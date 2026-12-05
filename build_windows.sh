#!/bin/bash
set -euo pipefail

SCRIPT_DIR="$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)"
PUBLISH_DIR="$SCRIPT_DIR/VideoToText.Avalonia/Publish"
APP_NAME="VideoTexter"
FINAL_ZIP="$PUBLISH_DIR/${APP_NAME}_Standalone_win-x64.zip"
FFMPEG_URL="https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip"
FFMPEG_CACHE="${TMPDIR:-/tmp}/videotexter-ffmpeg-win64-essentials.zip"

for tool in dotnet curl zip unzip; do
    command -v "$tool" >/dev/null 2>&1 || { echo "필수 도구를 찾을 수 없습니다: $tool" >&2; exit 1; }
done

mkdir -p "$PUBLISH_DIR"
WORK_DIR="$(mktemp -d "$PUBLISH_DIR/.build_win.XXXXXX")"
WORK_PUBLISH="$WORK_DIR/publish"
WORK_STAGE="$WORK_DIR/stage/$APP_NAME"
WORK_ZIP="$WORK_DIR/${APP_NAME}_Standalone_win-x64.zip"
PREVIOUS_DIR=""
PROMOTION_STARTED=0

restore_previous() {
    local failed=0
    if [ -e "$PREVIOUS_DIR/${APP_NAME}_Standalone_win-x64.zip" ]; then
        rm -rf "$FINAL_ZIP" || failed=1
        mv "$PREVIOUS_DIR/${APP_NAME}_Standalone_win-x64.zip" "$FINAL_ZIP" || failed=1
    fi
    return "$failed"
}

cleanup_work_dir() {
    local status=$?
    trap - EXIT HUP INT TERM
    if [ "${PROMOTION_STARTED:-0}" -eq 1 ] && [ -n "${PREVIOUS_DIR:-}" ] && [ -d "$PREVIOUS_DIR" ]; then
        if ! restore_previous; then
            echo "기존 Windows 산출물 복구에 실패했습니다. 백업 경로: $PREVIOUS_DIR" >&2
            exit "$status"
        fi
    fi
    rm -rf "$WORK_DIR"
    exit "$status"
}

trap cleanup_work_dir EXIT
trap 'exit 129' HUP
trap 'exit 130' INT
trap 'exit 143' TERM

echo "=== [1/5] .NET 프로젝트 게시 (win-x64) ==="
( cd "$SCRIPT_DIR"; dotnet publish VideoToText.Avalonia/VideoToText.Avalonia.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "$WORK_PUBLISH" )

echo "=== [2/5] 배포 폴더 구성 및 Whisper win-x64 런타임 정리 ==="
mkdir -p "$WORK_STAGE"
cp -R "$WORK_PUBLISH"/. "$WORK_STAGE/"
WHISPER_RUNTIME="$(find "$WORK_PUBLISH" -type d -path '*/runtimes/win-x64' -print -quit || true)"
if [ -z "$WHISPER_RUNTIME" ] && [ -d "$SCRIPT_DIR/VideoToText.Avalonia/bin/Release/net8.0/win-x64/runtimes/win-x64" ]; then
    WHISPER_RUNTIME="$SCRIPT_DIR/VideoToText.Avalonia/bin/Release/net8.0/win-x64/runtimes/win-x64"
fi
if [ -z "$WHISPER_RUNTIME" ]; then
    echo "Whisper Windows x64 런타임을 찾을 수 없습니다." >&2
    exit 1
fi
mkdir -p "$WORK_STAGE/runtimes"
cp -R "$WHISPER_RUNTIME" "$WORK_STAGE/runtimes/"
find "$WORK_STAGE/runtimes" -mindepth 1 -maxdepth 1 ! -name win-x64 -exec rm -rf {} +
rm -f "$WORK_STAGE/ggml-metal.metal"
find "$WORK_STAGE" -name '*.pdb' -delete

echo "=== [3/5] Windows용 정적 FFmpeg 다운로드 및 임베딩 ==="
if [ ! -s "$FFMPEG_CACHE" ]; then
    curl -fL --retry 3 --retry-delay 2 "$FFMPEG_URL" -o "$FFMPEG_CACHE"
fi
FFMPEG_EXTRACT="$WORK_DIR/ffmpeg_extract"
mkdir -p "$FFMPEG_EXTRACT"
unzip -q -j "$FFMPEG_CACHE" "*/bin/ffmpeg.exe" "*/bin/ffprobe.exe" -d "$WORK_STAGE"

echo "=== [4/5] 필수 파일 및 아카이브 검증 ==="
for required in "$WORK_STAGE/VideoToText.Avalonia.exe" "$WORK_STAGE/ffmpeg.exe" "$WORK_STAGE/ffprobe.exe" "$WORK_STAGE/runtimes/win-x64/whisper.dll"; do
    [ -s "$required" ] || { echo "필수 Windows 바이너리가 없습니다: $required" >&2; exit 1; }
done

( cd "$WORK_DIR/stage"; zip -qry "$WORK_ZIP" "$APP_NAME" )
UNPACKED_DIR="$WORK_DIR/unpacked"
unzip -q "$WORK_ZIP" -d "$UNPACKED_DIR"
for required in "$UNPACKED_DIR/$APP_NAME/VideoToText.Avalonia.exe" "$UNPACKED_DIR/$APP_NAME/ffmpeg.exe" "$UNPACKED_DIR/$APP_NAME/ffprobe.exe" "$UNPACKED_DIR/$APP_NAME/runtimes/win-x64/whisper.dll"; do
    [ -s "$required" ] || { echo "압축 해제본의 필수 Windows 파일이 없습니다: $required" >&2; exit 1; }
done

echo "=== [5/5] 검증된 Windows 산출물 승격 ==="
PREVIOUS_DIR="$WORK_DIR/previous"
mkdir -p "$PREVIOUS_DIR"
PROMOTION_STARTED=1

if [ -e "$FINAL_ZIP" ] && ! mv "$FINAL_ZIP" "$PREVIOUS_DIR/"; then
    echo "기존 Windows ZIP 백업에 실패했습니다." >&2
    exit 1
fi
if ! mv "$WORK_ZIP" "$FINAL_ZIP"; then
    rm -rf "$FINAL_ZIP"
    restore_previous || echo "기존 Windows 산출물 복구에 실패했습니다." >&2
    echo "Windows 산출물 승격에 실패하여 이전 산출물을 복구했습니다." >&2
    exit 1
fi
trap - EXIT
rm -rf "$WORK_DIR"
echo "Windows 빌드 완료: $FINAL_ZIP"
