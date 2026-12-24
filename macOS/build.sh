#!/bin/zsh
set -e
cd "${0:A:h}/.."
export CLANG_MODULE_CACHE_PATH="${TMPDIR:-/private/tmp}/pukey-clang"
export SWIFT_MODULE_CACHE_PATH="${TMPDIR:-/private/tmp}/pukey-swift"
swiftc -O -target arm64-apple-macos13.0 -framework AppKit -framework CoreGraphics -framework ScreenCaptureKit macOS/Pet.swift macOS/Track.swift macOS/Outline.swift macOS/Music.swift macOS/Playback.swift macOS/Motion.swift macOS/Preferences.swift macOS/Crossing.swift macOS/Seam.swift macOS/Live.swift macOS/Updater.swift macOS/Tuning.swift macOS/NumberField.swift -o macOS/PukeyGoddessPet
app=macOS/dist/PukeyGoddessPet.app
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp macOS/PukeyGoddessPet "$app/Contents/MacOS/PukeyGoddessPet"
cp macOS/AppIcon.icns "$app/Contents/Resources/AppIcon.icns"
cp macOS/Info.plist "$app/Contents/Info.plist"
rm -rf "$app/Contents/Resources/Assets"
cp -R src/FxePet/Assets "$app/Contents/Resources/Assets"
codesign --force --sign - "$app"
echo "Built $app"
