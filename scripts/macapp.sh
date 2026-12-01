#!/usr/bin/env bash
# Turns one program of a published macOS folder (from release.sh) into an .app bundle with the program
# icon, so it starts with a double click in the Finder and shows its icon in the Dock. The program file
# is moved into the bundle (Contents/MacOS); everything else stays in the folder.
#
#   scripts/macapp.sh <published folder> <program file> <app name> <bundle id> <version>
set -euo pipefail

if [[ $# -ne 5 ]]; then
    echo "Usage: $0 <published folder> <program file> <app name> <bundle id> <version>" >&2
    exit 1
fi
dir=$1 exe=$2 name=$3 id=$4 version=$5
root="$(cd "$(dirname "$0")/.." && pwd)"
[[ -f $dir/$exe ]] || { echo "Error: $dir/$exe not found." >&2; exit 1; }

app=$dir/$name.app
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
mv "$dir/$exe" "$app/Contents/MacOS/$exe"
chmod +x "$app/Contents/MacOS/$exe"
cp "$root/packaging/icons/ags-translation-editor.icns" "$app/Contents/Resources/"
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleDevelopmentRegion</key><string>en</string>
    <key>CFBundleDisplayName</key><string>$name</string>
    <key>CFBundleName</key><string>$name</string>
    <key>CFBundleExecutable</key><string>$exe</string>
    <key>CFBundleIdentifier</key><string>$id</string>
    <key>CFBundleIconFile</key><string>ags-translation-editor</string>
    <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$version</string>
    <key>CFBundleVersion</key><string>$version</string>
    <key>LSMinimumSystemVersion</key><string>12.0</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST
echo "App bundle: $app"
