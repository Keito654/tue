#!/bin/sh
set -eu

REPO_ROOT=$(CDPATH= cd -- "$(dirname "$0")/../.." && pwd)
INSTALL_SCRIPT="$REPO_ROOT/install.sh"

TMP_BASE=${TMPDIR:-/tmp}
while [ "${#TMP_BASE}" -gt 1 ]; do
    case "$TMP_BASE" in
        */) TMP_BASE=${TMP_BASE%/} ;;
        *) break ;;
    esac
done

TEST_ROOT=$(mktemp -d "$TMP_BASE/tue-install-tests.XXXXXX")
HTTP_ROOT="$TEST_ROOT/http"
GH_STORE="$TEST_ROOT/gh-store"
CLEAN_BIN="$TEST_ROOT/clean-bin"
NO_SHA256SUM_BIN="$TEST_ROOT/no-sha256sum-bin"
FAKE_GH_BIN="$TEST_ROOT/fake-gh-bin"
FAKE_UNAME_BIN="$TEST_ROOT/fake-uname-bin"
SERVER_PID=""
BASE_URL=""

PASS_COUNT=0
FAIL_COUNT=0
LAST_STATUS=0
LAST_OUT=""
LAST_ERR=""

cleanup() {
    if [ -n "$SERVER_PID" ]; then
        kill "$SERVER_PID" 2>/dev/null || true
        wait "$SERVER_PID" 2>/dev/null || true
    fi
    rm -rf "$TEST_ROOT"
}

trap cleanup EXIT
trap 'cleanup; trap - EXIT; exit 130' INT
trap 'cleanup; trap - EXIT; exit 143' TERM

HOST_OS=$(uname -s)
HOST_ARCH=$(uname -m)
case "$HOST_OS:$HOST_ARCH" in
    Darwin:arm64 | Darwin:aarch64)
        HOST_RID='osx-arm64'
        HOST_LIB='libporta_pty.dylib'
        ;;
    Linux:x86_64 | Linux:amd64)
        HOST_RID='linux-x64'
        HOST_LIB='libporta_pty.so'
        ;;
    *)
        printf 'Unsupported host for running test-install.sh: %s %s\n' "$HOST_OS" "$HOST_ARCH" >&2
        exit 1
        ;;
esac

setup_environment() {
    mkdir -p "$HTTP_ROOT" "$GH_STORE" "$CLEAN_BIN" "$NO_SHA256SUM_BIN" "$FAKE_GH_BIN" "$FAKE_UNAME_BIN"

    for _tool in sh curl tar gzip mktemp chmod mv ln rm mkdir rmdir cat cp grep sed tr tail basename dirname uname xattr sha256sum shasum; do
        if _path=$(command -v "$_tool" 2>/dev/null); then
            ln -s "$_path" "$CLEAN_BIN/$_tool"
            if [ "$_tool" != "sha256sum" ]; then
                ln -s "$_path" "$NO_SHA256SUM_BIN/$_tool"
            fi
        fi
    done

    if [ ! -e "$NO_SHA256SUM_BIN/shasum" ]; then
        _sha256sum_path=$(command -v sha256sum 2>/dev/null || true)
        if [ -n "$_sha256sum_path" ]; then
            cat <<EOF > "$NO_SHA256SUM_BIN/shasum"
#!/bin/sh
set -eu
if [ "\${1:-}" = "-a" ] && [ "\${2:-}" = "256" ] && [ \$# -eq 3 ]; then
    exec '$_sha256sum_path' "\$3"
fi
printf 'shasum shim: unexpected arguments: %s\n' "\$*" >&2
exit 2
EOF
            chmod 755 "$NO_SHA256SUM_BIN/shasum"
        fi
    fi

    cat <<'EOF' > "$FAKE_GH_BIN/gh"
#!/bin/sh
set -eu

if [ "${FAKE_GH_FAIL:-0}" = "1" ]; then
    printf 'To get started with GitHub CLI, please run: gh auth login\n' >&2
    exit 1
fi

_sub1=${1:-}
_sub2=${2:-}
shift 2 || exit 1

if [ "$_sub1" = "release" ] && [ "$_sub2" = "list" ]; then
    _repo=""
    while [ $# -gt 0 ]; do
        case "$1" in
            --repo)
                _repo=$2
                shift 2
                ;;
            --exclude-pre-releases)
                shift
                ;;
            --limit | --json | --jq)
                shift 2
                ;;
            *)
                printf 'fake gh release list: unexpected arg %s\n' "$1" >&2
                exit 1
                ;;
        esac
    done
    [ -n "$_repo" ] || exit 1
    if [ -n "${FAKE_GH_LATEST_TAG:-}" ]; then
        printf '%s\n' "$FAKE_GH_LATEST_TAG"
    else
        printf 'null\n'
    fi
    exit 0
fi

if [ "$_sub1" = "release" ] && [ "$_sub2" = "download" ]; then
    _tag=${1:-}
    shift || exit 1
    _repo=""
    _dir="."
    _patterns=""
    while [ $# -gt 0 ]; do
        case "$1" in
            --repo)
                _repo=$2
                shift 2
                ;;
            --dir)
                _dir=$2
                shift 2
                ;;
            --pattern)
                _patterns="${_patterns}${_patterns:+|}$2"
                shift 2
                ;;
            --clobber)
                shift
                ;;
            *)
                printf 'fake gh release download: unexpected arg %s\n' "$1" >&2
                exit 1
                ;;
        esac
    done

    _src_dir="$FAKE_GH_STORE/$_repo/$_tag"
    if [ ! -d "$_src_dir" ]; then
        printf 'release not found: %s\n' "$_tag" >&2
        exit 1
    fi

    _rest=$_patterns
    while [ -n "$_rest" ]; do
        case "$_rest" in
            *\|*)
                _pat=${_rest%%|*}
                _rest=${_rest#*|}
                ;;
            *)
                _pat=$_rest
                _rest=""
                ;;
        esac
        if [ ! -f "$_src_dir/$_pat" ]; then
            printf 'asset not found: %s\n' "$_pat" >&2
            exit 1
        fi
        cp "$_src_dir/$_pat" "$_dir/$_pat"
    done
    exit 0
