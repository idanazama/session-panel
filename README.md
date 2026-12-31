# Session Panel

See which Claude Code session needs you. A small window for Windows that shows all of them.

If you work with many sessions in the Claude desktop app, it is easy to miss one that is waiting for your answer. This panel stays on top of your other windows and shows them all in one place.

https://github.com/user-attachments/assets/b90753f4-2cd9-4565-920f-20997e4cf081

Turn the sound on to hear the explanation. The sessions in the video are examples. If it does not play here, [open the file](docs/session-panel.mp4).

## What it does

- **Shows every session by status:** waiting for you (with the question), working (the dot blinks, also while a task runs in the background), and finished.
- **Fills by itself.** Write to a session and it comes to the panel, even if you removed it before. A session that only another session wakes up does not, unless it has a question for you.
- **Opens a session with one click** in the Claude app.
- **Goes back and forward** between the last sessions you were in.
- **Pin** a session to keep it at the top. **Star** a session to put it first in its list.
- **Cleans up** old sessions from the panel. They stay in Claude.
- **Tells you** with a Windows notification when a starred session starts to wait. In the settings you can choose all sessions, or none.
- **Folds** to a small label, for example "3 waiting".
- Six colors, light and dark, three text sizes, any window size.

## What you need

- Windows 11 (64-bit). Windows 10 should work too, but nobody has tried it yet. There is no Mac version.
- The Claude desktop app, with Claude Code sessions on this computer. Cloud sessions do not show.
- .NET Desktop Runtime 9 or later, from Microsoft. Many developers already have it.

## Install

1. **[Download SessionPanel.exe](https://github.com/idanazama/session-panel/releases/latest/download/SessionPanel.exe)**
2. Put it in a folder where it can stay, for example a new folder in Documents.
3. Double-click it.

That is all. To open it every time Windows starts, click the gear and turn on **Start with Windows**.

**Windows shows a blue warning?** The program is not signed. Click **More info**, then **Run anyway**. If your company blocks it, ask your IT team.

**Windows says that .NET is missing?** Install the [.NET Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) from Microsoft, then open the panel again.

**Update:** click **Quit** in the settings, and put the new file in place of the old one. Your settings stay.

**Remove:** turn off **Start with Windows**, click **Quit**, and delete the folder.

### With a script

If you want an entry in the Start menu, download the zip from the [latest release](../../releases/latest), take all the files out of it, and run this in PowerShell in that folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

Run it with `-Uninstall` to remove the panel. In a clone of this repository the same command builds the program first, and needs the .NET SDK 9 or later.

## Use

| To do this | Do that |
|---|---|
| Open or fold the panel | `Ctrl+Alt+1` |
| Add the session you are in | `Ctrl+Alt+2` |
| Open a session | Click it |
| Star, pin or remove a session | Point at it and use the buttons on the right |
| Clean up a list | Click the broom beside its title |
| Move or resize the panel | Drag the title, or an edge. Double-click an edge to reset the size |
| Change keys, colors and more | Click the gear |

The X only hides the panel. To stop it, open the settings and click **Quit**.

## Good to know

- **Privacy:** the panel only reads files that Claude keeps on your computer. It never changes them and sends nothing over the network. Your choices are saved in `state.json`, beside the program. More in [PRIVACY.md](PRIVACY.md).
- **It can break after a Claude update.** It reads Claude's own files, and their format is not documented. If the panel shows nothing after an update, look for a new version here.
- **Load:** about 1% of one processor core when idle, and about 130 MB of memory.
- **Not an official product.** It is not made, supported or approved by Anthropic. Claude is a trademark of Anthropic.

## For developers

One WPF project with no packages, in `SessionPanel/`:

| File | What is in it |
|---|---|
| `Board.cs` | The rules: what shows, in which list, in what order. Also reads Claude's files |
| `History.cs` | The back and forward arrows |
| `Shortcut.cs` | The keyboard shortcuts |
| `Palette.cs` | The colors |
| `PanelWindow.xaml(.cs)` | The window |
| `SelfTest.cs` | Checks for all of the above, also for readable colors |

Run the checks:

```powershell
dotnet publish SessionPanel -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
.\dist\SessionPanel.exe --selftest | Out-Default
```

`store/build.ps1` makes the package for the Microsoft Store.

Sessions come from the `claude-code-sessions` folder in Claude's data folder, which is not in the same place on every computer (see `SessionsDirs` in `Board.cs`). Their live status comes from `~\.claude\sessions`. A click opens a `claude://` link.

## License

Made by [Idan Azama](https://github.com/idanazama). [MIT](LICENSE) license.
