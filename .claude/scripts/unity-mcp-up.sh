#!/usr/bin/env bash
# Makes sure the Unity Editor runs with this project and is connected to the Unity MCP server.
# Starts only what is missing. Never closes or restarts a running Editor (unsaved scenes).
#
# Usage:
#   unity-mcp-up.sh            # start what is missing, wait until connected
#   unity-mcp-up.sh --check    # only print the state, start nothing
#
# Exit code: 0 = connected, 1 = not connected (the output says why and what a human has to do).
#
# Optional environment (personal, e.g. "env" in .claude/settings.local.json):
#   UNITY_LAUNCH_CMD     shell command that opens the project, if the Editor isn't in Unity Hub's default folder or
#                        needs a wrapper (NixOS)
#   UNITY_MCP_URL        default http://127.0.0.1:8080
#   UNITY_MCP_TIMEOUT    seconds to wait, default 900 (a start with recompile takes minutes)

set -euo pipefail

# The Editor always has the main checkout open, also when Claude works in a git worktree.
PROJECT="$(dirname "$(git rev-parse --path-format=absolute --git-common-dir)")"
URL="${UNITY_MCP_URL:-http://127.0.0.1:8080}"
TIMEOUT="${UNITY_MCP_TIMEOUT:-900}"
LOG_DIR="$PROJECT/Library/MCPForUnity/Logs"

case "$(uname -s)" in
    Darwin) OS=mac; EDITOR_LOG="$HOME/Library/Logs/Unity/Editor.log" ;;
    MINGW* | MSYS* | CYGWIN*) OS=windows; EDITOR_LOG="$(cygpath -u "${LOCALAPPDATA:-}")/Unity/Editor/Editor.log" ;;
    *) OS=linux; EDITOR_LOG="$HOME/.config/unity3d/Editor.log" ;;
esac

server_up() { curl -sf -m 5 "$URL/health" > /dev/null; }

# The server lists every Editor whose bridge is connected, by project folder name.
connected() {
    curl -sf -m 5 "$URL/api/instances" 2> /dev/null | grep -qF "\"project\":\"$(basename "$PROJECT")\""
}

command_lines() {
    if [[ $OS == windows ]]; then
        powershell.exe -NoProfile -Command \
            "Get-CimInstance Win32_Process -Filter \"Name='Unity.exe'\" | ForEach-Object { \$_.CommandLine }" |
            tr '\\' '/' | tr -d '\r'
    else
        ps -Awwo args=
    fi
}

editor_running() {
    local path lines
    path="$(printf '%s' "$PROJECT" | sed 's/[][\.*^$+?(){}|]/\\&/g')"
    lines="$(command_lines)"
    # Path must end here: an Editor on a worktree below the project is a different one.
    grep -qiE -- "-projectPath[ =]+\"?$path/?\"?( |\$)" <<< "$lines"
}

detach() {
    if command -v setsid > /dev/null; then
        setsid nohup "$@" < /dev/null &
    else
        nohup "$@" < /dev/null &
    fi
}

start_editor() {
    mkdir -p "$LOG_DIR"
    local out="$LOG_DIR/editor-launch.log"
    if [[ -n "${UNITY_LAUNCH_CMD:-}" ]]; then
        detach bash -c "$UNITY_LAUNCH_CMD" > "$out" 2>&1
        return
    fi

    local version editor
    version="$(sed -n 's/^m_EditorVersion: *//p' "$PROJECT/ProjectSettings/ProjectVersion.txt" | tr -d '\r')"
    case $OS in
        mac) editor="/Applications/Unity/Hub/Editor/$version/Unity.app/Contents/MacOS/Unity" ;;
        windows)
            editor="$(cygpath -u "${PROGRAMFILES:-C:/Program Files}")"
            editor+="/Unity/Hub/Editor/$version/Editor/Unity.exe"
            ;;
        *) editor="$HOME/Unity/Hub/Editor/$version/Editor/Unity" ;;
    esac
    if [[ ! -x "$editor" ]]; then
        echo "FAILED: Unity $version not found at $editor. Install it, or set UNITY_LAUNCH_CMD."
        exit 1
    fi
    detach "$editor" -projectPath "$PROJECT" > "$out" 2>&1
}

# Same server version as the package in the project. A running Editor reconnects to it by itself.
start_server() {
    local manifest version
    manifest="$(ls "$PROJECT"/Library/PackageCache/com.coplaydev.unity-mcp@*/package.json 2> /dev/null | head -n 1)"
    version="$([[ -n "$manifest" ]] && sed -n 's/^ *"version": *"\([^"]*\)".*/\1/p' "$manifest" | head -n 1)" || true
    if [[ -z "$version" ]] || ! command -v uvx > /dev/null; then
        echo "Can't start the MCP server from here (uvx or the Unity MCP package is missing)."
        return
    fi
    mkdir -p "$LOG_DIR"
    detach uvx --from "mcpforunityserver==$version" mcp-for-unity --transport http --http-url "$URL" \
        --project-scoped-tools > "$LOG_DIR/server-launch-claude.log" 2>&1
}

fail() {
    echo "FAILED: $1"
    echo "Editor running: $(editor_running && echo yes || echo no), MCP server: $(server_up && echo up || echo down)"
    if [[ -f "$EDITOR_LOG" ]]; then
        echo "Compile errors or crash in $EDITOR_LOG:"
        grep -E "error CS[0-9]+|Caught fatal signal|Crash!!!" "$EDITOR_LOG" | sort -u | head -n 10 || true
    fi
    echo "What a human may have to do in the Editor:"
    echo "- answer an open dialog (Safe Mode after compile errors, scene recovery after a crash, license)"
    echo "- Window > MCP for Unity > Toggle MCP Window: Start Server / Start Session"
    echo "- same window, Advanced: turn on Auto-Start Server on Editor Load"
    exit 1
}

if connected; then
    echo "CONNECTED: $PROJECT"
    exit 0
fi

if [[ "${1:-}" == "--check" ]]; then
    echo "NOT CONNECTED: $PROJECT"
    echo "Editor running: $(editor_running && echo yes || echo no), MCP server: $(server_up && echo up || echo down)"
    exit 1
fi

SECONDS=0
SEEN_EDITOR=false
SERVER_TRIED=false
LAUNCHED=false

if editor_running; then
    SEEN_EDITOR=true
    echo "Editor is running, but not connected. Waiting."
else
    echo "Starting the Unity Editor with $PROJECT"
    start_editor
    LAUNCHED=true
fi

while ((SECONDS < TIMEOUT)); do
    sleep 5
    if connected; then
        echo "CONNECTED after ${SECONDS}s: $PROJECT"
        exit 0
    fi

    if editor_running; then
        SEEN_EDITOR=true
    elif $SEEN_EDITOR; then
        fail "the Editor closed or crashed while starting."
    elif ((SECONDS > 60)); then
        fail "the Editor did not start, see $LOG_DIR/editor-launch.log"
    fi

    # An Editor we launched starts the server itself (auto-start setting). One that was already open does it
    # only once per session, so a server that died stays down.
    if ! $LAUNCHED && ! $SERVER_TRIED && ((SECONDS > 30)) && ! server_up; then
        echo "MCP server is down, starting it"
        start_server
        SERVER_TRIED=true
    fi
done

fail "not connected after ${TIMEOUT}s."