fi

printf 'fake gh: unsupported command %s %s\n' "$_sub1" "$_sub2" >&2
exit 1
EOF
    chmod 755 "$FAKE_GH_BIN/gh"

    cat <<'EOF' > "$FAKE_UNAME_BIN/uname"
#!/bin/sh
case "${1:-}" in
    -s) printf '%s\n' "${FAKE_UNAME_S:-Linux}" ;;
    -m) printf '%s\n' "${FAKE_UNAME_M:-x86_64}" ;;
    *) printf '%s\n' "${FAKE_UNAME_S:-Linux}" ;;
esac
EOF
    chmod 755 "$FAKE_UNAME_BIN/uname"

    cat <<'EOF' > "$TEST_ROOT/server.py"
import http.server
import os
import sys

ROOT = sys.argv[1]
PORT_FILE = sys.argv[2]


class ReleaseHandler(http.server.BaseHTTPRequestHandler):
    def log_message(self, format, *args):
        pass

    def _handle(self, send_body):
        path = self.path.split("?", 1)[0]
        parts = [p for p in path.split("/") if p]

        if len(parts) == 4 and parts[2] == "releases" and parts[3] == "latest":
            repo_dir = os.path.join(ROOT, parts[0], parts[1])
            latest_file = os.path.join(repo_dir, "latest.tag")
            if not os.path.isfile(latest_file):
                self.send_response(404)
                self.end_headers()
                return
            with open(latest_file, "r", encoding="utf-8") as fh:
                target = fh.read().strip()
            if target == "404":
                self.send_response(404)
                self.end_headers()
                return
            if target == "NONE":
                location = f"/{parts[0]}/{parts[1]}/releases"
            else:
                location = f"/{parts[0]}/{parts[1]}/releases/tag/{target}"
            self.send_response(302)
            self.send_header("Location", location)
            self.end_headers()
            return

        if len(parts) == 5 and parts[2] == "releases" and parts[3] == "tag":
            self.send_response(200)
            self.end_headers()
            return

        if len(parts) == 3 and parts[2] == "releases":
            self.send_response(200)
            self.end_headers()
            return

        if len(parts) == 6 and parts[2] == "releases" and parts[3] == "download":
            file_path = os.path.join(ROOT, parts[0], parts[1], "releases", parts[4], parts[5])
            if not os.path.isfile(file_path):
                self.send_response(404)
                self.end_headers()
                return
            with open(file_path, "rb") as fh:
                data = fh.read()
            self.send_response(200)
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            if send_body:
                self.wfile.write(data)
            return

        self.send_response(404)
        self.end_headers()

    def do_HEAD(self):
        self._handle(False)

    def do_GET(self):
        self._handle(True)


server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), ReleaseHandler)
port = server.server_address[1]
with open(PORT_FILE + ".tmp", "w", encoding="utf-8") as fh:
    fh.write(str(port))
os.replace(PORT_FILE + ".tmp", PORT_FILE)
server.serve_forever()
EOF

    python3 "$TEST_ROOT/server.py" "$HTTP_ROOT" "$TEST_ROOT/server.port" &
    SERVER_PID=$!

    _waited=0
    while [ ! -f "$TEST_ROOT/server.port" ]; do
        if ! kill -0 "$SERVER_PID" 2>/dev/null; then
            printf 'Failed to start mock HTTP server\n' >&2
            exit 1
        fi
        _waited=$((_waited + 1))
        if [ "$_waited" -gt 100 ]; then
            printf 'Timed out waiting for mock HTTP server\n' >&2
            exit 1
        fi
        python3 -c 'import time; time.sleep(0.05)'
    done

    _port=$(cat "$TEST_ROOT/server.port")
    BASE_URL="http://127.0.0.1:$_port"
}

calc_sha256() {
    if command -v sha256sum >/dev/null 2>&1; then
        _out=$(sha256sum "$1")
    else
        _out=$(shasum -a 256 "$1")
    fi
    printf '%s' "${_out%% *}"
}

build_release_asset() {
    _bra_dest=$1
    _bra_ver=$2
    _bra_rid=$3
    _bra_reported=$4
    _bra_include_lib=${5:-1}
    _bra_cs_mode=${6:-valid}

    case "$_bra_rid" in
        osx-arm64) _bra_lib='libporta_pty.dylib' ;;
        linux-x64) _bra_lib='libporta_pty.so' ;;
        *) printf 'Unknown rid %s\n' "$_bra_rid" >&2; exit 1 ;;
    esac

    mkdir -p "$_bra_dest"
    _bra_stage=$(mktemp -d "$TEST_ROOT/pkg.XXXXXX")
    cat <<EOF > "$_bra_stage/tue"
#!/bin/sh
if [ "\${1:-}" = "--version" ]; then
    printf '%s\n' '$_bra_reported'
    exit 0
