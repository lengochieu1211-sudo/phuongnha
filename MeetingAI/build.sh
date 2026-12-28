#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUT_DIR="$ROOT_DIR/dist/win-x64"

echo "=== Running Core Unit Tests ==="
dotnet test "$ROOT_DIR/tests/MeetingAI.Core.Tests/MeetingAI.Core.Tests.csproj" -c Release

echo "=== Publishing Standalone Windows 10/11 (win-x64) .exe ==="
rm -rf "$OUT_DIR"
dotnet publish "$ROOT_DIR/src/MeetingAI.App/MeetingAI.App.csproj" \
  -c Release \
  -r win-x64 \
  --self-contained true \
  -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:IncludeAllContentForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true \
  -p:AllowedReferenceRelatedFileExtensions=none \
  -p:DebugType=none \
  -o "$OUT_DIR"

echo ""
echo "Hoàn tất! File chạy Windows 10/11 nằm tại: $OUT_DIR/MeetingAI.exe"
ls -lh "$OUT_DIR"
