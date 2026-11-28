#!/usr/bin/env bash
# Builds the Linux dedicated server, uploads it to the VPS, restarts the server instances and
# checks that each one came up. Run it on your own machine, from the repository, with the
# Unity editor closed:
#
#   Tools/Server/deploy.sh <admin-user>@<your-vps-host>
#
# Options:
#   --ports "7770 7771"   instances to restart (default: every /etc/gauntlet/<port>.env on the server)
#   --ssh-port <n>        SSH port (default 22)
#   --skip-build          upload Builds/Server-Linux as it is
#   --timeout <seconds>   how long to wait for each instance's ready line (default 120)
#   --keep <n>            releases to keep on the server (default 5)
#
# The host needs setup.sh to have been run once. Exit status is non-zero if anything fails,
# including an instance that does not log "[DedicatedServer] Ready." in time; the last lines
# of its journal are printed then.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

HOST=""
PORTS=""
SSH_PORT=22
SKIP_BUILD=0
TIMEOUT=120
KEEP=5
while [[ $# -gt 0 ]]; do
    case "$1" in
        --ports) PORTS="${2:-}"; shift 2 ;;
        --ssh-port) SSH_PORT="${2:-}"; shift 2 ;;
        --skip-build) SKIP_BUILD=1; shift ;;
        --timeout) TIMEOUT="${2:-}"; shift 2 ;;
        --keep) KEEP="${2:-}"; shift 2 ;;
        -h|--help) sed -n '2,19p' "$0"; exit 0 ;;
        -*) die "unknown option $1 (see --help)" ;;
        *) [[ -z "$HOST" ]] || die "one host only"; HOST="$1"; shift ;;
    esac
done
[[ -n "$HOST" ]] || die "usage: deploy.sh <admin-user>@<your-vps-host> [--ports \"7770 7771\"] (see --help)"
[[ "$TIMEOUT" =~ ^[0-9]+$ && "$KEEP" =~ ^[0-9]+$ && "$SSH_PORT" =~ ^[0-9]+$ ]] || die "--timeout, --keep and --ssh-port take numbers."

BUILD_DIR="$PROJECT_ROOT/Builds/Server-Linux"
BINARY="GAUTNLET-Server.x86_64"
SSH=(ssh -p "$SSH_PORT" -o BatchMode=yes -o ConnectTimeout=15 "$HOST")
remote() { "${SSH[@]}" "$@"; }

say "Checking the connection to $HOST"
remote true || die "cannot log in to $HOST with your SSH key (ssh -p $SSH_PORT $HOST). Has setup.sh run?"
remote 'test -d /opt/gauntlet/releases && test -w /opt/gauntlet/releases' ||
    die "$HOST is not set up (no writable /opt/gauntlet/releases). Run setup.sh there first."

if [[ $SKIP_BUILD -eq 0 ]]; then
    say "Building the Linux dedicated server"
    find_unity
    engines="$(playback_engines)"
    if [[ ! -d "$engines/LinuxStandaloneSupport" ]]; then
        die "this editor has no Linux build support. In Unity Hub: Installs > $UNITY_VERSION > Add modules > \
'Linux Dedicated Server Build Support' (and 'Linux Build Support (Mono)'), then run deploy.sh again."
    fi
    run_unity "$PROJECT_ROOT/Builds/Logs/server-linux.log" DedicatedServerBuild.BuildBatch -serverBuildTarget linux
fi
[[ -f "$BUILD_DIR/$BINARY" ]] || die "$BUILD_DIR/$BINARY is missing."
BUILD_ID="$(read_build_id "$BUILD_DIR")"
[[ "$BUILD_ID" =~ ^[A-Za-z0-9._-]+$ ]] || die "unexpected build id '$BUILD_ID'."
echo "Build $BUILD_ID"

