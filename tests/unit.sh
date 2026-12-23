#!/bin/sh
# Runs the unit tests: every folder in a process of its own, all at once. The app keeps state per process, so tests cannot share one.
# usage: unit.sh     Build tests/CsTtt.Tests first.
cd "$(dirname "$0")/CsTtt.Tests" || exit 1
logs=$(mktemp -d)
for folder in */; do
  name=${folder%/}
  ls "$name"/*Tests.cs >/dev/null 2>&1 || continue
  (bin/Debug/net11.0/CsTtt.Tests --no-ansi --no-progress --filter "FullyQualifiedName~CsTtt.Tests.$name." >"$logs/$name" 2>&1; echo $? >"$logs/$name.exit") &
done
wait
status=0
for log in "$logs"/*.exit; do
  name=$(basename "$log" .exit)
  if [ "$(cat "$log")" = 0 ]; then echo "ok   $name:$(grep 'succeeded:' "$logs/$name")"; else status=1; echo "FAIL $name"; grep -v '^skipped' "$logs/$name"; fi
done
rm -r "$logs"
exit $status
