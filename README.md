# Session Panel

See which Claude Code session needs you. A small window for Windows and Mac that shows all of them.

[![Download for Windows from the Microsoft Store, coming soon](docs/download-store.svg)](https://apps.microsoft.com/detail/9P7MK6X1GGRN) [![Download for Windows without the Store](docs/download-windows.svg)](https://github.com/idanazama/session-panel/releases/latest/download/SessionPanel.exe) [![Download for Mac, beta, for Apple chips](docs/download-mac.svg)](https://github.com/idanazama/session-panel/releases/latest/download/SessionPanel-mac-arm64.zip)

If you work with many sessions in the Claude desktop app, it is easy to miss one that is waiting for your answer. This panel stays on top of your other windows and shows them all in one place.

https://github.com/user-attachments/assets/64ef7998-4da7-4526-8456-198b6d39cbe5

The sessions in the videos are examples. There is also [a longer video with a voice](#every-feature-step-by-step) that explains every feature.

## What it does

- **Shows every session by status:** waiting for you (with the question), working (the dot blinks, also while a task runs in the background), and finished.
- **Fills by itself.** Write to a session and it comes to the panel, even if you removed it before. A session that only another session wakes up does not, unless it has a question for you.
- **Opens a session with one click** in the Claude app.
- **Goes back and forward** between the last sessions you were in.
- **Pin** a session to keep it at the top. **Star** a session to put it first in its list.
- **Cleans up** old sessions from the panel. They stay in Claude.
- **Tells you** with a notification when a starred session starts to wait. The Store version and the Mac version also play a short sound. In the settings you can choose all sessions, or none.
- **Folds** to a small label, for example "3 waiting".
- Six colors, light and dark, three text sizes, any window size.

### Every feature, step by step

https://github.com/user-attachments/assets/b7e04520-6179-4d1f-8efa-ed346b2892f3

Two minutes. Turn the sound on to hear the explanation. If it does not play here, [open the file](docs/session-panel.mp4).

## Install

### Windows, from the Microsoft Store

**Coming soon:** Microsoft is checking this version, and until then the Store page is empty. It will be the easiest way: click **Get**, and open **Session Panel** from the Start menu. There is no warning, nothing else to install, and the Store updates it by itself.

### Windows, without the Store

1. Click the second button above, and put the file in a folder where it can stay, for example a new folder in Documents.
2. Double-click it. Windows shows a blue warning, because the program is not signed: click **More info**, then **Run anyway**. If your company blocks it, ask your IT team.
3. If Windows says that .NET is missing, install the [.NET Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64, version 9 or later) from Microsoft, and open the panel again. Many developers already have it.

Both need Windows 11 (64-bit). Windows 10 should work too, but nobody has tried it yet.

**Update:** click **Quit** in the settings, and put the new file in place of the old one. Your settings stay. **Remove:** turn off **Start with Windows**, click **Quit**, and delete the folder.

### Mac (beta)

1. Click the third button above, open the zip, and move **Session Panel** to Applications.
2. Open it. The first time, macOS says that it does not know the developer. Go to **System Settings > Privacy & Security** and click **Open Anyway**. If your company blocks it, ask your IT team.
3. macOS asks if Session Panel may send notifications. Click **Allow** to know when a session waits for you.

It needs a Mac with an Apple chip (M1 or later) and macOS 14 or later. It is new: if something does not work, please [open an issue](https://github.com/idanazama/session-panel/issues).

**Update:** quit the panel and put the new app in place of the old one. **Remove:** turn off **Open at login**, quit, and move the app to the Trash.

### On every computer

You need the Claude desktop app, with Claude Code sessions on this computer. Cloud sessions do not show. To open the panel every time the computer starts, click the gear and turn on **Start with Windows** or **Open at login**.

### Windows, with a script

For an entry in the Start menu, download the zip from the [latest release](../../releases/latest), take all the files out of it, and run this in PowerShell in that folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Run it with `-Uninstall` to remove the panel. In a clone of this repository the same command builds the program first, and needs the .NET SDK 9 or later.

## Use

| To do this | Do that |
|---|---|
| Open or fold the panel | `Ctrl+Alt+1`, on a Mac `⌃⌥1` |
| Add the session you are in | `Ctrl+Alt+2`, on a Mac `⌃⌥2` |
| Open a session | Click it |
| Star, pin or remove a session | Point at it and use the buttons on the right |
| Clean up a list | Click the broom beside its title |
| Move or resize the panel | Drag the title, or an edge. Double-click an edge to reset the size |
| Change keys, colors and more | Click the gear |

The X only hides the panel. To stop it, open the settings and click **Quit**.

## Good to know

- **Privacy:** the panel only reads files that Claude keeps on your computer. It never changes them and sends nothing over the network. Your choices are saved in a file on your computer. More in [PRIVACY.md](PRIVACY.md).
- **It can break after a Claude update.** It reads Claude's own files, and their format is not documented. If the panel shows nothing after an update, look for a new version here.
- **Load:** about 1% of one processor core when idle, and about 130 MB of memory (about 200 MB on a Mac).
- **Not an official product.** It is not made, supported or approved by Anthropic. Claude is a trademark of Anthropic.

## For developers

The Windows version is one WPF project with no packages, in `SessionPanel/`. The Mac version is in `mac/`: a window in [Avalonia](https://avaloniaui.net) with the same rules.

| File | What is in it |
|---|---|
| `Board.cs` | The rules: what shows, in which list, in what order. Also reads Claude's files |
| `History.cs` | The back and forward arrows |
| `Shortcut.cs` | The keyboard shortcuts |
| `Palette.cs` | The colors |
| `Views.cs` | What a row and a list show |
| `PanelWindow.xaml(.cs)` | The window |
| `SelfTest.cs` | Checks for all of the above, also for readable colors |

Run the checks:

```powershell
dotnet publish SessionPanel -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
.\dist\SessionPanel.exe --selftest | Out-Default
```

`store/build.ps1` makes the package for the Microsoft Store. `mac/build.sh` makes the Mac app, on a Mac with the .NET SDK 10. [mac/TESTING.md](mac/TESTING.md) is a list of tests for it.

Sessions come from the `claude-code-sessions` folder in Claude's data folder, which is not in the same place on every computer (see `SessionsDirs` in `Board.cs`). Their live status comes from `~\.claude\sessions`. A click opens a `claude://` link.

## License

Made by [Idan Azama](https://github.com/idanazama). [MIT](LICENSE) license. The Mac version contains work of others: [notices](mac/NOTICES.md).
