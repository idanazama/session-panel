#!/bin/bash
# Builds "dist/Session Panel.app" and a zip of it. Runs on a Mac and needs the .NET SDK 10.
# usage: mac/build.sh [arm64|x64]    arm64 is for Apple chips, x64 for Intel. Without a choice: this Mac.
set -euo pipefail
cd "$(dirname "$0")/.."
arch="${1:-$([ "$(uname -m)" = arm64 ] && echo arm64 || echo x64)}"
app="dist/Session Panel.app"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' mac/SessionPanelMac.csproj)"
export AVALONIA_TELEMETRY_OPTOUT=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
dotnet publish mac -c Release -r "osx-$arch" --self-contained true -p:DebugType=none -o "$app/Contents/MacOS"
cp store/Sounds/Waiting.wav mac/NOTICES.md LICENSE "$app/Contents/Resources/"

icons="$(mktemp -d)/icon.iconset"
mkdir "$icons"
for size in 16 32 128 256 512; do
  sips -z $size $size mac/app-icon.png --out "$icons/icon_${size}x${size}.png" >/dev/null
  sips -z $((size * 2)) $((size * 2)) mac/app-icon.png --out "$icons/icon_${size}x${size}@2x.png" >/dev/null
done
iconutil -c icns "$icons" -o "$app/Contents/Resources/icon.icns"

cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
  <key>CFBundleIdentifier</key><string>io.github.idanazama.sessionpanel</string>
  <key>CFBundleName</key><string>Session Panel</string>
  <key>CFBundleDisplayName</key><string>Session Panel</string>
  <key>CFBundleExecutable</key><string>SessionPanel</string>
  <key>CFBundleIconFile</key><string>icon</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$version</string>
  <key>CFBundleVersion</key><string>$version</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>LSUIElement</key><true/>
  <key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST

# Not a signature of a known developer: only the seal without which an Apple chip runs nothing.
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
(cd dist && ditto -c -k --keepParent "Session Panel.app" "SessionPanel-mac-$arch.zip")
echo "Built $app $version for $arch"