say "Uploading to $HOST:/opt/gauntlet/releases/$BUILD_ID"
STAGE="/opt/gauntlet/releases/.upload-$BUILD_ID"
remote "rm -rf '$STAGE' && mkdir -p '$STAGE'"
if command -v rsync >/dev/null 2>&1; then
    rsync -az --delete -e "ssh -p $SSH_PORT -o BatchMode=yes" "$BUILD_DIR/" "$HOST:$STAGE/"
else
    # Git Bash has no rsync; tar over ssh does the same job for a fresh folder.
    tar -C "$BUILD_DIR" -czf - . | remote "tar -xzf - -C '$STAGE'"
fi
# Windows file systems carry no execute bit; set it on the server binary, then swap the
# "current" link in one rename so a restart never sees half a release.
remote "set -e
    chmod -R u+rwX,go+rX '$STAGE'
    chmod 755 '$STAGE/$BINARY'
    rm -rf '/opt/gauntlet/releases/$BUILD_ID'
    mv '$STAGE' '/opt/gauntlet/releases/$BUILD_ID'
    ln -sfn '/opt/gauntlet/releases/$BUILD_ID' /opt/gauntlet/current.new
    mv -Tf /opt/gauntlet/current.new /opt/gauntlet/current
    cd /opt/gauntlet/releases && ls -1t | grep -v '^\\.' | tail -n +$((KEEP + 1)) | while read -r old; do
        [ \"\$old\" = '$BUILD_ID' ] || rm -rf -- \"\$old\"
    done"

if [[ -z "$PORTS" ]]; then
    PORTS="$(remote 'for f in /etc/gauntlet/[0-9]*.env; do [ -e "$f" ] && basename "$f" .env; done' | tr '\n' ' ')"
fi
PORTS="$(echo "$PORTS" | xargs)"
[[ -n "$PORTS" ]] || die "no instances: create /etc/gauntlet/<port>.env on the server (see example.env)."
for port in $PORTS; do [[ "$port" =~ ^[0-9]+$ ]] || die "instance '$port' is not a port number."; done

say "Restarting: $PORTS"
SINCE="$(remote "date '+%Y-%m-%d %H:%M:%S'")"
for port in $PORTS; do
    remote "sudo -n systemctl enable gauntlet@$port >/dev/null 2>&1; sudo -n systemctl reset-failed gauntlet@$port >/dev/null 2>&1; sudo -n systemctl restart gauntlet@$port" ||
        die "could not restart gauntlet@$port (is the sudoers rule from setup.sh in place?)."
done

say "Waiting for each instance to log [DedicatedServer] Ready. (up to ${TIMEOUT}s)"
failed=0
for port in $PORTS; do
    deadline=$((SECONDS + TIMEOUT))
    line=""
    while (( SECONDS < deadline )); do
        line="$(remote "journalctl -u gauntlet@$port --since '$SINCE' -o cat --no-pager 2>/dev/null | grep -m1 -F '[DedicatedServer] Ready.'" || true)"
        [[ -n "$line" ]] && break
        if remote "journalctl -u gauntlet@$port --since '$SINCE' -o cat --no-pager 2>/dev/null | grep -q -F '[DedicatedServer] Not started'"; then
            break
        fi
        sleep 3
    done
    if [[ -n "$line" ]]; then
        echo "gauntlet@$port: $line"
        if [[ "$line" != *"build=$BUILD_ID"* ]]; then
            echo "gauntlet@$port is up but reports another build than $BUILD_ID." >&2
            failed=1
        fi
    else
        echo "gauntlet@$port did not become ready. Last journal lines:" >&2
        remote "journalctl -u gauntlet@$port -n 60 --no-pager; systemctl status gauntlet@$port --no-pager -l | head -n 15" >&2 || true
        failed=1
    fi
done

if [[ $failed -ne 0 ]]; then
    die "deploy check failed for build $BUILD_ID."
fi
echo "$BUILD_ID" > "$PROJECT_ROOT/Builds/last-deploy.txt"
say "Deployed build $BUILD_ID to $HOST ($PORTS)"
