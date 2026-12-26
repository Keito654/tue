#!/bin/sh
set -eu

OPT_VERSION=""
OPT_INSTALL_DIR=""
OPT_BIN_DIR=""
OPT_REPO=""
OPT_GITHUB_URL=""
OPT_NO_MODIFY_PATH=""

TARGET_RID=""
TARGET_ARCHIVE_EXT=""
TARGET_EXECUTABLE=""
TARGET_RUNTIME_LIB=""
TARGET_OS_KIND=""

REL_VERSION=""
REL_TAG=""
REL_ASSEMBLY_VERSION=""
REL_TRANSPORT=""

ARCHIVE_NAME=""
CHECKSUM_NAME=""
ARCHIVE_PATH=""
CHECKSUM_PATH=""

INSTALL_DIR=""
BIN_DIR=""

WORK_DIR=""
STAGE_DIR=""
BACKUP_DIR=""
TMP_LINK=""
HTTP_STATUS=""
CREATED_INSTALL_DIR=0
SWAP_IN_PROGRESS=0
INSTALL_COMMITTED=0

PROFILE_FILE=""
PROFILE_LINE=""
RELOAD_HINT=""
PATH_STATUS=""

die() {
    printf 'error: %s\n' "$1" >&2
    exit 1
}

has_cmd() {
    command -v "$1" >/dev/null 2>&1
}

strip_trailing_slashes() {
    _sts_p=$1
    while [ "${#_sts_p}" -gt 1 ]; do
        case "$_sts_p" in
            */) _sts_p=${_sts_p%/} ;;
            *) break ;;
        esac
    done
    printf '%s' "$_sts_p"
}

escape_dq() {
    printf '%s' "$1" | sed 's/\\/\\\\/g; s/"/\\"/g; s/\$/\\$/g; s/`/\\`/g'
}

print_usage() {
    cat <<'EOF'
Install tue from GitHub Releases.

Usage:
  install.sh [options] [version]
  curl -sSfL https://raw.githubusercontent.com/Keito654/tue/main/install.sh | sh
  curl -sSfL https://raw.githubusercontent.com/Keito654/tue/main/install.sh | sh -s -- v1.0.0

Options:
  -v, --version <ver>      Release version to install (e.g. 1.0.0, v1.0.0, 1.4.0-rc.1)
      --install-dir <dir>  Installation directory (default: ${XDG_DATA_HOME:-$HOME/.local/share}/tue)
      --bin-dir <dir>      Directory for the tue symlink (default: $HOME/.local/bin)
      --repo <owner/name>  GitHub repository (default: Keito654/tue)
      --no-modify-path     Do not edit shell profile files
  -h, --help               Show this help

Environment variables:
  TUE_VERSION, TUE_INSTALL_DIR, TUE_BIN_DIR, TUE_REPO,
  TUE_GITHUB_URL, TUE_NO_MODIFY_PATH=1
EOF
}

parse_version() {
    _pv_raw=$1
    _pv_err="Invalid version '$_pv_raw'. Expected Major.Minor.Patch[-prerelease]."
    case "$_pv_raw" in
        v*) _pv_ver=${_pv_raw#v} ;;
        *) _pv_ver=$_pv_raw ;;
    esac

    case "$_pv_ver" in
        *-*)
            _pv_core=${_pv_ver%%-*}
            _pv_pre=${_pv_ver#*-}
            [ -n "$_pv_pre" ] || die "$_pv_err"
            case "$_pv_pre" in
                *[!0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz.-]*) die "$_pv_err" ;;
            esac
            ;;
        *)
            _pv_core=$_pv_ver
            ;;
    esac

    case "$_pv_core" in
        *.*.*.*) die "$_pv_err" ;;
        *.*.*)
            _pv_maj=${_pv_core%%.*}
            _pv_rest=${_pv_core#*.}
            _pv_min=${_pv_rest%%.*}
            _pv_pat=${_pv_rest#*.}
            ;;
        *) die "$_pv_err" ;;
    esac

    if [ -z "$_pv_maj" ] || [ -z "$_pv_min" ] || [ -z "$_pv_pat" ]; then
        die "$_pv_err"
    fi
    case "$_pv_maj$_pv_min$_pv_pat" in
        *[!0123456789]*) die "$_pv_err" ;;
    esac

    REL_VERSION=$_pv_ver
    REL_TAG="v$_pv_ver"
    REL_ASSEMBLY_VERSION=$_pv_core
}

