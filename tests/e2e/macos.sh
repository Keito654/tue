#!/bin/sh
# usage: [LAG=0.15] macos.sh     The binary is left in artifacts/macos.
set -e
cd "$(dirname "$0")/../.."
dotnet=$(realpath "$(command -v dotnet)" 2>/dev/null || true)
case $dotnet in
  '' | */Cellar/*)
    dotnet=/usr/local/share/dotnet/dotnet
    if [ ! -x $dotnet ]; then
      echo 'Microsoft公式の.NET SDK 11を https://dotnet.microsoft.com/download から入れてください。HomebrewのSDKはリンクに失敗します (README.mdの「ビルド」)。' >&2
      exit 1
    fi ;;
esac
# A built program does not look for .NET in PATH. GitHub's runner keeps it in ~/.dotnet, where the program does not look either.
export DOTNET_ROOT="${dotnet%/*}"
PATH=$DOTNET_ROOT:$PATH

dotnet build tests/Tue.Tests
dotnet publish src/Tue -c Release -o artifacts/macos
python3 -m venv .venv
.venv/bin/pip install -r tests/e2e/requirements.txt
status=0
tests/unit.sh || status=1
for terminal in "KEYS=xterm LAG=0" "KEYS=kitty LAG=${LAG:-0.15}"; do
  echo "== $terminal"
  env $terminal .venv/bin/python tests/e2e/run.py artifacts/macos/tue || status=1
done
exit $status
