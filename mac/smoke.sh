#!/bin/bash
# Opens the built app with example data and looks at what it does. For GitHub's Mac, where no Claude is installed.
set -uo pipefail
out="$1"; mkdir -p "$out"
data="$HOME/Library/Application Support/Claude/claude-code-sessions/example/example"
mkdir -p "$data" "$HOME/.claude/sessions" "$HOME/Library/Application Support/SessionPanel"
session() { # number, title, question, minutes ago
  local t=$(( ($(date +%s) - $4 * 60) * 1000 ))
  printf '{"title":"%s","postTurnSummary":{"needs_action":"%s"},"lastTurnEdgeAt":%s,"lastActivityAt":%s,"lastFocusedAt":%s}' "$2" "$3" $t $t $t > "$data/local_0000000$1-0000-0000-0000-000000000000.json"
}
session 1 "Fix login timeout" "Retry two times or three times?" 4
session 2 "שיפור החיפוש" "להוסיף אינדקס לטבלה?" 35
session 3 "Weekly report" "" 65
echo '{"X":200,"Y":120,"Notify":2}' > "$HOME/Library/Application Support/SessionPanel/state.json"
picture() { screencapture -x "$out/$1.png" || echo "no picture $1"; }
running() { pgrep -x SessionPanel >/dev/null && echo "$1: running" || echo "$1: NOT RUNNING"; }

rm -rf "/Applications/Session Panel.app"; cp -R "dist/Session Panel.app" /Applications/
open "/Applications/Session Panel.app"; sleep 3; picture 0-first-seconds; sleep 5
running "after opening"; picture 1-open
session 4 "Rename the API fields" "Keep the old names too?" 0; sleep 6
running "after a new question"; picture 2-new-question
osascript -e 'tell application "System Events" to key code 18 using {control down, option down}' && sleep 3; picture 3-shortcut-folds
osascript -e 'tell application "System Events" to key code 18 using {control down, option down}' && sleep 3; picture 4-shortcut-opens
log show --last 1m --info --style compact --predicate 'process == "usernoted"' | grep -o 'Presentation reply.*sessionpanel.*' || echo "NO NOTIFICATION"
click() { osascript -e "tell application \"System Events\" to click at {$1}" >/dev/null || echo "no click $1"; sleep 2; }
click 446,140; picture 5-settings
click 787,14; picture 6-menu; osascript -e 'tell application "System Events" to key code 53'; sleep 1
ps -Ao pid,%cpu,rss,comm | grep '[S]essionPanel$'
"/Applications/Session Panel.app/Contents/MacOS/SessionPanel" --check
open "/Applications/Session Panel.app"; sleep 2; running "after opening it twice"; pgrep -x SessionPanel | wc -l

exe="/Applications/Session Panel.app/Contents/MacOS/SessionPanel"; login="$HOME/Library/LaunchAgents/io.github.idanazama.sessionpanel.plist"
pkill -x SessionPanel; "$exe" --login on; plutil -lint "$login"; launchctl bootstrap "gui/$(id -u)" "$login"; sleep 6
running "after a login"
"$exe" --login off; [ -f "$login" ] && echo "LOGIN FILE STAYS"
[ -f "$HOME/Library/Application Support/SessionPanel/error.log" ] && { echo "ERROR LOG:"; cat "$HOME/Library/Application Support/SessionPanel/error.log"; exit 1; }
pgrep -x SessionPanel >/dev/null