validate_repo() {
    _vr_err="Invalid repository '$1'. Expected owner/name."
    case "$1" in
        */*/*) die "$_vr_err" ;;
        */*)
            _vr_owner=${1%%/*}
            _vr_name=${1#*/}
            ;;
        *) die "$_vr_err" ;;
    esac

    if [ -z "$_vr_owner" ] || [ -z "$_vr_name" ] ||
       [ "$_vr_owner" = "." ] || [ "$_vr_owner" = ".." ] ||
       [ "$_vr_name" = "." ] || [ "$_vr_name" = ".." ]; then
        die "$_vr_err"
    fi
    case "$_vr_owner$_vr_name" in
        *[!0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz._-]*) die "$_vr_err" ;;
    esac
}

resolve_target() {
    _rt_os=$(uname -s)
    _rt_arch=$(uname -m)
    case "$_rt_os:$_rt_arch" in
        Darwin:arm64 | Darwin:aarch64)
            TARGET_RID='osx-arm64'
            TARGET_ARCHIVE_EXT='tar.gz'
            TARGET_EXECUTABLE='tue'
            TARGET_RUNTIME_LIB='libporta_pty.dylib'
            TARGET_OS_KIND='macos'
            ;;
        Linux:x86_64 | Linux:amd64)
            TARGET_RID='linux-x64'
            TARGET_ARCHIVE_EXT='tar.gz'
            TARGET_EXECUTABLE='tue'
            TARGET_RUNTIME_LIB='libporta_pty.so'
            TARGET_OS_KIND='linux'
            ;;
        MINGW*:* | MSYS*:* | CYGWIN*:*)
            die "Windows is not supported by install.sh. Run this command in PowerShell instead:
  irm https://raw.githubusercontent.com/Keito654/tue/main/install.ps1 | iex"
            ;;
        *)
            die "Unsupported platform: $_rt_os $_rt_arch. Supported Unix targets: macOS arm64 (osx-arm64), Linux x64 (linux-x64)."
            ;;
    esac
}

