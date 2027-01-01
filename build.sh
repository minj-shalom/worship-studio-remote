#!/bin/sh
# 테스트 → Windows 용 설치 파일 만들기 → releases/sender, releases/receiver
# macOS · Windows(Git Bash) 에서 실행. 버전은 Directory.Build.props 의 <Version>
set -e
cd "$(dirname "$0")"
DOTNET=$(command -v dotnet || echo "$HOME/.dotnet/dotnet")
export DOTNET_ROOT="${DOTNET_ROOT:-$(dirname "$DOTNET")}"
VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)
VPK_VERSION=1.2.161
[ -e .tools/vpk ] || [ -e .tools/vpk.exe ] || "$DOTNET" tool install vpk --version $VPK_VERSION --tool-path .tools
# Windows 가 아니면 Windows 용 패키지를 만든다고 알려 줘야 함
case "$(uname -s)" in MINGW*|MSYS*|CYGWIN*) TARGET="" ;; *) TARGET="[win]" ;; esac

"$DOTNET" test tests/Tests.csproj
rm -rf publish releases
for app in sender receiver; do
  case $app in sender) Name=Sender ;; receiver) Name=Receiver ;; esac
  "$DOTNET" publish "$app" -c Release -r win-x64 --self-contained -p:DebugType=none -o "publish/$app"
  # 이전 릴리스가 있으면 받아 둠 (첫 릴리스에는 없어도 됨)
  if [ -n "$PREVIOUS_FROM" ]; then
    .tools/vpk download github --repoUrl "$PREVIOUS_FROM" --channel "$app" --outputDir "releases/$app" || true
  fi
  .tools/vpk $TARGET pack \
    --packId "WorshipStudioRemote$Name" --packTitle "Worship Studio Remote $Name" \
    --packVersion "$VERSION" --packDir "publish/$app" --mainExe "Worship Studio Remote $Name.exe" \
    --icon "assets/$app.ico" --channel "$app" --runtime win-x64 --framework webview2 --outputDir "releases/$app"
done
