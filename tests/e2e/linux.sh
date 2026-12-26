#!/bin/sh
# usage: [CPUS=4] [LAG=0.15] linux.sh [name filter]     The binary is left in artifacts/linux.
set -e
root=$(cd "$(dirname "$0")/../.." && pwd)
filter=${1:-} cpus=${CPUS:-4}
docker build -q -t tue-check "$root/tests/e2e" >/dev/null
mkdir -p "$root/artifacts/linux"
set --
if [ "$(docker info --format '{{.NCPU}}')" -gt "$cpus" ]; then
  # GitHub's runner has 4 processors. getconf and Python count the ones in /sys/devices/system/cpu/online, whatever the cpuset is.
  echo "0-$((cpus - 1))" >"$root/artifacts/cpus"
  set -- --cpuset-cpus "0-$((cpus - 1))" -v "$root/artifacts/cpus":/sys/devices/system/cpu/online:ro
fi
docker run --rm --init "$@" -e LAG="0,${LAG:-0.15}" --tmpfs /small/xterm:size=64k --tmpfs /small/kitty:size=64k -v "$root":/src:ro -v "$root/artifacts/linux":/out -v tue-nuget:/root/.nuget tue-check sh -ec '
  mkdir /w && cd /src && tar cf - --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git --exclude=spikes . | tar xf - -C /w && cd /w
  dotnet build tests/Tue.Tests -v q --nologo 2>&1 | grep -E "error|warn" | sort -u || true
  dotnet publish src/Tue -c Release -o /out -v q --nologo 2>&1 | grep -E "error|warn" | sort -u || true
  status=0
  tests/unit.sh || status=1
  KEYS=xterm,kitty /venv/bin/python tests/e2e/run.py /out/tue "$0" || status=1
  exit $status' "$filter"
docker run --rm -v "$root/artifacts/linux":/out:ro debian:12-slim /out/tue --version
