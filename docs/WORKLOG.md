# PC Control Center — Worklog

> Reverse-chronological, compact log (3–5 bullets per session). No raw diffs or verbose transcripts.

## 2026-12-20 — v1.4.0 Optimization Plan Execution (Phases 0–6)
- Added `scripts/benchmark-pcc.ps1` (Idle baseline: `730.49 MB` WS / `310.63 MB` Private) and expanded CI safety net (`.github/workflows/ci.yml` Zig `pcc-cam.dll` build, 5 Node unit test suites, 8-check stubbed `tests/ui/smoke.mjs`).
- Made `pcc.exe desktop` 100% on-demand with race-safe startup/teardown (`Helpers.cs`), throttled `Monitor`/`Context`/`Media` to 5s when `Hub.ClientCount == 0`, and suspended LHM handles after 15s idle.
- Replaced `History.cs` queues with fixed ring buffers, added `Db.CheckpointIfNeeded` (`wal_checkpoint(TRUNCATE)`), and disposed WebView2 on window close / 60s hidden timeout (`Window.cs`, `Tray.cs`).
- Removed synchronous HTTP thread blocks (`Wake.cs` `Proc.RunAsync` + `Task.Delay`, `FilesApi.cs` `Shell.OperationAsync`, `WindowsUpdate.cs` `CancellationToken` + `Marshal.ReleaseComObject`) and added WS `metrics` deltas + `visibilitychange` throttling (`state.svelte.ts`).

## 2026-12-17 — Antigravity Token & Quota Optimization Setup
- Added `.antigravityignore` at repo root excluding ~1.65 GB of installers/build outputs (`dist-installer/`, `dist/`, `bin/`, `obj/`, `web/node_modules/`), lockfiles, `.claude/`, and `docs/internal/` historical reports.
- Added `AGENTS.md` with 8-step token-efficient workflow, targeted verification gates, and model routing policy.
- Created persistent memory system (`docs/PROJECT_CONTEXT.md`, `docs/CURRENT_STATE.md`, `docs/KNOWN_ISSUES.md`, `docs/WORKLOG.md`) integrated with existing `docs/ROADMAP.md` and `docs/PROJECT_STATUS.md`.

## 2026-12-16 — Post-1.3.0 Hardening & Repo Hygiene (`b1a105a`..`4a852ac`)
- Added GDI capture fallback (`GdiCapture.cs`) for DXGI stall/monitor-off plus monochrome cursor & secondary-monitor hardening (`b1a105a`, `4a852ac`).
- Fixed Wake-on-LAN NIC/PME/forced-speed detection, LAN-bound Magic Packet broadcast, and Offline/WakeSetup UX (`5d8560b`, `4a852ac`).
- Fixed `/api/diagnostics` uptime/streams reporting, preserved streaming sessions in `Sessions.List()`, and hardened phone WS reconnect (`4dd6e65`).
- Moved promotional/marketing assets out of public repo into private workspace (`9bd192c`).

## 2026-12-15 — Release v1.3.0 (`b94ac6f`..`40c4259`)
- Resolved audit bugs B1–B9 (Routines `ActiveRuns` race, `.RequireConfirm()` guards, UNC path blocking, `away` `closeApps` wiring, SQLite polling cache).
- Shipped `/api/diagnostics` + Settings Diagnostics card, 15 MCP/CLI tools (`processes_list`, `windows_close`, `system_diagnostics`), and filterable Audit Log UI.
- Built, verified, tagged, and published `v1.3.0`.
