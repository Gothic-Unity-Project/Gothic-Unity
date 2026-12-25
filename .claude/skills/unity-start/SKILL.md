---
name: unity-start
description: Starts the Unity Editor and the Unity MCP server for Gothic-Unity when they are not running. Use whenever
    a task needs Unity MCP and its tools are missing, refuse the connection or report no Unity instance, before
    telling the developer that Unity or MCP is down.
---

# Start Unity and Unity MCP

Do this yourself, without asking first. The developer only has to help when the script says so.

1. Run it in the background (`run_in_background`), a start takes minutes. Go on with work that needs no Unity:
   ```bash
   bash .claude/scripts/unity-mcp-up.sh
   ```
   It starts only what is missing: the Editor, or only the MCP server if the Editor is still open. `--check` prints
   the state and starts nothing.
2. `CONNECTED`: load a tool again with `ToolSearch` (e.g. `+unityMCP read_console`), this also reconnects the
   session. If the tools stay away, ask the developer to run `/mcp` and reconnect `unityMCP`.
3. Before the first tool call, read `mcpforunity://editor/state` and wait until `data.advice.ready_for_tools` is true.
4. `FAILED`: tell the developer the reason and the step the script printed, then stop the Unity part. Don't start it
   in a loop: a second try only after something changed.

## Rules

- **Never close, kill or restart a running Editor**, it may hold unsaved scenes or a play session. If a restart is the
  only way, ask.
- Only one Editor per project. Sub-agents don't start Unity, the main session does it before handing out work.
- The Editor has the **main checkout** open, not your git worktree. What MCP writes lands there, on the branch checked
  out there, and it compiles the code there. When you work in a worktree, tell the developer before you change assets
  through MCP, and don't call a change tested that only exists in the worktree.

## One-time setup per machine

- Unity: `Window > MCP for Unity > Toggle MCP Window`, `Advanced`: turn on `Auto-Start Server on Editor Load`. It is off
  by default, and without it a human has to press the start button after every Editor start.
- Editor not in Unity Hub's default folder, or it needs a wrapper (NixOS): set `UNITY_LAUNCH_CMD` in
  `.claude/settings.local.json`:
  ```json
  { "env": { "UNITY_LAUNCH_CMD": "steam-run /path/to/Editor/Unity -projectPath /path/to/Gothic-Unity" } }
  ```
