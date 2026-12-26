#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd -P)"
DOTNET_BIN="${DOTNET_BIN:-$ROOT_DIR/.dotnet/dotnet}"
if [[ ! -x "$DOTNET_BIN" ]]; then
    DOTNET_BIN="$(command -v dotnet || true)"
fi
if [[ -z "$DOTNET_BIN" ]]; then
    echo "Error: .NET 10 SDK not found. Install .NET 10 SDK or place portable SDK in .dotnet/." >&2
    exit 1
fi

if [[ -z "${DOTNET_ROOT:-}" ]]; then
    export DOTNET_ROOT="$(python3 -c 'import os,sys; print(os.path.dirname(os.path.realpath(sys.argv[1])))' "$DOTNET_BIN")"
fi
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1
export DOTNET_NOLOGO=1

MODE="${1:-build}" # build | publish
CONFIG="${CONFIG:-Release}"
RID="${RID:-osx-arm64}"
ENGINE_PROJ="$ROOT_DIR/MacEngine/GARbro.MacEngine.csproj"
OUT_DIR="$ROOT_DIR/dist/engine"

EXTRA_FLAGS=()
if [[ -n "${APP_VERSION:-}" ]]; then
    EXTRA_FLAGS+=("-p:Version=${APP_VERSION#v}")
fi
if [[ "${NO_RESTORE:-0}" == "1" ]]; then
    EXTRA_FLAGS+=(--no-restore)
fi

if [[ "$MODE" == "publish" ]]; then
    echo "Publishing self-contained GARbro engine ($RID, $CONFIG) -> $OUT_DIR"
    mkdir -p "$ROOT_DIR/dist"
    STAGE="$(mktemp -d "$ROOT_DIR/dist/.engine-XXXXXX")"
    trap 'rm -rf "$STAGE"' EXIT
    # Isolate both obj and bin. Project references can otherwise copy stale PDBs from a local build.
    "$DOTNET_BIN" publish "$ENGINE_PROJ" \
        -c "$CONFIG" \
        -r "$RID" \
        --self-contained true \
        -p:BaseOutputPath=bin/publish/ \
        -p:IntermediateOutputPath="obj/publish/$CONFIG/$RID/" \
        -p:DebugSymbols=false -p:DebugType=None \
        -p:PublishSingleFile=false \
        -p:PublishTrimmed=false \
        -p:PublishAot=false \
        ${EXTRA_FLAGS[@]+"${EXTRA_FLAGS[@]}"} \
        -o "$STAGE" \
        -m:1 -nr:false /p:UseSharedCompilation=false
    rm -f "$STAGE/createdump"
    chmod +x "$STAGE/garbro-cli"
    python3 "$ROOT_DIR/scripts/collect-notices.py" "$STAGE"
    rm -rf "$OUT_DIR"
    mv "$STAGE" "$OUT_DIR"
    echo "Published: $OUT_DIR/garbro-cli"
else
    echo "Building GARbro core & garbro-cli ($CONFIG, $RID)"
    "$DOTNET_BIN" build "$ENGINE_PROJ" \
        -c "$CONFIG" \
        -r "$RID" \
        ${EXTRA_FLAGS[@]+"${EXTRA_FLAGS[@]}"} \
        -m:1 -nr:false /p:UseSharedCompilation=false
fi