fi
printf 'running tue %s\n' '$_bra_ver'
EOF
    chmod 755 "$_bra_stage/tue"

    _bra_archive="tue-${_bra_ver}-${_bra_rid}.tar.gz"
    if [ "$_bra_include_lib" = "1" ]; then
        printf 'lib-version=%s\n' "$_bra_ver" > "$_bra_stage/$_bra_lib"
        COPYFILE_DISABLE=1 tar -czf "$_bra_dest/$_bra_archive" -C "$_bra_stage" tue "$_bra_lib"
    else
        COPYFILE_DISABLE=1 tar -czf "$_bra_dest/$_bra_archive" -C "$_bra_stage" tue
    fi
    rm -rf "$_bra_stage"

    _bra_hash=$(calc_sha256 "$_bra_dest/$_bra_archive")
    _bra_cs_file="$_bra_dest/${_bra_archive}.sha256"

    case "$_bra_cs_mode" in
        valid)
            printf '%s  %s\n' "$_bra_hash" "$_bra_archive" > "$_bra_cs_file"
            ;;
        uppercase_star)
            _bra_upper=$(printf '%s' "$_bra_hash" | tr 'abcdef' 'ABCDEF')
            printf '%s *%s\n' "$_bra_upper" "$_bra_archive" > "$_bra_cs_file"
            ;;
        mismatch)
            printf '0000000000000000000000000000000000000000000000000000000000000000  %s\n' "$_bra_archive" > "$_bra_cs_file"
            ;;
        malformed_short)
            printf 'deadbeef  %s\n' "$_bra_archive" > "$_bra_cs_file"
            ;;
        malformed_nonhex)
            printf 'zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz  %s\n' "$_bra_archive" > "$_bra_cs_file"
            ;;
        wrong_filename)
            printf '%s  other-file.tar.gz\n' "$_bra_hash" > "$_bra_cs_file"
            ;;
        multi_line)
            printf '%s  %s\n%s  %s\n' "$_bra_hash" "$_bra_archive" "$_bra_hash" "$_bra_archive" > "$_bra_cs_file"
            ;;
        empty)
            : > "$_bra_cs_file"
            ;;
        *)
            printf 'Unknown checksum mode: %s\n' "$_bra_cs_mode" >&2
            exit 1
            ;;
    esac
}

publish_http_release() {
    _phr_repo=$1
    _phr_ver=$2
    _phr_rid=$3
    _phr_reported=$4
    _phr_include_lib=${5:-1}
    _phr_cs_mode=${6:-valid}

    build_release_asset \
        "$HTTP_ROOT/$_phr_repo/releases/v$_phr_ver" \
        "$_phr_ver" "$_phr_rid" "$_phr_reported" "$_phr_include_lib" "$_phr_cs_mode"
}

set_http_latest() {
    mkdir -p "$HTTP_ROOT/$1"
    printf '%s\n' "$2" > "$HTTP_ROOT/$1/latest.tag"
}

publish_gh_release() {
    _pgr_repo=$1
    _pgr_ver=$2
    _pgr_rid=$3
    _pgr_reported=$4
    _pgr_include_lib=${5:-1}
    _pgr_cs_mode=${6:-valid}

    build_release_asset \
        "$GH_STORE/$_pgr_repo/v$_pgr_ver" \
        "$_pgr_ver" "$_pgr_rid" "$_pgr_reported" "$_pgr_include_lib" "$_pgr_cs_mode"
}

run_capture() {
    _rc_out="$TEST_ROOT/last.out"
    _rc_err="$TEST_ROOT/last.err"
    set +e
    "$@" >"$_rc_out" 2>"$_rc_err"
    LAST_STATUS=$?
    set -e
    LAST_OUT=$(cat "$_rc_out")
    LAST_ERR=$(cat "$_rc_err")
}

fail_msg() {
    printf '  ASSERTION FAILED: %s\n' "$1" >&2
    if [ -n "$LAST_OUT" ]; then
        printf '  stdout: %s\n' "$LAST_OUT" >&2
    fi
    if [ -n "$LAST_ERR" ]; then
        printf '  stderr: %s\n' "$LAST_ERR" >&2
    fi
    return 1
}

assert_eq() {
    if [ "$1" != "$2" ]; then
        fail_msg "$3 (expected '$2', got '$1')"
    fi
}

assert_contains() {
    case "$1" in
        *"$2"*) return 0 ;;
        *) fail_msg "$3 (expected output to contain '$2', got '$1')" ;;
    esac
}

assert_not_contains() {
    case "$1" in
        *"$2"*) fail_msg "$3 (did not expect output to contain '$2')" ;;
        *) return 0 ;;
    esac
}

assert_file() {
    [ -f "$1" ] && [ ! -L "$1" ] || fail_msg "$2 (expected regular file: $1)"
}

assert_symlink_to() {
    [ -L "$1" ] || fail_msg "$3 (expected symlink: $1)"
    _ast_target=$(readlink "$1")
    [ "$_ast_target" = "$2" ] || fail_msg "$3 (expected symlink '$1' -> '$2', got '$_ast_target')"
}

assert_not_exists() {
    if [ -e "$1" ] || [ -L "$1" ]; then
        fail_msg "$2 (expected path not to exist: $1)"
    fi
}

run_test() {
    _rt_name=$1
    set +e
    (
        set -eu
        LAST_STATUS=0
        LAST_OUT=""
        LAST_ERR=""
        "$_rt_name"
    )
    _rt_rc=$?
    set -e
    if [ "$_rt_rc" -eq 0 ]; then
        PASS_COUNT=$((PASS_COUNT + 1))
        printf 'PASS %s\n' "$_rt_name"
    else
        FAIL_COUNT=$((FAIL_COUNT + 1))
        printf 'FAIL %s\n' "$_rt_name" >&2
    fi
}

make_case_dir() {
    _mcd="$TEST_ROOT/cases/$1"
    rm -rf "$_mcd"
    mkdir -p "$_mcd/home" "$_mcd/tmp"
    printf '%s' "$_mcd"
}

