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
# Keep local build paths and symbols in the build tree, outside the signed app.
strip -S -x "$APP_BUNDLE/Contents/MacOS/GARbro"
plutil -lint "$ROOT_DIR/MacApp/Resources/"*.lproj/*.strings
cp -R "$ROOT_DIR/MacApp/Resources/"*.lproj "$APP_BUNDLE/Contents/Resources/"
cp "$ROOT_DIR/MacApp/Resources/Info.plist" "$APP_BUNDLE/Contents/Info.plist"
if [[ -n "${APP_VERSION:-}" ]]; then
    CLEAN_VER="${APP_VERSION#v}"
    SHORT_VER="${CLEAN_VER%%-*}"
    /usr/libexec/PlistBuddy -c "Set :CFBundleShortVersionString $SHORT_VER" "$APP_BUNDLE/Contents/Info.plist"
    # macOS uses a compact build suffix. Keep the full tag for CLI and package names.
    BUILD_VER="${CLEAN_VER/-beta./b}"
    /usr/libexec/PlistBuddy -c "Set :CFBundleVersion $BUILD_VER" "$APP_BUNDLE/Contents/Info.plist"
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
else
    SIGN_FLAGS+=(--timestamp=none)
fi

sign_item() {
    local target="$1"
    shift
    local attempt
    for attempt in 1 2 3; do
        if codesign "${SIGN_FLAGS[@]}" ${@+"$@"} "$target"; then
            return 0
        fi
        if [[ "$attempt" -eq 3 ]]; then
            return 1
        fi
        echo "codesign retry $attempt for $target..." >&2
        sleep 1
    done
}

# Strip pre-existing Microsoft signatures on .NET runtime dylibs/host before re-signing inside-out
find "$APP_BUNDLE/Contents/Resources/engine" -type f -name "*.dylib" | while read -r dylib; do
    codesign --remove-signature "$dylib" 2>/dev/null || true
    touch "$dylib"
    sign_item "$dylib"
done
codesign --remove-signature "$APP_BUNDLE/Contents/Resources/engine/garbro-cli" 2>/dev/null || true
touch "$APP_BUNDLE/Contents/Resources/engine/garbro-cli"
sign_item "$APP_BUNDLE/Contents/Resources/engine/garbro-cli" --entitlements "$ENTITLEMENTS"
sign_item "$APP_BUNDLE/Contents/MacOS/GARbro"
sign_item "$APP_BUNDLE"
codesign --verify --deep --strict "$APP_BUNDLE"

echo ""
echo "Built standalone macOS app successfully:"
echo "  App : $APP_BUNDLE"
echo "  CLI : $APP_BUNDLE/Contents/MacOS/garbro-cli"
du -sh "$APP_BUNDLE"
