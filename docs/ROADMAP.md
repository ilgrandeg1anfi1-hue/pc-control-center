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
| 17 | P1 | v1.5.3 | Automatic Update, Desktop Without Password, Away in Two Levels, "Now" as a Remote, Call | Released 2026-12-23 |
| 12 | P1 | v1.6.0 | Remote Desktop Rework, Sound, Core & Auth Review | Released 2026-12-25 and installed by the update on the owner's PC |
| 13 | P2 | v1.7.0 | The PC Knows You and Notifies You: Remembered Devices, Passkeys, Push | Ships with 1.9.0 |
| 18 | P2 | v1.8.0 | Several Devices at Once: Viewers, Extra Monitors, Phone as Trackpad | Ships with 1.9.0 |
| 14 | P2 | v1.9.0 | Phone & PC Connected: Clipboard, Search, Share, Macros | Released 2026-12-28 |
| 19 | P2 | v1.9.1 | Architecture Decision (after 1.9.0, at most three restructurings) | Done 2026-12-29: two, ready and not released |
| 15 | P3 | v1.10.0 | Understand the PC: Energy, Weekly Summary, Settings Backup | Planned |
| 16 | P1 | v2.0.0 | Final Milestone: Full QA, Polish & Signed Release | Planned |

**Version rules:** one theme per minor version; bug-only fixes ship as patch versions (`x.y.z`). Each area is reviewed just before something is built on it. The owner approved this order on 2026-12-24: commits and pushes on the work branch need no question, except that a security fix is pushed only with the release that carries it; installs, merges, releases and deletions are always asked.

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

- **Status:** `[~] Released 2026-12-23, the automatic self-update still to be seen`
- **Owner's decisions (2026-12-23):** updates on for everybody; the remote desktop does not ask for the password; Away goes up by half (30 to 45%) while the app is used; a call is answered by hand.
- **Done when:** an installed PC has updated itself from 1.5.3 to the version after it, the watts at rest and in use are written here, and a call works from a real iPhone on Wi-Fi and 4G. If the call cannot connect there, move its media to `pcc-link`.
- **Results (owner, 2026-12-24):** call and desktop confirmed on the iPhone; 70 W in use, 59 W while out with Away on. On 2026-12-29 the installed PC went from a trial build to the signed 1.9.0 by itself, most likely from the Install button: the automatic one, after 10 idle minutes, is still to be seen.

## 12. Remote Desktop Rework, Sound, Core & Auth Review (v1.6.0)

- **Status:** `[~] In progress`
- **Done:** the desktop page, colours, sharpness, long and lossy paths, with figures in `WORKLOG.md`. On the owner's iPhone over 4G the worst moments went from 202 to 143 ms; the median (132 ms) is the network's.
- **Done (2026-12-24):** review of Core and Auth, self-update included.
- **Left:** the PC's sound with the iPhone in silent mode, the only thing that failed in the trial.
- **Not now (owner, 2026-12-24):** opening a router port for a direct path on 4G.

## 13. The PC Knows You and Notifies You (v1.7.0)

- **Status:** `[x] Ready`, ships with 1.9.0
- **Done:** all of the scope below, with a security review in two rounds.
- **Tried by the owner on the iPhone (2026-12-28):** Face ID and notifications with the app closed.
- **Scope:** review of Jobs, Agents and Power first, then:
  - The password once per device: remembered until it is disconnected in Settings. What cannot be undone asks for Face ID or a fingerprint instead of the password.
  - Opt-in Web Push with the app closed: agent finished or waiting for permission, high temperature, disk full, routine failed, suspicious sign-in. Encrypted, but delivered through Apple/Google servers: off until enabled. On iPhone the app must be on the Home Screen.
  - "Tell me when it finishes": notification when a chosen program closes (routines already detect `app_exit:`).
  - Passkey sign-in and confirmation (Face ID / fingerprint), password kept as fallback.

## 18. Several Devices at Once (v1.8.0)

- **Status:** `[x] Ready`, ships with 1.9.0. Tried with browsers on the PC itself, not with real phones and tablets nor in the installed service.
- **Done:**
  - Up to four devices on the remote desktop together: Windows gives a monitor to four processes at most. Measured with three on an RTX 2060 at 1080p: same delay as with one, encoder from 8 to 11%, about 130 MB of memory for each device after the first. The frames went from 29 to 20 a second, with the three browsers on the same PC.
  - Phone and tablet each as an extra monitor of the PC, or the tablet as the screen and the phone as trackpad and keyboard only.
