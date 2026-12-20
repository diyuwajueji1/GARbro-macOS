#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST_DIR="$ROOT_DIR/dist"
APP_BUNDLE="$DIST_DIR/GARbro.app"
ENGINE_DIR="$DIST_DIR/engine"
RELEASE_DIR="$DIST_DIR/release"

VERSION="${1:-}"
if [[ -z "$VERSION" ]]; then
    VERSION="$(git -C "$ROOT_DIR" describe --tags --always 2>/dev/null || echo "dev")"
fi
# Sanitize version string for filenames
SAFE_VER="$(printf '%s' "$VERSION" | tr '/ ' '--')"

if [[ ! -d "$APP_BUNDLE" || ! -d "$ENGINE_DIR" ]]; then
    echo "Error: $APP_BUNDLE or $ENGINE_DIR not found. Run ./scripts/build-macos.sh first." >&2
    exit 1
fi

rm -rf "$RELEASE_DIR"
mkdir -p "$RELEASE_DIR"

DMG_NAME="GARbro-macOS-${SAFE_VER}-arm64.dmg"
DMG_PATH="$RELEASE_DIR/$DMG_NAME"
CLI_STEM="garbro-cli-${SAFE_VER}-osx-arm64"
CLI_TAR_NAME="${CLI_STEM}.tar.gz"
CLI_TAR_PATH="$RELEASE_DIR/$CLI_TAR_NAME"

STAGING="$(mktemp -d "${TMPDIR:-/tmp}/garbro-pkg-XXXXXX")"
trap 'rm -rf "$STAGING"' EXIT

echo "==> [1/3] Creating macOS DMG ($DMG_NAME)..."
DMG_STAGE="$STAGING/dmg"
mkdir -p "$DMG_STAGE"
cp -a "$APP_BUNDLE" "$DMG_STAGE/GARbro.app"
ln -s /Applications "$DMG_STAGE/Applications"
cp "$ROOT_DIR/LICENSE" "$DMG_STAGE/LICENSE.txt"
cp "$ROOT_DIR/LICENSE-UPSTREAM-MIT" "$DMG_STAGE/LICENSE-UPSTREAM-MIT.txt"
cp "$ROOT_DIR/THIRD_PARTY_NOTICES.md" "$DMG_STAGE/THIRD_PARTY_NOTICES.md"
codesign --verify --deep --strict "$DMG_STAGE/GARbro.app"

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

echo "==> [2/3] Creating standalone CLI archive ($CLI_TAR_NAME)..."
CLI_STAGE="$STAGING/$CLI_STEM"
mkdir -p "$CLI_STAGE"
cp -a "$ENGINE_DIR/"* "$CLI_STAGE/"
cp "$ROOT_DIR/LICENSE" "$CLI_STAGE/LICENSE"
cp "$ROOT_DIR/LICENSE-UPSTREAM-MIT" "$CLI_STAGE/LICENSE-UPSTREAM-MIT"
cp "$ROOT_DIR/THIRD_PARTY_NOTICES.md" "$CLI_STAGE/THIRD_PARTY_NOTICES.md"
tar -C "$STAGING" -czf "$CLI_TAR_PATH" "$CLI_STEM"

echo "==> [3/3] Generating SHA256SUMS.txt..."
(
    cd "$RELEASE_DIR"
    shasum -a 256 "$DMG_NAME" "$CLI_TAR_NAME" > SHA256SUMS.txt
)

echo ""
echo "Packaged release artifacts in $RELEASE_DIR:"
ls -lh "$RELEASE_DIR"
cat "$RELEASE_DIR/SHA256SUMS.txt"
