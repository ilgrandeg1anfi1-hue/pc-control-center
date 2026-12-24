# PC Control Center — Permanent Engineering Roadmap

> Source of truth for what comes next. Read `CURRENT_STATE.md` first, then only the section of the version in progress. Update the status here when an item is finished.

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
| 9 | P4 | v2.0.0 | Authenticode Code Signing & Real Hardware Matrix | Backlog |
| 10 | P0 | v1.4.1 | Audit Fixes Review & Stabilization | Ships with v1.5.0 |
| 11 | P1 | v1.5.0 | Desktop Input Rework | Done; confirmed on a real iPhone 2026-12-24 |
| 17 | P1 | v1.5.3 | Automatic Update, Desktop Without Password, Away in Two Levels, "Now" as a Remote, Call | Released 2026-12-23; only the self-update is unproven |
| 12 | P1 | v1.6.0 | Measured Latency & Performance Pass | Planned |
| 13 | P2 | v1.7.0 | The PC Notifies You: Push & Passkey Sign-In | Planned |
| 14 | P2 | v1.8.0 | Phone & PC Connected: Clipboard, Search, Share, Macros | Planned |
| 15 | P3 | v1.9.0 | Understand the PC: Energy, Weekly Summary, Settings Backup | Planned |
| 16 | P1 | v2.0.0 | Final Milestone: Full QA, Polish & Signed Release | Planned |

**Version rules:** one theme per minor version; bug-only fixes ship as patch versions (`x.y.z`). Every commit, push and release needs the owner's approval. The owner approved this plan on 2026-12-22.

---

Details of items 1–8: [`ROADMAP_ARCHIVE.md`](./ROADMAP_ARCHIVE.md).

---

## 9. Authenticode Code Signing & Real Hardware Matrix (Backlog — v2.0.0)

- **Status:** `[ ] Backlog`
- **Target Version:** `2.0.0`
- **Objective:** Complete end-to-end Authenticode signing with a trusted CA certificate (`docs/SIGNING.md`) to eliminate Windows SmartScreen warnings, and execute physical-device QA matrix (real iPhone iOS Safari, Android Chrome on 4G/DERP, dual-monitor placement + Parsec VDD second screen).
- **Problems Solved:** Removes installation friction on Windows 11 Smart App Control and closes the remaining real-hardware verification gaps.
- **Components to Modify:** Release pipeline / offline signing hardware, `docs/SIGNING.md`, `docs/PROJECT_STATUS.md`
- **Estimated Difficulty:** External dependency (CA certificate & physical test devices)

---

## 10. Audit Fixes Review & Stabilization (v1.4.1)

- **Status:** `[x] Code done, not published` — owner's decision of 2026-12-22: it ships with v1.5.0. Still open: the RAM/CPU measurements and the `v1.4.0` tag.
- **Scope:**
  - Split the uncommitted work: v1.4.1 audit fixes here, the desktop rework stays on its own for v1.5.0.
  - Review the audit diff, especially `Auth/`, `Files/` and `Agents/`.
  - Add the missing `temp:` / `idle:` / `winget_updates` controls to `Routines.svelte`.
  - The public tag `v1.4.0` points to `e4b0c76`, which lacks the reboot fix #33: decide with the owner what to do with it.
  - Measure RAM/CPU in the four states (idle, active, paused, remote 1080p30) with `scripts/benchmark-pcc.ps1`; only idle has figures today.
- **Done when:** `pcc-verify --all` passes on the v1.4.1 changes alone, without the new desktop code.

## 11. Desktop Input Rework (v1.5.0)

- **Status:** `[x] Done, confirmed by the owner on a real iPhone (2026-12-24)`
- **Owner's requirements (2026-12-22):** full use of the PC away from home; iPhone, Android, tablets and other people's PCs; trackpad by default plus direct touch; paste from the phone, missing keys, popular shortcuts; a key layout edited like a phone's home screen; layouts that follow the rotation.
- **Decisions:** keys are stored per device and per mode. Another PC still needs Tailscale: opening PCC to the Internet would be a separate security project.
- **Done when:** `pcc-verify` passes and the owner has confirmed it on a real iPhone.

