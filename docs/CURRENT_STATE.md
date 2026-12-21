# PC Control Center — Current State

- **Last Updated:** 2026-12-21
- **Version:** `1.4.0` (branch `release/v1.4.1` — **NOT published**, no release/tag created)
- **Branch / HEAD:** `release/v1.4.1` (audit fixes `821d11e`, local `main` aligned to `release/v1.4.0` `dd6459c`, preserving PR #33 `24916b5`)
- **Working Tree:** Clean — **v1.4.1 implemented, audited & tested locally, NOT installed/published**
- **Next Session Reminder:** **Ask the user whether to proceed with finalizing/installing/releasing `release/v1.4.1`** (push `main` + `release/v1.4.1`, optional UI wizard controls for `temp:`/`idle:`/`winget_updates` in `Routines.svelte`, real-device benchmarks & 4G/DERP QA, signed release tag).
- **Next Roadmap Item:** **#9 — Authenticode Code Signing & Real Hardware Matrix** (external CA & physical devices) — see `docs/ROADMAP.md`

## Post-1.3.0 Commits on `main`
- `4a852ac` — Hardened GDI monochrome cursor & secondary-monitor fallback, LAN-bound WoL broadcast, regression tests (`RegressionAuditTests.cs`) & CI updates.
- `4dd6e65` — Accurate `/api/diagnostics` uptime/streams, preserve streaming sessions in `Sessions.List()`, resilient phone WebSocket.
- `5d8560b` — Detect forced NIC speed/PME, NIC/boot detection fixes, LAN Magic Packet API & Offline/WakeSetup UX fixes.
- `b1a105a` — GDI capture fallback (`GdiCapture.cs`) when DXGI Desktop Duplication stalls or monitor is off.

## Last Verified Baseline Gates
- Idle live benchmark (`docs/benchmark-v1.4.1-idle.json`): **353.63 MB WS / 165.62 MB Private / 2179 Handles / 0.03% CPU** (3 processes; `pcc:desktop` on-demand sleeping; down from 730.49 MB WS baseline).
- WAN / Tailscale diagnostics (`docs/diagnostics-latency-v1.4.1.json`): UDP `true`, UPnP, MTU `1280`, nearest DERP `fra` `39.1 ms`. iOS peer offline (4G/DERP & `Remote1080p30` pending live device).
- `dotnet test src/Pcc.Tests`: passing (includes new Auto-Update, Winget Schedule, and Thermal/Idle Routine trigger tests)
- `npm --prefix web run check` & `build`: 0 errors, 0 warnings
- `tests/*.mjs`: passing
- `go vet ./...; go test ./...` (`src/link`): passing

## Reference Docs
- Roadmap & specs: `docs/ROADMAP.md`
- Architecture map: `docs/PROJECT_CONTEXT.md`
- Open issues & regressions: `docs/KNOWN_ISSUES.md`
- Recent changes: `docs/WORKLOG.md`
- Historical v1.3.0 baseline audit: `docs/PROJECT_STATUS.md`
