#!/bin/bash
# Builds mac/build/Keepers.app for Apple silicon and Intel with Apple's command line tools (xcode-select --install).
#   ./build.sh        the app        ./build.sh test    the test runner
set -euo pipefail
cd "$(dirname "$0")"; mkdir -p build
FLAGS=(-O -Xfrontend -warn-long-expression-type-checking=800 -swift-version 5 -parse-as-library -framework AppKit -framework ImageIO)
SDK=$(xcrun --show-sdk-path)
if [ "${1:-}" = test ]; then swiftc "${FLAGS[@]}" -D TESTS -sdk "$SDK" src/*.swift test/*.swift -o build/KeepersTest; echo "Built build/KeepersTest"; exit; fi
VERSION=${VERSION:-1.0.0}; APP=build/Keepers.app; rm -rf "$APP"; mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
for arch in arm64 x86_64; do swiftc "${FLAGS[@]}" -target $arch-apple-macos12.0 -sdk "$SDK" src/*.swift -o build/Keepers-$arch & done; wait %1; wait %2
lipo -create build/Keepers-arm64 build/Keepers-x86_64 -output "$APP/Contents/MacOS/Keepers"; rm build/Keepers-arm64 build/Keepers-x86_64
sed "s/VERSION/$VERSION/" Info.plist > "$APP/Contents/Info.plist"
SET=build/Keepers.iconset; rm -rf $SET; mkdir $SET
for s in 16 32 128 256 512; do sips -z $s $s icon.png --out $SET/icon_${s}x$s.png >/dev/null; sips -z $((s*2)) $((s*2)) icon.png --out $SET/icon_${s}x$s@2x.png >/dev/null; done
iconutil -c icns $SET -o "$APP/Contents/Resources/Keepers.icns"; rm -rf $SET
codesign --force --sign - "$APP"          # signed locally, not with an Apple developer account
echo "Built $APP ($(du -sk "$APP" | cut -f1) KB)"