## 17. Before 1.6 (v1.5.3)

- **Status:** `[~] Released 2026-12-23, self-update still to be proven`
- **Owner's decisions (2026-12-23):** updates on for everybody; the remote desktop does not ask for the password; Away goes up by half (30 to 45%) while the app is used; a call is answered by hand.
- **Done when:** an installed PC has updated itself from 1.5.3 to the version after it, the watts at rest and in use are written here, and a call works from a real iPhone on Wi-Fi and 4G. If the call cannot connect there, move its media to `pcc-link`.
- **Results (owner, 2026-12-24):** call and desktop confirmed on the iPhone; 70 W in use, 59 W while out with Away on. The self-update will be proven by the release of 1.6.0: no 1.5.4.

## 12. Measured Latency & Performance Pass (v1.6.0)

- **Status:** `[ ] Planned`
- **Scope:** measure network, capture, encode and decode separately, then fix the slowest stage first. First suspect: the phone was on the DERP relay (`fra`, about 39 ms) instead of a direct path in `docs/LATENCY_OPTIMIZATION_REPORT.md`.
  - In-app guide to a Tailscale Peer Relay when the path is relayed.
  - Test with 2–5% packet loss and 100–300 ms delay. `peer.go` already sends video unordered with a packet lifetime.
  - Recovery after a GPU driver reset without losing the session.
- **Done when:** before/after figures from the same device and network show the gain.

## 13. The PC Notifies You (v1.7.0)

- **Status:** `[ ] Planned`
- **Scope:**
  - Opt-in Web Push with the app closed: agent finished or waiting for permission, high temperature, disk full, routine failed, suspicious sign-in. Encrypted, but delivered through Apple/Google servers: off until enabled. On iPhone the app must be on the Home Screen.
  - "Tell me when it finishes": notification when a chosen program closes (routines already detect `app_exit:`).
  - Passkey sign-in and confirmation (Face ID / fingerprint), password kept as fallback.

## 14. Phone & PC Connected (v1.8.0)

- **Status:** `[ ] Planned`
- **Scope:**
  - Send or fetch clipboard text and links without opening the remote desktop.
  - File search across the PC (today only the open folder is filtered).
  - Share files and links from the phone's share menu (iPhone needs a Shortcut: Safari has no share target for web apps).
  - Desktop macros: saved key sequences started with one tap.

## 15. Understand the PC (v1.9.0)

- **Status:** `[ ] Planned`
- **Scope:**
  - Estimated energy use and cost from the CPU/GPU watts already read; shown as partial, the rest of the PC is not measured.
  - Weekly summary: peak temperatures, shrinking disk space, heaviest programs.
  - Settings backup and restore (routines, actions, preferences), never passwords or tokens.

## 16. Final Milestone (v2.0.0)

- **Status:** `[ ] Planned`
- **Scope:** no new features. Full regression and security review, real-device matrix and code signing (#9), EN/IT and accessibility polish, updated guides.
- **Done when:** no known critical or high defect is open. Signing depends on buying an external certificate.

## Unscheduled Ideas
From the earlier technical roadmap (2026-12-21); the owner decides if and when:
- MCP over Streamable HTTP (loopback only) with per-tool `allow` / `ask` / `deny` and approval from the phone; needs push (#13) first.
- Streaming a single window instead of the whole monitor (Windows Graphics Capture).
- Virtual second screen that adapts to the phone's resolution.
- Windows UI Automation tools for AI agents; needs the approvals above.
- UI consistency pass: spacing, empty/loading/error states, animations.
- WebTransport: isolated experiment only.
- Virtual gamepad for remote play.
