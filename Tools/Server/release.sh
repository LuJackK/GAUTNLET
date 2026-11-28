#!/usr/bin/env bash
# Deploys the server and publishes the tester client from the same commit, so both carry the
# same build id and pass each other's login check. If the deploy check fails, nothing is
# published. Run it with the Unity editor closed:
#
#   Tools/Server/release.sh <admin-user>@<your-vps-host> --target <itch-user>/<itch-game>
#
# Options: everything deploy.sh takes (--ports, --ssh-port, --timeout, --keep), plus
#   --target <user/game>   passed to publish-client.sh (or ITCH_TARGET in publish.local.conf)
#   --allow-dirty          release uncommitted changes (both builds then end in -dirty)
set -euo pipefail
HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$HERE/common.sh"

DEPLOY_ARGS=()
PUBLISH_ARGS=()
ALLOW_DIRTY=0
while [[ $# -gt 0 ]]; do
    case "$1" in
        --target) PUBLISH_ARGS+=(--target "${2:-}"); shift 2 ;;
        --allow-dirty) ALLOW_DIRTY=1; PUBLISH_ARGS+=(--allow-dirty); shift ;;
        --ports|--ssh-port|--timeout|--keep) DEPLOY_ARGS+=("$1" "${2:-}"); shift 2 ;;
        -h|--help) sed -n '2,11p' "$0"; exit 0 ;;
        -*) die "unknown option $1 (see --help)" ;;
        *) DEPLOY_ARGS+=("$1"); shift ;;
    esac
done

if [[ $ALLOW_DIRTY -ne 1 ]] && ! tree_is_clean; then
    die "the working tree has uncommitted changes. Commit them first, so the release matches a commit (or pass --allow-dirty)."
fi
COMMIT="$(git -C "$PROJECT_ROOT" rev-parse --short HEAD)"
say "Releasing commit $COMMIT"

"$HERE/deploy.sh" "${DEPLOY_ARGS[@]}" || die "deploy failed; the client was NOT published."
SERVER_BUILD="$(read_build_id "$PROJECT_ROOT/Builds/Server-Linux")"

if [[ "$(git -C "$PROJECT_ROOT" rev-parse --short HEAD)" != "$COMMIT" ]]; then
    die "HEAD moved during the deploy; not publishing a client from another commit."
fi

"$HERE/publish-client.sh" "${PUBLISH_ARGS[@]}" --expect-build "$SERVER_BUILD" ||
    die "the server runs build $SERVER_BUILD but the client was not published. Fix the problem above and run: Tools/Server/publish-client.sh --skip-build --expect-build $SERVER_BUILD"
say "Release $SERVER_BUILD: server deployed and client published."
