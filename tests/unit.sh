#!/bin/sh
cd "$(dirname "$0")/Tue.Tests" || exit 1
[ -x bin/Debug/net11.0/Tue.Tests ] || { echo "Missing bin/Debug/net11.0/Tue.Tests. Build tests/Tue.Tests first." >&2; exit 1; }
procs=$(getconf _NPROCESSORS_ONLN)
logs=$(mktemp -d)
export logs
TUE_SLOW_WORK=${TUE_SLOW_WORK:-250,150}
export TUE_SLOW_WORK
weight() {
  awk '
    { lines++ }
    /Repo\.Conflict\(/ { conf++ }
    /merge-file/ { mf++ }
    /AppWithCommit|Repo\.Create|Git\(|LspApp/ { git++ }
    /new TestApp|Start\(|Opened\(|Open\(/ { app++ }
    END { print conf * 1500 + mf * 8000 + git * 250 + app * 100 + lines }
  ' "$@"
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
done | LC_ALL=C sort -k1,1nr -k2,2 | awk -v p="$procs" '
  {
    b = 1
    for (i = 2; i <= p; i++) if (w[i] < w[b]) b = i
    w[b] += $1
    f[b] = (f[b] ? f[b] "|" : "") "FullyQualifiedName~Tue.Tests." $2 "."
    n[b] = (n[b] ? n[b] "," : "") $2
  }
  END { for (i = 1; i <= p; i++) if (f[i]) printf "%d\n%s\n%s\n", i, n[i], f[i] }
' | xargs -P "$procs" -n 3 sh -c '
  printf "%s\n" "$2" >"$logs/$1.name"
  bin/Debug/net11.0/Tue.Tests --no-ansi --progress off --filter "$3" >"$logs/$1" 2>&1
  echo $? >"$logs/$1.exit"' sh
status=0
for log in "$logs"/*.exit; do
  id=$(basename "$log" .exit)
  name=$(cat "$logs/$id.name")
  if [ "$(cat "$log")" = 0 ]; then
    echo "ok   [$id] $name:$(grep 'succeeded:' "$logs/$id")$(grep 'duration:' "$logs/$id")"
  else
    status=1
    echo "FAIL [$id] $name"
    grep -v '^skipped' "$logs/$id"
  fi
done
rm -r "$logs"
exit $status
