# PC Control Center — Known Issues & Regression Guards

> Keep concise. Remove resolved items once verified and recorded in `docs/WORKLOG.md`.

## Open Platform / External Limitations
1. **Authenticode Code Signing (P4 / External):** Installer/portable binaries use ECDSA P-256 release verification for self-updates, but lack a paid CA Authenticode cert (Windows SmartScreen warning on fresh install). Tracked in `docs/ROADMAP.md` #9 and `docs/SIGNING.md`.
2. **Real-Device Hardware QA Matrix (P4):** Physical iOS Safari, Android Chrome over 4G/DERP, and multi-monitor + Parsec VDD second-screen matrix still pending physical testing (`docs/ROADMAP.md` #9).
3. **CPU Temperature under LHM:** Without a kernel driver, LibreHardwareMonitor may return `null` for CPU temp on some systems; HWiNFO shared-memory fallback is supported and surfaced via `/api/diagnostics`.
4. **Public tag `v1.4.0` lacks fix #33:** it points to `e4b0c76` instead of `dd6459c`. Never build or publish a release from it (`docs/ROADMAP.md` #10).

## Critical Fixed Regressions (Do Not Reintroduce)
- **Android's Back Button Under an Open Layer:** whatever opens over a page passes its `close` to `use:trap` (it holds the `CloseWatcher`); what lives outside the pages also closes on `popstate`, for Safari. Without it the page changes under a question that stays open.
- **Monitor Names Are Not Fixed:** when a virtual monitor goes, its `\\.\DISPLAYn` passes to another one, and Windows gives all of them the default size back. Recognise ours by the driver's index in the monitor's address (`VirtualScreen.Device`), and let `Restore` put its size back; the changes of different processes go one at a time (`Alone`).
- **Second Screen That Vanishes:** seen to go by itself with the stream still open. The stream must never go on with the main monitor in its place: `Restore` plugs it in again (`tests/ui/extra.mjs`).
- **Orphan Virtual Monitors:** the driver keeps every monitor as long as any process pings it, so one left by a crash stays while another device has its own. `VirtualScreen.Plug` removes the ones whose process is gone (`_owners`), never those of other programs.
- **Right Click From a Page That Was Stuck:** a browser hands over the moves of a finger with each frame, so while none comes a moving finger looks still. A long press counts only the time in which frames came (`stuck` in `controller.ts`), never the plain clock.
- **Light Behind the Remote Desktop:** it is the app's own (`RoomLight.svelte`) and stands still. Taking it from the video made the page grey next to a blue app; reading pixels back (`getImageData`, `toBlob`) or changing a CSS gradient as wide as the page while the video plays stops a phone for 50-160 ms.
- **Encoded Path Traversal in the Helper Proxy:** build helper addresses only with `HelperProxy.Target`. A path copied into a `Uri` turns `%2e%2e` (sent as `%252e%252e`) into `..`, past the token scopes and the blocked internal routes.
- **Blurred Picture When Zoomed on an iPhone:** the canvas of the remote desktop keeps on the page the size of all its pixels, and only its `scale` changes. Safari enlarges it from the size it is laid out at; Chrome and WebKit for Windows do not, so no suite here sees the blur.
- **DXGI Stall / Monitor-Off Black Screen:** Keep GDI fallback (`GdiCapture.cs`) including monochrome cursor & secondary-monitor handling (`b1a105a`, `4a852ac`).
- **Routines `ActiveRuns` 409 Lockout Race:** Must use `TryUpdate(r.Id, jobId, -1)` so fast-finishing jobs cannot be re-inserted (`Routines.cs`).
- **UNC / Device Path SMB Leak:** Local folder/file endpoints and `open_folder` custom action must pass `AppsApi.IsSafeLocalFolderPath`.
- **Unsaved Work Lost on "Close an App":** `HeavyApps.End` with `force: false` ends nothing while a window that was asked to close is still there; only Away forces it.
- **A Routine That Starts After a Restart:** its last change is in the database (`routines.changed`), not in memory: `Due` looks five minutes back.
- **Missing `.RequireConfirm()` / Danger Scope:** Keep `.RequireConfirm()` on `/api/u/apps/close`, `/api/routines/{id}/toggle`, `/api/u/agents/*` deletes; keep `close_app` in `RequiresDangerScope`/`HasDangerSteps`, and `cleanup` in the first.
- **Transcripts and PCC's Own Data:** `/api/u/jobs` stays out of the agent tokens' list and `Runner.IsTranscript` jobs need the password; every path of `FilesApi` goes through `R` (read) or `W` (write), also the result of a new name.
- **Playwright UI Suite Side Effects:** Dev server drives the real PC; UI tests touching input/menus must stub POST/WS input via `ctx.route`.
- **Video Frames Out of Order:** `rtc.ts` hands frames to the decoder in order and waits for one being sent again; only a keyframe may skip a gap. Never drop a frame just because a later one completed, nor those behind a keyframe still coming in: each keyframe then asks for the next.
- **Bitrate at Its Minimum With No Congestion:** a slow answer may be distance. `RateControl.Probe` empties the queue and measures again before the bitrate goes all the way down, and the frames on their way follow the distance (`InFlight`), never a fixed number. A large page is late because it is large: only what it takes beyond that is a queue (`burst`).
- **Blurred Text on a Still Screen:** the encoder needs frames to sharpen a picture, so `Streamer` sends the same one again for a second after a large change (`sharpenUntil`). Only after 100 ms with nothing new, or a film loses its pace.
- **Colours:** keep `Streamer.SetColours`. Without it each driver picks a range the browser does not expect.
- **"Kicked" Lost, Page Reconnects by Itself:** cancelling a WebSocket `ReceiveAsync` or `SendAsync` aborts the socket. Send the last message, close, wait for the reply, and only then cancel (`HelperProxy.ForwardSocket`, `Webcam.Watch`, `RemoteApi`).
- **Remembered Devices and Their Keys:** never on the PC itself (`Nodes.IsThisPc`, `KeyNode`), nor without a Tailscale node: any program or user of the PC could use them to drive a service that runs as SYSTEM. Whatever signs a device out for good must also drop its keys (`Passkeys.Drop`), or it comes back with Face ID.
- **An Update That Looks Like a Restart of the PC:** whatever is saved together with the start of Windows (Away, pause, remote access block, routines) compares it with `Boot.At()`. If the way it is computed changes again, translate the saved values first, as `Boot.Adopt` does: updates run also while the owner is away.
- **A Phone That Vanished Still Looks Connected:** an open socket does not prove that somebody is there. Notifications are held back only when the page answers to the event (`Hub.Answered`).
- **Requests Held Back During a Sign-Out:** the gate checks the session when the headers arrive, the body can come much later. What saves something a sign-out deletes (keys, notifications) checks the session again while it saves, under the same lock or in the same query.
- **Face ID in Safari:** `navigator.credentials` may need a tap right before it. Fetch the question first, open it from a button, and keep the button when the automatic attempt is refused (`passkey.svelte.ts`, `Dialogs.svelte`).
- **Sentences of the Event Log:** hand the interpolated string to `Events.Add` as it is, or cast it to `(EventText)` inside a `?:`. Its values then stay apart from the sentence, which the page and the notifications translate; joined beforehand it stays in English. `tests/i18n.test.mjs` finds both mistakes.
- **Push Services:** only those in `Push.Known` are contacted. Apple refuses a sender that makes a new token too often: one per service, kept for hours. No test may reach the real ones.
- **When the PC Started:** only `Boot.At()` knows. With Fast Startup the tick count goes on across a shutdown, so on its own it misses the start.
- **Idle Time:** Windows counts the time asleep as idle, and knows nothing of who uses the PC from another device: triggers go through `Routines.IdleSince`. A routine just saved or switched on starts counting from there (`Armed`).
- **.NET 11:** `Environment.TickCount64` will no longer count the time asleep. Before upgrading, change `Context.IdleSeconds`, `Away.BootTime` and what compares them with Windows' own ticks.
- **Shutdown Held by Open Pages:** `Server.cs` closes every socket on `ApplicationStopping`; past `ShutdownTimeout` the Windows service ends with an unhandled exception and is restarted.
