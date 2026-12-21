# PC Control Center — Permanent Engineering Roadmap

> **Permanent Operating Rule:** This document is the single source of truth for the evolution of **PC Control Center**. Whenever development resumes (e.g. *"Lavora sul progetto PC Control Center"*), read `docs/PROJECT_STATUS.md` and this file first, resume from the first incomplete item, preserve all history and architectural decisions, and update statuses upon completion.

---

## Roadmap Summary

| # | Priority | Target | Title | Status |
|---|---|---|---|---|
| 1 | P0 | v1.3.0 | Consolidate Post-1.2 Work & Fix Audit Security/Concurrency Bugs | Done |
| 2 | P1 | v1.3.0 | System Health & Diagnostics Control Plane (`/api/diagnostics`, UI, CLI, MCP) | Done |
| 3 | P1 | v1.3.0 | Agent-Native MCP & CLI v1.3 Expansion (`processes_list`, `windows_close`, `system_diagnostics`) | Done |
| 4 | P2 | v1.3.0 | Security Audit Log & Notifications Filtering/Search UX | Done |
| 5 | P2 | v1.3.0 | Release 1.3.0 QA, Clean Build, Local Install, Git Tag & Push | Done |
| 6 | P1 | v1.4.1 | Automatic App Updates (PC Control Center Self-Update & Scheduled Winget Updates) | Done (local, unreleased) |
| 7 | P3 | v1.4.0 | Active-Mode On-Demand Desktop Helper Auto-Sleep (RAM Reduction) | Done (in v1.4.0 `Helpers.cs`) |
| 8 | P2 | v1.4.1 | Thermal & Idle Automation Triggers for Routines | Done (local, unreleased) |
| 9 | P4 | v1.4.0 | Authenticode Code Signing & Real Hardware Matrix | Backlog |

---

## 1. Consolidate Post-1.2 Work & Fix Audit Security/Concurrency Bugs

