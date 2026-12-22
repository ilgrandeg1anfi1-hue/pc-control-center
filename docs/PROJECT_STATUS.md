# PC Control Center — Project Status & Audit Matrix

> **Historical Baseline (v1.3.0):** For current live state, recent changes, and open issues, read [`CURRENT_STATE.md`](./CURRENT_STATE.md), [`WORKLOG.md`](./WORKLOG.md), and [`KNOWN_ISSUES.md`](./KNOWN_ISSUES.md).

- **Last Updated:** 2026-12-16
- **Current Repository Version:** `1.3.0`
- **Latest Published GitHub Release:** `v1.3.0` (2026-12-15, signed & published)
- **Active Branch:** `main`
- **Installed Local Version:** `1.3.0` (`PCControlCenter` Windows service running)
- **Last Completed Roadmap Item:** **Item 5 — Release 1.3.0 QA, Clean Build, Local Install, Git Tag & Push**
- **Next Roadmap Item to Execute:** **Item 6 — Automatic App Updates (PC Control Center Self-Update & Scheduled Winget Updates)**

---

## 1. Initial Audit Findings (Baseline 2026-12-15)

### Git & Uncommitted State
- `main` is synced with `origin/main` at `456fcb3` (`Release 1.2.0: Agent-Native MCP/CLI, low-latency desktop UX, and stability hardening (#26)`).
- Working tree at baseline audit contained **77 modified files** (`+4285 / -1929` lines) plus **2 new code files** (`web/src/lib/CustomActions.svelte`, `tests/ui/routines_ux.mjs`) — consolidated and released in `v1.3.0`.
- All existing baseline tests pass on the working tree:
  - `dotnet test src/Pcc.Tests`: **226/226 passed**
  - `node --test tests/context.test.mjs tests/i18n.test.mjs`: **2/2 passed** (1200 i18n keys)
  - `npm run check` (`svelte-check` + `tsc`): **0 errors, 0 warnings**
  - `go test ./...` (`src/link`): **passed**

### Live Resource Baseline (Windows 11, Idle Active Mode)
| Process | Session | Working Set | Private Bytes | Handles | Threads | Role |
|---|---:|---:|---:|---:|---:|---|
| `pcc.exe` (5956) | 0 | 259.3 MB | 126.3 MB | 1071 | 27 | `PCControlCenter` Windows Service (SYSTEM) |
| `pcc.exe` (8704) | 1 | 146.4 MB | 51.0 MB | 583 | 14 | Desktop Helper (SYSTEM, console session) |
| `pcc.exe` (13900) | 1 | 238.7 MB | 91.2 MB | 890 | 21 | User Helper (logged-on user, tray, WebView2) |
| `pcc.exe` (21980) | 1 | 75.3 MB | 31.6 MB | 301 | 7 | `pcc mcp` stdio sidecar (spawned by MCP client) |

---

## 2. Complete Feature Audit Matrix