- **Left out:** microphone, speaker and webcam are still kept by one device at a time. To measure again with real devices, over Wi-Fi and 4G.

## 14. Phone & PC Connected (v1.9.0)

- **Status:** `[x] Released` (2026-12-28); the iPhone shortcut and Android's share menu are to be tried on real phones
- **Scope:** review of Apps, Files, Devices and Monitoring first, then:
  - Send or fetch clipboard text and links without opening the remote desktop.
  - File search across the PC (today only the open folder is filtered).
  - Share files and links from the phone's share menu (iPhone needs a Shortcut: Safari has no share target for web apps).
  - Desktop macros: saved key sequences started with one tap.

## 19. Architecture Decision (after v1.9.0)

- **Status:** `[x] Ready` (2026-12-29), ships with 1.9.1
- **Done, two restructurings:**
  - One road for the remote mouse and keyboard: the JSON input from before 1.5, which no page used, is gone with its thread per session. The structures of `SendInput` are in one place (`Input.cs`).
  - One rule for late answers in the web app: `setCache` keeps the newest answer, `fresh` reads a list again when the PC changed it meanwhile.
- **Looked at and left as they are:** a table for the kinds of routine steps (a permission check closed by default is enough), one register for the open streams, the sign-in gate and the scheduler as separate services, `Desktop.svelte` and `controller.ts` in smaller files, the three processes with their proxy, the two job runners, the WebRTC sidecar. None has a defect that a restructuring would remove.

## 15. Understand the PC (v1.10.0)

- **Status:** `[ ] Planned`
- **Scope:**
  - Estimated energy use and cost from the CPU/GPU watts already read; shown as partial, the rest of the PC is not measured.
  - Weekly summary: peak temperatures, shrinking disk space, heaviest programs.
  - Settings backup and restore (routines, actions, preferences), never passwords or tokens.

## 16. Final Milestone (v2.0.0)

- **Status:** `[ ] Planned`
- **Scope:** no new features beyond the owner's requests below. Full regression and security review, real-device matrix and code signing (#9), EN/IT and accessibility polish, updated guides.
- **To do, icon animations:** small interactive animations for the icons, such as those in the desktop mode settings (`SettingsSheet.svelte`): each icon moves a little when its row is used. Today only a few icons react to a press (`app.css`, by `data-i`). Off with reduced motion.
- **To do, simpler logos and icons (owner, 2026-12-31):** keep the ones there are, with less colour and fewer details: the app's logo (`web/public/icon*`), the icons (`Icon.svelte`) and the colours of the sections (`--c-*` in `app.css`).
- **To do, "Now" always in the bottom bar (owner, 2026-12-31):** on a phone it opens only from the Dashboard and from More (`tabs` in `Shell.svelte`). To decide: a sixth tab, or which of the five gives up its place.
- **To do, volume of each app (owner, 2026-12-31):** a panel always in view and in the foreground, with the volume and mute of the PC and of each app that is playing. Today there is only the PC's volume (`/api/u/context/volume` in `Context.cs`, `volumeB` in `Now.svelte`): the volume of the single apps is new work on the PC too. To decide: in view on every page or only in "Now".
- **Done when:** no known critical or high defect is open. Signing depends on buying an external certificate.

## Next Videos

- **Topic (owner, 2026-12-30):** the next videos are not about the remote desktop. They show all the other features, for example files, power, live monitoring, routines, notifications, shared clipboard and search.

## Unscheduled Ideas
From the earlier technical roadmap (2026-12-21); the owner decides if and when:
- MCP over Streamable HTTP (loopback only) with per-tool `allow` / `ask` / `deny` and approval from the phone; needs push (#13) first.
- Streaming a single window instead of the whole monitor (Windows Graphics Capture).
- Virtual second screen that adapts to the phone's resolution.
- Windows UI Automation tools for AI agents; needs the approvals above.
- UI consistency pass: spacing, empty/loading/error states, animations.
- WebTransport: isolated experiment only.
- Virtual gamepad for remote play.
