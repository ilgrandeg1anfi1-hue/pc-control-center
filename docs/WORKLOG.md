# PC Control Center — Worklog

> Reverse-chronological, compact log (3–5 bullets per session). No raw diffs or verbose transcripts.

## 2027-01-01 — 1.9.1 reviewed and numbered (not released)
- Review of everything since 1.9.0. Security: nothing found. Code: seven defects, all corrected: a routine told to close a Store app would have closed them all (`ApplicationFrameHost`), and web apps and prompts were offered under the name of their launcher (`Launcher.Hosts`); notices covered "Paste here"; the countdown of a shutdown stood still while paused; Windows Update said "Loading…" for good after a first failure; a lock after a restart hid the restart from the question; a phone signed out by a new password was not told when the first try failed (`Push.Deliver`).
- Each has a test that failed before (`bar`, `countdown`, `unanswered`, `question`, `hosts` in `pages.mjs`, `PushTests`, `ContextTests`). `pcc-verify` passed in all its parts. Version and date are 1.9.1 in the app, web package, changelogs, site and issue template.

## 2026-12-31 — 1.9.1: the row of open windows on an iPhone (not released)
- Reported by the owner: in Apps > Open the cards past the edge could not be reached. The row had `pointer-events: none` (so that the room above it, for a card flying away, let touches through), and an iPhone does not scroll such a row, not even from its cards (WebKit 183870). The room is now there only while a card is lifted (`.deck.lift`, `WindowCards.svelte`).
- Checked in `gestures.mjs things` on Edge, where the row scrolled before too: only the owner's iPhone can tell that the cause was this one.

## 2026-12-31 — 1.9.1: the 184 numbered defects of the interface (not released)
- Asked for by the owner, who saw each one in a picture: all corrected, those of taste too. New shared pieces: `Failed.svelte` (an error with Retry), `AppPick.svelte` (one app of the PC, with its own search), `notes.ts` (notes of a release, in the language of the app), `decode.ts` (text files not in UTF-8), `routines.ts`, `fades` in `motion.ts`. On the PC: `StartApp.Process`, `Winget.Install` and `/api/u/display/extra/install` (password asked).
- `release.yml` adds `CHANGELOG.it.md` to the notes, under "## Italiano": each version needs its section there too.
- Found while checking: a notice after a question came out of the top and then jumped down (a closing panel is `inert`: it no longer counts); on an iPhone a full panel with the keyboard went under the clock; the quick command ignored the keyboard on a tablet.
- Checked: `pcc-verify --all`, `sweep`, `gestures`, `pages`, `mobile`, `edges`, `mouse`, `share`, `now-control`, `call` (`PCC_RTC=1`), `remote-control` on the fake PC; a picture of every case on Edge, those of the phone on WebKit too; whole pages on 8 devices, light and dark, in both languages. `agents`, `routines_ux`, `v13_ux`, `camera` and `phone` follow the new words but need the dev server: not run.