| Feature / Module | Current State | Verification Performed | Bugs / Gaps Identified | Priority | Required Action |
|---|---|---|---|---|---|
| **Auth, Sessions, 2FA (TOTP), Rate Limiter** | Working & Hardened | Code audit (`AuthApi.cs`, `Sessions.cs`, `Totp.cs`), 226 xUnit tests | TOTP DPAPI migrated to `CurrentUser` (uncommitted); solid Host/Origin/Tailnet/Node binding | P0 | Commit & retain regression tests |
| **Agent-Native MCP (`pcc mcp`) & CLI (`pcc ctl`)** | Working (12 tools) | Live MCP `pc_status` call succeeded (213 ms); code audit of `McpServer.cs`, `AgentTokens.cs` | Strict allowlist added (uncommitted); missing `processes_list`, `windows_close`, `system_diagnostics` | P1 | Expand to 15 tools + `pcc ctl doctor` (Roadmap #3) |
| **Routines 2.0 (Wizard, Scheduler, App Triggers)** | Uncommitted, Partially Buggy | Full source audit (`Routines.cs`, `Routines.svelte`, `RoutinesTests.cs`) | **B1:** `ActiveRuns` fast-finish permanent 409 lockout race; **B4:** `/toggle` lacks `.RequireConfirm()`; **B5:** `close_app` missing from `RequiresDangerScope`/`HasDangerSteps`; **B6:** `away` `closeApps` body ignored by `Away.cs`; **B8:** 5s unconditional SQLite polling | P0 | Fix B1, B4, B5, B6, B8 + tests (Roadmap #1) |
| **Custom Actions 2.0** | Uncommitted, Security Gap | Full source audit (`Tools.cs`, `CustomActions.svelte`) | **B3:** `open_folder` allows UNC/device paths (SMB/NTLM leak risk) | P0 | Block UNC/device paths + tests (Roadmap #1) |
| **Apps & Windows Management** | Working, New Endpoints Unhardened | Source audit (`AppsApi.cs`, `Launcher.cs`, `Media.cs`, `Winget.cs`) | **B2:** new `POST /api/u/apps/close` calls `p.Kill()` without `.RequireConfirm()` or audit event; **B3:** `POST /api/u/apps/open-folder` allows UNC paths | P0 | Add `.RequireConfirm()`, audit log, UNC guard (Roadmap #1) |
| **AI Agents & Web Terminal** | Working | Source audit (`AgentsApi.cs`, `Claude.cs`, `Terminal.cs`) | **B7:** `DELETE /api/u/agents/projects/{id}` and `DELETE /api/u/agents/custom/{id}` lack `.RequireConfirm()` | P0 | Add `.RequireConfirm()` + verify UI `attempt()` (Roadmap #1) |
| **Remote Desktop (WebSocket + WebRTC `pcc-link`)** | Working & Hardened | Code audit (`RemoteApi.cs`, `Streamer.cs`, `src/link/peer.go`), Go + xUnit tests | Uncommitted fixes for `SingleReader` waiter bug, `streamer` disposal race, chunk terminator; real iOS/Android & multi-monitor pending | P0 / P4 | Consolidate fixes; real hardware matrix in Backlog #8 |
| **Hardware Monitoring & Sensors** | Working | Live MCP telemetry verified (RTX 2060, disks, LHM active); code audit (`Monitor.cs`, `Sampler.cs`) | Uncommitted GPU PDH engine throttle + `metrics_tier_ts` index; CPU temp null under LHM without kernel driver (HWiNFO supported) | P1 | Add `/api/diagnostics` visibility (Roadmap #2) |
| **File Manager** | Working & Hardened | Code audit (`FilesApi.cs`, `Helpers.cs`) | Strong `ProtectSystem` + `RequireControl` + CSP sandbox on `/api/u/files/raw` | P0 | Preserve & test |
| **Power, Wake-on-LAN, Away Mode** | Working | Code audit (`PowerApi.cs`, `Away.cs`, `Wake.cs`), xUnit tests | `Away` ignores `closeApps` flag sent by `Routines.cs` (**B6**) | P0 | Fix wiring in `Routines.cs` (Roadmap #1) |
| **Phone Devices (Mic, Speaker, Webcam, Second Screen)** | Working | Code audit (`Phone.cs`, `VirtualCamera.cs`, `Webcam.cs`), xUnit tests | Uncommitted lifecycle/disposal fixes; real iPhone/Android test still pending | P4 | Preserve & track in Backlog #8 |
| **Notifications / Audit Log UI** | Working, Basic | Code audit (`Notifications.svelte`) | Only has All / Warnings filter; no category filters or search | P2 | Upgrade UX with category chips & search (Roadmap #4) |
| **System Health & Diagnostics** | Missing | Code audit (`Server.cs`, `Settings.svelte`, `Helpers.cs`) | No unified diagnostics endpoint or UI panel | P1 | Implement `/api/diagnostics` + Settings card (Roadmap #2) |
| **Command Palette (`Ctrl+K` / `Ctrl+Alt+Space`)** | Working | Code audit (`CommandPalette.svelte`) | Integrates nav, quick actions, routines, custom actions, Start apps | P0 | Verify via Playwright (`routines_ux.mjs`) |
| **Updater, Installer & Portable Build** | Working & Hardened | Code audit (`Updates.cs`, `pcc.iss`, `build.ps1`, `release.yml`) | Uncommitted bounded download, isolated `TEMP`, Inno reparse-point guards; unsigned Authenticode | P2 / P4 | Build & verify v1.3.0 installer (Roadmap #5) |

---

## 3. Open Bugs Tracker

- [x] **B1 (High):** `Routines.Run` `ActiveRuns` race condition — fixed with `ActiveRuns.TryUpdate(r.Id, jobId, -1)`.
- [x] **B2 (High):** `POST /api/u/apps/close` — added `.RequireConfirm()` and audit logging (`events.Add`).
- [x] **B3 (High):** `open-folder` endpoint & `open_folder` custom action — added `AppsApi.IsSafeLocalFolderPath` rejecting UNC and Win32 device paths.
- [x] **B4 (High):** `POST /api/routines/{id}/toggle` — added `.RequireConfirm()`.
- [x] **B5 (High):** `Routines.RequiresDangerScope` & `HasDangerSteps` — added `"close_app"`.
- [x] **B6 (Medium):** Routine `away` step `closeApps: true` — wired to invoke `/api/u/away/close-apps` and included in `NeedsUser`.
- [x] **B7 (Medium):** `DELETE /api/u/agents/projects/{id}` and `DELETE /api/u/agents/custom/{id}` — added `.RequireConfirm()`.
- [x] **B8 (Medium):** `Routines.Schedule` — added version-cached routine snapshot (`_catalogVersion`) eliminating idle SQLite polling.
- [x] **B9 (Low):** Cleaned untracked build/media artifacts from repository tracking and moved non-code promotional assets out of the public code repository.

---

## 4. Changelog of Completed CTO Actions

- **2026-12-15:** Completed full repository, Git, live service, security, performance, and UX audit. Created permanent `docs/ROADMAP.md` and `docs/PROJECT_STATUS.md`.
- **2026-12-15:** Completed Roadmap Item 1: fixed B1–B9, added comprehensive xUnit security & routine tests (226/226 passing), consolidated all post-1.2.0 work cleanly.
- **2026-12-15:** Completed Roadmap Items 2, 3, and 4: added `GET /api/diagnostics` + Settings Diagnostics card, expanded MCP/CLI to 15 tools (`system_diagnostics`, `processes_list`, `windows_close`, `pcc ctl doctor`, `pcc ctl processes`, `pcc ctl windows close`), upgraded Notifications with live search & category filter chips, verified 1221 i18n keys and Playwright E2E (`routines_ux.mjs`, `v13_ux.mjs`, `agents.mjs`) with 0px mobile overflow.
- **2026-12-15:** Completed Roadmap Item 5: bumped all version artifacts to `1.3.0`, updated `CHANGELOG.md`, `README.md`, `docs/AGENT_SKILL.md`, `site/`, built clean installer & portable archive (`installer/build.ps1`), verified SHA-256 checksums and Portable 1.3.0 live smoke test, committed & tagged `v1.3.0`, pushed to `origin`, and published release `v1.3.0`.
- **2026-12-16:** Repository hygiene pass: moved promotional/marketing assets and growth scripts out of the public repository into a separate private workspace, aligned `CHANGELOG.md` and `README*.md` release notes, and verified external MCP listings (approved on Glama and mcpservers.org; `punkpeye/awesome-mcp-servers` PR #23214 open with Glama badge verified).
