#!/bin/sh
# Windows 용 실행 파일 만들기 (macOS · Windows 의 sh 에서 실행) → publish/
set -e
cd "$(dirname "$0")"
DOTNET=$(command -v dotnet || echo "$HOME/.dotnet/dotnet")
"$DOTNET" test tests/Tests.csproj
for app in sender receiver; do
  "$DOTNET" publish "$app" -c Release -r win-x64 --self-contained \
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "publish/$app"
done
