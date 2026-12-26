#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/GARbro.app"
RELEASE_DIR="$DIST_DIR/release"

VERSION="${1:-}"
if [[ -z "$VERSION" ]]; then
    VERSION="$(git -C "$ROOT_DIR" describe --tags --always 2>/dev/null || echo "dev")"
fi
SAFE_VER="$(printf '%s' "$VERSION" | tr '/ ' '--')"

if [[ ! -x "$APP_BUNDLE/Contents/MacOS/garbro-cli" ]]; then
    echo "Error: missing bundled CLI in $APP_BUNDLE. Run ./scripts/build-macos.sh first." >&2
    exit 1
fi

DMG_NAME="GARbro-macOS-${SAFE_VER}-arm64.dmg"
CLI_STEM="garbro-cli-${SAFE_VER}-osx-arm64"
CLI_TAR_NAME="${CLI_STEM}.tar.gz"

# Prepare both packages on the destination filesystem before replacing any outputs.
STAGING="$(mktemp -d "$DIST_DIR/.package-XXXXXX")"
MOUNT="$STAGING/mounted"
cleanup() {
    if [[ -d "$MOUNT/GARbro.app" ]]; then
        hdiutil detach "$MOUNT" >/dev/null || return 1
    fi
    rm -rf "$STAGING"
}
trap cleanup EXIT

echo "==> [1/4] Creating macOS DMG ($DMG_NAME)..."
DMG_STAGE="$STAGING/dmg"
DMG_PATH="$STAGING/$DMG_NAME"
RESOURCES="$DMG_STAGE/GARbro.app/Contents/Resources"
mkdir -p "$DMG_STAGE"
cp -a "$APP_BUNDLE" "$DMG_STAGE/GARbro.app"
codesign --verify --deep --strict "$DMG_STAGE/GARbro.app"
if [[ "$SAFE_VER" =~ ^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9a-zA-Z]+([.-][0-9a-zA-Z]+)*)?$ ]]; then
    APP_VERSION="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleShortVersionString' "$DMG_STAGE/GARbro.app/Contents/Info.plist")"
    APP_BUILD="$(/usr/libexec/PlistBuddy -c 'Print :CFBundleVersion' "$DMG_STAGE/GARbro.app/Contents/Info.plist")"
    EXPECTED="${SAFE_VER#v}"
    if [[ "$APP_VERSION" != "${EXPECTED%%-*}" || "$APP_BUILD" != "${EXPECTED/-beta./b}" ]]; then
        echo "Error: app version $APP_VERSION ($APP_BUILD) does not match $SAFE_VER. Rebuild with APP_VERSION=$SAFE_VER." >&2
        exit 1
    fi
fi
ln -s /Applications "$DMG_STAGE/Applications"
cp "$RESOURCES/LICENSE" "$DMG_STAGE/LICENSE.txt"
cp "$RESOURCES/LICENSE-UPSTREAM-MIT" "$DMG_STAGE/LICENSE-UPSTREAM-MIT.txt"
cp "$RESOURCES/THIRD_PARTY_NOTICES.md" "$DMG_STAGE/THIRD_PARTY_NOTICES.md"

for attempt in 1 2 3; do
    if hdiutil create \
        -volname "GARbro ${SAFE_VER}" \
        -srcfolder "$DMG_STAGE" \
        -ov \
        -format UDZO \
        -imagekey zlib-level=9 \
        "$DMG_PATH" >/dev/null; then
        break
    fi
    if [[ "$attempt" -eq 3 ]]; then
        echo "Error: hdiutil create failed after 3 attempts." >&2
        exit 1
    fi
    echo "hdiutil create attempt $attempt failed; retrying..." >&2
    sleep 2
done
hdiutil verify "$DMG_PATH" >/dev/null

echo "==> [2/4] Creating standalone CLI archive ($CLI_TAR_NAME)..."
CLI_STAGE="$STAGING/$CLI_STEM"
CLI_TAR_PATH="$STAGING/$CLI_TAR_NAME"
cp -a "$RESOURCES/engine" "$CLI_STAGE"
cp "$RESOURCES/LICENSE" "$RESOURCES/LICENSE-UPSTREAM-MIT" "$RESOURCES/THIRD_PARTY_NOTICES.md" "$CLI_STAGE/"
# Use the macOS system tar and keep local user names and extended attributes out of the archive.
COPYFILE_DISABLE=1 /usr/bin/tar --uid 0 --gid 0 --uname root --gname wheel \
    -C "$STAGING" -czf "$CLI_TAR_PATH" "$CLI_STEM"

echo "==> [3/4] Verifying the mounted app and extracted CLI..."
mkdir -p "$MOUNT" "$STAGING/unpacked"
hdiutil attach -readonly -nobrowse -noautoopen -mountpoint "$MOUNT" "$DMG_PATH" >/dev/null
/usr/bin/tar -xzf "$CLI_TAR_PATH" -C "$STAGING/unpacked"
APP="$MOUNT/GARbro.app"
CLI="$STAGING/unpacked/$CLI_STEM/garbro-cli"
codesign --verify --deep --strict "$APP"
codesign --verify --strict "$CLI"
cmp "$APP/Contents/MacOS/garbro-cli" "$CLI"
if [[ "$SAFE_VER" =~ ^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9a-zA-Z]+([.-][0-9a-zA-Z]+)*)?$ ]]; then
    test "$("$CLI" --version)" = "garbro-cli ${SAFE_VER#v}"
    test "$("$APP/Contents/MacOS/garbro-cli" --version)" = "garbro-cli ${SAFE_VER#v}"
fi
cmp "$ROOT_DIR/ArcFormats/Resources/Formats.dat" "$APP/Contents/Resources/engine/GameData/Formats.dat"
cmp "$ROOT_DIR/ArcFormats/Resources/Formats.dat" "$(dirname "$CLI")/GameData/Formats.dat"
(
    cd "$STAGING"
    env -i PATH=/usr/bin:/bin "$APP/Contents/MacOS/garbro-cli" status --json > app.json
    env -i PATH=/usr/bin:/bin "$CLI" status --json > cli.json
    cmp app.json cli.json
    python3 -c 'import json, sys
status = json.load(sys.stdin)
if not status["schemeLoaded"] or status.get("schemeSource") != "GARbro-Mod" or not status["archiveFormats"]:
    sys.exit("Packaged engine failed to load Formats.dat or archive handlers")' < app.json
)
hdiutil detach "$MOUNT" >/dev/null

echo "==> [4/4] Generating SHA256SUMS.txt..."
(
    cd "$STAGING"
    shasum -a 256 "$DMG_NAME" "$CLI_TAR_NAME" > SHA256SUMS.txt
    shasum -a 256 -c SHA256SUMS.txt
)
mkdir -p "$RELEASE_DIR"
mv -f "$DMG_PATH" "$CLI_TAR_PATH" "$STAGING/SHA256SUMS.txt" "$RELEASE_DIR/"
echo "Packaged release artifacts in $RELEASE_DIR:"
cat "$RELEASE_DIR/SHA256SUMS.txt"