- **Status:** `[x] Done (2026-12-15)`
- **Target Version:** `1.3.0`
- **Objective:** Preserve and consolidate all uncommitted post-1.2.0 work (Routines 2.0 wizard & engine, Custom Actions 2.0, AgentTokens allowlist, TOTP DPAPI `CurrentUser`, Hub frame cap, HelperProxy CSP/header allowlist, Updates bounded download + isolated TEMP, Inno Setup reparse-point guards, RemoteApi & `pcc-link` fixes, GPU PDH throttle) while resolving every security, concurrency, wiring, and performance bug found during the CTO audit.
- **Problems Solved:**
  - **B1 (High — Concurrency):** `Routines.Run` (`ActiveRuns[r.Id] = createdJob.Id`) can re-insert an entry after a fast job's `finally` block has already called `TryRemove`, permanently locking the routine with HTTP 409 until service restart.
  - **B2 (High — Security):** `POST /api/u/apps/close` force-kills arbitrary processes via `p.Kill()` without `.RequireConfirm()` and without audit logging.
  - **B3 (High — Security):** `POST /api/u/apps/open-folder` and Custom Action `open_folder` accept UNC (`\\server\share`) and device paths (`\\.\`, `\\?\`), enabling outbound SMB / NTLM hash leakage.
  - **B4 (High — Security):** `POST /api/routines/{id}/toggle` enables/disables scheduled/boot/app-trigger routines (potentially containing power or program steps) without `.RequireConfirm()`.
  - **B5 (High — Security):** `Routines.RequiresDangerScope` and `HasDangerSteps` omit `close_app`, allowing `control`-only agent tokens to kill processes through routines and bypassing the UI danger warning.
  - **B6 (Medium — Broken Wiring):** Routine `away` step passes `{ closeApps = true }` to `POST /api/power/away`, which ignores the body (`Away.cs`), so heavy apps are never closed.
  - **B7 (Medium — Security):** `DELETE /api/u/agents/projects/{id}` and `DELETE /api/u/agents/custom/{id}` lack `.RequireConfirm()`.
  - **B8 (Medium — Performance):** `Routines.Schedule` queries SQLite every 5 seconds forever even when zero routines or zero app-triggers exist.
  - **B9 (Low — Hygiene):** Keep generated/promotional artifacts outside the public source repository.
- **Components to Modify:**
  - `src/Pcc/Jobs/Routines.cs`, `src/Pcc/Apps/AppsApi.cs`, `src/Pcc/Jobs/Tools.cs`, `src/Pcc/Agents/AgentsApi.cs`
  - `src/Pcc.Tests/RoutinesTests.cs`, `src/Pcc.Tests/SecurityTests.cs`, `src/Pcc.Tests/AgentControlTests.cs`
  - `.gitignore`
- **Estimated Difficulty:** Medium
- **Risks:** Ensuring UI flows that call `/api/routines/{id}/toggle` or `/api/u/agents/*` deletes handle HTTP 403 `confirm` gracefully via `attempt()`.
- **Required Tests:**
  - Unit tests for `Routines` fast-completion race, `close_app` danger/scope classification, `away` + `closeApps` user-helper requirement, UNC/device path rejection in `open-folder` and `ToolsApi`, `RequireConfirm` metadata on `/api/u/apps/close`, `/api/routines/{id}/toggle`, and `/api/u/agents/*` deletes.
  - Full `dotnet test`, `go test`, `node --test`, `npm run check`.
- **Objective Completion Criteria:**
  - All 9 audit findings (B1–B9) fixed and covered by automated tests.
  - Zero test failures, zero Svelte/TS diagnostics, zero uncommitted regressions.

---

## 2. System Health & Diagnostics Control Plane

- **Status:** `[x] Done (2026-12-15)`
- **Target Version:** `1.3.0`
- **Objective:** Give owners, troubleshooting sessions, and local AI agents a single deterministic view of PC Control Center's own health: version, runtime mode, uptime, service memory/threads/handles, helper health (`user` / `desktop`), active streams, SQLite database & WAL size, sensor source state, and Tailscale status.
- **Problems Solved:** Diagnosing helper restarts, memory footprint, DB growth, or sensor fallback currently requires inspecting Windows Services, Task Manager, and log files manually.
- **Features to Develop:**
  - Backend `GET /api/diagnostics` endpoint (service mode + dev/portable mode compatible) returning structured JSON without leaking any secrets or tokens.
  - **Settings → System & Diagnostics** collapsible/compact card in `web/src/pages/Settings.svelte` (with live refresh button, status badges, tabular numbers, EN + IT localization).
  - Loopback agent token `read`-scope access to `/api/diagnostics`.
- **Components to Modify:**
  - `src/Pcc/Server.cs` (or dedicated `src/Pcc/Core/Diagnostics.cs`), `src/Pcc/Auth/AgentTokens.cs`
  - `web/src/pages/Settings.svelte`, `web/src/lib/locales/it.json`
  - `src/Pcc.Tests/SecurityTests.cs`, `src/Pcc.Tests/AgentControlTests.cs`
- **Estimated Difficulty:** Low-Medium
- **Risks:** Must never expose internal keys, tokens, session hashes, or arbitrary file paths outside safe diagnostic metadata; must not block HTTP threads on slow WMI/Tailscale calls.
- **Required Tests:**
  - xUnit tests verifying payload shape, absence of sensitive fields, auth enforcement (401 unauthenticated, allowed for `read` agent token on loopback, blocked over `X-Forwarded-For`).
  - `tests/i18n.test.mjs`, `npm run check`, UI render verification.
- **Objective Completion Criteria:**
  - `GET /api/diagnostics` returns accurate live telemetry in <50 ms.
  - Settings page renders Diagnostics cleanly on desktop and mobile (portrait & landscape, 0 px horizontal overflow).

---

## 3. Agent-Native MCP & CLI v1.3 Expansion

- **Status:** `[x] Done (2026-12-15)`
- **Target Version:** `1.3.0`
- **Objective:** Expand the zero-dependency MCP server (`pcc mcp`) and deterministic CLI (`pcc ctl`) from 12 to 15 tools so AI agents can inspect running processes, check service diagnostics, and close hung windows safely within strict least-privilege scopes.
- **Problems Solved:** Local agents can currently inspect aggregate CPU/RAM (`pc_status`) and focus windows (`windows_focus`), but cannot identify which process consumes CPU/RAM, close an unresponsive window, or run a self-health check (`doctor`).
- **Features to Develop:**
  - `processes_list` (MCP + `pcc ctl processes [--query ...] [--limit N]`, `read` scope): returns top processes sorted by CPU/memory via `/api/processes`.
  - `windows_close` (MCP + `pcc ctl windows close <handle|title>`, `control` scope): gracefully closes an open desktop window via `/api/u/windows/close` (WM_CLOSE, never force-kill).
  - `system_diagnostics` (MCP + `pcc ctl doctor`, `read` scope): queries `/api/diagnostics` and reports service/helper/DB/sensor/stream health.
  - Allowlist `GET /api/processes` and `GET /api/diagnostics` under `read` scope in `AgentTokens.RequiredScope`.
- **Components to Modify:**
  - `src/Pcc/Auth/AgentTokens.cs`, `src/Pcc/Agents/AgentClient.cs`, `src/Pcc/Agents/McpServer.cs`, `src/Pcc/Agents/ControlCli.cs`
  - `src/Pcc.Tests/AgentControlTests.cs`
  - `docs/AGENT_SKILL.md`, `README.md`, `README.it.md`
- **Estimated Difficulty:** Medium
- **Risks:** Scope creep — strictly keep file access, keystroke injection, auth/settings, and `p.Kill()` outside `read`/`control` scopes.
- **Required Tests:**
  - xUnit MCP JSON-RPC tests for all 15 tools (`tools/list`, `tools/call` for `processes_list`, `windows_close`, `system_diagnostics`), CLI argument parsing tests, and scope denial tests (`read` cannot call `windows_close`).
- **Objective Completion Criteria:**
  - 15 MCP tools registered and tested via JSON-RPC.
  - `pcc ctl doctor`, `pcc ctl processes`, and `pcc ctl windows close` working and documented.

---

## 4. Security Audit Log & Notifications Filtering UX

- **Status:** `[x] Done (2026-12-15)`
- **Target Version:** `1.3.0`
- **Objective:** Transform the Notifications page into a fast, filterable Security & Operations Audit Log so users can isolate security events, agent invocations, power actions, routine runs, or search by keyword directly from mobile or desktop.
- **Problems Solved:** `Notifications.svelte` only toggles between "All" and "Warnings and errors", making it hard to audit sign-ins, agent tool executions, or routine failures in a busy event stream.
- **Features to Develop:**
  - Category filter chips (`All`, `Security`, `Power`, `Routines`, `AI agents`, `System`, `Monitoring`, `Remote`) derived dynamically from present event kinds + live text search input.
  - Clean mobile portrait & landscape layout with wrapped/scrollable filter rail and zero horizontal page overflow.
  - Full English + Italian localization (`web/src/lib/locales/it.json`).
- **Components to Modify:**
  - `web/src/pages/Notifications.svelte`, `web/src/lib/locales/it.json`
- **Estimated Difficulty:** Low
- **Risks:** Must keep touch targets ≥ 44 px and avoid horizontal overflow on 320–390 px viewports.
- **Required Tests:**
  - `tests/i18n.test.mjs`, `npm run check`, `npm run build`, Playwright responsive & filtering check.
- **Objective Completion Criteria:**
  - Filtering by severity, category, and keyword works instantaneously with zero console errors and zero horizontal overflow on desktop and mobile.

---

## 5. Release 1.3.0 QA, Clean Build, Local Install, Git Tag & Push

- **Status:** `[x] Done (2026-12-15 — local UAC elevation step documented for owner)`
- **Target Version:** `1.3.0`
- **Objective:** Consolidate all work into clean, descriptive commits, pass every automated test and UI verification, build the signed-ready installer & portable archive, install/upgrade locally (or document UAC gate cleanly), tag `v1.3.0`, push to GitHub, and track the GitHub Actions CI & Release pipeline.
- **Components to Modify:**
  - Version bump to `1.3.0` in `src/Pcc/Pcc.csproj`, `web/package.json`, `site/index.html`, `site/it/index.html`, `.github/ISSUE_TEMPLATE/bug.yml`
  - `CHANGELOG.md`, `README.md`, `README.it.md`, `docs/AGENT_SKILL.md`, `docs/ROADMAP.md`, `docs/PROJECT_STATUS.md`
- **Required Tests:**
  - `dotnet test src/Pcc.Tests`
  - `go vet ./...` & `go test ./...` in `src/link`
  - `node --test tests/context.test.mjs tests/i18n.test.mjs`
  - `npm run check` & `npm run build` in `web`
  - Playwright UI regression tests (`routines_ux.mjs`, `agents.mjs`, diagnostics & notifications verification) against a live isolated dev server
  - Full `installer/build.ps1` clean release build & SHA-256 checksum verification
- **Objective Completion Criteria:**
  - Clean working tree, all CI gates green, `v1.3.0` tagged and pushed, GitHub Actions CI & Release workflows triggered and verified, local installation status documented honestly.

---

## 6. Automatic App Updates (PC Control Center Self-Update & Scheduled Winget Updates)

- **Status:** `[ ] Planned (Next)`
- **Target Version:** `1.4.0`
- **Objective:** Keep PC Control Center (and optionally installed Windows apps via `winget`) automatically up to date without manual intervention, while strictly preserving cryptographic signature verification, zero disruption during active use/gaming, and automatic rollback on failure.
- **Problems Solved:** Today, updates are only checked daily and require the user to open Settings and manually tap "Install" with password confirmation; security fixes and stability improvements can sit uninstalled for days or weeks.
- **Features to Develop:**
  - **PC Control Center automatic self-update (`Updates.cs`):** opt-in toggle in **Settings → Updates** (protected by `.RequireConfirm()`), configurable quiet/maintenance window or idle-only install, mandatory ECDSA P-256 (`SHA256SUMS.txt.sig`) + SHA-256 verification before install, deferred automatically if a remote desktop/webcam/phone stream is active, a job is running, or a fullscreen game/app is detected. Full audit event on auto-install / defer / rollback.
  - **Optional scheduled `winget` app updates:** allow routines or an opt-in weekly schedule to update selected/allowlisted Windows apps via `Winget`, skipping currently running processes to avoid killing open user work, with full job logs and audit events.
- **Components to Modify:**
  - `src/Pcc/Core/Updates.cs`, `src/Pcc/Apps/Winget.cs`, `src/Pcc/Jobs/Routines.cs`, `src/Pcc/Core/Db.cs`
  - `web/src/pages/Settings.svelte`, `web/src/lib/Routines.svelte`, `web/src/lib/locales/it.json`
  - `src/Pcc.Tests/UpdatesTests.cs`, `src/Pcc.Tests/RoutinesTests.cs`
- **Estimated Difficulty:** Medium
- **Risks:** Mid-session service restart interrupting a remote session or game (mitigated by active-stream, running-job, and fullscreen-app deferral guards + Inno Setup automatic rollback); unsigned or tampered release (mitigated by mandatory offline ECDSA P-256 signature verification).
- **Required Tests:**
  - xUnit tests for auto-update deferral rules (active stream, running jobs, paused mode, quiet hours, failed signature rejection, cooldown after failed attempt) and Settings persistence + `.RequireConfirm()` enforcement.
  - `tests/i18n.test.mjs`, `npm run check`, Playwright verification of Settings → Updates auto-update controls.
- **Objective Completion Criteria:**
  - Auto-update setting persists across restarts, requires password confirmation to toggle, strictly enforces ECDSA P-256 + SHA-256 verification, defers cleanly when busy, and logs all actions to the audit log.

---

## 7. Active-Mode On-Demand Desktop Helper Auto-Sleep (Backlog — v1.4.0)

- **Status:** `[ ] Backlog`
- **Target Version:** `1.4.0`
- **Objective:** Stop keeping `pcc.exe desktop` (~146 MB WS / ~51 MB private RAM) resident 24/7 during active mode when no remote desktop, preview, or display/volume request has occurred for 10+ minutes, waking it on demand via the event-driven `Helpers.DesktopOnDemand` mechanism.
- **Problems Solved:** Reduces steady-state idle RAM footprint of PC Control Center on gaming/workstation PCs by ~20–25%.
- **Components to Modify:** `src/Pcc/Core/Helpers.cs`, `src/Pcc/Remote/RemoteApi.cs`, `src/Pcc.Tests/StabilityTests.cs`
- **Estimated Difficulty:** Medium
- **Risks:** Cold-start latency (~400–800 ms) on the very first `/api/d/preview` or `/ws/d/stream` after idle sleep; must ensure `DesktopOnDemand` handles concurrent callers cleanly outside paused mode.
- **Required Tests:** Load/concurrency tests on `DesktopOnDemand` in active mode + live remote desktop wake latency measurement.

---

## 8. Thermal & Idle Automation Triggers for Routines (Backlog — v1.4.0)

- **Status:** `[ ] Backlog`
- **Target Version:** `1.4.0`
- **Objective:** Add event-driven triggers to Routines: sustained CPU/GPU temperature threshold (e.g. `temp:gpu>=85:60s`) and Windows user-idle duration (`idle:30m`), enabling automatic safe cooling/away/sleep workflows.
- **Problems Solved:** Bridges live hardware telemetry (`Monitor.cs`) and automation (`Routines.cs`) so the PC can react autonomously to thermal spikes or prolonged inactivity.
- **Components to Modify:** `src/Pcc/Jobs/Routines.cs`, `src/Pcc/Monitoring/Monitor.cs`, `web/src/lib/Routines.svelte`, `src/Pcc.Tests/RoutinesTests.cs`
- **Estimated Difficulty:** Medium-High
- **Risks:** False triggers during transient thermal spikes (mitigate with sustained-duration window + cooldown).

---

## 9. Authenticode Code Signing & Real Hardware Matrix (Backlog — v1.4.0)

- **Status:** `[ ] Backlog`
- **Target Version:** `1.4.0`
- **Objective:** Complete end-to-end Authenticode signing with a trusted CA certificate (`docs/SIGNING.md`) to eliminate Windows SmartScreen warnings, and execute physical-device QA matrix (real iPhone iOS Safari, Android Chrome on 4G/DERP, dual-monitor placement + Parsec VDD second screen).
- **Problems Solved:** Removes installation friction on Windows 11 Smart App Control and closes the remaining real-hardware verification gaps.
- **Components to Modify:** Release pipeline / offline signing hardware, `docs/SIGNING.md`, `docs/PROJECT_STATUS.md`
- **Estimated Difficulty:** External dependency (CA certificate & physical test devices)