resolve_abs_dir() {
    _rad_raw=$(strip_trailing_slashes "$1")
    case "$_rad_raw" in
        /*) _rad_path=$_rad_raw ;;
        *) _rad_path="$(pwd)/$_rad_raw" ;;
    esac
    if [ -d "$_rad_path" ]; then
        (cd "$_rad_path" && pwd)
        return 0
    fi
    _rad_base=$(basename "$_rad_path")
    case "$_rad_base" in
        "" | "." | ".." | "/")
            die "Invalid directory path: $1"
            ;;
    esac
    printf '%s' "$_rad_path"
}

parse_args() {
    OPT_VERSION=${TUE_VERSION:-}
    OPT_INSTALL_DIR=${TUE_INSTALL_DIR:-}
    OPT_BIN_DIR=${TUE_BIN_DIR:-}
    OPT_REPO=${TUE_REPO:-Keito654/tue}
    OPT_GITHUB_URL=${TUE_GITHUB_URL:-https://github.com}
    OPT_NO_MODIFY_PATH=${TUE_NO_MODIFY_PATH:-0}

    _pa_has_flag_ver=0
    _pa_has_pos_ver=0
    _pa_end_opts=0

    while [ $# -gt 0 ]; do
        if [ "$_pa_end_opts" -eq 0 ]; then
            case "$1" in
                -h | --help)
                    print_usage
                    exit 0
                    ;;
                -v | --version)
                    [ $# -ge 2 ] && [ -n "$2" ] || die "Option $1 requires a value."
                    [ "$_pa_has_pos_ver" -eq 0 ] || die "Cannot combine positional version with $1."
                    _pa_has_flag_ver=1
                    OPT_VERSION=$2
                    shift 2
                    continue
                    ;;
                --version=*)
                    _pa_val=${1#*=}
                    [ -n "$_pa_val" ] || die "Option --version requires a value."
                    [ "$_pa_has_pos_ver" -eq 0 ] || die "Cannot combine positional version with --version."
                    _pa_has_flag_ver=1
                    OPT_VERSION=$_pa_val
                    shift
                    continue
                    ;;
                --install-dir)
                    [ $# -ge 2 ] && [ -n "$2" ] || die "Option $1 requires a value."
                    OPT_INSTALL_DIR=$2
                    shift 2
                    continue
                    ;;
                --install-dir=*)
                    _pa_val=${1#*=}
                    [ -n "$_pa_val" ] || die "Option --install-dir requires a value."
                    OPT_INSTALL_DIR=$_pa_val
                    shift
                    continue
                    ;;
                --bin-dir)
                    [ $# -ge 2 ] && [ -n "$2" ] || die "Option $1 requires a value."
                    OPT_BIN_DIR=$2
                    shift 2
                    continue
                    ;;
                --bin-dir=*)
                    _pa_val=${1#*=}
                    [ -n "$_pa_val" ] || die "Option --bin-dir requires a value."
                    OPT_BIN_DIR=$_pa_val
                    shift
                    continue
                    ;;
                --repo)
                    [ $# -ge 2 ] && [ -n "$2" ] || die "Option $1 requires a value."
                    OPT_REPO=$2
                    shift 2
                    continue
                    ;;
                --repo=*)
                    _pa_val=${1#*=}
                    [ -n "$_pa_val" ] || die "Option --repo requires a value."
                    OPT_REPO=$_pa_val
                    shift
                    continue
                    ;;
                --no-modify-path)
                    OPT_NO_MODIFY_PATH=1
                    shift
                    continue
                    ;;
                --)
                    _pa_end_opts=1
                    shift
                    continue
                    ;;
                -*)
                    die "Unknown option: $1. Run with --help for usage."
                    ;;
            esac
        fi

        [ "$_pa_has_flag_ver" -eq 0 ] || die "Cannot combine positional version with -v/--version."
        [ "$_pa_has_pos_ver" -eq 0 ] || die "Unexpected argument: $1"
        [ -n "$1" ] || die "Version cannot be empty."
        _pa_has_pos_ver=1
        OPT_VERSION=$1
        shift
    done

    validate_repo "$OPT_REPO"
    OPT_GITHUB_URL=$(strip_trailing_slashes "$OPT_GITHUB_URL")
    case "$OPT_GITHUB_URL" in
        http://* | https://*) ;;
        *) die "Invalid GitHub URL '$OPT_GITHUB_URL'. Expected http:// or https://." ;;
    esac

    if [ -n "$OPT_VERSION" ]; then
        parse_version "$OPT_VERSION"
    fi

    if [ -z "$OPT_INSTALL_DIR" ]; then
        if [ -n "${XDG_DATA_HOME:-}" ]; then
            OPT_INSTALL_DIR="$(strip_trailing_slashes "$XDG_DATA_HOME")/tue"
        else
            [ -n "${HOME:-}" ] || die "HOME is not set. Pass --install-dir."
            OPT_INSTALL_DIR="$(strip_trailing_slashes "$HOME")/.local/share/tue"
        fi
    fi

    if [ -z "$OPT_BIN_DIR" ]; then
        [ -n "${HOME:-}" ] || die "HOME is not set. Pass --bin-dir."
        OPT_BIN_DIR="$(strip_trailing_slashes "$HOME")/.local/bin"
    fi

    INSTALL_DIR=$(resolve_abs_dir "$OPT_INSTALL_DIR")
    if [ "$INSTALL_DIR" = "/" ]; then
        die "--install-dir cannot be /."
    fi
    BIN_DIR=$(resolve_abs_dir "$OPT_BIN_DIR")
}

check_prerequisites() {
    has_cmd curl || die "Required command 'curl' not found."
    has_cmd tar || die "Required command 'tar' not found."
    has_cmd mktemp || die "Required command 'mktemp' not found."
    if ! has_cmd sha256sum && ! has_cmd shasum; then
        die "Neither 'sha256sum' nor 'shasum' found. Cannot verify SHA-256 checksum."
    fi
}

cleanup() {
    if [ -n "$TMP_LINK" ]; then
        rm -f "$TMP_LINK" 2>/dev/null || true
    fi
    if [ "$SWAP_IN_PROGRESS" -eq 1 ]; then
        rollback_swap
    fi
    if [ -n "$BACKUP_DIR" ] && [ -d "$BACKUP_DIR" ]; then
        rm -rf "$BACKUP_DIR" 2>/dev/null || true
    fi
    if [ -n "$STAGE_DIR" ] && [ -d "$STAGE_DIR" ]; then
        rm -rf "$STAGE_DIR" 2>/dev/null || true
    fi
    if [ "$CREATED_INSTALL_DIR" -eq 1 ] && [ "$INSTALL_COMMITTED" -eq 0 ] && [ -d "$INSTALL_DIR" ]; then
        rmdir "$INSTALL_DIR" 2>/dev/null || true
    fi
    if [ -n "$WORK_DIR" ] && [ -d "$WORK_DIR" ]; then
        rm -rf "$WORK_DIR" 2>/dev/null || true
    fi
}

resolve_release_source() {
    if [ -n "$REL_VERSION" ]; then
        REL_TRANSPORT='https'
        return 0
    fi

    _rrs_curl_err=""
    _rrs_url="$OPT_GITHUB_URL/$OPT_REPO/releases/latest"
    if _rrs_effective=$(curl -fsSLI -o /dev/null -w '%{url_effective}' "$_rrs_url" </dev/null 2>"$WORK_DIR/curl-latest.err"); then
        case "$_rrs_effective" in
            */releases/tag/*)
                _rrs_tag=${_rrs_effective##*/releases/tag/}
                _rrs_tag=${_rrs_tag%%[?#]*}
                _rrs_tag=${_rrs_tag%%/*}
                if [ -n "$_rrs_tag" ]; then
                    parse_version "$_rrs_tag"
                    REL_TRANSPORT='https'
                    return 0
                fi
                ;;
        esac
    else
        _rrs_curl_err=$(tr '\r\n' '  ' < "$WORK_DIR/curl-latest.err" | sed 's/^ *//; s/ *$//') || _rrs_curl_err=""
    fi

    _rrs_gh_err=""
    if has_cmd gh; then
        if _rrs_gh_tag=$(gh release list --repo "$OPT_REPO" --exclude-pre-releases --limit 1 --json tagName --jq '.[0].tagName' </dev/null 2>"$WORK_DIR/gh-list.err"); then
            _rrs_gh_tag=$(printf '%s' "$_rrs_gh_tag" | tr -d '\r')
            if [ -n "$_rrs_gh_tag" ] && [ "$_rrs_gh_tag" != "null" ]; then
                parse_version "$_rrs_gh_tag"
                REL_TRANSPORT='gh'
                return 0
            fi
        else
            _rrs_gh_err=$(tr '\r\n' '  ' < "$WORK_DIR/gh-list.err" | sed 's/^ *//; s/ *$//') || _rrs_gh_err=""
        fi
    fi

    if [ -n "$_rrs_curl_err" ] && [ -n "$_rrs_gh_err" ]; then
        die "Failed to query latest release at $_rrs_url ($_rrs_curl_err), and 'gh' failed ($_rrs_gh_err). Draft releases require 'gh auth login'."
    fi
    if [ -n "$_rrs_curl_err" ]; then
        die "Failed to query latest release at $_rrs_url ($_rrs_curl_err). If this is a draft release, authenticate GitHub CLI via 'gh auth login'."
    fi
    if [ -n "$_rrs_gh_err" ]; then
        die "No published release found for $OPT_REPO, and 'gh' failed ($_rrs_gh_err). Draft releases require 'gh auth login'."
    fi
    die "No published release found for $OPT_REPO. Draft releases require GitHub CLI ('gh') authenticated via 'gh auth login'."
}

download_http_asset() {
    _dha_url=$1
    _dha_dest=$2
    if ! _dha_status=$(curl -sSL -w '%{http_code}' -o "$_dha_dest" "$_dha_url" </dev/null); then
        rm -f "$_dha_dest"
        die "Failed to download $_dha_url."
    fi
    HTTP_STATUS=$_dha_status
    if [ "$HTTP_STATUS" = "404" ]; then
        rm -f "$_dha_dest"
        return 1
    fi
    if [ "$HTTP_STATUS" != "200" ]; then
        rm -f "$_dha_dest"
        die "Failed to download $_dha_url (HTTP $HTTP_STATUS)."
    fi
    return 0
}

download_via_gh() {
    if ! has_cmd gh; then
        die "GitHub CLI 'gh' is required to download release $REL_TAG. Draft releases require 'gh auth login'."
    fi
    if ! gh release download "$REL_TAG" \
        --repo "$OPT_REPO" \
        --pattern "$ARCHIVE_NAME" \
        --pattern "$CHECKSUM_NAME" \
        --dir "$WORK_DIR" \
        --clobber </dev/null >&2; then
        die "Failed to download $REL_TAG via 'gh'. Draft releases require 'gh auth login' with access to $OPT_REPO."
    fi
    if [ ! -f "$ARCHIVE_PATH" ] || [ ! -f "$CHECKSUM_PATH" ]; then
        die "Expected assets ($ARCHIVE_NAME, $CHECKSUM_NAME) were not downloaded for $REL_TAG."
    fi
}

download_release_assets() {
    ARCHIVE_NAME="tue-${REL_VERSION}-${TARGET_RID}.${TARGET_ARCHIVE_EXT}"
    CHECKSUM_NAME="${ARCHIVE_NAME}.sha256"
    ARCHIVE_PATH="$WORK_DIR/$ARCHIVE_NAME"
    CHECKSUM_PATH="$WORK_DIR/$CHECKSUM_NAME"

    if [ "$REL_TRANSPORT" = "gh" ]; then
        download_via_gh
        return 0
    fi

    _dra_base="$OPT_GITHUB_URL/$OPT_REPO/releases/download/$REL_TAG"
    _dra_not_found=0

    if ! download_http_asset "$_dra_base/$ARCHIVE_NAME" "$ARCHIVE_PATH"; then
        _dra_not_found=1
    elif ! download_http_asset "$_dra_base/$CHECKSUM_NAME" "$CHECKSUM_PATH"; then
        _dra_not_found=1
    fi

    if [ "$_dra_not_found" -eq 1 ]; then
        rm -f "$ARCHIVE_PATH" "$CHECKSUM_PATH"
        if has_cmd gh; then
            REL_TRANSPORT='gh'
            download_via_gh
            return 0
        fi
        die "Release assets for $REL_TAG were not found at $_dra_base (HTTP 404). Draft releases require 'gh auth login'."
    fi
}

compute_sha256() {
    if has_cmd sha256sum; then
        _cs_out=$(sha256sum "$1") || die "Failed to compute SHA-256 with sha256sum."
    elif has_cmd shasum; then
        _cs_out=$(shasum -a 256 "$1") || die "Failed to compute SHA-256 with shasum."
    else
        die "Neither 'sha256sum' nor 'shasum' found."
    fi
    printf '%s' "${_cs_out%% *}"
}

verify_checksum() {
    _vc_line=""
    _vc_count=0
    while IFS= read -r _vc_raw || [ -n "$_vc_raw" ]; do
        _vc_raw=$(printf '%s' "$_vc_raw" | tr -d '\r')
        [ -n "$_vc_raw" ] || continue
        _vc_count=$((_vc_count + 1))
        if [ "$_vc_count" -gt 1 ]; then
            die "Malformed checksum file '$CHECKSUM_NAME': expected a single line."
        fi
        _vc_line=$_vc_raw
    done < "$CHECKSUM_PATH"

    if [ "$_vc_count" -ne 1 ]; then
        die "Malformed checksum file '$CHECKSUM_NAME': file is empty."
    fi

    case "$_vc_line" in
        *" "*)
            _vc_expected=${_vc_line%% *}
            _vc_file=${_vc_line#* }
            ;;
        *)
            die "Malformed checksum file '$CHECKSUM_NAME': missing filename."
            ;;
    esac

    case "$_vc_file" in
        " "*) _vc_file=${_vc_file# } ;;
    esac
    case "$_vc_file" in
        \**) _vc_file=${_vc_file#\*} ;;
    esac

    if [ "${#_vc_expected}" -ne 64 ]; then
        die "Malformed checksum file '$CHECKSUM_NAME': expected 64 hex characters."
    fi
    case "$_vc_expected" in
        *[!0123456789abcdefABCDEF]*)
            die "Malformed checksum file '$CHECKSUM_NAME': hash contains non-hex characters."
            ;;
    esac
    if [ "$_vc_file" != "$ARCHIVE_NAME" ]; then
        die "Checksum filename mismatch in '$CHECKSUM_NAME': expected '$ARCHIVE_NAME', got '$_vc_file'."
    fi

    _vc_actual=$(compute_sha256 "$ARCHIVE_PATH")
    _vc_expected_lc=$(printf '%s' "$_vc_expected" | tr 'ABCDEFGHIJKLMNOPQRSTUVWXYZ' 'abcdefghijklmnopqrstuvwxyz')
    _vc_actual_lc=$(printf '%s' "$_vc_actual" | tr 'ABCDEFGHIJKLMNOPQRSTUVWXYZ' 'abcdefghijklmnopqrstuvwxyz')
    if [ "$_vc_actual_lc" != "$_vc_expected_lc" ]; then
        die "SHA-256 checksum mismatch for $ARCHIVE_NAME: expected $_vc_expected_lc, got $_vc_actual_lc."
    fi
}

