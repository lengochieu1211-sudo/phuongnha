#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJ="$ROOT_DIR/src/SysPulseMonitor/SysPulseMonitor.csproj"
VERSION="1.4.38"

echo "==> Verifying embedded official PawnIO package..."
python3 "$ROOT_DIR/scripts/fetch-pawnio.py"
python3 "$ROOT_DIR/scripts/build-voice-r2.py"

echo "==> Cleaning previous publish/dist outputs..."
rm -rf "$ROOT_DIR/publish" "$ROOT_DIR/dist"
mkdir -p "$ROOT_DIR/publish/installer-payload" "$ROOT_DIR/publish/portable" "$ROOT_DIR/publish/lite" "$ROOT_DIR/dist"

echo "==> 1/4 Publishing self-contained payload for Windows 10/11 Installer (win-x64)..."
dotnet publish "$PROJ" \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=false \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$ROOT_DIR/publish/installer-payload"

echo "==> 2/4 Publishing single-file Portable EXE (self-contained, zero prerequisites)..."
dotnet publish "$PROJ" \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  -o "$ROOT_DIR/publish/portable"

cp "$ROOT_DIR/publish/portable/SysPulseMonitor.TEST.exe" \
   "$ROOT_DIR/dist/SysPulseMonitor-Portable-Compact-Update-${VERSION}-win-x64.exe"

echo "==> 3/4 Publishing Lite EXE (includes voice R2; uses installed .NET 8 Desktop Runtime)..."
dotnet publish "$PROJ" \
  -c Release \
  -r win-x64 \
  --self-contained false \
  -p:SelfContained=false \
  -p:PublishSingleFile=true \
  -p:DebugType=none \
  -p:DebugSymbols=false \
  --force \
  -o "$ROOT_DIR/publish/lite"

cp "$ROOT_DIR/publish/lite/SysPulseMonitor.TEST.exe" \
   "$ROOT_DIR/dist/SysPulseMonitor-Lite-Compact-Update-${VERSION}-win-x64.exe"

echo "==> 4/4 Building NSIS Windows Installer EXE..."
python3 "$ROOT_DIR/scripts/gen-nsis-uninstall.py" "$ROOT_DIR/publish/installer-payload" "$ROOT_DIR/installer/payload-uninstall.nsh"
(cd "$ROOT_DIR/installer" && makensis "-DOUTPUT_FILE=$ROOT_DIR/dist/SysPulseMonitor-Compact-Update-${VERSION}-win-x64.exe" SysPulseMonitor.nsi)

echo ""
echo "==> Build complete! Artifacts in $ROOT_DIR/dist:"
ls -lh "$ROOT_DIR/dist"
file "$ROOT_DIR/dist"/*.exe
