#!/bin/sh
# usage: linux.sh [name filter]     The binary is left in artifacts/linux.
set -e
root=$(cd "$(dirname "$0")/../.." && pwd)
docker build -q -t cs-ttt-check "$root/tests/e2e" >/dev/null
mkdir -p "$root/artifacts/linux"
docker run --rm --init --tmpfs /small:size=64k -v "$root":/src:ro -v "$root/artifacts/linux":/out -v cs-ttt-nuget:/root/.nuget cs-ttt-check sh -ec '
  mkdir /w && cd /src && tar cf - --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git --exclude=spikes . | tar xf - -C /w && cd /w
  dotnet build tests/CsTtt.Tests -v q --nologo 2>&1 | grep -E "error|warn" | sort -u || true
  dotnet publish src/CsTtt -c Release -o /out -v q --nologo 2>&1 | grep -E "error|warn" | sort -u || true
  tests/unit.sh > /tmp/unit 2>&1 & unit=$!
  status=0
  for keys in xterm kitty; do echo "== keys as in $keys"; KEYS=$keys /venv/bin/python tests/e2e/run.py /out/cs-ttt "$0" || status=1; done
  wait $unit || status=1
  tail -n 60 /tmp/unit
  exit $status' "${1:-}"
docker run --rm -v "$root/artifacts/linux":/out:ro debian:12-slim /out/cs-ttt --version