stage_and_verify() {
    if [ -e "$INSTALL_DIR" ] || [ -L "$INSTALL_DIR" ]; then
        if [ ! -d "$INSTALL_DIR" ]; then
            die "Install path $INSTALL_DIR exists and is not a directory."
        fi
    else
        mkdir -p "$INSTALL_DIR" || die "Failed to create directory $INSTALL_DIR."
        CREATED_INSTALL_DIR=1
    fi
    INSTALL_DIR=$(cd "$INSTALL_DIR" && pwd)

    STAGE_DIR=$(mktemp -d "$INSTALL_DIR/.tue-stage.XXXXXX") || die "Failed to create staging directory in $INSTALL_DIR."
    tar -xzf "$ARCHIVE_PATH" -C "$STAGE_DIR" || die "Failed to extract $ARCHIVE_NAME."

    _sv_exe="$STAGE_DIR/$TARGET_EXECUTABLE"
    _sv_lib="$STAGE_DIR/$TARGET_RUNTIME_LIB"
    if [ ! -f "$_sv_exe" ] || [ -L "$_sv_exe" ]; then
        die "Extracted archive is missing executable '$TARGET_EXECUTABLE'."
    fi
    if [ ! -f "$_sv_lib" ] || [ -L "$_sv_lib" ]; then
        die "Extracted archive is missing runtime library '$TARGET_RUNTIME_LIB'."
    fi

    chmod 755 "$_sv_exe"
    chmod a+r "$_sv_lib"

    if [ "$TARGET_OS_KIND" = "macos" ] && has_cmd xattr; then
        xattr -d com.apple.quarantine "$_sv_exe" "$_sv_lib" 2>/dev/null || true
    fi

    _sv_expected="tue $REL_ASSEMBLY_VERSION"
    if ! _sv_actual=$("$_sv_exe" --version </dev/null 2>"$WORK_DIR/version.err"); then
        _sv_err=$(cat "$WORK_DIR/version.err" 2>/dev/null || true)
        die "Extracted binary failed '--version'${_sv_err:+: $_sv_err}"
    fi
    _sv_actual=$(printf '%s' "$_sv_actual" | tr -d '\r')
    if [ "$_sv_actual" != "$_sv_expected" ]; then
        die "Extracted binary version mismatch: expected '$_sv_expected', got '$_sv_actual'."
    fi
}

