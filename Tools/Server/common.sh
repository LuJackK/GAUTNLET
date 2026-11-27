# Shared by deploy.sh, publish-client.sh and release.sh. Sourced, not run.
# Runs on the developer's machine (Git Bash on Windows, or bash on Linux/macOS).

PROJECT_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
UNITY_VERSION="$(sed -n 's/^m_EditorVersion: *//p' "$PROJECT_ROOT/ProjectSettings/ProjectVersion.txt" | tr -d '\r')"

die() { printf '%s: %s\n' "$(basename "$0")" "$*" >&2; exit 1; }
say() { printf '\n== %s\n' "$*"; }

# The Unity editor: $UNITY if set, else the Hub's default install of the project's version.
find_unity() {
    if [[ -n "${UNITY:-}" ]]; then
        [[ -x "$UNITY" || -f "$UNITY" ]] || die "UNITY=$UNITY does not exist."
        return
    fi
    local candidate
    for candidate in \
        "/c/Program Files/Unity/Hub/Editor/$UNITY_VERSION/Editor/Unity.exe" \
        "/Applications/Unity/Hub/Editor/$UNITY_VERSION/Unity.app/Contents/MacOS/Unity" \
        "$HOME/Unity/Hub/Editor/$UNITY_VERSION/Editor/Unity"; do
        if [[ -f "$candidate" ]]; then UNITY="$candidate"; return; fi
    done
    die "Unity $UNITY_VERSION not found. Install it with Unity Hub, or set UNITY=/path/to/Unity(.exe)."
}

# The editor's folder of installed build targets.
playback_engines() {
    local editor_dir
    editor_dir="$(dirname "$UNITY")"
    if [[ -d "$editor_dir/Data/PlaybackEngines" ]]; then
        echo "$editor_dir/Data/PlaybackEngines"
    elif [[ -d "$editor_dir/../PlaybackEngines" ]]; then   # macOS: Unity.app/Contents/MacOS/..
        echo "$editor_dir/../PlaybackEngines"
    else
        echo "$editor_dir/PlaybackEngines"
    fi
}

# Runs a static method in batch mode. The editor must not have the project open.
# usage: run_unity <log file> <method> [extra args...]
run_unity() {
    local log="$1" method="$2"; shift 2
    if [[ -f "$PROJECT_ROOT/Temp/UnityLockfile" ]]; then
        # On Windows an open editor holds the file locked; a leftover from a crash can be removed.
        if [[ "$OSTYPE" == msys* || "$OSTYPE" == cygwin* ]]; then
            rm -f "$PROJECT_ROOT/Temp/UnityLockfile" 2>/dev/null ||
                die "the project is open in the Unity editor. Close it first (batch builds need the project to themselves)."
        else
            echo "Note: Temp/UnityLockfile exists. If the editor has this project open, close it, or the build will fail." >&2
        fi
    fi
    mkdir -p "$(dirname "$log")"
    echo "Running $method (log: $log). This can take several minutes."
    if ! "$UNITY" -batchmode -nographics -quit -projectPath "$PROJECT_ROOT" -executeMethod "$method" -logFile "$log" "$@"; then
        echo "---- last lines of $log ----" >&2
        tail -n 40 "$log" >&2 || true
        die "$method failed; see $log."
    fi
}

# Exit status 0 when the working tree matches the commit (same rule as the build id).
tree_is_clean() {
    git -C "$PROJECT_ROOT" diff --quiet HEAD -- && [[ -z "$(git -C "$PROJECT_ROOT" ls-files --others --exclude-standard)" ]]
}

read_build_id() {
    local file="$1/build-id.txt"
    [[ -f "$file" ]] || die "$file is missing: the build did not finish, or predates build ids."
    tr -d '\r\n' < "$file"
}
