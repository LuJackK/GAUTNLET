#!/usr/bin/env bash
# Builds the Windows client and pushes it to the restricted itch.io page with butler, so the
# itch app updates every tester. Run it on your own machine, from the repository, with the
# Unity editor closed:
#
#   Tools/Server/publish-client.sh --target <itch-user>/<itch-game>
#
# The target can instead live in Tools/Server/publish.local.conf (git ignores it):
#   ITCH_TARGET=<itch-user>/<itch-game>
#
# Options:
#   --target <user/game>     the itch.io project (see above)
#   --channel <name>         butler channel (default: windows)
#   --skip-build             push Builds/Client-Windows as it is
#   --allow-dirty            push a build made from uncommitted changes (normally refused, so
#                            testers only ever get a build that matches a commit)
#   --expect-build <id>      refuse unless the client's build id is this (release.sh uses it
#                            so the client always matches the server it just deployed)
#
# butler must be installed and logged in: "butler login" once, or BUTLER_API_KEY in the
# environment (for automation). This script never asks for, stores or prints the key.
set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/common.sh"

TARGET=""
CHANNEL="windows"
SKIP_BUILD=0
ALLOW_DIRTY=0
EXPECT=""
while [[ $# -gt 0 ]]; do
    case "$1" in
        --target) TARGET="${2:-}"; shift 2 ;;
        --channel) CHANNEL="${2:-}"; shift 2 ;;
        --skip-build) SKIP_BUILD=1; shift ;;
        --allow-dirty) ALLOW_DIRTY=1; shift ;;
        --expect-build) EXPECT="${2:-}"; shift 2 ;;
        -h|--help) sed -n '2,23p' "$0"; exit 0 ;;
        *) die "unknown argument $1 (see --help)" ;;
    esac
done

CONFIG="$PROJECT_ROOT/Tools/Server/publish.local.conf"
if [[ -z "$TARGET" && -f "$CONFIG" ]]; then
    TARGET="$(sed -n 's/^ITCH_TARGET=//p' "$CONFIG" | tr -d '\r"'"'" | tail -n 1)"
fi
[[ -n "$TARGET" ]] || die "no itch.io target. Pass --target <itch-user>/<itch-game>, or put ITCH_TARGET=<itch-user>/<itch-game> in Tools/Server/publish.local.conf."
[[ "$TARGET" =~ ^[A-Za-z0-9_-]+/[A-Za-z0-9_-]+$ ]] || die "target '$TARGET' should look like <itch-user>/<itch-game>."
[[ "$CHANNEL" =~ ^[A-Za-z0-9_.-]+$ ]] || die "channel '$CHANNEL' is not a valid butler channel."

BUILD_DIR="$PROJECT_ROOT/Builds/Client-Windows"
if [[ $SKIP_BUILD -eq 0 ]]; then
    say "Building the Windows client"
    find_unity
    run_unity "$PROJECT_ROOT/Builds/Logs/client-windows.log" ClientBuild.BuildBatch
fi
[[ -f "$BUILD_DIR/GAUTNLET.exe" ]] || die "$BUILD_DIR/GAUTNLET.exe is missing."
BUILD_ID="$(read_build_id "$BUILD_DIR")"
echo "Client build $BUILD_ID"

case "$BUILD_ID" in
    unknown|"") die "the build has no build id (was git available during the build?)." ;;
    *-dirty)
        if [[ $ALLOW_DIRTY -ne 1 ]]; then
            die "build $BUILD_ID was made from uncommitted changes. Commit them and run again, or pass --allow-dirty to push it anyway."
        fi
        echo "Warning: pushing a build from uncommitted changes (--allow-dirty)." >&2 ;;
esac
if [[ -n "$EXPECT" && "$BUILD_ID" != "$EXPECT" ]]; then
    die "client build $BUILD_ID does not match the expected $EXPECT; not pushing."
fi

say "Checking butler"
BUTLER="${BUTLER:-}"
if [[ -z "$BUTLER" ]]; then
    BUTLER="$(command -v butler || command -v butler.exe || true)"
fi
if [[ -z "$BUTLER" ]]; then
    die "butler is not installed (or not on PATH). Install it from https://itch.io/docs/butler/installing.html
(or through the itch app), check with 'butler -V', log in once with 'butler login', then run this again."
fi
logged_in=0
if [[ -n "${BUTLER_API_KEY:-}" ]]; then
    logged_in=1
else
    for creds in "$HOME/.config/itch/butler_creds" \
                 "${USERPROFILE:-$HOME}/.config/itch/butler_creds" \
                 "$HOME/Library/Application Support/itch/butler_creds"; do
        [[ -s "$creds" ]] && logged_in=1
    done
fi
[[ $logged_in -eq 1 ]] || die "butler is not logged in. Run 'butler login' once (it opens the browser), or set BUTLER_API_KEY, then run this again."

say "Pushing build $BUILD_ID to $TARGET:$CHANNEL"
"$BUTLER" push "$BUILD_DIR" "$TARGET:$CHANNEL" --userversion "$BUILD_ID"
"$BUTLER" status "$TARGET:$CHANNEL" || true
echo "$BUILD_ID" > "$PROJECT_ROOT/Builds/last-publish.txt"
say "Published build $BUILD_ID. Testers with the itch app get it on their next launch."
