# PC Control Center — Current State

> What is true now, nothing else. History goes to `WORKLOG.md`, plans to `ROADMAP.md`. Keep under 50 lines.

- **Last updated:** 2026-12-27
- **Published:** `1.6.0` (2026-12-25, signed by the owner, merged into `main` with #36; the site links to it).
- **Owner's PC:** since 2026-12-27 at 16:20 a trial build of 1.9.0 (commit `c479336`, still numbered 1.6.0), put there with `dev-deploy.ps1`; it answers on the PC and over Tailscale. The one before (`72ca6eb`) is kept beside it for going back, the published 1.6.0 is on GitHub. The version of `pcc.exe` says from which commit.
- **Next:** is the PC's sound heard with the iPhone in silent mode (it was not in the trial of 2026-12-24; a silent media element was added since). Then the release of 1.7.0.
- **1.7.0 ready on `release/v1.7.0`, which starts from 1.6.0 (2026-12-25, not released):** review of Jobs, Agents and Power, remembered devices, Face ID, notifications with the app closed, "tell me when it closes" (`WORKLOG.md`). Its release waits for the owner's word. Not tried: a real iPhone (Face ID, notifications through Apple), Fast Startup, a real sleep and wake, a real Claude session, restoring a network setting.
- **1.8.0 ready on `release/v1.8.0`, which starts from 1.7.0 (2026-12-25, not released):** up to four devices on the remote desktop together, several second screens, trackpad and keyboard only (`WORKLOG.md`, `tests/ui/several.mjs`). Its release waits for 1.7.0. Not tried: the installed service (the extra processes run there as the desktop helper does), real phones and tablets.
- **1.7.0 is skipped by the owner's choice (2026-12-25):** its work goes out with 1.8.0; the texts of the two are to be merged before the release.
- **iPhone-like feel on `release/v1.8.0` (2026-12-25, defects found by the owner and others corrected on 2026-12-26; not released, the corrections not tried on a real phone):** one spring engine (`motion.ts`), panels and menus (`sheet.ts`, `Panel.svelte`, `Menu.svelte`, `touch.ts`), pages that travel (`Shell.svelte`, `pages.ts`), window cards, file viewer, slide to power off, settings in pages (`/settings/<id>`). Checked on a fake PC (`tests/ui/gestures.mjs`, `pages.mjs`) and on a dev server (`agents`, `files`, `passkey`, `system`, `phone`, `motion`, `resync`, `english`, `now`, `responsive`, `routines_ux`). Never seen to happen: the bar of the sections at the bottom of a phone that disappears.
- **Bug and security pass and second external audit (2026-12-24):** fixes in the service, helpers and page (`WORKLOG.md`), Go 1.27.5. Not tried on the installed service or a real phone: webcam and desktop closed from the PC, pointer shape position, Wake on LAN undo, a password copied from a real password manager.
- **Tried on a real Android phone over USB (2026-12-26), its defects corrected:** back button, scales and gaps of the Monitor charts, quick command (`WORKLOG.md`). Not tried there: WebRTC, sound heard, passkey.
- **Remote desktop in the look of 1.8.0 (2026-12-27, on `release/v1.8.0`, in the trial build of the owner's PC):** light of the PC's screen behind the glass, gliding picture (`WORKLOG.md`). On `release/v1.9.0`, in that build too: the drop of glass on every key, carried by the finger (`seg` in `motion.ts`, part `glass` of `tests/ui/remote-control.mjs`). Neither tried on a real iPhone.
- **1.9.0 ready on `release/v1.9.0`, which starts from 1.8.0 (2026-12-27, not released):** Share page, Android's share menu, a key for an iPhone shortcut (`ShareKeys.cs`), search by name (`Search.cs`), sequences of keys (`WORKLOG.md`, `ShareTests.cs`, `tests/ui/share.mjs`). Not tried: the share menu of a real Android phone, a real iPhone shortcut, the installed service (there these routes go through the user helper).
- **Bug and security pass on 1.9.0 (2026-12-27, on `release/v1.9.0`, pushed, in the build on the owner's PC):** seventeen defects corrected in two parts (`WORKLOG.md`), every page tried on the real Android phone in both languages, attacks on a throwaway server stopped, no known vulnerability in the libraries. Not tried: a real iPhone, the corrections one by one on the installed service. A third part, on every movement of the remote desktop, corrected fourteen more: committed on the branch, not pushed and not in the build on the owner's PC.
- **Writing with the phone turned (2026-12-27, on `release/v1.9.0`, not pushed, not in that build):** the view zooms by itself and follows the PC's text cursor (`Caret.cs`, `setWriting` in `controller.ts`, message `typing` → `caret`). Not tried: the installed service, a phone really turned with its own keyboard up (its height was emulated on the real phone), an iPhone.
- **Backup of the pre-v1.5 desktop:** folder `PCC-DesktopControl-Backup-v1.4.1` next to the repository.

## Desktop Control v1.5
- **Where:** `src/Pcc/Remote/Control/`, `web/src/lib/remote-control/`, `web/src/pages/Desktop.svelte`; tests in `ControlV15Tests.cs`, `InputV15Tests.cs`, `tests/remote-control.test.mjs`, `tests/ui/remote-control.mjs`.
- **Page reworked again on 2026-12-24 after the owner's list (not released; the owner tried it on the iPhone with a very good result):** left, wheel, right and Drag always in view, then Keyboard, Windows, Actions, Options; turned, the picture is as high as the screen with the keys in the four corners, and exit and mode are in Options. One list of shortcuts for both modes (`rd.keys`), no strip of keys, no choice of connection.
- **Actions** (`exchange.svelte.ts`, `/api/u/files/clipboard`): send files to Download and paste them, get the files selected in Explorer, text both ways, picture of the screen, open a link, dictate, hear the PC. Ctrl+C is pressed by itself only when Explorer or the desktop is in front.
- **Windows:** icon and name of the app only (`WindowApp.cs`), the title when an app has more than one; hold for minimize, maximize, close. `OpenWindows.Focus` now answers 409 when Windows refuses: never tried on a real PC.
- **Pointer:** the trackpad sends positions, not deltas, and ignores the PC's reports while moving, so a slow network does not pull it back. A zoomed view follows it.
- **Direct touch:** phone gestures by default (tap, slide = scroll, hold = right button, hold and move = aim with a lens and click where it is let go, two fingers = zoom and move the view); Drag, Right and Wheel choose what the next touch does; Windows' own touch is an option (`nativeTouch`).
- **View:** stays inside the picture and goes to rest by itself after every gesture, also one cut short; a slide and a pinch are told apart by both fingers together (`two-fingers.ts`).
- **Edges (2026-12-24, not released, not tried on a phone):** nothing covers the picture at 1×; a tap lands where the finger came down; within 3 px of the device's edge it means the PC's last pixel.
- **Dictation (2026-12-24, not released, not tried on a phone):** a microphone key in the keyboard bar and among the keys (`dictation.ts`) writes on the PC what is said, with the browser's own recognition (the audio goes to its maker). An iPhone app on the home screen uses the phone keyboard's microphone instead (WebKit bug 321436).
- **Video (2026-12-24, not released, fine on the owner's iPhone):** right colours on every browser; the frame rate asked for holds on a long path, and losses no longer set off a chain of keyframes (`RateControl.cs`, `Streamer.cs`, `peer.go`, `rtc.ts`; figures in `WORKLOG.md`). A still screen becomes sharp by itself within a second; on a link that proves slow a whole new page takes about a fifth of a second (`RateControl.Page`, `net.page` in the report, KB).
- **PC's sound (2026-12-24, not released, not tried on a phone):** "Hear the PC" and the speaker in Devices show and switch the same state, never two sounds at once; the desktop's own ends with the page. An iPhone in silent mode muted it: the page now says that it plays media (`navigator.audioSession`), except while the microphone is in use (`microphone()` in `audio.ts`: whoever opens one must call it). `link.sound` in the report counts packets received and played.
- **Second screen:** opens in direct touch and keeps its settings apart (`rd.control.extra`). Fixed after 1.5.3, ships with 1.6.0; confirmed on a phone by the owner.
- **Clipboard:** text copied on the PC is written to this device by itself only after "Copy" was pressed on the page; otherwise it is offered.

## `DESKTOP_CONTROL_AUDIT.md` Critical Defects
- C1–C5 are fixed in code. C5 (leaving `connecting`), the pointer, the exit button and the menus are covered by `tests/ui/remote-control.mjs` against a fake server; the owner confirmed the desktop on an iPhone.

## 1.5.3
- **Updates:** on by default, at any hour, PC idle for 10 minutes; a saved choice is kept. A 1.5.0 where the switch was touched keeps its quiet hours (2-6).
- **Password:** desktop, keys and Ctrl+Alt+Del need only the session; writing files still needs the password, and using the desktop no longer unlocks it.
- **Away:** CPU 30/20% (plugged in/battery) at rest with monitoring paused, 45/30% while a page is open on another device or a stream or call is on, back after 2 minutes (`Away.cs`).
- **Now:** one movable layout, a remote for the PC (`tests/ui/now-control.mjs`).
- **Call:** `Calls.cs` + `call.svelte.ts` (`CallsTests.cs`, `tests/ui/call.mjs` with real WebRTC between two pages).
- **External audit of 2026-12-23** (made on a pre-1.4 copy): checked entry by entry, the real ones fixed with small changes (`WORKLOG.md`). Not tried on the installed service: pause on the lock screen, restoring the pages after a cancelled setup, a new shutdown over a scheduled one.
- **Owner's trial (2026-12-24):** call and desktop confirmed on the iPhone; 70 W in use, 59 W while out with Away on.
- **Not confirmed one by one:** WebView2's microphone and camera, the PC ringing. **Never tried:** a real update from one version to the next.

## Last Verified (2026-12-22, version 1.5.0)
- `pcc-verify --all`, and `remote-control`, `edges`, `mobile` in `tests/ui/` on the fake PC. Again on 2026-12-24 on the unreleased work: full C# suite, web, every fake-PC suite, `remote` and `responsive` on a dev server.
- Installed build, idle: no measurable CPU, about 115 MB (service) and 100 MB (user helper) of private memory.
- Never verified: Android on the new desktop, native touch on a real PC, RAM/CPU outside idle.

## Open Points
- `tests/ui/`: `remote-control`, `doubletap`, `edges`, `mobile`, `mouse`, `gestures`, `pages`, `call` (with `PCC_RTC=1`) run on a fake PC (`fake-pc.mjs`); `remote`, `latency`, `network`, `rtc`, `soak`, `swdecode`, `motion`, `responsive` pass on a dev server with input dropped by `guardInput` (`pw.mjs`), except `responsive` at 700 px wide (sidebar item cut by the fold, not the desktop page).
- `extra` and `several` (with `screens`) plug virtual monitors in the real PC for a few seconds: both pass on 2026-12-25. Updated but not run: `offline` (needs stop/start commands). `passkey` signs every other session out: never beside another suite. `tests/e2e/remote-input.mjs` still looks for the pre-1.5 page.
- The public tag `v1.4.0` points to `e4b0c76`, without fix #33.
