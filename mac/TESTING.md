# Testing the Mac version

For someone with a Mac and the Claude desktop app who wants to help. Give this page to Claude Code on that Mac and say: **"Follow this page and give me the report."** It takes about 15 minutes. Claude does the technical part, and asks you about what only a person can see.

## Rules for Claude

- Do not show names, questions or content of sessions in the report. Only numbers, yes or no, and error texts.
- Ask before each step that changes something on this Mac. Those steps are marked with **(ask)**.
- If macOS or the company of this Mac blocks a step, stop there, write down the exact message, and do not look for a way around it.
- When something fails, write what happened and go on with the next test. Do not fix the code.

## 1. Get the app

Use the way that the person who sent you this page chose. If they did not say, use A.

**A. Build it here.** This needs the .NET SDK 10 from Microsoft. Check with `dotnet --list-sdks`. If it is missing, get it into a folder of its own **(ask)**. It needs no administrator, and it can be deleted at the end:

```bash
curl -sSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh
bash /tmp/dotnet-install.sh --channel 10.0 --install-dir ~/session-panel-dotnet
export DOTNET_ROOT=~/session-panel-dotnet PATH=~/session-panel-dotnet:$PATH
```

Then build. It takes about a minute:

```bash
git clone --branch mac https://github.com/idanazama/session-panel.git
cd session-panel
dotnet run --project mac -c Release -- --selftest    # has to say: selftest ok
mac/build.sh
```

The app is now `dist/Session Panel.app`.

**B. A file that you received.** Open the zip. The first time, macOS says that it does not know the developer. The person can allow it in **System Settings > Privacy & Security > Open Anyway**. Do not do this for them, and do not remove the mark that macOS puts on downloaded files.

## 2. Open it

1. Copy the app to the Applications folder **(ask)** and open it: `open "/Applications/Session Panel.app"`
2. macOS asks if Session Panel may send notifications. The person should choose **Allow**. If they missed the question: **System Settings > Notifications > Session Panel**.
3. Run the check and copy all of its lines into the report. It prints no names:

```bash
"/Applications/Session Panel.app/Contents/MacOS/SessionPanel" --check
```

## 3. What only a person can see

Ask the person these questions, one by one, and write down each answer.

| # | Do this | It is right when |
|---|---|---|
| 1 | Look at the panel | It shows your sessions, with sharp text and rounded corners. All titles start at the left, also in Hebrew |
| 2 | Compare it with the list in Claude | Waiting, working and finished sessions are in the right list |
| 3 | Click a session | It opens in Claude |
| 4 | Click another app | The panel stays on top of it |
| 5 | Go to another desktop, and to an app that fills the screen | The panel is there too |
| 6 | Drag the title, then an edge | It moves, and it changes its size |
| 7 | Point at a session and click the star, the pin and the X | Each one works. After the X there is an Undo |
| 8 | Click the broom beside a list, then Cancel | A question opens and closes |
| 9 | Press `⌃⌥1` twice, while another app is in front | The panel folds to a small label, and opens again |
| 10 | Drag the small label, then click it | It moves, and a click opens the panel |
| 11 | Look at a session in Claude and press `⌃⌥2` | The panel says that it was added, or that it is already there |
| 12 | Close the panel with its X, then press `⌃⌥1` | It comes back |
| 13 | Look at the menu bar | There is an icon with three lines. Its menu opens the panel |
| 14 | In the settings (the gear), change the color, the theme and the text size | Each one changes at once |
| 15 | In the settings, click a shortcut and press other keys, for example `⌃⌥K` | It is saved, and the new keys work. Put the old ones back |

## 4. Notifications

1. In the settings of the panel choose **All** under "Notify me when a session waits", and leave **Play a sound** on.
2. Open a second session in Claude and write: `Wait 20 seconds, then ask me one question and stop.` Go to another app at once.
3. Ask the person:

| # | It is right when |
|---|---|
| 16 | A notification comes with the question |
| 17 | There is a short sound of two notes |
| 18 | The notification is still in the notification center after a minute |
| 19 | A click on it opens that session |
| 20 | After the person answers in Claude, the notification is gone |
| 21 | While the session works, its dot in the panel blinks |

## 5. Opening at login

1. Turn on **Open at login** in the settings.
2. Check: `ls ~/Library/LaunchAgents/io.github.idanazama.sessionpanel.plist`
3. If the person agrees, they log out and in again. The panel should open by itself.
4. Turn it off again if they do not want to keep it.

## 6. Load and errors

```bash
ps -Ao %cpu,rss,comm | grep '[S]essionPanel$'     # three times, 10 seconds apart
cat ~/Library/Application\ Support/SessionPanel/error.log
```

## 7. The report

Write it in this form, and nothing else:

```text
SESSION PANEL ON MAC: REPORT
Mac: <macOS version, chip, managed by a company: yes/no>
Way: <A built here / B file>. Blocked by macOS or the company: <no / the exact message>
Check:
<the lines of --check>
Tests: 1 ok, 2 ok, 3 FAILED, ...
What failed: <number: what happened instead>
Login: <ok / failed / not tried>
Load: <the three lines of ps>
Errors: <none / the text>
What felt wrong or strange: <in the words of the person>
```

## To remove it

Click **Quit** in the settings of the panel, then **(ask)**:

```bash
rm -rf "/Applications/Session Panel.app" ~/Library/Application\ Support/SessionPanel ~/Library/LaunchAgents/io.github.idanazama.sessionpanel.plist ~/session-panel-dotnet
```