test_published_latest_http() {
    _d=$(make_case_dir published_latest_http)
    _repo="owner/latest-pub"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0"
    set_http_latest "$_repo" "v1.0.0"

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        SHELL="/bin/zsh" \
        PATH="$CLEAN_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo"

    assert_eq "$LAST_STATUS" "0" "install should succeed"
    _inst="$_d/home/.local/share/tue"
    _bin="$_d/home/.local/bin"
    assert_file "$_inst/tue" "tue binary installed"
    assert_file "$_inst/$HOST_LIB" "runtime library installed"
    assert_symlink_to "$_bin/tue" "$_inst/tue" "bin symlink points to install dir"
    _ver=$("$_bin/tue" --version)
    assert_eq "$_ver" "tue 1.0.0" "installed symlink reports expected version"
    assert_contains "$LAST_OUT" "Installed tue 1.0.0" "summary shows installed version"
}

test_explicit_versions_and_prerelease() {
    _d=$(make_case_dir explicit_versions)
    _repo="owner/explicit"
    publish_http_release "$_repo" "1.2.3" "$HOST_RID" "tue 1.2.3"
    publish_http_release "$_repo" "1.2.3-rc.1" "$HOST_RID" "tue 1.2.3"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.2.3 --install-dir "$_d/i1" --bin-dir "$_d/b1" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "--version 1.2.3 should succeed"
    assert_eq "$("$_d/b1/tue" --version)" "tue 1.2.3" "--version 1.2.3 binary works"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version v1.2.3 --install-dir "$_d/i2" --bin-dir "$_d/b2" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "--version v1.2.3 should succeed"
    assert_eq "$("$_d/b2/tue" --version)" "tue 1.2.3" "--version v1.2.3 binary works"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" TUE_VERSION="9.9.9" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --install-dir "$_d/i3" --bin-dir "$_d/b3" --no-modify-path v1.2.3
    assert_eq "$LAST_STATUS" "0" "positional v1.2.3 overriding TUE_VERSION should succeed"
    assert_eq "$("$_d/b3/tue" --version)" "tue 1.2.3" "positional v1.2.3 binary works"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" -v 1.2.3-rc.1 --install-dir "$_d/i4" --bin-dir "$_d/b4" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "prerelease 1.2.3-rc.1 should succeed"
    assert_eq "$("$_d/b4/tue" --version)" "tue 1.2.3" "prerelease verifies core assembly version"
    assert_contains "$(cat "$_d/i4/$HOST_LIB")" "lib-version=1.2.3-rc.1" "prerelease archive installed"
}

test_draft_fallback_latest() {
    _d=$(make_case_dir draft_latest)
    _repo="owner/draft-latest"
    set_http_latest "$_repo" "NONE"
    publish_gh_release "$_repo" "2.0.0" "$HOST_RID" "tue 2.0.0"

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        PATH="$FAKE_GH_BIN:$CLEAN_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        FAKE_GH_STORE="$GH_STORE" \
        FAKE_GH_LATEST_TAG="v2.0.0" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path

    assert_eq "$LAST_STATUS" "0" "draft latest via gh should succeed"
    assert_eq "$("$_d/bin/tue" --version)" "tue 2.0.0" "draft latest installed binary works"

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        PATH="$CLEAN_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --install-dir "$_d/inst2" --bin-dir "$_d/bin2" --no-modify-path

    assert_eq "$LAST_STATUS" "1" "draft latest without gh should fail"
    assert_contains "$LAST_ERR" "gh auth login" "error mentions gh auth login"
}

test_draft_fallback_explicit_404() {
    _d=$(make_case_dir draft_explicit)
    _repo="owner/draft-explicit"
    publish_gh_release "$_repo" "2.1.0" "$HOST_RID" "tue 2.1.0"

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        PATH="$FAKE_GH_BIN:$CLEAN_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        FAKE_GH_STORE="$GH_STORE" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 2.1.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path

    assert_eq "$LAST_STATUS" "0" "HTTP 404 fallback to gh should succeed"
    assert_eq "$("$_d/bin/tue" --version)" "tue 2.1.0" "draft explicit binary works"

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        PATH="$CLEAN_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 2.1.0 --install-dir "$_d/inst2" --bin-dir "$_d/bin2" --no-modify-path

    assert_eq "$LAST_STATUS" "1" "HTTP 404 without gh should fail"
    assert_contains "$LAST_ERR" "gh auth login" "missing gh error mentions gh auth login"

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        PATH="$FAKE_GH_BIN:$CLEAN_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        FAKE_GH_STORE="$GH_STORE" \
        FAKE_GH_FAIL="1" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 2.1.0 --install-dir "$_d/inst3" --bin-dir "$_d/bin3" --no-modify-path

    assert_eq "$LAST_STATUS" "1" "HTTP 404 with failing gh should fail"
    assert_contains "$LAST_ERR" "gh auth login" "failing gh error mentions gh auth login"
}

test_checksum_uppercase_star_and_shasum_fallback() {
    _d=$(make_case_dir checksum_formats)
    _repo="owner/cs-upper"
    publish_http_release "$_repo" "1.3.0" "$HOST_RID" "tue 1.3.0" 1 uppercase_star

    run_capture env -i \
        HOME="$_d/home" \
        TMPDIR="$_d/tmp" \
        PATH="$NO_SHA256SUM_BIN" \
        TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.3.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path

    assert_eq "$LAST_STATUS" "0" "uppercase hex + star prefix + shasum fallback should succeed"
    assert_eq "$("$_d/bin/tue" --version)" "tue 1.3.0" "installed binary works"
}

test_checksum_mismatch_preserves_existing() {
    _d=$(make_case_dir checksum_mismatch)
    _repo="owner/cs-bad"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0"
    publish_http_release "$_repo" "1.1.0" "$HOST_RID" "tue 1.1.0" 1 mismatch

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "initial 1.0.0 install should succeed"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.1.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "checksum mismatch should fail"
    assert_contains "$LAST_ERR" "checksum mismatch" "error reports checksum mismatch"
    assert_eq "$("$_d/bin/tue" --version)" "tue 1.0.0" "existing binary preserved"
    assert_eq "$(cat "$_d/inst/$HOST_LIB")" "lib-version=1.0.0" "existing runtime library preserved"
}

