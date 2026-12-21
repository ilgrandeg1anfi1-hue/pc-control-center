# PC Control Center — v1.4.0 Mass Optimization Execution Plan

**Source:** Roadmap `v1.4.0` ("Big Optimization" & CI Safety Net)
**Targets:**
- Idle (0 clients): from ~744 MB WS / ~329 MB Private to **< 250 MB WS / < 120 MB Private**
- **0** blocking synchronous operations on HTTP request threads
- **100%** CI (`.NET`, `Go`, `Web`, JS unit tests, Playwright Smoke) green without regressions

**Execution Rules (Token & Safety):**
- Always check `AWAY-REMOTE-GUARD` before any live deploy; deploy only via `safe-pcc-update.ps1`.
- Follow `AGENTS.md` routing: **Hydrogen/Helium (Med–High)** for CI, tests, benchmark script, 1–2 file changes; **Neon (Med)** for multi-module/lifecycle/RAM/async design; **Neon (High)** for critical concurrency/race/COM lifetime bugs.
- Execute **1 phase per short session** (or `/compact` between phases) and run **filtered tests** per phase, full suite only at Phase 6.

---

## Phase 0 — Baseline Benchmark Script (`Hydrogen High`)
- **Create:** `scripts/benchmark-pcc.ps1` (read-only metrics collector using `Get-Process` + `/api/diagnostics`).
- **Measure 4 states:** `Idle (0 clients)`, `Active (dashboard open)`, `Paused`, `Remote 1080p30`.
- **Capture:** Working Set, Private Bytes, Handle Count, CPU%, network bytes/sec for `pcc` service/user/desktop + `pcc-link`.
- **Save baseline** output to `artifacts/` or `docs/` snapshot for before/after comparison.

## Phase 1 — CI & Anti-Regression Safety Net (`Hydrogen High` / `Helium`)
1. **CI `pcc-cam.dll` (`src/cam/pcc-cam.cpp` -> `.github/workflows/ci.yml`):**
   - Add Zig setup + compile step for `pcc-cam.dll` before `dotnet test`.
2. **JS Unit Tests (`tests/` + `ci.yml`):**
   - Add Node unit tests covering `web/src/lib/remote.ts`, `rtc.ts`, `api.ts`, `state.svelte.ts`, `web/public/sw.js` (e.g., `node --test` / `tests/*.test.mjs`).
3. **Playwright Smoke Suite (`tests/ui/` + `ci.yml`):**
   - 8–10 core smoke tests: auth, dashboard, files, remote connect/disconnect, pause/resume (always stubbing destructive/real-input POST/WS via `ctx.route`).
- **Gate:** `npm --prefix web run check`, `node tests/*.test.mjs`, targeted `tests/ui/` suite, `dotnet test src/Pcc.Tests`.

## Phase 2 — On-Demand `pcc.exe desktop` & Idle Smart Scaling (`Neon Medium` / `Neon High` for concurrency)
1. **100% On-Demand Desktop Helper (`src/Pcc/Core/Helpers.cs`, `HelperHost.cs`, routing/proxy):**
   - Spawn `pcc.exe desktop` only on first `/api/d/*` or `/ws/d/*` request (with optional lightweight pre-warm trigger when dashboard opens).
   - Auto-terminate cleanly after `N` minutes of zero active viewers/requests, preserving crash-recovery and `Active` vs `Paused` invariants.
   - Guard startup/teardown with race-safe locking so concurrent requests don't double-spawn or hit half-closed helper.
2. **Idle Smart Scaling when `hubClients == 0` (`src/Pcc/Core/Hub.cs`, `Monitoring/Monitor.cs`, `Monitoring/Sensors.cs`, `Apps/Context.cs`, `Apps/Media.cs`):**
   - Throttle 1 Hz polling loops dynamically when `Hub.ClientCount == 0`.
   - Suspend/close LHM handles (`Sensors.cs`) when no clients, alerts, or routines require real-time sensor polling; reopen lazily on client/alert demand.
- **Gate:** `dotnet test src/Pcc.Tests --filter "FullyQualifiedName~MonitorTests|ContextTests|Diagnostics|SecurityTests" --verbosity minimal` + verify `helpers.desktop.alive` transitions cleanly.

## Phase 3 — Memory Footprint, SQLite WAL & WebView2 (`Neon Medium`)
1. **History Buffer (`src/Pcc/Monitoring/History.cs`):**
   - Replace frequent heap allocations with compact circular ring buffers / value structs.
2. **SQLite WAL Checkpointing (`src/Pcc/Core/Db.cs`):**
   - Add periodic `PRAGMA wal_checkpoint(TRUNCATE)` (or `PASSIVE` + threshold `TRUNCATE`) so `pcc.db-wal` stays bounded instead of growing to 4+ MB.
3. **WebView2 Lifetime (`src/Pcc/Window.cs`, `src/Pcc/Tray.cs`):**
   - Verify full suspension/disposal of WebView2 resources when local window is closed or hidden.
- **Gate:** `dotnet test src/Pcc.Tests --filter "FullyQualifiedName~History|Db|MonitorTests"` + check `pcc.db-wal` size & process Private Bytes.

## Phase 4 — Eliminate Synchronous HTTP Thread Blocks (`Neon Medium` / `Neon High` for COM/PInvoke)
1. **`src/Pcc/Power/Wake.cs`:**
   - Replace `Thread.Sleep(500) × 10` (`Wake.cs:84`) and blocking PowerShell calls with async `Task.Delay` / async process execution + `CancellationToken` timeout.
