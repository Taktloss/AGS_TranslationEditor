## Downloads

| System | File |
|---|---|
| Windows (most PCs) | `…-win-x64.zip` |
| Windows on ARM | `…-win-arm64.zip` |
| Linux (most PCs) | `…-linux-x64.tar.gz` |
| Linux on ARM (e.g. Raspberry Pi 4/5, 64-bit) | `…-linux-arm64.tar.gz` |
| Linux, as AppImage (download, make executable, start) | `…-x86_64.AppImage` |
| Linux on ARM, as AppImage | `…-aarch64.AppImage` |
| macOS, Apple Silicon (M1 and newer) | `…-osx-arm64.tar.gz` |
| macOS, Intel | `…-osx-x64.tar.gz` |

Each archive contains the translator (`AGS_TranslationEditor`), the font editor
(`AGSFontEditor.App`), the command line tool (`AGSTranslate`) and the user guide (`docs/`).
No .NET installation is needed. The AppImage starts the translator; `--cli` runs `AGSTranslate`
(e.g. `./AGS_TranslationEditor-…-x86_64.AppImage --cli mcp`) and `--font-editor` the font editor.

**macOS:** the translator and the font editor are apps with icon (`AGS Translation Editor.app`,
`AGS Font Editor.app`) in the unpacked folder; `AGSTranslate` stays a command line tool. The apps are not notarized. After unpacking, remove the download quarantine once:
`xattr -dr com.apple.quarantine AGS_TranslationEditor-*`

SHA-256 checksums: `SHA256SUMS.txt`
