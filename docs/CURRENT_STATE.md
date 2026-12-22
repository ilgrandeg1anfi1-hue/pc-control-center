# PC Control Center — Current State

> What is true now, nothing else. History goes to `WORKLOG.md`, plans to `ROADMAP.md`. Keep under 50 lines.

- **Last updated:** 2026-12-22
- **Version in code:** `1.5.0`, branch `release/v1.5.0`, pull request to `main`. It contains 1.4.0 and 1.4.1, never offered as downloads; the latest published release is 1.3.0.
- **Release:** the tag `v1.5.0` makes the workflow publish a draft. The owner signs and publishes it (`installer/sign-release.ps1`), then the pull request is merged: the merge updates the site, whose links need the published release.
- **Next:** the owner tries the desktop page (`ROADMAP.md` #11) on a real iPhone, on 4G and from another PC; then `ROADMAP.md` #12.
- **Backup of the pre-v1.5 desktop:** folder `PCC-DesktopControl-Backup-v1.4.1` next to the repository.

## Desktop Control v1.5
- **Where:** `src/Pcc/Remote/Control/`, `web/src/lib/remote-control/`, `web/src/pages/Desktop.svelte`; tests in `ControlV15Tests.cs`, `InputV15Tests.cs`, `tests/remote-control.test.mjs`, `tests/ui/remote-control.mjs`.
- **Page reworked on 2026-12-22:** trackpad by default and direct touch; portrait, landscape and mouse layouts; editable keys per mode, stored on the device (`rd.keys.*`, catalog in `shortcuts.ts`); the features lost from the old page are back.
- **Pointer:** the trackpad sends positions, not deltas, and ignores the PC's reports while moving, so a slow network does not pull it back. A zoomed view follows it.
- **Direct touch:** phone gestures by default (tap, slide = scroll, hold = right button, hold and move = drag, two fingers = zoom and move the view); Windows' own touch is an option (`nativeTouch`). A zoomed view can be pulled past its edges, so every corner is reachable. Panels close when pulled down.
- **Clipboard:** text copied on the PC is written to this device by itself only after "Copy" was pressed on the page; otherwise it is offered.

## `DESKTOP_CONTROL_AUDIT.md` Critical Defects
- C1–C5 are fixed in code. C5 (leaving `connecting`), the pointer, the exit button and the menus are covered by `tests/ui/remote-control.mjs` against a fake server; none was checked on a phone.

## Last Verified (2026-12-22)
- `pcc-verify --all`, and `remote-control`, `edges`, `mobile` in `tests/ui/` on the fake PC.
- Installed build, idle: no measurable CPU, about 115 MB (service) and 100 MB (user helper) of private memory.
- Never verified: iPhone/Android on the new desktop, native touch on a real PC, 4G through the relay, RAM/CPU outside idle.

## Open Points
- `tests/ui/`: `remote-control`, `doubletap`, `edges`, `mobile`, `mouse` run on a fake PC (`fake-pc.mjs`); `remote`, `latency`, `network`, `rtc`, `soak`, `swdecode`, `motion`, `responsive` pass on a dev server with input dropped by `guardInput` (`pw.mjs`), except `responsive` at 700 px wide (sidebar item cut by the fold, not the desktop page).
- Updated but not run: `extra` (plugs a virtual monitor), `offline` (needs stop/start commands). `tests/e2e/remote-input.mjs` still looks for the pre-1.5 page.
- The public tag `v1.4.0` points to `e4b0c76`, without fix #33.
