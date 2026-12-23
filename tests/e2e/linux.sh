#!/bin/sh
# Runs the unit tests and the end-to-end checks on Linux in Docker, then starts the binary on Debian 12.
# usage: linux.sh [name filter]     The binary is left in artifacts/linux.
set -e
root=$(cd "$(dirname "$0")/../.." && pwd)
docker build -q -t cs-ttt-check "$root/tests/e2e" >/dev/null
mkdir -p "$root/artifacts/linux"
# Copies the sources so that build output of the two systems never mixes. The volume keeps NuGet packages between runs.
docker run --rm --init -v "$root":/src:ro -v "$root/artifacts/linux":/out -v cs-ttt-nuget:/root/.nuget cs-ttt-check sh -ec '
  mkdir /w && cd /src && tar cf - --exclude=bin --exclude=obj --exclude=artifacts --exclude=.git --exclude=spikes . | tar xf - -C /w && cd /w
  dotnet build tests/CsTtt.Tests -v q --nologo 2>&1 | grep -E "error|warn" | sort -u || true
  dotnet publish src/CsTtt -c Release -o /out -v q --nologo 2>&1 | grep -E "error|warn" | sort -u || true
  dotnet test --project tests/CsTtt.Tests --no-build > /tmp/unit 2>&1 & unit=$!
  status=0
  /venv/bin/python tests/e2e/run.py /out/cs-ttt "$0" || status=1
  wait $unit || status=1
  tail -n 40 /tmp/unit
  exit $status' "${1:-}"
docker run --rm -v "$root/artifacts/linux":/out:ro debian:12-slim /out/cs-ttt --version