backup_owned_file() {
    _bof_name=$1
    _bof_src="$INSTALL_DIR/$_bof_name"
    _bof_dst="$BACKUP_DIR/$_bof_name"
    if [ ! -e "$_bof_src" ] && [ ! -L "$_bof_src" ]; then
        return 0
    fi
    if [ -L "$_bof_src" ]; then
        cp -P "$_bof_src" "$_bof_dst" || return 1
    else
        ln "$_bof_src" "$_bof_dst" 2>/dev/null || cp -p "$_bof_src" "$_bof_dst" || return 1
    fi
}

restore_owned_file() {
    _rof_name=$1
    if [ -e "$STAGE_DIR/$_rof_name" ] || [ -L "$STAGE_DIR/$_rof_name" ]; then
        return 0
    fi
    _rof_bak="$BACKUP_DIR/$_rof_name"
    _rof_dst="$INSTALL_DIR/$_rof_name"
    if [ -e "$_rof_bak" ] || [ -L "$_rof_bak" ]; then
        mv -f "$_rof_bak" "$_rof_dst" 2>/dev/null || true
    else
        rm -f "$_rof_dst" 2>/dev/null || true
    fi
}

rollback_swap() {
    if [ "$SWAP_IN_PROGRESS" -ne 1 ] || [ -z "$STAGE_DIR" ]; then
        return 0
    fi
    restore_owned_file "$TARGET_RUNTIME_LIB"
    restore_owned_file "$TARGET_EXECUTABLE"
    SWAP_IN_PROGRESS=0
}

