# PC Control Center — Current State

> What is true now, nothing else. History goes to `WORKLOG.md`, plans to `ROADMAP.md`. Keep under 50 lines.

- **Last updated:** 2026-12-29
- **Published:** `1.9.0` (2026-12-28, signed by the owner, merged into `main` with #37; the site links to it). 1.7.0 and 1.8.0 came out inside it.
- **Owner's PC:** the signed `1.9.0` (`1361988`) since 2026-12-29 at 16:53: the update from the trial build went through and started again by itself. It came a minute and a half after Windows started, so most likely from the Install button (the automatic one waits for 10 idle minutes).
- **Next:** release 1.9.1 (the owner decides), then 1.10.0. No more passes over the code before 2.0.0.
- **1.9.1, ready on the local branch `release/v1.9.1`, not pushed:** devices signed out by a new password are told (`AuthApi.cs`, `Push.Send`), the text cursor is followed across monitors, and the two restructurings of the architecture decision (`ROADMAP.md` #19): one road for the remote mouse and keyboard, one rule for late answers (`setCache`, `fresh`). The changelog has the rest.
- **1.9.0 on `release/v1.9.0`, with 1.7.0 and 1.8.0 inside, each on its own branch too:** 1.7.0 is the review of Jobs, Agents and Power, remembered devices, Face ID, notifications with the app closed, "tell me when it closes"; 1.8.0 is up to four devices on the remote desktop together, several second screens, trackpad and keyboard only (`tests/ui/several.mjs`); 1.9.0 is the Share page with the folder where files go (`share_dir`, `FolderPicker.svelte`), Android's share menu, a key for an iPhone shortcut, in its address (`ShareKeys.cs`), search by name (`Search.cs`), sequences of keys (`ShareTests.cs`, `tests/ui/share.mjs`). Not tried: Fast Startup, a real sleep and wake, a real Claude session, restoring a network setting, tablets, the share menu of a real Android phone, a real iPhone shortcut.
- **iPhone-like feel (2026-12-25 to 28):** one spring engine (`motion.ts`), panels and menus (`sheet.ts`, `Panel.svelte`, `Menu.svelte`, `touch.ts`), pages that travel (`Shell.svelte`, `pages.ts`), window cards, file viewer, slide to power off, settings in pages (`/settings/<id>`); in the remote desktop the gliding picture, the colours of the app and the drop of glass on every key (`seg` in `motion.ts`). Checked by `tests/ui/gestures.mjs`, `pages.mjs` and part `glass` of `remote-control.mjs`. Never seen to happen: the bar of the sections at the bottom of a phone that disappears.
- **Passes over the code (2026-12-23 to 28, `WORKLOG.md`; details in `.claude/audit/REGISTRO.md`, A1-A173):** the last one, on 2026-12-28, is over: the defects found are corrected, or written there with the reason, and the pages were tried on the real Android phone. Its corrections are in the build on the owner's PC. Not tried on the installed service or a real phone: webcam and desktop closed from the PC, pointer shape position, Wake on LAN undo, pause on the lock screen, a new shutdown over a scheduled one, a real full disk, WebRTC and passkey on Android.
- **Writing with the phone turned (2026-12-27, in 1.9.0):** the view zooms by itself and follows the PC's text cursor (`Caret.cs`, `setWriting` in `controller.ts`, message `typing` → `caret`). Tried by the owner on the iPhone on 2026-12-28, with the installed service: it works as designed. Not tried: an Android phone really turned with its own keyboard up (its height was emulated there).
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
- **Owner's trial (2026-12-24):** call and desktop confirmed on the iPhone; 70 W in use, 59 W while out with Away on.
- **Not confirmed one by one:** WebView2's microphone and camera, the PC ringing. **Never tried:** a real update from one version to the next.

## Last Verified (2026-12-29, 1.9.1)
- `pcc-verify --all`; `pages`, `share`, `gestures`, `mobile`, `now-control`, `mouse`, `doubletap`, `edges`, `call` and every part of `remote-control` in `tests/ui/` on the fake PC. Not on a phone, nor with real input on a PC. For 1.9.0 (2026-12-28) also every page and the corrected defects on the Android phone, against the fake PC.
- Installed build, idle: no measurable CPU, about 115 MB (service) and 100 MB (user helper) of private memory. Never verified: Android on the new desktop, native touch on a real PC, RAM/CPU outside idle.

## Open Points
- `tests/ui/`: `remote-control`, `doubletap`, `edges`, `mobile`, `mouse`, `gestures`, `pages`, `call` (with `PCC_RTC=1`) run on a fake PC (`fake-pc.mjs`); `remote`, `latency`, `network`, `rtc`, `soak`, `swdecode`, `motion`, `responsive` pass on a dev server with input dropped by `guardInput` (`pw.mjs`), except `responsive` at 700 px wide (sidebar item cut by the fold, not the desktop page).
- `extra` and `several` (with `screens`) plug virtual monitors in the real PC for a few seconds: both pass on 2026-12-25. Updated but not run: `offline` (needs stop/start commands). `passkey` signs every other session out: never beside another suite. `tests/e2e/remote-input.mjs` looks for the pre-1.5 page, and since 1.9.1 the messages it sends have no receiver: it can go, or be written again.
