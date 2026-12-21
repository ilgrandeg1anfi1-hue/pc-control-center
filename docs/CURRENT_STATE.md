# PC Control Center — Current State

- **Last Updated:** 2026-12-21
- **Version:** `1.4.0` (prepared for release tag `v1.4.0`)
- **Branch / HEAD:** `debug/pre-1.5-recovery` (v1.4.0 optimizations + 13-technique latency/hardening pass)
- **Working Tree:** Clean release preparation for `v1.4.0`
- **Next Roadmap Item:** **#6 — Automatic App Updates (Self-Update & Scheduled Winget)** (`v1.4.0`) — see `docs/ROADMAP.md`

## Post-1.3.0 Commits on `main`
- `4a852ac` — Hardened GDI monochrome cursor & secondary-monitor fallback, LAN-bound WoL broadcast, regression tests (`RegressionAuditTests.cs`) & CI updates.
- `4dd6e65` — Accurate `/api/diagnostics` uptime/streams, preserve streaming sessions in `Sessions.List()`, resilient phone WebSocket.
- `5d8560b` — Detect forced NIC speed/PME, NIC/boot detection fixes, LAN Magic Packet API & Offline/WakeSetup UX fixes.
- `b1a105a` — GDI capture fallback (`GdiCapture.cs`) when DXGI Desktop Duplication stalls or monitor is off.

## Last Verified Baseline Gates
- `dotnet test src/Pcc.Tests`: passing (241/241 tests)
- `npm --prefix web run check` & `build`: 0 errors, 0 warnings
- `tests/*.mjs` (7 JS/TS suites) + `tests/ui/smoke.mjs` (8 Playwright smoke checks): passing
- `go vet ./...; go test ./...` (`src/link`): passing

## Reference Docs
- Roadmap & specs: `docs/ROADMAP.md`
- Architecture map: `docs/PROJECT_CONTEXT.md`
- Open issues & regressions: `docs/KNOWN_ISSUES.md`
- Recent changes: `docs/WORKLOG.md`
- Historical v1.3.0 baseline audit: `docs/PROJECT_STATUS.md`
