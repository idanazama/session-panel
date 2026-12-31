using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using Avalonia.Input;

namespace SessionPanel;

/// <summary>What the panel needs from macOS itself. On another system every call does nothing, so that the window can be tried there.</summary>
static unsafe class Mac
{
    const string Name = "io.github.idanazama.sessionpanel";

    // The window loads this by itself. The check of the app has no window.
    static Mac()
    {
        if (OperatingSystem.IsMacOS()) NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
    }

    /// <summary>The user clicked the notification of this session.</summary>
    public static Action<string>? NotificationClicked;

    // ---- opening links ----

    public static bool OpenUrl(string url)
    {
        try
        {
            // The address is an argument of its own, so nothing in it can become another command.
            using var p = OperatingSystem.IsMacOS() ? Process.Start(new ProcessStartInfo("/usr/bin/open", [url])) : Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }

    // ---- opening at login ----

    /// <summary>SessionPanel.app, or null when the program runs outside of an app.</summary>
    static string? App => AppContext.BaseDirectory.Split("/Contents/MacOS") is [var app, _, ..] && app.EndsWith(".app") ? app : null;
    static string LoginFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", Name + ".plist");

    public static bool OpensAtLogin
    {
        get => OperatingSystem.IsMacOS() && File.Exists(LoginFile);
        set
        {
            if (!OperatingSystem.IsMacOS()) return;
            if (!value) { File.Delete(LoginFile); return; }
            if (App is not { } app) return;
            Directory.CreateDirectory(Path.GetDirectoryName(LoginFile)!);
            File.WriteAllText(LoginFile, $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0"><dict>
                  <key>Label</key><string>{Name}</string>
                  <key>ProgramArguments</key><array><string>/usr/bin/open</string><string>-g</string><string>{SecurityElement.Escape(app)}</string></array>
                  <key>RunAtLoad</key><true/>
                </dict></plist>
                """);
        }
    }

    // ---- the window ----

    /// <summary>On every desktop, and also beside an app that fills the screen.</summary>
    public static void ShowOnAllDesktops(nint window)
    {
        if (OperatingSystem.IsMacOS() && window != 0) Send(window, Sel("setCollectionBehavior:"), (nint)(1 | 1 << 8));
    }

    public static void BringForward()
    {
        if (OperatingSystem.IsMacOS()) Send(Send(Class("NSApplication"), Sel("sharedApplication")), Sel("activateIgnoringOtherApps:"), 1);
    }

    static nint Workspace => Send(Class("NSWorkspace"), Sel("sharedWorkspace"));

    /// <summary>False when the user asked macOS for less motion.</summary>
    public static bool Motion => !OperatingSystem.IsMacOS() || (byte)Send(Workspace, Sel("accessibilityDisplayShouldReduceMotion")) == 0;

    /// <summary>The process of the app that is in front.</summary>
    public static int FrontProcess =>
        OperatingSystem.IsMacOS() && Send(Workspace, Sel("frontmostApplication")) is not 0 and var app ? (int)Send(app, Sel("processIdentifier")) : 0;

    // ---- shortcuts that work in every app ----

    [StructLayout(LayoutKind.Sequential)] struct HotKey { public uint Owner, Id; }
    [StructLayout(LayoutKind.Sequential)] struct EventKind { public uint Class, Kind; }

    static Action<int>? onHotKey;
    static readonly Dictionary<int, nint> hotKeys = [];

    public static void ListenToHotKeys(Action<int> pressed)
    {
        onHotKey = pressed;
        if (!OperatingSystem.IsMacOS()) return;
        var kind = new EventKind { Class = 0x6B657962, Kind = 5 }; // 'keyb', pressed
        InstallEventHandler(GetEventDispatcherTarget(), &OnHotKey, 1, &kind, 0, null);
    }

    /// <summary>Takes these keys instead of the ones that had this number before. False when another app has them.</summary>
    public static bool SetHotKey(int id, KeyGesture? keys)
    {
        if (hotKeys.Remove(id, out var old)) UnregisterEventHotKey(old);
        if (keys is null || !OperatingSystem.IsMacOS()) return keys is not null;
        uint with = 0;
        if (keys.KeyModifiers.HasFlag(KeyModifiers.Meta)) with |= 0x100;
        if (keys.KeyModifiers.HasFlag(KeyModifiers.Shift)) with |= 0x200;
        if (keys.KeyModifiers.HasFlag(KeyModifiers.Alt)) with |= 0x800;
        if (keys.KeyModifiers.HasFlag(KeyModifiers.Control)) with |= 0x1000;
        nint taken = 0;
        if (Shortcut.Code(keys.Key) is not { } code || RegisterEventHotKey(code, with, new HotKey { Owner = 0x53506E6C, Id = (uint)id }, GetEventDispatcherTarget(), 0, &taken) != 0) return false;
        hotKeys[id] = taken;
        return true;
    }

    [UnmanagedCallersOnly]
    static int OnHotKey(nint next, nint pressed, nint data)
    {
        HotKey key;
        if (GetEventParameter(pressed, 0x2D2D2D2D, 0x686B6964, null, (uint)sizeof(HotKey), null, &key) == 0) // the number of the shortcut
            try { onHotKey?.Invoke((int)key.Id); }
            catch (Exception e) { Program.Log(e); } // an exception must not reach macOS
        return 0;
    }

    const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    [DllImport(Carbon)] static extern nint GetEventDispatcherTarget();
    [DllImport(Carbon)] static extern int InstallEventHandler(nint target, delegate* unmanaged<nint, nint, nint, int> handler, uint count, EventKind* kinds, nint data, nint* made);
    [DllImport(Carbon)] static extern int RegisterEventHotKey(uint key, uint with, HotKey id, nint target, uint options, nint* made);
    [DllImport(Carbon)] static extern int UnregisterEventHotKey(nint hotKey);
    [DllImport(Carbon)] static extern int GetEventParameter(nint from, uint name, uint type, uint* actualType, uint size, uint* actualSize, HotKey* value);

    // ---- notifications ----

    static nint center;

    static bool FindCenter()
    {
        if (!OperatingSystem.IsMacOS() || App is null || Send(Send(Class("NSBundle"), Sel("mainBundle")), Sel("bundleIdentifier")) == 0) return false; // macOS ends a program that asks without an app
        NativeLibrary.Load("/System/Library/Frameworks/UserNotifications.framework/UserNotifications");
        center = Send(Class("UNUserNotificationCenter"), Sel("currentNotificationCenter"));
        return center != 0;
    }

    static readonly ManualResetEventSlim told = new();
    static nint permission = -1;

    /// <summary>What the user answered when macOS asked about notifications. For the check of the app.</summary>
    public static string NotificationState()
    {
        if (!FindCenter()) return "only inside of the app";
        Send(center, Sel("getNotificationSettingsWithCompletionHandler:"), Block((nint)(delegate* unmanaged<nint, nint, void>)&OnSettings));
        told.Wait(3000);
        return permission switch { 0 => "not asked yet", 1 => "not allowed, or not answered yet", 2 => "allowed", -1 => "macOS did not say", var other => $"{other}" };
    }

    [UnmanagedCallersOnly] static void OnSettings(nint block, nint settings) { permission = Send(settings, Sel("authorizationStatus")); told.Set(); }

    /// <summary>Asks for permission the first time. macOS remembers the answer.</summary>
    public static void SetUpNotifications()
    {
        if (!FindCenter()) return;

        var type = objc_allocateClassPair(Class("NSObject"), "SessionPanelNotifications", 0);
        class_addMethod(type, Sel("userNotificationCenter:didReceiveNotificationResponse:withCompletionHandler:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnClicked, "v@:@@@?");
        class_addMethod(type, Sel("userNotificationCenter:willPresentNotification:withCompletionHandler:"), (nint)(delegate* unmanaged<nint, nint, nint, nint, nint, void>)&OnShown, "v@:@@@?");
        objc_registerClassPair(type);
        Send(center, Sel("setDelegate:"), Send(type, Sel("new"))); // the center keeps no hold of it, and it is never freed
        Send(center, Sel("removeAllDeliveredNotifications")); // from the last run; the panel shows who waits now
        Send(center, Sel("requestAuthorizationWithOptions:completionHandler:"), 2 | 4, Block((nint)(delegate* unmanaged<nint, byte, nint, void>)&OnAnswer)); // sound and banner
    }

    /// <summary>Stays in the notification center until <see cref="TakeBack"/>. A click opens the session.</summary>
    public static void Notify(string id, string title, string text, bool sound)
    {
        if (center == 0) return;
        var content = Send(Class("UNMutableNotificationContent"), Sel("new"));
        Send(content, Sel("setTitle:"), Text(title));
        Send(content, Sel("setBody:"), Text(text));
        if (sound) Send(content, Sel("setSound:"), Send(Class("UNNotificationSound"), Sel("soundNamed:"), Text("Waiting.wav"))); // in the Resources of the app
        var request = Send(Class("UNNotificationRequest"), Sel("requestWithIdentifier:content:trigger:"), Text(id), content, 0);
        Send(center, Sel("addNotificationRequest:withCompletionHandler:"), request, 0);
        Send(content, Sel("release"));
    }

    public static void TakeBack(string id)
    {
        if (center != 0) Send(center, Sel("removeDeliveredNotificationsWithIdentifiers:"), Send(Class("NSArray"), Sel("arrayWithObject:"), Text(id)));
    }

    [UnmanagedCallersOnly]
    static void OnAnswer(nint block, byte allowed, nint error)
    {
        if (error != 0 && Send(error, Sel("code")) != 1) Program.Log(new InvalidOperationException("Notifications: " + Read(error))); // 1: the user did not allow them
    }

    [UnmanagedCallersOnly]
    static void OnClicked(nint self, nint selector, nint from, nint response, nint done)
    {
        var id = Send(Send(Send(response, Sel("notification")), Sel("request")), Sel("identifier"));
        if (Marshal.PtrToStringUTF8(Send(id, Sel("UTF8String"))) is { } session) NotificationClicked?.Invoke(session);
        ((delegate* unmanaged<nint, void>)Marshal.ReadIntPtr(done, 16))(done);
    }

    // Without this macOS shows nothing while the panel itself is in front.
    [UnmanagedCallersOnly]
    static void OnShown(nint self, nint selector, nint from, nint notification, nint show) =>
        ((delegate* unmanaged<nint, nuint, void>)Marshal.ReadIntPtr(show, 16))(show, 2 | 8 | 16); // sound, notification center, banner

    // ---- Objective-C ----

    static readonly Dictionary<nint, nint> blocks = [];

    /// <summary>A function in the form in which Objective-C takes one. It holds no data, so each is made once and stays.</summary>
    static nint Block(nint function)
    {
        if (blocks.TryGetValue(function, out var made)) return made;
        var description = (nuint*)NativeMemory.AllocZeroed(2, (nuint)sizeof(nuint));
        description[1] = 32;
        var block = (nint*)NativeMemory.AllocZeroed(4, (nuint)sizeof(nint));
        block[0] = NativeLibrary.GetExport(NativeLibrary.Load("/usr/lib/libSystem.dylib"), "_NSConcreteGlobalBlock");
        *(int*)&block[1] = 1 << 28; // global: macOS neither copies nor frees it
        block[2] = function;
        block[3] = (nint)description;
        return blocks[function] = (nint)block;
    }

    static nint Class(string name) => objc_getClass(name);
    static nint Sel(string name) => sel_registerName(name);
    static nint Text(string text) => SendText(Class("NSString"), Sel("stringWithUTF8String:"), text);
    static string Read(nint error) => Marshal.PtrToStringUTF8(Send(Send(error, Sel("description")), Sel("UTF8String"))) ?? "unknown error";

    const string Runtime = "/usr/lib/libobjc.A.dylib";
    [DllImport(Runtime)] static extern nint objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Runtime)] static extern nint sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [DllImport(Runtime)] static extern nint objc_allocateClassPair(nint parent, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nint extra);
    [DllImport(Runtime)] static extern void objc_registerClassPair(nint type);
    [DllImport(Runtime)] static extern byte class_addMethod(nint type, nint selector, nint function, [MarshalAs(UnmanagedType.LPUTF8Str)] string encoding);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] static extern nint Send(nint to, nint selector);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] static extern nint Send(nint to, nint selector, nint a);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] static extern nint Send(nint to, nint selector, nint a, nint b);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] static extern nint Send(nint to, nint selector, nint a, nint b, nint c);
    [DllImport(Runtime, EntryPoint = "objc_msgSend")] static extern nint SendText(nint to, nint selector, [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
}
