#!/bin/sh
# usage: unit.sh     Build tests/Tue.Tests first.
cd "$(dirname "$0")/Tue.Tests" || exit 1
logs=$(mktemp -d)
export logs
REAL_GIT=$(command -v git)
PATH=$PWD/../slow:$PATH
export REAL_GIT PATH
# With more groups at once than processors, tests with a time limit fail on small machines.
for folder in */; do
  ls "$folder"*Tests.cs >/dev/null 2>&1 && echo "${folder%/}"
done | xargs -P "$(getconf _NPROCESSORS_ONLN)" -n 1 sh -c '
  bin/Debug/net11.0/Tue.Tests --no-ansi --no-progress --filter "FullyQualifiedName~Tue.Tests.$1." >"$logs/$1" 2>&1
  echo $? >"$logs/$1.exit"' sh
status=0
for log in "$logs"/*.exit; do
  name=$(basename "$log" .exit)
  if [ "$(cat "$log")" = 0 ]; then echo "ok   $name:$(grep 'succeeded:' "$logs/$name")"; else status=1; echo "FAIL $name"; grep -v '^skipped' "$logs/$name"; fi
done
rm -r "$logs"
exit $status