test_malformed_checksum_fails_before_extraction() {
    _d=$(make_case_dir malformed_checksum)
    _repo="owner/cs-malformed"
    publish_http_release "$_repo" "1.0.1" "$HOST_RID" "tue 1.0.1" 1 malformed_short
    publish_http_release "$_repo" "1.0.2" "$HOST_RID" "tue 1.0.2" 1 malformed_nonhex
    publish_http_release "$_repo" "1.0.3" "$HOST_RID" "tue 1.0.3" 1 wrong_filename
    publish_http_release "$_repo" "1.0.4" "$HOST_RID" "tue 1.0.4" 1 multi_line
    publish_http_release "$_repo" "1.0.5" "$HOST_RID" "tue 1.0.5" 1 empty

    for _v in 1.0.1 1.0.2 1.0.3 1.0.4 1.0.5; do
        _parent="$_d/never-created-$_v"
        run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
            sh "$INSTALL_SCRIPT" --repo "$_repo" --version "$_v" --install-dir "$_parent/tue" --bin-dir "$_d/bin" --no-modify-path
        assert_eq "$LAST_STATUS" "1" "malformed checksum $_v should fail"
        assert_not_exists "$_parent" "extraction staging parent not created for $_v"
    done
}

test_missing_companion_lib_preserves_existing() {
    _d=$(make_case_dir missing_lib)
    _repo="owner/missing-lib"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0" 1
    publish_http_release "$_repo" "1.1.0" "$HOST_RID" "tue 1.1.0" 0

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "initial install should succeed"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.1.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "missing runtime lib should fail"
    assert_contains "$LAST_ERR" "$HOST_LIB" "error names missing runtime library"
    assert_eq "$("$_d/bin/tue" --version)" "tue 1.0.0" "existing binary preserved"
    assert_eq "$(cat "$_d/inst/$HOST_LIB")" "lib-version=1.0.0" "existing runtime library preserved"
}

test_wrong_version_output_preserves_existing() {
    _d=$(make_case_dir wrong_version_out)
    _repo="owner/wrong-ver"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0"
    publish_http_release "$_repo" "1.1.0" "$HOST_RID" "tue 9.9.9"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "initial install should succeed"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.1.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "mismatched --version output should fail"
    assert_contains "$LAST_ERR" "expected 'tue 1.1.0', got 'tue 9.9.9'" "error shows expected and actual version"
    assert_eq "$("$_d/bin/tue" --version)" "tue 1.0.0" "existing binary preserved"
    assert_eq "$(cat "$_d/inst/$HOST_LIB")" "lib-version=1.0.0" "existing runtime library preserved"
}

test_idempotent_upgrade_and_rerun() {
    _d=$(make_case_dir idempotent_upgrade)
    _repo="owner/upgrade"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0"
    publish_http_release "$_repo" "1.1.0" "$HOST_RID" "tue 1.1.0"

    _parent="$_d/install-parent"
    _inst="$_parent/tue"
    _bin="$_d/bin"

    for _v in 1.0.0 1.1.0 1.1.0; do
        run_capture env -i \
            HOME="$_d/home" \
            TMPDIR="$_d/tmp" \
            SHELL="/bin/zsh" \
            PATH="$CLEAN_BIN" \
            TUE_GITHUB_URL="$BASE_URL" \
            sh "$INSTALL_SCRIPT" --repo "$_repo" --version "$_v" --install-dir "$_inst" --bin-dir "$_bin"
        assert_eq "$LAST_STATUS" "0" "install $_v should succeed"
    done

    assert_eq "$("$_bin/tue" --version)" "tue 1.1.0" "upgraded binary reports 1.1.0"
    assert_eq "$(cat "$_inst/$HOST_LIB")" "lib-version=1.1.0" "upgraded runtime lib is 1.1.0"

    _leftover=$(ls -A "$_parent")
    assert_eq "$_leftover" "tue" "no leftover stage or backup dirs in install parent"
    _leftover_inst=$(ls -A "$_inst" | LC_ALL=C sort | tr '\n' ' ')
    _expected_inst=$(printf '%s\n%s\n' "tue" "$HOST_LIB" | LC_ALL=C sort | tr '\n' ' ')
    assert_eq "$_leftover_inst" "$_expected_inst" "no leftover stage or backup dirs in install dir"
    _leftover_bin=$(ls -A "$_bin")
    assert_eq "$_leftover_bin" "tue" "no leftover temp symlinks in bin dir"
    _leftover_tmp=$(ls -A "$_d/tmp")
    assert_eq "$_leftover_tmp" "" "no leftover temp work dirs in TMPDIR"

    _expected_line="export PATH=\"$_bin:\$PATH\""
    _matches=$(grep -Fxc -- "$_expected_line" "$_d/home/.zshrc")
    assert_eq "$_matches" "1" "PATH entry appears exactly once in .zshrc"
}

