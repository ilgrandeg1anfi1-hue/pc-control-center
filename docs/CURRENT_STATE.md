# PC Control Center — Current State

> What is true now, nothing else. History goes to `WORKLOG.md`, plans to `ROADMAP.md`. Keep under 50 lines.

- **Last updated:** 2026-12-23
- **Published:** `1.5.0` (2026-12-22, signed by the owner); it contains 1.4.0 and 1.4.1.
- **In release from `release/v1.5.3`:** `1.5.3` (`ROADMAP.md` #17). The tag builds a draft; the owner signs and publishes it, then the pull request is merged into `main`. A build from before the audit fixes is installed on the owner's PC, one release instead of three by decision of the owner. Version raised everywhere, site included.
- **Next:** signature and merge of 1.5.3, trial on a real iPhone (call, desktop, Away); then `ROADMAP.md` #12. `/security-review` of 2026-12-23: no findings (code reading only).
- **Backup of the pre-v1.5 desktop:** folder `PCC-DesktopControl-Backup-v1.4.1` next to the repository.

## Desktop Control v1.5
- **Where:** `src/Pcc/Remote/Control/`, `web/src/lib/remote-control/`, `web/src/pages/Desktop.svelte`; tests in `ControlV15Tests.cs`, `InputV15Tests.cs`, `tests/remote-control.test.mjs`, `tests/ui/remote-control.mjs`.
- **Page reworked on 2026-12-22:** trackpad by default and direct touch; portrait, landscape and mouse layouts; editable keys per mode, stored on the device (`rd.keys.*`, catalog in `shortcuts.ts`); the features lost from the old page are back.
- **Pointer:** the trackpad sends positions, not deltas, and ignores the PC's reports while moving, so a slow network does not pull it back. A zoomed view follows it.
- **Direct touch:** phone gestures by default (tap, slide = scroll, hold = right button, hold and move = drag, two fingers = zoom and move the view); Windows' own touch is an option (`nativeTouch`). A zoomed view can be pulled past its edges, so every corner is reachable. Panels close when pulled down.
- **Second screen:** opens in direct touch and keeps its settings apart (`rd.control.extra`). Fixed after 1.5.3, not released; not tried on a phone.
- **Clipboard:** text copied on the PC is written to this device by itself only after "Copy" was pressed on the page; otherwise it is offered.

## `DESKTOP_CONTROL_AUDIT.md` Critical Defects
- C1–C5 are fixed in code. C5 (leaving `connecting`), the pointer, the exit button and the menus are covered by `tests/ui/remote-control.mjs` against a fake server; none was checked on a phone.

## 1.5.3
- **Updates:** on by default, at any hour, PC idle for 10 minutes; a saved choice is kept. A 1.5.0 where the switch was touched keeps its quiet hours (2-6).
- **Password:** desktop, keys and Ctrl+Alt+Del need only the session; writing files still needs the password, and using the desktop no longer unlocks it.
- **Away:** CPU 30/20% (plugged in/battery) at rest with monitoring paused, 45/30% while a page is open on another device or a stream or call is on, back after 2 minutes (`Away.cs`).
- **Now:** one movable layout, a remote for the PC (`tests/ui/now-control.mjs`).
- **Call:** `Calls.cs` + `call.svelte.ts` (`CallsTests.cs`, `tests/ui/call.mjs` with real WebRTC between two pages).
- **External audit of 2026-12-23** (made on a pre-1.4 copy): checked entry by entry, the real ones fixed with small changes (`WORKLOG.md`). Not tried on the installed service: pause on the lock screen, restoring the pages after a cancelled setup, a new shutdown over a scheduled one.
- **Never tried:** a real update from one version to the next, watts saved by Away, WebView2's microphone and camera, the PC ringing, a call from an iPhone or over 4G.

## Last Verified (2026-12-22, version 1.5.0)
- `pcc-verify --all`, and `remote-control`, `edges`, `mobile` in `tests/ui/` on the fake PC.
- Installed build, idle: no measurable CPU, about 115 MB (service) and 100 MB (user helper) of private memory.
- Never verified: iPhone/Android on the new desktop, native touch on a real PC, 4G through the relay, RAM/CPU outside idle.

## Open Points
- `tests/ui/`: `remote-control`, `doubletap`, `edges`, `mobile`, `mouse` run on a fake PC (`fake-pc.mjs`); `remote`, `latency`, `network`, `rtc`, `soak`, `swdecode`, `motion`, `responsive` pass on a dev server with input dropped by `guardInput` (`pw.mjs`), except `responsive` at 700 px wide (sidebar item cut by the fold, not the desktop page).
- Updated but not run: `extra` (plugs a virtual monitor), `offline` (needs stop/start commands). `tests/e2e/remote-input.mjs` still looks for the pre-1.5 page.
- The public tag `v1.4.0` points to `e4b0c76`, without fix #33.