swap_install_dir() {
    if [ -d "$INSTALL_DIR/$TARGET_EXECUTABLE" ]; then
        die "Cannot install $TARGET_EXECUTABLE at $INSTALL_DIR/$TARGET_EXECUTABLE: a directory already exists there."
    fi
    if [ -d "$INSTALL_DIR/$TARGET_RUNTIME_LIB" ]; then
        die "Cannot install $TARGET_RUNTIME_LIB at $INSTALL_DIR/$TARGET_RUNTIME_LIB: a directory already exists there."
    fi

    BACKUP_DIR=$(mktemp -d "$INSTALL_DIR/.tue-backup.XXXXXX") || die "Failed to create backup directory in $INSTALL_DIR."
    if ! backup_owned_file "$TARGET_RUNTIME_LIB" || ! backup_owned_file "$TARGET_EXECUTABLE"; then
        die "Failed to back up existing installation in $INSTALL_DIR."
    fi

    SWAP_IN_PROGRESS=1
    if ! mv -f "$STAGE_DIR/$TARGET_RUNTIME_LIB" "$INSTALL_DIR/$TARGET_RUNTIME_LIB"; then
        rollback_swap
        die "Failed to install $TARGET_RUNTIME_LIB into $INSTALL_DIR."
    fi
    if ! mv -f "$STAGE_DIR/$TARGET_EXECUTABLE" "$INSTALL_DIR/$TARGET_EXECUTABLE"; then
        rollback_swap
        die "Failed to install $TARGET_EXECUTABLE into $INSTALL_DIR."
    fi
    SWAP_IN_PROGRESS=0
    INSTALL_COMMITTED=1

    rm -rf "$BACKUP_DIR" "$STAGE_DIR"
    BACKUP_DIR=""
    STAGE_DIR=""
}

