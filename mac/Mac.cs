using System.Diagnostics;

namespace SessionPanel;

/// <summary>What the panel needs from macOS itself.</summary>
static class Mac
{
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

    public static bool OpensAtLogin { get; set; } // comes with the rest of the Mac parts
}
