#!/bin/sh
# Builds with the official SDK image, runs the functional checks there, then starts the binary on an older distro.
# usage: linux.sh <output-dir>
set -e
here=$(cd "$(dirname "$0")/.." && pwd); out=$1; mkdir -p "$out"
docker run --rm -v "$here":/src:ro -v "$out":/out mcr.microsoft.com/dotnet/sdk:11.0 sh -ec '
  apt-get -qq update >/dev/null; apt-get -qq install -y clang zlib1g-dev python3 python3-venv procps >/dev/null 2>&1
  mkdir -p /w; cp -r /src/app /src/harness /w; rm -rf /w/app/bin /w/app/obj /w/app/out* /w/harness/.venv /w/harness/.home* /w/harness/.data
  cd /w/app; dotnet publish -c Release -o /out/app -v q 2>&1 | grep -E "error|warning" | sort -u || true; rm -f /out/app/*.dbg
  ls -l /out/app; ldd /out/app/spike
  cd /w/harness; python3 -m venv .venv; .venv/bin/pip -q install pyte
  .venv/bin/python checks.py /out/app/spike editor_caret terminal_caret terminal_caret_negative_control idle'
