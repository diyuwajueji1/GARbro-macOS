#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DOTNET_BIN="${DOTNET_BIN:-$ROOT_DIR/.dotnet/dotnet}"
if [[ ! -x "$DOTNET_BIN" ]]; then
    DOTNET_BIN="$(command -v dotnet || true)"
fi
if [[ -z "$DOTNET_BIN" ]]; then
    echo "Error: .NET 10 SDK not found. Install .NET 10 SDK or place portable SDK in .dotnet/." >&2
    exit 1
fi

export DOTNET_ROOT="$(cd "$(dirname "$DOTNET_BIN")" && pwd)"
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_NOLOGO=1

MODE="${1:-build}" # build | publish
CONFIG="${CONFIG:-Release}"
RID="osx-arm64"
ENGINE_PROJ="$ROOT_DIR/MacEngine/GARbro.MacEngine.csproj"
OUT_DIR="$ROOT_DIR/dist/engine"

if [[ "$MODE" == "publish" ]]; then
    echo "Publishing self-contained GARbro engine ($RID, $CONFIG) -> $OUT_DIR"
    "$DOTNET_BIN" publish "$ENGINE_PROJ" \
        -c "$CONFIG" \
        -r "$RID" \
        --self-contained true \
        -p:PublishSingleFile=false \
        -p:PublishTrimmed=false \
        -p:PublishAot=false \
        -o "$OUT_DIR" \
        -m:1 -nr:false /p:UseSharedCompilation=false
    chmod +x "$OUT_DIR/garbro-cli"
    echo "Published: $OUT_DIR/garbro-cli"
else
    echo "Building GARbro core & garbro-cli ($CONFIG)"
    "$DOTNET_BIN" build "$ENGINE_PROJ" \
        -c "$CONFIG" \
        -m:1 -nr:false /p:UseSharedCompilation=false
fi
