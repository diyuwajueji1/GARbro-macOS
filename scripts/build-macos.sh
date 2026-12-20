#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/GARbro.app"
ENGINE_DIR="$DIST_DIR/engine"
SIGN_IDENTITY="${CODESIGN_IDENTITY:--}" # default ad-hoc; set Developer ID for notarized release

echo "==> [1/4] Publishing self-contained .NET 10 osx-arm64 engine & garbro-cli..."
"$ROOT_DIR/scripts/build-core.sh" publish

echo "==> [2/4] Building native SwiftUI + AppKit GARbro executable..."
(cd "$ROOT_DIR/MacApp" && swift build -c release --disable-sandbox)
SWIFT_BIN="$ROOT_DIR/MacApp/.build/release/GARbro"
if [[ ! -x "$SWIFT_BIN" ]]; then
    SWIFT_BIN="$(cd "$ROOT_DIR/MacApp" && swift build -c release --disable-sandbox --show-bin-path)/GARbro"
fi

echo "==> [3/4] Assembling standalone GARbro.app bundle..."
rm -rf "$APP_BUNDLE"
mkdir -p "$APP_BUNDLE/Contents/MacOS" "$APP_BUNDLE/Contents/Resources/engine"
cp "$SWIFT_BIN" "$APP_BUNDLE/Contents/MacOS/GARbro"
cp "$ROOT_DIR/MacApp/Resources/Info.plist" "$APP_BUNDLE/Contents/Info.plist"
if [[ -n "${APP_VERSION:-}" ]]; then
    CLEAN_VER="${APP_VERSION#v}"
    SHORT_VER="${CLEAN_VER%%-*}"
    /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $SHORT_VER" "$APP_BUNDLE/Contents/Info.plist"
    /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $CLEAN_VER" "$APP_BUNDLE/Contents/Info.plist"
fi
cp -R "$ENGINE_DIR/"* "$APP_BUNDLE/Contents/Resources/engine/"
ln -sf "../Resources/engine/garbro-cli" "$APP_BUNDLE/Contents/MacOS/garbro-cli"

# Include GPLv2 license & third-party notices inside app Resources for distribution compliance
cp "$ROOT_DIR/LICENSE" "$APP_BUNDLE/Contents/Resources/LICENSE"
cp "$ROOT_DIR/LICENSE-UPSTREAM-MIT" "$APP_BUNDLE/Contents/Resources/LICENSE-UPSTREAM-MIT"
cp "$ROOT_DIR/THIRD_PARTY_NOTICES.md" "$APP_BUNDLE/Contents/Resources/THIRD_PARTY_NOTICES.md"

python3 "$ROOT_DIR/scripts/make-icns.py" "$APP_BUNDLE/Contents/Resources/AppIcon.icns"

echo "==> [4/4] Code signing nested binaries & GARbro.app (identity: $SIGN_IDENTITY)..."
ENTITLEMENTS="$ROOT_DIR/MacApp/Resources/GARbro.entitlements"
SIGN_FLAGS=(--force --sign "$SIGN_IDENTITY")
if [[ "$SIGN_IDENTITY" != "-" ]]; then
    SIGN_FLAGS+=(--options runtime --timestamp)
fi

# Sign nested native dylibs without entitlements, then .NET host with JIT entitlements, then main Swift app bundle
find "$APP_BUNDLE/Contents/Resources/engine" -type f -name "*.dylib" | while read -r dylib; do
    codesign "${SIGN_FLAGS[@]}" "$dylib"
done
codesign "${SIGN_FLAGS[@]}" --entitlements "$ENTITLEMENTS" "$APP_BUNDLE/Contents/Resources/engine/garbro-cli"
codesign "${SIGN_FLAGS[@]}" "$APP_BUNDLE/Contents/MacOS/GARbro"
codesign "${SIGN_FLAGS[@]}" "$APP_BUNDLE"
codesign --verify --deep --strict "$APP_BUNDLE"

echo ""
echo "Built standalone macOS app successfully:"
echo "  App : $APP_BUNDLE"
echo "  CLI : $APP_BUNDLE/Contents/MacOS/garbro-cli"
du -sh "$APP_BUNDLE"