test_path_profiles_and_guards() {
    _repo="owner/path-tests"
    publish_http_release "$_repo" "1.0.0" "osx-arm64" "tue 1.0.0"
    publish_http_release "$_repo" "1.0.0" "linux-x64" "tue 1.0.0"

    _d=$(make_case_dir path_zsh_zdotdir)
    mkdir -p "$_d/zdot"
    printf 'setopt interactivecomments' > "$_d/zdot/.zshrc"
    run_capture env -i HOME="$_d/home" ZDOTDIR="$_d/zdot" TMPDIR="$_d/tmp" SHELL="/bin/zsh" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "zsh install should succeed"
    _line="export PATH=\"$_d/bin:\$PATH\""
    assert_eq "$(grep -Fxc -- "$_line" "$_d/zdot/.zshrc")" "1" "zsh wrote PATH line to ZDOTDIR/.zshrc on its own line"
    assert_eq "$(grep -Fxc -- "setopt interactivecomments" "$_d/zdot/.zshrc")" "1" "existing line preserved without corruption"

    _d=$(make_case_dir path_bash_macos)
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" SHELL="/bin/bash" PATH="$FAKE_UNAME_BIN:$CLEAN_BIN" \
        FAKE_UNAME_S="Darwin" FAKE_UNAME_M="arm64" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "bash macos install should succeed"
    assert_file "$_d/home/.bash_profile" "bash macos writes .bash_profile"
    assert_eq "$(grep -Fxc -- "export PATH=\"$_d/bin:\$PATH\"" "$_d/home/.bash_profile")" "1" "bash macos line present"
    assert_not_exists "$_d/home/.bashrc" "bash macos does not touch .bashrc"

    _d=$(make_case_dir path_bash_linux)
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" SHELL="/bin/bash" PATH="$FAKE_UNAME_BIN:$CLEAN_BIN" \
        FAKE_UNAME_S="Linux" FAKE_UNAME_M="x86_64" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "bash linux install should succeed"
    assert_file "$_d/inst/libporta_pty.so" "linux install extracts libporta_pty.so"
    assert_file "$_d/home/.bashrc" "bash linux writes .bashrc"
    assert_eq "$(grep -Fxc -- "export PATH=\"$_d/bin:\$PATH\"" "$_d/home/.bashrc")" "1" "bash linux line present"
    assert_not_exists "$_d/home/.bash_profile" "bash linux does not touch .bash_profile"

    _d=$(make_case_dir path_fish)
    run_capture env -i HOME="$_d/home" XDG_CONFIG_HOME="$_d/cfg" TMPDIR="$_d/tmp" SHELL="/usr/local/bin/fish" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "fish install should succeed"
    assert_file "$_d/cfg/fish/conf.d/tue.fish" "fish conf.d file created"
    assert_eq "$(grep -Fxc -- "fish_add_path \"$_d/bin\"" "$_d/cfg/fish/conf.d/tue.fish")" "1" "fish_add_path line present"

    _d=$(make_case_dir path_fallback)
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" SHELL="/bin/sh" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "fallback shell install should succeed"
    assert_eq "$(grep -Fxc -- "export PATH=\"$_d/bin:\$PATH\"" "$_d/home/.profile")" "1" "fallback writes .profile"

    _d=$(make_case_dir path_no_modify)
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" SHELL="/bin/zsh" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "--no-modify-path should succeed"
    assert_not_exists "$_d/home/.zshrc" "--no-modify-path does not touch .zshrc"
    assert_contains "$LAST_OUT" "export PATH=\"$_d/bin:\$PATH\"" "--no-modify-path prints manual export"

    _d=$(make_case_dir path_no_modify_env)
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" SHELL="/bin/zsh" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" TUE_NO_MODIFY_PATH=1 \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "TUE_NO_MODIFY_PATH=1 should succeed"
    assert_not_exists "$_d/home/.zshrc" "TUE_NO_MODIFY_PATH=1 does not touch .zshrc"

    _d=$(make_case_dir path_already_in_path)
    mkdir -p "$_d/bin"
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" SHELL="/bin/zsh" PATH="$_d/bin/:$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_d/inst" --bin-dir "$_d/bin"
    assert_eq "$LAST_STATUS" "0" "install with bin_dir already in PATH should succeed"
    assert_not_exists "$_d/home/.zshrc" "profile not modified when bin_dir is already on PATH"
    assert_not_contains "$LAST_OUT" "export PATH=" "does not prompt for manual PATH update when already on PATH"
}

test_unsupported_platforms() {
    _d=$(make_case_dir unsupported_platforms)

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$FAKE_UNAME_BIN:$CLEAN_BIN" \
        FAKE_UNAME_S="Darwin" FAKE_UNAME_M="x86_64" \
        sh "$INSTALL_SCRIPT" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "Darwin x86_64 should fail"
    assert_contains "$LAST_ERR" "Darwin x86_64" "error names detected platform"
    assert_contains "$LAST_ERR" "osx-arm64" "error names supported macOS target"
    assert_contains "$LAST_ERR" "linux-x64" "error names supported Linux target"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$FAKE_UNAME_BIN:$CLEAN_BIN" \
        FAKE_UNAME_S="Linux" FAKE_UNAME_M="aarch64" \
        sh "$INSTALL_SCRIPT" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "Linux aarch64 should fail"
    assert_contains "$LAST_ERR" "Linux aarch64" "error names detected platform"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$FAKE_UNAME_BIN:$CLEAN_BIN" \
        FAKE_UNAME_S="MINGW64_NT-10.0" FAKE_UNAME_M="x86_64" \
        sh "$INSTALL_SCRIPT" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "MINGW64 should fail"
    assert_contains "$LAST_ERR" "irm https://raw.githubusercontent.com/Keito654/tue/main/install.ps1 | iex" "Windows error shows install.ps1 PowerShell command"
}

test_boundary_validation_errors() {
    _d=$(make_case_dir boundary_errors)

    for _bad_ver in "1.2" "vv1.0.0" "1.2.3-" "1.2.3.4" "1.2.3+meta" "not-a-version"; do
        run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
            sh "$INSTALL_SCRIPT" --version "$_bad_ver" --no-modify-path
        assert_eq "$LAST_STATUS" "1" "invalid version '$_bad_ver' should fail"
    done

    for _bad_repo in "noslash" "a/b/c" "/name" "owner/" "../evil" "owner/repo?x=1"; do
        run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
            sh "$INSTALL_SCRIPT" --repo "$_bad_repo" --no-modify-path
        assert_eq "$LAST_STATUS" "1" "invalid repo '$_bad_repo' should fail"
    done

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
        sh "$INSTALL_SCRIPT" --bogus-flag
    assert_eq "$LAST_STATUS" "1" "unknown flag should fail"

    for _flag in -v --version --install-dir --bin-dir --repo; do
        run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
            sh "$INSTALL_SCRIPT" "$_flag"
        assert_eq "$LAST_STATUS" "1" "missing value for $_flag should fail"
    done

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
        sh "$INSTALL_SCRIPT" v1.0.0 --version 1.0.0
    assert_eq "$LAST_STATUS" "1" "positional + --version should fail"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
        sh "$INSTALL_SCRIPT" --version 1.0.0 v1.0.0
    assert_eq "$LAST_STATUS" "1" "--version + positional should fail"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" \
        sh "$INSTALL_SCRIPT" v1.0.0 v2.0.0
    assert_eq "$LAST_STATUS" "1" "multiple positional args should fail"
}