link_executable() {
    mkdir -p "$BIN_DIR" || die "Failed to create bin directory $BIN_DIR."
    BIN_DIR=$(cd "$BIN_DIR" && pwd)

    _le_phys_install=$(cd "$INSTALL_DIR" && pwd -P)
    _le_phys_bin=$(cd "$BIN_DIR" && pwd -P)
    if [ "$_le_phys_install" = "$_le_phys_bin" ]; then
        return 0
    fi

    _le_dest="$BIN_DIR/$TARGET_EXECUTABLE"
    if [ -d "$_le_dest" ] && [ ! -L "$_le_dest" ]; then
        die "Cannot create symlink at $_le_dest: a directory already exists there."
    fi

    TMP_LINK="$BIN_DIR/.tue-link.$$"
    rm -f "$TMP_LINK"
    ln -s "$INSTALL_DIR/$TARGET_EXECUTABLE" "$TMP_LINK" || die "Failed to create symlink in $BIN_DIR."
    mv -f "$TMP_LINK" "$_le_dest" || die "Failed to place symlink at $_le_dest."
    TMP_LINK=""
}

path_contains() {
    _pc_needle=$(strip_trailing_slashes "$1")
    _pc_rest=${PATH:-}
    while [ -n "$_pc_rest" ]; do
        case "$_pc_rest" in
            *:*)
                _pc_entry=${_pc_rest%%:*}
                _pc_rest=${_pc_rest#*:}
                ;;
            *)
                _pc_entry=$_pc_rest
                _pc_rest=""
                ;;
        esac
        [ -n "$_pc_entry" ] || continue
        if [ "$(strip_trailing_slashes "$_pc_entry")" = "$_pc_needle" ]; then
            return 0
        fi
    done
    return 1
}

