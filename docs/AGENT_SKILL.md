---
name: pc-control-center
description: Control and inspect the local Windows PC deterministically via PC Control Center's native MCP server (`pcc mcp`) or CLI (`pcc ctl`). Use when asked to check hardware/system state, launch/focus apps, control media or volume, run saved routines, capture a desktop screenshot, or manage power state.
---

# PC Control Center — Agent Operating Protocol

## 1. Quick MCP Setup (Antigravity, Claude Desktop, Cursor, VS Code)

1. Create a local scoped token in **Settings -> AI Agents & MCP** (or via CLI: `pcc token create antigravity --scopes read,control --save`).
2. Add the MCP server entry to your client's MCP configuration:

```json
{
  "mcpServers": {
    "pc-control-center": {
      "command": "C:\\Program Files\\PC Control Center\\pcc.exe",
      "args": ["mcp"],
      "env": {
        "PCC_TOKEN": "pcc_ag_YOUR_TOKEN_HERE"
      }
    }
  }
}
```

> Security boundary: `pcc_ag_*` Bearer tokens are accepted **strictly on loopback HTTP (`127.0.0.1`)** without proxy headers and can never cross Tailscale or be used to modify auth/settings/tokens.

## 2. Deterministic Execution Loop (Observe -> Act -> Verify)

1. **Observe first:** Call `pc_status`, `system_diagnostics`, or `processes_list` (or `apps_list` / `windows_list` / `routines_list`) before mutating state so you use exact IDs, handles, or routine names.
2. **Prefer high-level primitives:** Use `routines_run`, `apps_launch`, `windows_focus`, `windows_close`, `volume_control`, and `media_control` instead of spawning ad-hoc PowerShell scripts.
3. **Verify post-action:** Every tool returns a structured envelope:
   ```json
   { "ok": true, "action": "apps_launch", "verified": true, "observation": { ... }, "elapsedMs": 390 }
   ```
   - When `verified` is `false` or visual proof is needed, call `pc_status` or `pc_screenshot`.
4. **CLI Fallback:** If MCP is not configured in the current environment, use `pcc ctl <command> --json` (`status`, `doctor`, `processes`, `apps list|launch`, `windows list|focus|close`, `media`, `volume`, `routines`, `power`, `mode`, `screenshot`).
5. **Respect safety & scopes:**
   - `read`: telemetry, diagnostics, processes, sensors, windows, apps, routines, screenshots.
   - `control`: launch/focus/close windows, launch apps, media, volume, lock screen, pause/resume mode, run non-destructive routines.
   - `danger`: `power_action` (`shutdown`, `restart`, `sleep`, `hibernate`), process kill, destructive tools.
   - Destructive power actions default to `dryRun: true` in MCP; confirm with the user before passing `dryRun: false`.
   - On `403 scope_denied`, stop and ask the user to grant the required scope—never attempt to bypass it.
