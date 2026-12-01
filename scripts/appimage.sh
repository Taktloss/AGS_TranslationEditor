#!/usr/bin/env bash
# Packs a published Linux folder (from release.sh) into an AppImage: one file that runs on most Linux
# systems without unpacking. The translation editor starts by default; "--cli" runs AGSTranslate and
# "--font-editor" the font and image editor (see packaging/appimage/AppRun).
#
#   scripts/appimage.sh <published folder> <x86_64|aarch64> <output.AppImage>
#
# Needs mksquashfs (squashfs-tools) and the AppImage runtime of the architecture, runtime-x86_64 or
# runtime-aarch64 from https://github.com/AppImage/type2-runtime/releases, in $APPIMAGE_RUNTIME_DIR
# (default ~/.cache/agstranslate-appimage). The runtime is only put in front of the image, not run.
set -euo pipefail

if [[ $# -ne 3 ]] || [[ $2 != x86_64 && $2 != aarch64 ]]; then
    echo "Usage: $0 <published folder> <x86_64|aarch64> <output.AppImage>" >&2
    exit 1
fi
src=$1 arch=$2 output=$3
root="$(cd "$(dirname "$0")/.." && pwd)"
runtime=${APPIMAGE_RUNTIME_DIR:-$HOME/.cache/agstranslate-appimage}/runtime-$arch
if [[ ! -f $runtime ]]; then
    echo "Error: $runtime not found (AppImage runtime, see the comment in $0)." >&2
    exit 1
fi
command -v mksquashfs >/dev/null || { echo "Error: mksquashfs not found (install squashfs-tools)." >&2; exit 1; }

work=$(mktemp -d)
trap 'rm -rf -- "$work"' EXIT
appdir=$work/AppDir
cp -r "$src" "$appdir"
cp "$root/packaging/appimage/AppRun" "$appdir/AppRun"
chmod +x "$appdir/AppRun"
cp "$root/packaging/appimage/ags-translation-editor.desktop" "$root/packaging/appimage/ags-translation-editor.png" "$appdir/"
ln -s ags-translation-editor.png "$appdir/.DirIcon"

mksquashfs "$appdir" "$work/image.squashfs" -root-owned -noappend -comp zstd -quiet
cat "$runtime" "$work/image.squashfs" > "$output"
chmod +x "$output"
echo "AppImage: $output"