test_piped_invocation() {
    _d=$(make_case_dir piped)
    _repo="owner/piped"
    publish_http_release "$_repo" "1.2.3" "$HOST_RID" "tue 1.2.3"
    set_http_latest "$_repo" "v1.2.3"

    _out="$TEST_ROOT/last.out"
    _err="$TEST_ROOT/last.err"

    set +e
    cat "$INSTALL_SCRIPT" | env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" TUE_REPO="$_repo" \
        sh -s -- --install-dir "$_d/i1" --bin-dir "$_d/b1" --no-modify-path >"$_out" 2>"$_err"
    LAST_STATUS=$?
    set -e
    LAST_OUT=$(cat "$_out")
    LAST_ERR=$(cat "$_err")
    assert_eq "$LAST_STATUS" "0" "piped install with flags should succeed"
    assert_eq "$("$_d/b1/tue" --version)" "tue 1.2.3" "piped install binary works"

    set +e
    cat "$INSTALL_SCRIPT" | env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        TUE_REPO="$_repo" TUE_INSTALL_DIR="$_d/i2" TUE_BIN_DIR="$_d/b2" TUE_NO_MODIFY_PATH=1 \
        sh -s -- v1.2.3 >"$_out" 2>"$_err"
    LAST_STATUS=$?
    set -e
    LAST_OUT=$(cat "$_out")
    LAST_ERR=$(cat "$_err")
    assert_eq "$LAST_STATUS" "0" "piped install with positional v1.2.3 should succeed"
    assert_eq "$("$_d/b2/tue" --version)" "tue 1.2.3" "piped positional binary works"
}

test_install_dir_equals_bin_dir() {
    _d=$(make_case_dir same_dir)
    _repo="owner/same-dir"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0"
    publish_http_release "$_repo" "1.1.0" "$HOST_RID" "tue 1.1.0"

    _shared="$_d/tue-dir"
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_shared" --bin-dir "$_shared" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "same dir initial install should succeed"
    assert_file "$_shared/tue" "tue is a regular file, not a self-symlink"
    assert_file "$_shared/$HOST_LIB" "runtime library present alongside tue"
    assert_eq "$("$_shared/tue" --version)" "tue 1.0.0" "binary runs cleanly"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.1.0 --install-dir "$_shared" --bin-dir "$_shared" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "same dir upgrade should succeed"
    assert_file "$_shared/tue" "tue remains a regular file after upgrade"
    assert_eq "$("$_shared/tue" --version)" "tue 1.1.0" "upgraded binary runs cleanly"
}