## 2026-12-31 — 1.9.1: things that left their place (not released)
- Asked for by the owner. The tab bar has one size and one place. The owner then saw it vanish on the phone when the page is scrolled too far: pages no longer give at their ends (`overscroll-behavior: none` in `app.css`), since on an iPhone what is fixed follows them, and a compensation for iOS 26 (WebKit 297779) is gone, because it could push the bar off the screen. From the window cards the page scrolls first; a card is lifted only at the end of the page, after 40 px, and closes at 60% of its height; `EnumWindows` goes front to back, so each tap shuffled them: they now keep their order.
- Panels no longer rise above their place, the page does not scroll under an open menu, a drag must be straighter (`STRAIGHT` in `motion.ts`), a block pressed near the edge while arranging does not run away.
- Checked in `gestures.mjs` (`scroll`, `panels`, `things`, `places`, `layers`) and `pages.mjs` (`apps`) on the fake PC. The bounce of an iPhone cannot be reproduced here: the owner tries it.
- The owner then saw the bar go up on short pages of the iPhone, with an empty strip under it: from the home screen the app is shorter than the screen by the status bar while the page is no taller than that (frappe/frappe-ui#1284). `html` now has a `min-height` in `app.css`, only for the installed app.
- `tests/ui/sweep.mjs` (new) opens 33 pages and 23 panels, menus and questions on 8 devices (phones, one turned, tablets), with the keyboard up and the phone turned; an iPhone's shorter app is imitated. It found: the last rows of a full panel squeezed out of reach (`grid-auto-rows` in `Panel.svelte`), the routine editor wider than its panel on phones up to 360 px, the side bar 2 px off at the end of a page (`Shell.svelte`), a block of the Dashboard too wide at 320 px. It passes on Edge and WebKit, and fails when four things are broken on purpose; `gestures`, `pages`, `remote-control` and `pcc-verify` pass. Not tried: a real iPhone, not installed yet.

## 2026-12-29 — 1.9.1: two promised fixes and the architecture decision (not released)
- A new password or two-step verification tells the devices it signs out (the notice is sent before their session goes); the text cursor is followed on the new monitor too. `CameraTests` failed on GitHub because a picture took 972 ms on a busy machine: it now runs alone.
- Architecture, with a second opinion from Gemini: two restructurings out of six candidates. The JSON input from before 1.5 is gone (about 250 lines, one thread per session); late answers follow one rule in `cache.ts` and `api.ts` instead of a guard on each page.
- Found on the way: a slow save closed the action being written after it, the volume jumped back when moved at once, a moment offline stopped following Windows Update, text could be lost right after a UAC prompt. Group `late` of `tests/ui/pages.mjs` fails without the fixes.

## 2026-12-28 — 1.9.0 released
- Signed and published by the owner; signature, checksums and build provenance checked again, #37 merged into `main`, the site links to the new installer.
- `CameraTests.Programs_see_the_waiting_picture_then_the_phone` failed once on GitHub, then passed in the later runs, the one of the tag too: cause not looked for.
- Still to see: the automatic update on the owner's PC.

## 2026-12-28 — 1.9.0 prepared for its signature
- Version and date 1.9.0 in the app, web package, changelog, site and issue template. `pcc-verify --all` passed on the code before the change of number.
- The same code, still numbered 1.6.0, went on the owner's PC first, so that the signed release is a real automatic update there too.

## 2026-12-28 — After the owner's trials on the iPhone: back, speed, and Share again (1.9.0, not released)
- A swipe goes back from the remote desktop and the webcam too, from anywhere but the touchpad, the mouse keys and the picture when it is touched directly, zoomed or dragged on (`free` in `Desktop.svelte`, `data-own` and `data-free` for `motion.ts`). Pages and panels take about a fifth less to open and close. Chosen files are in sight at once, also while the phone is still preparing them (`pick` in `exchange.svelte.ts`).
- Share: the folder of the PC where files go is chosen by opening folders and kept on the PC (`share_dir`); the iPhone's shortcut follows it, and falls back to Download when the folder is not there. The shortcut needs one address, with the key inside, instead of address and header; a file alone as the body and any name of the fields are accepted; the page says when it last reached the PC, and a notification says what did not arrive. The names of Apple's buttons in the Italian steps were wrong: corrected from Apple's guide for iOS 26.
- Found while reading it again: forty files at once covered the page; files sent before the page knew the chosen folder went to Download. Tried on the real Android phone with its own swipes, against the fake PC. Not tried: an iPhone, the real shortcut, the installed service.

## 2026-12-28 — Last hunt for defects before 1.9.0, by three (not released)
- Two agents (one on the service, one on the real Android phone over USB and on Edge) and Antigravity (read-only) went over what is new since 1.6.0. About forty reports; the real ones are corrected, each with a check where one is possible.
- The ones that mattered: a request held back half way still went through after a sign-out, a block or the five minutes of the password (the gate now reads the body first, then looks again); with the disk full or the database busy, timed routines stopped until the next start of the service and no alert reached the phone; a long "wait" step let the PC sleep; routines "at start" ran although deleted, or twice; a second screen that failed showed the main monitor; the last-hour chart stood still while a value did.
- In the pages: "Exit" from the remote desktop and the webcam goes back, so the phone's back button no longer opens them again; a notification tapped closes what is open over the page; the PC search ran twice; the panel of a job could show another one, or lose and repeat lines while it opened; two quick taps on "Pause" paused PCC with no end; a routine slow to save closed the editor of another one; the PC's errors were in English in the Italian interface (`told` in `i18n.ts`, now checked by `i18n.test.mjs`). The Dashboard no longer shows the notice about HWiNFO, by the owner's choice.
- Not tried: a real full disk, sleep and Fast Startup, the virtual monitor, a real Claude session, the installed service. Two tests failed only beside the others (power requests, real sound): they now run alone. Details in `.claude/audit/REGISTRO.md` (A141-A173).

## 2026-12-28 — Getting 1.9.0 ready for its release (not released)
- Debug stops here: one release, 1.9.0, carries 1.7.0 and 1.8.0 too. `pcc-verify --all` passed with the corrections of the fourth pass.
- `DesktopsTests` had failed once on GitHub with code that had passed just before: it gave a process half a second to end. It now waits for it, and still fails if it never ends.
- The remote desktop is as blue as the app, asked for by the owner: a layer coloured by the video (`ScreenLight.svelte`, removed) made it grey whenever the PC showed a dark window. The room of the app stays in view, and touchpad and mouse keys carry its tone (`--tint` in `Desktop.svelte`), in both themes.
- Tried by the owner on the iPhone: still dark, and the picture a blur nobody could read. Dark because a grey screen gave the app a grey tone: it is now blue (`lively` in `ambient.svelte.ts`), and so are ground and glass of the desktop. The blur most likely because Safari draws a canvas at its size on the page and then enlarges it, up to nine times with the phone turned and its keyboard up: the picture is now laid out with all its pixels (`full` in `Desktop.svelte`). Not reproduced on WebKit for Windows; with the new build the owner found the iPhone fine, and chose not to publish for now.

## 2026-12-27 — Fourth bug + security pass on 1.9.0, with an outside review (not released)
- A read-only review of the not-yet-released code by Antigravity (Gemini, `agy` CLI) ran beside a check by hand: 15 reports, 9 real and fixed, 6 left as out-of-scope or the owner's call. Gate attacks hand-written against a throwaway server (Host/Origin spoofing, forwarded-for, path tricks, request smuggling, cross-site WebSocket) all stopped. The phone ran clean on every page and on the remote desktop with real touches.
- The one that mattered: a request whose body was held back until after its session was revoked or the password changed could still create agent tokens, routines or custom actions, because the confirm filter trusted an in-memory flag; now it re-reads the session from the store. Also: a hostile foreground window could crash the SYSTEM desktop helper through the caret reader; a page could send a background cross-site POST to `/share`; a read-scope agent token could read custom-action output; and four remote-desktop gesture/transform glitches (zoom divide-by-zero, a brushed third finger, a 3-finger swipe with a button held, a stray move after blur).
- A test each (`ConfirmRevalidationTests` with fail-first checked, `AgentControlTests`, `remote-control.test.mjs`, `sw.test.mjs`); `pcc-verify` passed with the full C# suite. Details in `.claude/audit/REGISTRO.md` (A132-A140). Not pushed, not in the build on the owner's PC.

## 2026-12-27 — Writing on the remote desktop with the phone turned (1.9.0, not released)
- With the phone's keyboard up the picture was a strip about 100 px high and a line of the PC's text 2 px. Now the view comes close (a line is 17 px), follows the text cursor and goes back when the keyboard closes; a zoom chosen by hand stays. The most zoom is now five times the width of the view, not of the picture.
- `Caret.cs` finds the text cursor while the page asks: Windows' own caret, the accessible one (Chrome, Edge), UI Automation (Windows Terminal). Only its place leaves the PC. Where a program does not say, the view stays on the pointer or the last tap.
- Tried: `CaretTests` and Edge on a desktop nobody sees, part `typing` of `tests/ui/remote-control.mjs` on Edge and WebKit, the real phone with an emulated height. The part `phone` failed now and then because its finger slowed down on a busy PC: corrected in the test.

## 2026-12-27 — Every movement of the remote desktop, one by one (1.9.0, not released)
- Every sequence of six finger events (eleven contexts) and of four keyboard actions through the real engine, then 31 gestures in twelve contexts and eleven gestures broken off in six ways on the real Android phone. Fourteen defects corrected; Antigravity looked in parallel and found six of them on its own.
- The ones that were felt: a mouse key held with one hand was let go by a tap of the other; right clicks from a finger that only came or went; the pointer dead after a long press; keys deaf while another finger is on the page; two fingers threw the page at half their speed, so it often did not go on; a tap that stops the scroll also clicked. The file manager now refuses the service's folder too, for a PC with UAC off.
- Part `hands` of `tests/ui/remote-control.mjs` (two hands, real touches) and seven tests in `tests/remote-control.test.mjs`. The suites pass on Edge and WebKit. Not tried: a real iPhone, this build on the owner's PC.

## 2026-12-27 — Bug and security pass on 1.9.0, second part (not released)
- The unreleased code read again with fresh eyes: no security defect found. Four corrected in the pages: three lists stopped the whole page when the PC named the same thing twice (an event already read and then pushed on Now, a program winget lists once per installed version, two Windows folders moved to the same place in Files); a routine's panel could show the output of a user job with the same number.
- Part `twice` in `tests/ui/pages.mjs`, each case failing before. `shell`, `v13_ux`, `taps`, `fullscreen`, `camera` (its selector was out of date) and five minutes of `soak` pass on a throwaway server.

## 2026-12-27 — Bug and security pass on 1.9.0 (not released)
- Work that could be lost: "Close an app" ended a program that was asking to save after 10 s (since the review of the apps); now it stays open and the step says so. A routine saved for a time just gone by started when the service restarted, also one that shuts the PC down: when it was changed is now in the database.
- Notifications: a disk full again after a restart is told again; a page that answers at once counts as open. Pages: events of an agent lost while its list arrived, a search result in the folder already open, an app that stayed in the list after its removal, the text of remote power-on in Italian, lost spaces. A webcam that hangs no longer keeps the next viewer waiting.
- Each with a test that failed before. Every page tried on the real Android phone, in both languages; attacks on a throwaway server (no session, another site, keys and tokens beyond their scope, forged paths) stopped; no known vulnerability in npm, NuGet and Go packages. Full C# suite and the suites of the touched pages pass; pages do not leak memory. Not tried: a real iPhone, the installed service.

## 2026-12-27 — The drop of glass on every key of the remote desktop (1.9.0, not released)
- Asked for by the owner: it was only on two selectors. `seg` in `motion.ts` now also serves groups of keys (`use:seg={'pick' | 'press'}`), in rows, columns and grids: the glass rises as the finger lands, follows it, and the key it is let go on gets the click, in the `touchend`, where iOS still opens its keyboard. Keys that act at the touch (`data-hold`: the mouse with the trackpad, a key that is repeating) keep the finger: the glass only leans.
- Found on the way: in the whole app the carried glass was up to 14 px further on than the finger (`scale` enlarged its `translateX` too); its place is now in `translate`. With a layer of its own it no longer halves the frames of the Android phone while the PC's picture arrives (33 to 17 ms a frame).
- Part `glass` in `tests/ui/remote-control.mjs`, a tighter limit in `gestures.mjs` (`carry`); both suites pass, `remote-control` also on WebKit. Tried on the Android phone, with Android's own touches too. Not tried: a real iPhone.

## 2026-12-27 — Phone and PC connected (1.9.0, not released)
- Page `/share` over two new routes: `/api/u/clipboard` (text, private marks respected) and `/api/u/files/share` (a form with files or text). The second is the only one a share key opens: one per Tailscale device, made with the password, gone with the device.
- Android's share sheet posts to `/share`, answered by the service worker alone; the page takes it once and waits for a tap.
- Search: breadth first, links not followed, PCC's own data left out, one line of JSON per result, at most 200 results or a minute. On the owner's PC a name that does not exist takes 11.5 s over all the disks, hidden folders left out.
- `ShareTests` and `tests/ui/share.mjs`; `pages`, `gestures` and `remote-control` pass again on the fake PC. Not tried: real phones, the installed service.

## 2026-12-27 — The look of 1.8.0 on the remote desktop too (1.8.0, not released)
- The page was the one left behind. Now the PC's screen lights the room behind its controls (`ScreenLight.svelte`); upright, the picture glides to its place when the mode changes or the keyboard opens; a drop of glass goes to the chosen mouse key and can be carried there; the touchpad lights up under the finger; bars, keys and notices also leave gently; a lost connection blurs the last picture.
- Measured on the Android phone with a real H.264 stream: the first version of the light stopped the page for 50-160 ms at every change (pixels read back, gradients as wide as the page drawn again). Made in the graphics card alone it takes 2 ms four times a second, and no frame is lost to it. That phone's graphics card is three quarters busy with the video alone.
- Found on the way, there since 1.5.0: while the page gave no frames, a finger that moved or tapped could end in a right click on the PC. The time the page is stuck no longer counts as holding still (`controller.ts`, `tests/remote-control.test.mjs`). The header no longer goes past the edge while connecting.
- `remote-control` (Edge and WebKit), `edges`, `mobile`, `mouse`, `doubletap`, `gestures`, `pages` pass on the fake PC. Not tried: a real iPhone, a phone really turned (seen in Edge).

## 2026-12-26 — First trial on a real Android phone, and what it found (1.8.0, not released)
- Android 13, Chrome 159, driven over USB (adb and DevTools), every change to the PC held back: all the pages in both languages, the settings, panels, the phone turned, the PC not answering, the remote desktop with real touches, zoom, right button and typing (accents too) into a test window: exact to the pixel.
- Corrected, and tried again there: the back button closes what is on top before it changes page (`trap.ts`, `CloseWatcher`; in Safari what is open closes when the page changes); in Monitor the scale is no longer cut (160 Mbit/s read 60), a temperature the PC does not give has no scale, a line stops where nothing was recorded, disk writes have a colour of their own; quick command keeps to its panel; the labels on the live preview have no blur, which cost the phone frames while scrolling the Dashboard.
- Groups `back` and `charts` in `tests/ui/gestures.mjs`; `gestures`, `pages` and `pcc-verify` pass. Not tried: WebRTC (over USB it is the WebSocket), whether the PC's sound is heard, passkey, a real iPhone. The blur of the tab bar still costs a few frames there.

## 2026-12-26 — What the restyle broke, and the review of Files, Apps, Devices, Monitoring (1.8.0, not released, no real phone yet)
- Selectors dragged with a finger: the browser took the finger, because it was told too late (`touch-action` set at the touch). A held button, a menu opened by a long press, a page pulled aside while its content is redrawn: each had a real defect, now in `tests/ui/gestures.mjs` and `pages.mjs`.
- Heavy at every frame: sparklines, light of the room, a folder of 1000 files (worst frame from 1.8 to 0.3 s with the processor slowed 4 times).
- Service: a name ending with a dot or a space acted on another file; ending Explorer ended every program opened from the Start menu; the GPU load stayed the last one seen; a winget error looked like "up to date".
- The suites that press what acts on the real PC are now guarded (`guardPc`, `guardInput` in `tests/ui/pw.mjs`), and up to date with the new pages.

## 2026-12-25 — The feel of an iPhone (1.8.0, not released, no real phone yet)
- One home-made spring behind pages, panels, menus, selectors, rows and notices (`motion.ts`, `sheet.ts`, `touch.ts`): it takes the finger's speed and can be caught half way. No new dependency, nothing changed in the service.
- Open windows as cards, file viewer out of the thumbnail, slide to power off, blocks that jiggle while being moved; Settings split in pages (`/settings/<id>`) whose controls save by themselves.
- On the fake PC: `tests/ui/gestures.mjs`, no sideways overflow on 24 pages in 4 formats, median 60 frames a second also with the processor slowed 4 times. The dot of the sparklines, there from before, is what the Dashboard costs at rest.

## 2026-12-25 — Release 1.6.0
- Signed by the owner and public; signature, checksum and provenance checked again with the key 1.5.3 has. #36 merged, site published.
- The two features pages of the site still offered 1.5.3: corrected in the same pull request. They hold the version too, at every release.
- The owner's PC went from 1.5.3 to 1.6.0 with the update (21:17), service and page up again.

## 2026-12-25 — Several devices at once (1.8.0, not released, no real phone or tablet yet)
- Each device after the first has its own `pcc desktop` process (`Desktops.cs`), four in all; leaving, pausing and closing from the PC work for every one. A phone can be a trackpad and keyboard only: no picture is captured for it, and its moves go as steps, across all the monitors.
- Two second screens together showed two real defects: Windows hands the name of a monitor that has gone to another one, and puts every virtual monitor back to its default size when one comes or goes. Ours is now found by the driver's index.
- A second screen vanished by itself once, and the page went on with the main monitor: it is now plugged in again (`extra.mjs` takes it away on purpose).
- Code review, five fixes: the page says when a second screen cannot come back, instead of a still picture; a monitor left by a crashed process is removed (`several.mjs`); a desktop process that dies at once is not started at every attempt; the trackpad has the same speed on a scaled display, and a late step no longer moves the pointer after a click.

## 2026-12-25 — Remembered devices, Face ID and notifications (1.7.0, not released, no real phone yet)
- Sign-in: "Remember this device" and WebAuthn with .NET alone (`Passkeys.cs`), checked against the official test vector and what Edge's virtual authenticator sends. A key belongs to a Tailscale device, never to the PC itself.
- Security review in two rounds. The first found three ways to come back after being signed out: a key added on the PC's own node, a request held back until after the disconnection, sessions opened before two-step verification was turned on. The second found a sign-in that could outlive a password reset, and a device able to break the list it is disconnected from. Fixed, each with a test.
- Code review of the whole version: seven problems fixed. The worst: after a Fast Startup, the update itself would have looked like a restart of the PC, ending Away and the block of remote access. Also notifications lost when a phone drops off the network, and security alerts that a busy program could silence.
- Notifications with the app closed (`Push.cs`, with .NET alone, checked against the example of RFC 8291) and "tell me when it closes" (`Watch.cs`). Only the four browser makers' services are contacted; the tests use a fake one, so nothing has gone through the real ones yet.
- The sentences of the event log keep their values apart (`EventText`): the list and the notifications are translated, and `i18n.test.mjs` finds the ones that are not.

## 2026-12-25 — Review of Jobs, Agents and Power (1.7.0, not released)
- Routines: temperature triggers never started with no page open, "PC idle" started right after a wake or a save, a routine saved just after its time ran at once. All three seen on the old build and gone on the new one, except the wake (unit test only).
- The PC stays awake during jobs, a working Claude session, file transfers and remote desktop (`KeepAwake`). A start with Fast Startup counts as a start (`Boot`; not tried, this PC does not use it).
- Agents: `power_action` previews whatever the case of the action, an ended Claude session needs the password, its cost is counted once. Power: "Restore" for the network settings changed from the page.

## 2026-12-24 — Review of Core and Auth, self-update included, and 1.6.0 prepared
- Updates: a stalled download hung for ever, a failed check waited 24 h, a version that does not start was tried every 6 h for ever; an update now waits for files and pages in use, and open pages load the new version (tried by swapping two versions under an open page).
- Installer: a PC turned off halfway left the service disabled; a silent update went on without a backup; sleep during the setup; camera service stopped during calls. New steps in `test-install.ps1`, passed on a clean runner (1.5.3 over 1.5.3).
- Auth: signing out stops files on their way, recovery codes work without a readable secret, long uploads and typing in a terminal keep the session (5-minute limit: closed at 325 s before, alive at 424 s now).
- Code review of everything since 1.5.3: a hold with a finger that had slipped by 5-10 px gave a left click, and copying the folder above PCC's own data got around its protection. Both fixed with a test. Full checks and the fake-PC suites pass (`edges` and `mobile` failed once with nine browsers open together, and pass alone).
- Owner's trial on the iPhone: everything works except the sound in silent mode. Added the known way around it, a silent media element played with the PC's sound (`audio.ts`); seen playing in Edge, still to be confirmed on the iPhone.

## 2026-12-24 — The PC's sound on the iPhone, and one switch for it (1.6.0, no real phone yet)
- The owner heard nothing on the iPhone. Two causes found in the code, neither tried on a phone: silent mode mutes a page that does not say it plays media, and the sound was started after a wait, when iOS may no longer count it as a tap.
- "Hear the PC" on the desktop and the speaker in Devices did not know of each other: both on meant the sound twice, out of step. Each now shows the other's state and turns it off; the connection report says where the sound stops.
- New order of the roadmap agreed with the owner: 1.6.0 right after the review of Core and Auth, several devices at once in 1.8.0.

## 2026-12-24 — Remote desktop, from the PC to the screen (1.6.0, no real phone yet)
- Colours were wrong everywhere: the driver wrote 0-255 and browsers read 16-235, so the light grey of a window came out white and the dark one almost black.
- Far away or with losses: 4 frames on their way for everyone (23 fps at 130 ms, now 30 and 60 as asked); a longer path taken for a queue, which put the bitrate at its minimum for 10 s; a page change over 512 KB, or a loss next to a keyframe, that made each keyframe ask for the next. In Edge through the real sidecar: High at 100 ms 29 → 60 fps; at 200 ms with 1% loss 10 → 17 fps, longest freeze 1.4 → 0.4 s.
- Text stayed blurred on a still screen, at home too, and each page more than the one before: the encoder counts bits per frame, and a still screen has none. After a large change the same picture is now encoded again for a second (23-36 dB for good → 51-58 at once).
- With it, on a slow link: a page of 500 KB is limited to a fifth of a second (first picture 0.6-1.0 → 0.3 s at 5 Mbit/s, sharp within a second), and a large page no longer takes 30% off the bitrate.
- Also: turning the sound on no longer rebuilds the stream (a quarter of a second frozen), the hardware encoder is tried again after a failure, captures follow the screen's refresh (picture 8 → 2 ms old at 60 fps), the PC's sound starts again after a call or a locked phone (untested on iOS).

## 2026-12-24 — Remote desktop reworked after the owner's list (1.6.0, no real phone yet)
- Page: mouse keys and Drag always in view, one bar (Keyboard, Windows, Actions, Options), keys in the corners when turned, aiming with a lens in direct touch, windows by app icon and name, files both ways, new glass icons and motion. The choice of connection and the strip of keys are gone.
- Zoom, each with its test: a two-finger slide was read as a pinch because the moves arrive one finger at a time, or when the phone stutters; the view left the picture by up to 35%, jumped, and stayed shrunk when a call or a turn cut the gesture short.
- Found on the way: a second finger more than 180 ms late became a right click; a tap on a notice closed the phone's keyboard; keys pressed with no connection stayed lit; a text over 100,000 characters was cut without a word; bringing a window to the front said done when Windows had refused; the report was empty just after a reconnection.
- Owner's iPhone on 4G through the DERP relay in Frankfurt, 120 samples: full frame 133 ms (p95 202), of which PC and phone 24; the network takes about 80%. Only a direct path can change that.

## 2026-12-24 — Connection report and automatic transport (1.6.0, installed on the owner's PC)
- Capture, encoding, decoding and the time held back by the viewer now have p50/p95 over the last 2 minutes in "Copy connection report"; before, only the last second.
- Baseline on the PC itself (1080p, NVENC, headless Edge): capture 6 ms, encoding 6 ms, full frame 12 ms at 60 fps; 9, 9 and 14 ms at 30 fps.
- Automatic left WebRTC for 5 minutes when the whole path slowed down (6 → 90 ms on both links): 20 heartbeats are 10 s on WebRTC and 20 s on the WebSocket. The gap must now last 10 s; the test fails on the old code.
- The report starts again with every connection (a move from Wi-Fi to 4G mixed the two) and carries the Tailscale path with the statistics closed.
- Owner's iPhone, 1080p at 30 fps: full frame 31 ms on Wi-Fi, about 135 ms on 4G, where the PC takes 12 and the network about 115. The 4G figure is one second only: to be repeated.

## 2026-12-24 — Second external audit, checked entry by entry
- Fixed, each with a test that failed before unless noted: transcripts of terminals and agents readable without the password and by `read` tokens; PCC's own data open to the file manager, and protected folders checked on the parent only; a routine that deletes files run by a `control` token; passwords copied from a password manager sent to the viewer; a `//host` link on the offline page; an old 2FA secret left readable by the whole PC. Without a test: Claude's `WebFetch` now asks, the MCP container no longer runs as root.
- Left as they are: what the owner decided (desktop without the password, a device Tailscale cannot identify is accepted), what needs a paid certificate, and hardening against programs that already run as the user.

## 2026-12-24 — Bug and security pass
- Security: an empty `setup-code.txt` accepted an empty code; "Close from the PC" and Pause lost their message in the service's proxy and in `Webcam.cs`, so the page could reopen the screen or the camera by itself; "Now" asks before a dangerous routine; Go 1.27.5 (GO-2026-7038).
- Service: a timed routine missed once never ran again; alerts never fired with no page open; an error in the update loop could stop the service; an upload that replaces a file could lose both copies; terminal deadlock before Windows 11 24H2; Wake on LAN undo value saved before the change; a routine ended by an unexpected error was saved as done.
- Page: wheel dead over WebRTC after 32768 moves, keys and buttons left down after a rotation, a transport switch or a panel, a bar key repeating forever, a call answered while the caller reconnects, pointer drawn off by its hotspot, dictation off after one network error.
- Full C# suite, web, Go, `remote-control` (new `held` part) and `call` (new case) pass on the fake PC.

## 2026-12-24 — Dictation on the remote desktop (not installed)
- One recognition per sentence, written once at its end; stuck, denied and unsupported cases have their own message. Tested with a fake recognition on Edge and WebKit, never with a real voice.
- The hidden keyboard field is emptied 5 s after the last text instead of at once, so the phone keyboard's dictation can rewrite it. Long notices no longer push their buttons off the screen.

## 2026-12-24 — Direct touch: edges and precision, key icons (not installed)
- In landscape the bars covered the picture's corners, and Chromium handed a touch near a button to that button: the picture now sits between the bars and has its own click listener (`ownTouches` in `Desktop.svelte`, do not remove).
- A tap used the point where the finger lifted; now where it came down. `reachEdge` stretches the last 3 px at the edge of the device.
- `edges` (new check at 1×), `remote-control`, `doubletap`, `mobile` and `pcc-verify` pass on the fake PC; no real phone.

## 2026-12-24 — Owner's trial of 1.5.3 on the iPhone
- Call, desktop and second screen confirmed; 70 W in use, 59 W while out with Away on (11 W less).
- No 1.5.4: the second-screen fix waits for 1.6.0, whose release also proves the self-update.

## 2026-12-23 — Second screen could not be touched (after 1.5.3, not released)
- Since 1.5.0 it opened as a trackpad: a tap clicked where the pointer was, often on the main monitor. Now direct touch by default, with its own saved settings.
- The picture could be measured while the page was sliding in, leaving taps up to 8 px off; measured again when the animation ends.
- `remote-control` (new `extra` part), `doubletap`, `edges` on the fake PC; no real phone or virtual monitor.

## 2026-12-23 — External audit checked against 1.5.3
- Security: encoded path traversal in `HelperProxy`, contradictory `SHA256SUMS.txt`, SYSTEM's pipe token, UNC folders for agents and terminals, one sign-in limit for all loopback addresses.
- Stability: loopback audio reopened 4 times a second in silence, keyframe held back while the pointer moved, old bitrate on a new encoder, third viewer, `Runner` start race and `ActiveRuns` lockout, clipboard held by another program, pages missing after a cancelled setup.
- Left as they are by design: Recycle Bin without the password, `/api/auth/control` renewal for upload queues, ending Away without the password.

## 2026-12-23 — v1.5.3 before 1.6
- Automatic update on by default and allowed during Away; no password for the desktop; Away with two CPU levels; "Now" rebuilt as a remote; calls, page to page over WebRTC.
- `tests/integration/security.sh` no longer sends Win+R and Ctrl+Alt+Del: without the password they would reach the real PC.
- Verified with unit tests and on a fake PC; installed with `dev-deploy.ps1` (first try failed: a `pcc mcp` started by an AI client kept `pcc.exe` open). No real phone and no power measurement recorded yet.

## 2026-12-22 — v1.5.0 review and release preparation
- Video over WebRTC: a frame overtaken by the next one was dropped together with its keyframe, so a lossy link could stay frozen; frames now wait for their turn. Bitrate goes down only above 10% loss.
- Service crash at shutdown: open pages held Kestrel until `ShutdownTimeout`; sockets close at once and the rest is cut after 2 s. Native touch: releasing a finger the watchdog had already lifted no longer voids the whole frame.
- CI: 1.4.0 failed because the site still said 1.3.0, and on a race in `CameraTests`. A real network card address was replaced in the tests.

## 2026-12-22 — Desktop icons and landscape layout (uncommitted, installed)
- Closing the keyboard is the one light key of its bar; keyboard and left click stand out; landscape keys in two side columns; PC webcam first in Options.
- PC webcam: Windows refuses to start the owner's USB camera (0xC00D3704, ffmpeg fails too), so not a PCC fault; the page now says what to do.
- `remote-control` (Edge; phone part also on WebKit), `edges`, `mobile` and `pcc-verify` pass.

## 2026-12-22 — Local install for the v1.5.0 trial
- Built the uncommitted tree and installed it with `dev-deploy.ps1`; service running, page served on port 47100. No tests rerun, no real input tried.

## 2026-12-22 — Desktop page rework for v1.5.0 (uncommitted)
- New page on the v1.5 input engine: portrait, landscape and mouse layouts, editable keys per mode, windows, volume, resolution, clipboard, physical keyboard and statistics back.
- Fixed on the way: pointer pulled back by late reports, zoomed view not following it, paste overtaken by its Ctrl+V, second-screen sizes the PC refused.
- Verified against a fake server only (`tests/ui/remote-control.mjs`, Edge and WebKit); no real phone and no real PC input yet.

## 2026-12-22 — Desktop page: corners, touch gestures, panels (uncommitted)
- Zoom reaches every corner; phone gestures by default in direct touch; panels close when pulled down.
- Fixed: zoom drifting while two fingers move the view, drag lock not released by a tap, phone keyboard losing focus on a touch of the pad.
- `tests/ui/` moved to the new page; the old input filter let the new binary packets through to the real PC, `guardInput` now drops them.

## 2026-12-22 — v1.4.1 review and debug (uncommitted)
- 1.4.1: fixed request timeouts that cancelled long jobs, offline shell, rollback loop of the auto-update, winget schedule reruns; added the missing UI for `temp:`/`idle:` routines and the winget schedule.
- Desktop v1.5: fixed stuck buttons and keys, cursor thread, phantom touches, video artifacts after a drop, idle loop, Android backspace, translations.
- Intermittent test host crash: parallel full servers made LibreHardwareMonitor free its static buffer twice; those tests now share the `server` collection.

## 2026-12-22 — Project docs and version plan
- Reconciled the docs with the code, planned versions 1.4.1 to 2.0.0, moved finished roadmap items to `ROADMAP_ARCHIVE.md`.
- `pcc-verify`: two failures from the uncommitted v1.5 work, listed in `CURRENT_STATE.md`.

## 2026-12-21 — v1.4.1 features and desktop control v1.5 (unreleased)
- Committed opt-in auto-update, scheduled winget, thermal/idle routine triggers and audit fixes (`b09ec71`, `821d11e`).
- Rewrote remote desktop input (binary protocol, `ControlEngine`, gestures, UI), then audited it: `DESKTOP_CONTROL_V1_5.md`, `DESKTOP_CONTROL_AUDIT.md`. Not committed.

## 2026-12-20 — v1.4.0 Optimization Plan Execution (Phases 0–6)
- Added `scripts/benchmark-pcc.ps1` (Idle baseline: `730.49 MB` WS / `310.63 MB` Private) and expanded CI safety net (`.github/workflows/ci.yml` Zig `pcc-cam.dll` build, 5 Node unit test suites, 8-check stubbed `tests/ui/smoke.mjs`).
- Made `pcc.exe desktop` 100% on-demand with race-safe startup/teardown (`Helpers.cs`), throttled `Monitor`/`Context`/`Media` to 5s when `Hub.ClientCount == 0`, and suspended LHM handles after 15s idle.
- Replaced `History.cs` queues with fixed ring buffers, added `Db.CheckpointIfNeeded` (`wal_checkpoint(TRUNCATE)`), and disposed WebView2 on window close / 60s hidden timeout (`Window.cs`, `Tray.cs`).
- Removed synchronous HTTP thread blocks (`Wake.cs` `Proc.RunAsync` + `Task.Delay`, `FilesApi.cs` `Shell.OperationAsync`, `WindowsUpdate.cs` `CancellationToken` + `Marshal.ReleaseComObject`) and added WS `metrics` deltas + `visibilitychange` throttling (`state.svelte.ts`).

## 2026-12-17 — Antigravity Token & Quota Optimization Setup
- Added `.antigravityignore` at repo root excluding ~1.65 GB of installers/build outputs (`dist-installer/`, `dist/`, `bin/`, `obj/`, `web/node_modules/`), lockfiles, `.claude/`, and `docs/internal/` historical reports.
- Added `AGENTS.md` with 8-step token-efficient workflow, targeted verification gates, and model routing policy.
- Created persistent memory system (`docs/PROJECT_CONTEXT.md`, `docs/CURRENT_STATE.md`, `docs/KNOWN_ISSUES.md`, `docs/WORKLOG.md`) integrated with existing `docs/ROADMAP.md` and `docs/PROJECT_STATUS.md`.

## 2026-12-16 — Post-1.3.0 Hardening & Repo Hygiene (`b1a105a`..`4a852ac`)
- Added GDI capture fallback (`GdiCapture.cs`) for DXGI stall/monitor-off plus monochrome cursor & secondary-monitor hardening (`b1a105a`, `4a852ac`).
- Fixed Wake-on-LAN NIC/PME/forced-speed detection, LAN-bound Magic Packet broadcast, and Offline/WakeSetup UX (`5d8560b`, `4a852ac`).
- Fixed `/api/diagnostics` uptime/streams reporting, preserved streaming sessions in `Sessions.List()`, and hardened phone WS reconnect (`4dd6e65`).
- Moved promotional/marketing assets out of public repo into private workspace (`9bd192c`).

## 2026-12-15 — Release v1.3.0 (`b94ac6f`..`40c4259`)
- Resolved audit bugs B1–B9 (Routines `ActiveRuns` race, `.RequireConfirm()` guards, UNC path blocking, `away` `closeApps` wiring, SQLite polling cache).
- Shipped `/api/diagnostics` + Settings Diagnostics card, 15 MCP/CLI tools (`processes_list`, `windows_close`, `system_diagnostics`), and filterable Audit Log UI.
- Built, verified, tagged, and published `v1.3.0`.