2. **`src/Pcc/Files/FilesApi.cs`:**
   - Isolate `SHFileOperation` (`FilesApi.cs:411`) off ASP.NET request threads with cooperative timeout/cancellation handling (preserving `IsSafeLocalFolderPath` & `.RequireConfirm()`/.`RequireControl()`).
3. **`src/Pcc/Jobs/WindowsUpdate.cs`:**
   - Add cooperative `CancellationToken` checks and deterministic `Marshal.ReleaseComObject` cleanup (`finally`) on all COM objects (`UpdateSession`, searchers, collections) to stop handle/memory leaks.
- **Gate:** `dotnet test src/Pcc.Tests --filter "FullyQualifiedName~Wake|Files|Update|AgentControl"` + verify `0` `Thread.Sleep` on HTTP endpoints.

## Phase 5 — Network WS Deltas & Frontend Background Throttling (`Hydrogen High` / `Neon Medium`)
1. **WS Delta Payloads (`src/Pcc/Core/Hub.cs`, `Monitoring/Monitor.cs`, `Apps/Context.cs`, `web/src/lib/state.svelte.ts`):**
   - Send delta or changed-field updates for high-frequency `metrics`/`context` frames over `/ws` (backward-compatible schema).
2. **PWA Background Suspension (`web/src/lib/api.ts`, `state.svelte.ts`, `remote.ts`, `web/public/sw.js`):**
   - Ensure `visibilitychange` / hidden state pauses unnecessary polling, timers, and stale retry loops cleanly.
- **Gate:** `npm --prefix web run check; npm --prefix web run build`, `node tests/context.test.mjs`, JS unit tests, Playwright Smoke Suite.

## Phase 6 — Final Benchmark, Full Regression & Safe Deploy (`Hydrogen High` + `Neon Medium` review)
1. Run full suite: `dotnet test src/Pcc.Tests`, `npm --prefix web run check`, `npm --prefix web run build`, all `tests/*.mjs` + Playwright Smoke Suite, `go vet ./...; go test ./...` (`src/link`).
2. Re-run `scripts/benchmark-pcc.ps1` across all 4 states and verify target (`< 250 MB WS / < 120 MB Private` idle).
3. Update `docs/CURRENT_STATE.md` and `docs/WORKLOG.md` (max 3–5 bullets).
4. If away from home: deploy **only** via `safe-pcc-update.ps1` after build/test pass; inspect `last-update.log` + `system_diagnostics`.

---

## Execution Status (2026-12-20)
- **Phase 0 — DONE (Idle baseline):** Created [scripts/benchmark-pcc.ps1](file:///C:/Users/ilgra/Progetti/PC%20Control%20Center/scripts/benchmark-pcc.ps1) and captured Idle baseline in `docs/benchmark-baseline-v1.4.json` (`730.49 MB` WS / `310.63 MB` Private across 4 processes; `/api/diagnostics` returned `401` without session/agent token). Multi-state capture (`Active`, `Paused`, `Remote 1080p30`) and post-deploy verification remain pending until live deploy.
- **Phase 1 — DONE:** Updated `.github/workflows/ci.yml` with Zig 0.17.1 + `build-cam.ps1`, JS unit tests (`tests/api.test.mjs`, `remote.test.mjs`, `rtc.test.mjs`, `state.test.mjs`, `sw.test.mjs` via `tests/ts-loader.mjs`), and `tests/ui/smoke.mjs` (8 stubbed Playwright smoke checks).
- **Phase 2 — DONE:** `pcc.exe desktop` is 100% on-demand in both `Active` and `Paused` (`Helpers.ShouldKeepDesktopAlive`, race-safe `_desktopWaitGate`); `Monitor.cs`, `Context.cs`, `Media.cs` scale polling to 5s when `Hub.ClientCount == 0`, and `Monitor.cs` suspends/closes LHM after 15s idle (`Hub.ClientConnected` wakes immediately).
- **Phase 3 — DONE:** `History.cs` uses fixed-capacity `RingBuffer` + per-tier accumulators; `Db.cs` adds `Checkpoint` / `CheckpointIfNeeded` (`TRUNCATE` >= 1 MB WAL); `Window.cs` & `Tray.cs` remove startup WebView2 prewarm, dispose WebView2 on window close, and auto-dispose hidden minimized WebView2 after 60s.
- **Phase 4 — DONE:** Replaced `Wake.cs` `Thread.Sleep` + blocking `Proc.Run` with `Proc.RunAsync` + `Task.Delay`; replaced `FilesApi.cs` `Shell.Operation` blocking `Thread.Join` with `Shell.OperationAsync`; added cooperative `CancellationToken` checks + deterministic `Marshal.ReleaseComObject` cleanup in `WindowsUpdate.cs`.
- **Phase 5 — DONE:** `Monitor.cs` sends backward-compatible `delta: true` WS frames (`BuildDeltaPayload`, full frame on client connect and every 30 ticks); `state.svelte.ts` merges deltas (`applyMetricsFrame`) and suspends WS/watchdog/clock timers when `document.hidden`.
- **Phase 6 — PARTIAL (No live deploy):** Full regression suite green (`dotnet test`: 241/241, `go vet/test`, `svelte-check`: 0 errors, `vite build`, 7 JS/TS test suites, 8 Playwright smoke checks). Live deploy via `safe-pcc-update.ps1` and post-deploy 4-state benchmark not executed (no deploy requested).