test_shared_install_dir_preserves_unrelated_files() {
    _d=$(make_case_dir shared_install_dir)
    _repo="owner/shared-dir"
    publish_http_release "$_repo" "1.0.0" "$HOST_RID" "tue 1.0.0"
    publish_http_release "$_repo" "1.1.0" "$HOST_RID" "tue 1.1.0" 1 mismatch
    publish_http_release "$_repo" "1.2.0" "$HOST_RID" "tue 9.9.9"
    publish_http_release "$_repo" "1.3.0" "$HOST_RID" "tue 1.3.0"

    _sep_inst="$_d/sep-inst"
    _sep_bin="$_d/sep-bin"
    mkdir -p "$_sep_inst"
    printf 'unrelated separate tool\n' > "$_sep_inst/other-tool"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_sep_inst" --bin-dir "$_sep_bin" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "shared install-dir initial install (separate bin-dir) should succeed"
    assert_eq "$(cat "$_sep_inst/other-tool")" "unrelated separate tool" "other-tool preserved after initial install"
    assert_eq "$("$_sep_bin/tue" --version)" "tue 1.0.0" "initial binary works"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.1.0 --install-dir "$_sep_inst" --bin-dir "$_sep_bin" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "bad checksum should fail"
    assert_eq "$(cat "$_sep_inst/other-tool")" "unrelated separate tool" "other-tool preserved after checksum failure"
    assert_eq "$("$_sep_bin/tue" --version)" "tue 1.0.0" "existing tue preserved after checksum failure"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.2.0 --install-dir "$_sep_inst" --bin-dir "$_sep_bin" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "wrong --version output should fail"
    assert_eq "$(cat "$_sep_inst/other-tool")" "unrelated separate tool" "other-tool preserved after version verification failure"
    assert_eq "$("$_sep_bin/tue" --version)" "tue 1.0.0" "existing tue preserved after version verification failure"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.3.0 --install-dir "$_sep_inst" --bin-dir "$_sep_bin" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "shared install-dir upgrade (separate bin-dir) should succeed"
    assert_eq "$(cat "$_sep_inst/other-tool")" "unrelated separate tool" "other-tool preserved after upgrade"
    assert_eq "$("$_sep_bin/tue" --version)" "tue 1.3.0" "upgraded binary works"
    assert_eq "$(cat "$_sep_inst/$HOST_LIB")" "lib-version=1.3.0" "upgraded runtime library works"
    _sep_entries=$(ls -A "$_sep_inst" | LC_ALL=C sort | tr '\n' ' ')
    _sep_expected=$(printf '%s\n%s\n%s\n' "other-tool" "tue" "$HOST_LIB" | LC_ALL=C sort | tr '\n' ' ')
    assert_eq "$_sep_entries" "$_sep_expected" "no leftover staging or backup dirs in shared install-dir"

    _same_dir="$_d/same-bin"
    mkdir -p "$_same_dir"
    printf 'unrelated same-dir tool\n' > "$_same_dir/other-tool"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_same_dir" --bin-dir "$_same_dir" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "shared install-dir==bin-dir initial install should succeed"
    assert_eq "$(cat "$_same_dir/other-tool")" "unrelated same-dir tool" "other-tool preserved in install-dir==bin-dir"
    assert_file "$_same_dir/tue" "tue is regular file in install-dir==bin-dir"
    assert_eq "$("$_same_dir/tue" --version)" "tue 1.0.0" "initial binary works in install-dir==bin-dir"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.1.0 --install-dir "$_same_dir" --bin-dir "$_same_dir" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "bad checksum in install-dir==bin-dir should fail"
    assert_eq "$(cat "$_same_dir/other-tool")" "unrelated same-dir tool" "other-tool preserved after checksum failure in install-dir==bin-dir"
    assert_eq "$("$_same_dir/tue" --version)" "tue 1.0.0" "existing tue preserved after checksum failure in install-dir==bin-dir"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.2.0 --install-dir "$_same_dir" --bin-dir "$_same_dir" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "wrong --version output in install-dir==bin-dir should fail"
    assert_eq "$(cat "$_same_dir/other-tool")" "unrelated same-dir tool" "other-tool preserved after version failure in install-dir==bin-dir"
    assert_eq "$("$_same_dir/tue" --version)" "tue 1.0.0" "existing tue preserved after version failure in install-dir==bin-dir"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.3.0 --install-dir "$_same_dir" --bin-dir "$_same_dir" --no-modify-path
    assert_eq "$LAST_STATUS" "0" "shared install-dir==bin-dir upgrade should succeed"
    assert_eq "$(cat "$_same_dir/other-tool")" "unrelated same-dir tool" "other-tool preserved after upgrade in install-dir==bin-dir"
    assert_eq "$("$_same_dir/tue" --version)" "tue 1.3.0" "upgraded binary works in install-dir==bin-dir"
    assert_eq "$(cat "$_same_dir/$HOST_LIB")" "lib-version=1.3.0" "upgraded lib works in install-dir==bin-dir"

    _file_path="$_d/not-a-dir"
    printf 'keep this file\n' > "$_file_path"
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.0.0 --install-dir "$_file_path" --bin-dir "$_d/bin-file" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "install-dir pointing to existing regular file should fail"
    assert_contains "$LAST_ERR" "not a directory" "error explains install-dir is not a directory"
    assert_eq "$(cat "$_file_path")" "keep this file" "existing regular file at install-dir preserved"

    _fresh_fail="$_d/fresh-fail-dir"
    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$BASE_URL" \
        sh "$INSTALL_SCRIPT" --repo "$_repo" --version 1.2.0 --install-dir "$_fresh_fail" --bin-dir "$_d/bin-fresh" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "fresh install failing version check should fail"
    assert_not_exists "$_fresh_fail" "empty newly created install-dir removed on verification failure"
}

test_resolve_latest_network_error_visibility() {
    _d=$(make_case_dir network_error)
    _closed_port=$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); p = s.getsockname()[1]; s.close(); print(p)')
    _dead_url="http://127.0.0.1:$_closed_port"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$CLEAN_BIN" TUE_GITHUB_URL="$_dead_url" \
        sh "$INSTALL_SCRIPT" --repo "owner/unreachable" --install-dir "$_d/inst" --bin-dir "$_d/bin" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "unreachable host without gh should fail"
    assert_contains "$LAST_ERR" "$_dead_url" "error includes queried URL"
    assert_contains "$LAST_ERR" "curl:" "error includes curl failure detail"

    run_capture env -i HOME="$_d/home" TMPDIR="$_d/tmp" PATH="$FAKE_GH_BIN:$CLEAN_BIN" \
        TUE_GITHUB_URL="$_dead_url" FAKE_GH_STORE="$GH_STORE" FAKE_GH_FAIL="1" \
        sh "$INSTALL_SCRIPT" --repo "owner/unreachable" --install-dir "$_d/inst2" --bin-dir "$_d/bin2" --no-modify-path
    assert_eq "$LAST_STATUS" "1" "unreachable host with failing gh should fail"
    assert_contains "$LAST_ERR" "curl:" "error includes curl failure detail when gh also fails"
    assert_contains "$LAST_ERR" "gh auth login" "error includes gh failure detail when gh also fails"
}

main() {
    setup_environment

    run_test test_published_latest_http
    run_test test_explicit_versions_and_prerelease
    run_test test_draft_fallback_latest
    run_test test_draft_fallback_explicit_404
    run_test test_checksum_uppercase_star_and_shasum_fallback
    run_test test_checksum_mismatch_preserves_existing
    run_test test_malformed_checksum_fails_before_extraction
    run_test test_missing_companion_lib_preserves_existing
    run_test test_wrong_version_output_preserves_existing
    run_test test_idempotent_upgrade_and_rerun
    run_test test_path_profiles_and_guards
    run_test test_unsupported_platforms
    run_test test_boundary_validation_errors
    run_test test_piped_invocation
    run_test test_install_dir_equals_bin_dir
    run_test test_shared_install_dir_preserves_unrelated_files
    run_test test_resolve_latest_network_error_visibility

    printf '\nSummary: %d passed, %d failed\n' "$PASS_COUNT" "$FAIL_COUNT"
    [ "$FAIL_COUNT" -eq 0 ]
}

main "$@"
