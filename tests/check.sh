#!/bin/sh
# usage: check.sh     Runs the tests this system can run, on the files as they are now. The pre-push hook accepts only what passed here.
{ # sh reads a block to its end before it runs it, so that this file can be edited during a run.
set -e
cd "$(dirname "$0")/.."

# A copy leaves what the user has staged alone, and still knows the tracked files that .gitignore names.
index=$(mktemp)
cp "$(git rev-parse --git-path index)" "$index"
GIT_INDEX_FILE=$index git add -A
tree=$(GIT_INDEX_FILE=$index git write-tree)
rm "$index"

passed=$(git rev-parse --git-common-dir)/tue-checked/$tree
finish() {
  if [ "$(git rev-parse 'HEAD^{tree}')" = "$tree" ]; then echo 'このコミットはpushできます。'
  else echo 'コミットしていない変更も含めて確認しました。すべてコミットするとpushできます。'; fi
  exit 0
}
if [ -e "$passed" ]; then echo "確認済みの内容です ($tree)。"; finish; fi

host=$(uname)
case $host in
  Darwin) legs='linux macos install release' ;;
  Linux) legs='linux install release' ;;
  MINGW* | MSYS*) legs='windows install release' ;;
  *) echo "$host では実行できません。" >&2; exit 1 ;;
esac

missing= checked=
need() {
  case " $checked " in *" $1 "*) return 0 ;; esac
  checked="$checked $1"
  command -v "$1" >/dev/null || { echo "$1 が見つかりません。$2を入れてください。" >&2; missing=1; }
}
for leg in $legs; do
  case $leg in
    linux) docker info >/dev/null 2>&1 || { echo 'docker infoが失敗しました。Dockerを起動してください。' >&2; missing=1; } ;;
    macos) need rg ripgrep; need python3 'Python 3' ;;
    windows) need rg ripgrep; need dotnet '.NET SDK 11' ;;
    install)
      need pwsh 'PowerShell 7'
      case $host in MINGW* | MSYS*) ;; *) need python3 'Python 3'; need curl curl ;; esac
      ;;
    release) need pwsh 'PowerShell 7' ;;
  esac
done
[ -z "$missing" ] || exit 1

for old in artifacts/check/*/; do kill -0 "$(basename "$old")" 2>/dev/null || rm -rf "$old"; done
run=$PWD/artifacts/check/$$
mkdir -p "$run/src"
git archive "$tree" | tar xf - -C "$run/src"

pids=
stop() {
  trap '' INT TERM HUP
  set +e
  for signal in TERM KILL; do
    for pid in $pids; do kill -s $signal -- "-$pid"; done
    wait
    for _ in 1 2 3 4 5 6 7 8 9 10; do
      alive=
      for pid in $pids; do kill -0 -- "-$pid" && alive=1; done
      [ -n "$alive" ] || break 2
      sleep 1
    done
  done 2>/dev/null
  echo '中断しました。' >&2
  exit 130
}
trap stop INT TERM HUP

echo "$tree を確認します。ログ: $run/*.log"
for leg in $legs; do
  case $leg in
    linux | macos) set -- "tests/e2e/$leg.sh" ;;
    windows) set -- sh -c 'dotnet build tests/Tue.Tests && pwsh -NoProfile tests/unit.ps1' ;;
    install)
      case $host in
        MINGW* | MSYS*) set -- sh -c 'status=0; pwsh -NoProfile -File tests/install/Test-Install.ps1 || status=1; powershell.exe -NoProfile -ExecutionPolicy Bypass -File tests/install/Test-Install.ps1 || status=1; exit $status' ;;
        *) set -- sh -c 'status=0; (sh -n install.sh && sh -n tests/install/test-install.sh && sh tests/install/test-install.sh) || status=1; pwsh -NoProfile -File tests/install/Test-Install.ps1 || status=1; exit $status' ;;
      esac
      ;;
    release) set -- pwsh -NoProfile -File tests/release/Test-Release.ps1 ;;
  esac
  # A session of its own has no terminal, as in CI, and is a process group that stop can signal.
  (cd "$run/src" && leg=$leg exec perl -MPOSIX -e 'setsid; exec @ARGV or die' sh -c '
    start=$(date +%s) result="ok  " status=0
    "$@" >"../$leg.log" 2>&1 || { result=FAIL status=1; }
    echo "$result $leg ($(($(date +%s) - start))秒)"
    exit $status' sh "$@") </dev/null &
  pids="$pids $!"
done

failed=
set -- $pids
for leg in $legs; do
  wait "$1" || failed="$failed $leg"
  shift
done
for leg in $failed; do
  printf '\n== %s: %s\n' "$leg" "$run/$leg.log"
  grep '^FAIL' "$run/$leg.log" || true
  echo '--'
  grep -v -e '^ok ' -e '^PASS ' -e '^$' "$run/$leg.log" | tail -n 60
done
[ -z "$failed" ] || { printf '\n通りませんでした:%s\n' "$failed" >&2; exit 1; }

rm -rf "$run/src"
mkdir -p "${passed%/*}"
: >"$passed"
for system in linux macos windows; do
  case " $legs " in
    *" $system "*) ;;
    *)
      case $system in
        macos) echo 'macos はここでは確認していません。CIも止めてあるため、macOS端末で確認してください。' ;;
        *) echo "$system はここでは確認していません。CIだけが確認します。" ;;
      esac ;;
  esac
done
finish
}
