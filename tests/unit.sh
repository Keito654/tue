#!/bin/sh
cd "$(dirname "$0")/Tue.Tests" || exit 1
[ -x bin/Debug/net11.0/Tue.Tests ] || { echo "Missing bin/Debug/net11.0/Tue.Tests. Build tests/Tue.Tests first." >&2; exit 1; }
logs=$(mktemp -d)
export logs
weight() {
  lines=$(($(cat "$@" | wc -l)))
  heavy=$(cat "$@" | grep -cE 'AppWithCommit|Repo\.|LspApp|new TestApp|Git\(|MergeFile' || true)
  echo $((heavy * 200 + lines))
}
for folder in */; do
  set -- "$folder"*Tests.cs
  [ -f "$1" ] || continue
  name=${folder%/}
  if [ "$#" -ge 7 ]; then
    for file in "$@"; do
      class=${file##*/}
      printf '%d %s.%s\n' "$(weight "$file")" "$name" "${class%.cs}"
    done
  else
    printf '%d %s\n' "$(weight "$@")" "$name"
  fi
done | LC_ALL=C sort -k1,1nr -k2,2 | cut -d ' ' -f 2 | xargs -P "$(getconf _NPROCESSORS_ONLN)" -n 1 sh -c '
  bin/Debug/net11.0/Tue.Tests --no-ansi --progress off --filter "FullyQualifiedName~Tue.Tests.$1." >"$logs/$1" 2>&1
  echo $? >"$logs/$1.exit"' sh
status=0
for log in "$logs"/*.exit; do
  name=$(basename "$log" .exit)
  if [ "$(cat "$log")" = 0 ]; then
    echo "ok   $name:$(grep 'succeeded:' "$logs/$name")$(grep 'duration:' "$logs/$name")"
  else
    status=1
    echo "FAIL $name"
    grep -v '^skipped' "$logs/$name"
  fi
done
rm -r "$logs"
exit $status