resolve_shell_profile() {
    _rsp_shell=$(basename "${SHELL:-sh}")
    _rsp_escaped=$(escape_dq "$BIN_DIR")
    PROFILE_FILE=""
    RELOAD_HINT=""
    case "$_rsp_shell:$TARGET_OS_KIND" in
        zsh:*)
            _rsp_base=${ZDOTDIR:-${HOME:-}}
            PROFILE_LINE="export PATH=\"$_rsp_escaped:\$PATH\""
            if [ -n "$_rsp_base" ]; then
                PROFILE_FILE="$(strip_trailing_slashes "$_rsp_base")/.zshrc"
                RELOAD_HINT="source \"$PROFILE_FILE\""
            fi
            ;;
        bash:macos)
            _rsp_base=${HOME:-}
            PROFILE_LINE="export PATH=\"$_rsp_escaped:\$PATH\""
            if [ -n "$_rsp_base" ]; then
                PROFILE_FILE="$(strip_trailing_slashes "$_rsp_base")/.bash_profile"
                RELOAD_HINT="source \"$PROFILE_FILE\""
            fi
            ;;
        bash:linux)
            _rsp_base=${HOME:-}
            PROFILE_LINE="export PATH=\"$_rsp_escaped:\$PATH\""
            if [ -n "$_rsp_base" ]; then
                PROFILE_FILE="$(strip_trailing_slashes "$_rsp_base")/.bashrc"
                RELOAD_HINT="source \"$PROFILE_FILE\""
            fi
            ;;
        fish:*)
            if [ -n "${XDG_CONFIG_HOME:-}" ]; then
                _rsp_cfg=$(strip_trailing_slashes "$XDG_CONFIG_HOME")
            elif [ -n "${HOME:-}" ]; then
                _rsp_cfg="$(strip_trailing_slashes "$HOME")/.config"
            else
                _rsp_cfg=""
            fi
            PROFILE_LINE="fish_add_path \"$_rsp_escaped\""
            if [ -n "$_rsp_cfg" ]; then
                PROFILE_FILE="$_rsp_cfg/fish/conf.d/tue.fish"
                RELOAD_HINT="source \"$PROFILE_FILE\""
            fi
            ;;
        *)
            _rsp_base=${HOME:-}
            PROFILE_LINE="export PATH=\"$_rsp_escaped:\$PATH\""
            if [ -n "$_rsp_base" ]; then
                PROFILE_FILE="$(strip_trailing_slashes "$_rsp_base")/.profile"
                RELOAD_HINT=". \"$PROFILE_FILE\""
            fi
            ;;
    esac
}

configure_path() {
    if path_contains "$BIN_DIR"; then
        PATH_STATUS='in_path'
        return 0
    fi

    resolve_shell_profile

    if [ "$OPT_NO_MODIFY_PATH" = "1" ]; then
        PATH_STATUS='manual'
        return 0
    fi

    if [ -z "$PROFILE_FILE" ]; then
        die "HOME is not set. Pass --no-modify-path or set HOME."
    fi

    if [ -f "$PROFILE_FILE" ] && grep -Fqx -- "$PROFILE_LINE" "$PROFILE_FILE"; then
        PATH_STATUS='already_configured'
        return 0
    fi

    mkdir -p "$(dirname "$PROFILE_FILE")" || die "Failed to create directory for $PROFILE_FILE."
    if [ -s "$PROFILE_FILE" ] && [ -n "$(tail -c 1 "$PROFILE_FILE")" ]; then
        printf '\n' >> "$PROFILE_FILE"
    fi
    printf '%s\n' "$PROFILE_LINE" >> "$PROFILE_FILE"
    PATH_STATUS='updated'
}

print_summary() {
    printf 'Installed tue %s (%s)\n' "$REL_VERSION" "$TARGET_RID"
    printf '  Install dir: %s\n' "$INSTALL_DIR"
    printf '  Executable:  %s\n' "$BIN_DIR/$TARGET_EXECUTABLE"
    case "$PATH_STATUS" in
        updated)
            printf '  PATH:        added to %s\n' "$PROFILE_FILE"
            printf 'Run `%s` or restart your shell to use tue.\n' "$RELOAD_HINT"
            ;;
        already_configured)
            printf '  PATH:        already configured in %s\n' "$PROFILE_FILE"
            printf 'Run `%s` or restart your shell to use tue.\n' "$RELOAD_HINT"
            ;;
        manual)
            printf '  PATH:        not modified (--no-modify-path)\n'
            printf 'Add tue to your PATH:\n  %s\n' "$PROFILE_LINE"
            ;;
    esac
}

main() {
    parse_args "$@"
    resolve_target
    check_prerequisites

    trap cleanup EXIT
    trap 'cleanup; trap - EXIT; exit 130' INT
    trap 'cleanup; trap - EXIT; exit 143' TERM

    _main_tmp=$(strip_trailing_slashes "${TMPDIR:-/tmp}")
    WORK_DIR=$(mktemp -d "$_main_tmp/tue-install.XXXXXX") || die "Failed to create temporary directory."

    resolve_release_source
    download_release_assets
    verify_checksum
    stage_and_verify
    swap_install_dir
    link_executable
    configure_path
    print_summary
}

main "$@"
