# Changelog

## 1.9.1 (not released yet)

- **A new password tells the devices it signs out.** Changing the password, or turning on two-step verification, now sends them a notice first: if it was not you, your phone says so.
- **What you have just done stays.** On a slow network, an answer that comes late from the PC no longer puts back the volume you moved, a task that has already ended, a routine that has just started or the action you are writing.
- **A moment without network** no longer empties Power, nor stops following the installation of Windows updates.
- **Things stay where they belong.** On a phone the bar at the bottom no longer shrinks or moves, and stays behind the keyboard. The cards of the open windows let the page scroll, keep their order, and close only when thrown up a long way from the end of the page. Panels are not pushed above their place, the page stays still under an open menu, and a slanted scroll no longer drags the page away. On an iPhone, with PCC on the home screen, no empty strip is left under the bar on short pages. The last rows of a full panel, such as the choice of a folder with the phone on its side, can be reached again, and the routine editor fits narrow phones.
- **Remote desktop:** with the phone on its side, the view finds the place where you write also after a change of monitor. Text dictated or sent right after a Windows permission request or the lock screen is no longer lost.
- **Nearly two hundred small defects of the pages are gone**, looked for one by one on phones, tablets and PCs: words cut or broken in two, buttons that covered each other, rows that jumped while loading, titles behind the clock, dates and sizes written in different ways, weak contrast in the light theme.
- **Routines:** each app to open or close has its own search and is chosen by name; the options of "When" open under the one you choose; the week starts on Monday; a routine without a time, an address or an app cannot be saved, and the page says what is missing. Before running, the question says what will happen to the PC.
- **When the PC does not answer**, the pages say so in the same way, with Retry, and the last picture and numbers are shown as old ones, not as live.
- **Notices come out of the lower edge**, where they do not cover the title; with a panel or the keyboard open, out of the top.
- **Files:** a long name keeps its end, text files with accents are read correctly, an empty file or a photo that cannot be opened says so, and "Move to the Recycle Bin" is no longer confused with "Delete permanently".
- **The driver of the second screen is installed from Devices**, with one button and your password, instead of a command to type.
- **What is new in an update** is shown with titles and points, and in Italian when the app is in Italian.
- The messages for mouse and keyboard of the remote desktop before 1.5, which no page used any more, are gone.

## 1.9.0 (28 December 2026)

The largest update so far: it also carries what was prepared as 1.7.0 and 1.8.0.

### A new feel, everywhere
- **Everything moves as on an iPhone:** buttons give under the finger, pages come from the right and go back with a swipe from any point (in the remote desktop, anywhere but the touchpad and the keys), panels follow the finger and close when pulled down. Every movement can be caught half way.
- **A drop of glass under the finger**, as in the bars of an iPhone, also on the keys of the remote desktop: it rises on the key you touch, follows the finger, and the key you let go on is the one pressed; away from the keys, none is. The keys of the mouse still press at once.
- **Open windows are cards:** tap one to bring it to the front; on a phone, throw it upwards to close it. Rows slide to the left for their actions, menus grow out of the button, notices come down from the top.
- **Photos** open out of their thumbnail, turn with the finger and close when pulled down.
- **Slide to power off**, and to restart, on touch screens. The password is asked where it was.
- **Settings are a list** with a page for each group and what is set now on the right. Every control saves by itself.
- **Files:** boxes to select only when you ask for them; hold a file for its menu.
- Larger titles, fuller cards, the system's own font on Apple devices, a light theme cared for as much as the dark one. With "Reduce motion" on, only fades are left.

### Signing in
- **Remember this device:** the password once for each device. It stays signed in until you disconnect it in Settings, or do not use it for 90 days. Keep the phone's screen lock on: a remembered phone opens the PC without asking anything.
- **Face ID, a fingerprint or Windows Hello** in place of the password, to sign in and to confirm. The password keeps working.
- On the PC itself nothing changes: the password is always needed there.

### Notifications
- **Also with the app closed**, on the devices where you turn them on (More → Notifications): an AI agent that has finished or needs you, a PC that gets too hot, a disk nearly full, a routine that failed, a sign-in from a new device or from one you had disconnected. Apple, Google, Mozilla or Microsoft carry them without being able to read them. On an iPhone or iPad the app must be on the Home Screen.
- **Tell me when it closes:** the bell next to a program, in Apps or in Monitor, for a long export or download.
- The list of events, and the errors of the PC, are now entirely in the language of the app.

### Phone and PC, connected
- **Share, a new page (More → Share):** write a text or a link on the phone and copy it on the PC, or open it there; take the text copied on the PC; send files to the folder of the PC you choose, Download at first. All without opening the remote desktop. A password copied from a password manager stays on the PC.
- **From the share menu of Android:** with the app installed, choose PC Control in any other app. What you share waits for your tap before it goes to the PC.
- **From the share sheet of an iPhone**, with a shortcut you set up once by pasting one address (More → Share, on the iPhone); files go to the same folder. The page says when it last reached the PC, and a notice says when what you shared did not arrive. Its key works only from that device and only to send files and text; no file on the PC is ever replaced.
- **Search the PC by name**, in Files: the nearest results come first, as they are found. In a folder, the filter can go on in the folders inside.

### Remote desktop
- **Up to four devices together**, each with its own picture, quality and controls: nobody is disconnected any more. With a fifth, whoever has been there longest gives way. The PC says it for each device that connects.
- **Phone and tablet each as one more monitor** of the PC, also on the same side.
- **Trackpad and keyboard only** (Options → Control): the phone moves the pointer and types while you look at the PC, the TV or a tablet. No picture is sent to it, and the pointer crosses all the monitors.
- **Writing with the phone turned:** the view comes close enough to read by itself, follows the point where you are writing on the PC, and goes back to the whole screen when the keyboard closes. Pinch, or tap the × on the picture, for another size.
- **Sequences of keys** (Actions → Edit): several combinations one after the other with one tap, such as Win+R and then Enter.
- **Two hands:** a mouse key held with one hand stays held whatever the other does on the touchpad, and every key answers also while another finger is on the page.
- **Fingers that come and go** no longer click by themselves, and the pointer goes on moving with the finger that stays. Two fingers throw the page as fast as they were going; the tap that stops it does not click.
- A second screen that vanished from the PC went on showing the main monitor: it now comes back by itself.

### Routines, power and agents
- Routines that start with a temperature now do so with no page open. "PC idle" no longer counts the time asleep or the use from another device, and a routine saved just after its time waits for the next one.
- Turning the PC on with Fast Startup counts as a start.
- Routines keep running after the disk was full or the database busy: before, those with a time stopped until the next start. A long pause inside a routine keeps the PC awake.
- Two quick taps on "Pause", in the Dashboard, no longer pause PC Control Center until you resume it.
- The PC stays awake during an update, a working Claude session, a file on its way and the remote desktop.
- "Restore" puts back the network settings changed from the Remote power-on page.

### Security
- Turning on two-step verification now signs the other devices out, as changing the password does. A device you disconnect needs the password to come back.
- After a password reset on the PC, nothing from before stays signed in; a request left half way does not outlive the session it came from, a block of remote access or the five minutes of the password.
- What an ended Claude session wrote, and what a custom action printed, needs the password to be read, as for the open ones.

## 1.6.0 (24 December 2026)

### Remote desktop
- **New page:** left, wheel, right and Drag always in view, with one bar for Keyboard, Windows, Actions and Options. Turned sideways the picture is as high as the screen, with the keys in the four corners.
- **Actions:** send files to the PC and get the ones selected in Explorer, pass text both ways, take a picture of the screen, open a link, dictate, hear the PC.
- **Direct touch is more precise:** a tap lands where the finger came down, holding aims with a lens, and the edges and corners of the screen can be reached. The second screen opens in direct touch.
- **Better picture:** right colours in every browser, text that becomes sharp by itself on a still screen, and 30 or 60 frames a second also far from home. New pages arrive sooner on slow links.
- **Zoom fixed:** sliding with two fingers is no longer taken for a pinch, and the view always stays inside the picture.
- **The PC's sound** starts more reliably on an iPhone and has one switch: never the same sound twice. If an iPhone stays quiet, check that silent mode is off.

### Updates
- **An update can no longer get stuck:** a download that stops arriving ends, a failed check is tried again after 15 minutes, and a version that does not start is given up after three attempts.
- **Updates wait for you:** also while a file is on its way or a page is open on another device. Pages left open load the new version by themselves.
- **Safer setup:** a PC turned off halfway starts PC Control Center again, the PC does not go to sleep during the setup, and the webcam of a call stays on.

### Security and fixes
- Signing a device out, or blocking remote access, now also stops the files it is downloading or uploading.
- Transcripts of terminals and agents need the password, PC Control Center's own data is closed to the file manager, and passwords copied from a password manager are not sent to the other device.
- Recovery codes work even when the two-step secret can no longer be read.
- Long uploads and typing in a terminal count as activity: the session no longer ends in the middle.
- Timed routines missed once run again, and alerts arrive with no page open.

## 1.5.3 (23 December 2026)

- **Call:** one tap connects the microphone, camera and speaker of a phone with those of the PC, both ways, with echo cancellation. Either side can call; the PC rings and opens its window, and the call is always answered by hand. Sound and pictures go straight from one device to the other over your network or Tailscale. A phone rings only while the app is open on it.
- **Connect everything**, in Devices: the phone becomes the PC's microphone, camera and speaker in one tap, for Discord, Zoom and the others.
- **Away mode saves more, and wakes up when you need it.** At rest the CPU stays at 30% (20% on battery), with core parking, PCIe, USB and disk savings, and monitoring is paused. While you use the app from another device the limit goes up by half (45%, or 30% on battery) and monitoring runs; two minutes after you leave, it goes back to rest.
- **"Now" is a remote for the PC:** its live screen, what waits for you (an agent's question, running jobs, a scheduled shutdown, a hot CPU or GPU), shortcuts of the app in front, media and volume, open windows to switch to or close, your routines and actions. One layout for every app, movable as before. The dials and the token counters are gone: Monitor and AI agents have them.
- **PC Control Center updates itself:** on unless you turn it off in Settings › Updates. Only signed versions, when nobody has used the PC for 10 minutes and no remote desktop, job, terminal or full-screen app is running; Away mode no longer holds it back. A choice already made is kept.
- **The remote desktop opens without asking for the password again.** Signing in, the two-step code and the password before power, terminal, agents and writing files stay. Whoever holds an unlocked phone with the app open controls the PC: see `SECURITY.md`.
- **Security and stability fixes** after an external audit: a crafted address could take a read-only agent token to other parts of the PC's API; an update list that contradicts itself is refused; the picture no longer waits for the pointer to stop after a change of network; PDF previews open in the installed version; a new shutdown replaces the scheduled one.

## 1.5.0 (22 December 2026)

Version 1.4.0 was tagged but never offered as a download: coming from 1.3.0, this update brings the changes of both.

### Remote desktop, rebuilt
- **New page:** a trackpad by default or direct touch on the picture, with layouts of their own for portrait, landscape and a computer with a mouse.
- **Phone gestures in direct touch:** tap to click, slide to scroll, hold for the right button, hold and move to drag, two fingers to zoom and move the view up to every corner. Windows' own multi-touch is an option.
- **Your keys, like a home screen:** hold a key to move it, remove it, add one from the catalog or build a combination. They are kept on the device, separately for the trackpad and for touch.
- **Text and clipboard:** autocorrect, accents and emoji from the phone's keyboard, paste from the phone, and text copied on the PC offered to the device.
- **New input engine on the PC:** binary messages, hardware key codes, and every key, button and finger released when the connection drops.
- **Steadier video on weak networks:** a frame whose packet is sent again is waited for instead of being thrown away with the ones after it, and a few lost packets no longer take the quality to its minimum.

### Automation
- **Routines when the CPU or GPU gets hot, or when nobody uses the PC**, and a step that updates chosen apps.
- **Weekly app updates with winget** for the apps you choose, skipping the ones that are open.
- **Automatic updates of PC Control Center** (off by default): signed releases only, when the PC is idle and no job, terminal, agent or stream is running. A version that failed to install is not tried again and again.

### Reliability and security
- **Clean shutdown:** open pages no longer hold the Windows service until its time runs out, which ended it with an error in the event log.
- **Weak mobile connections:** the interface opens from its saved copy when the PC does not answer, and terminal, webcam and phone devices reconnect by themselves.
- Long jobs (file copies, app updates) are no longer cancelled by a request timeout.
- Agent project folders on network or device paths are refused; damaged password records and unsafe cover images are rejected.
- Fixed the MCP bridge calls for windows, volume and lock.

## 1.4.0 (21 December 2026)

### Performance & Memory Optimization
- **On-demand `pcc.exe desktop` & idle smart scaling:** desktop helper now spawns only when needed and exits cleanly after inactivity; `Monitor`, `Context`, and `Media` throttle polling to 5 s when no hub clients are connected, and LibreHardwareMonitor suspends cleanly after 15 s idle.
- **Lower memory footprint & bounded SQLite WAL:** fixed-capacity `RingBuffer` accumulators in `History.cs`, periodic `PRAGMA wal_checkpoint(TRUNCATE)` in `Db.cs`, removed startup WebView2 pre-warm, and automatic disposal of hidden minimized WebView2 instances after 60 s.
- **Zero blocking HTTP request threads:** replaced `Thread.Sleep` / blocking `Proc.Run` in `Wake.cs` with `Proc.RunAsync` + `Task.Delay`; moved `Shell.Operation` in `FilesApi.cs` to async execution; added cooperative cancellation and deterministic `Marshal.ReleaseComObject` cleanup in `WindowsUpdate.cs`.
- **Delta WebSocket frames & background PWA throttling:** `Monitor.cs` emits backward-compatible `delta: true` metric frames while `state.svelte.ts` merges deltas and suspends unnecessary timers when `document.hidden`.

### Low-Latency Remote Desktop & Security Hardening
- **Latest-frame mailboxes (server + browser):** replaced the unbounded server video `Channel` in `RemoteApi.cs` with a bounded 8-frame `DropOldest` queue that automatically requests a fresh keyframe on overflow; added a `requestAnimationFrame` latest-frame `VideoFrame` mailbox in `web/src/lib/remote.ts` to prevent pre-vsync render buildup.
- **Capture & encoder tuning:** enabled MMCSS `"Games"` scheduling (non-REALTIME) and best-effort `IDXGIDevice.GPUThreadPriority = 7` in `Streamer.cs`; explicitly set `AVEncMPVDefaultBPictureCount = 0` and `AVEncCommonQualityVsSpeed = 0` with a ~200 µs adaptive spin before yielding in `Encoder.WaitEvent()`.
- **Named Pipe & process mitigation hardening:** added `ProcessHardening.cs` applying .NET 10 JIT-safe `ProcessImageLoadPolicy` (no-remote / no-low-label) across all modes and `ProcessExtensionPointDisablePolicy` on `service` (exposed read-only in `/api/diagnostics`); added explicit `NetworkSid` Deny ACEs on `HelperHost.cs` and `VirtualCamera.cs` named pipes.
- **Diagnostics & CI safety net:** added `scripts/diagnostics-latency.ps1` (WPR/WPA, PresentMon/dotnet-trace auto-detection, Tailscale MTU/relay path checks), `scripts/benchmark-pcc.ps1`, `docs/LATENCY_OPTIMIZATION_REPORT.md`, `LatencyHardeningTests.cs`, 7 JS/TS unit test suites, and Playwright smoke tests in `.github/workflows/ci.yml`.

## 1.3.0 (15 December 2026)

### Automation & Workflows
- **Routines 2.0 (4-step wizard & live stepper):** ready-made templates, `weekdays`/`weekends`/`weekly`/`boot`/`app_start:`/`app_exit:` triggers, enable/disable toggle, duplicate, live step-by-step progress over WebSocket (`routine_progress`), `stopOnError`, duplicate-run guards, real-boot detection (`routines_last_boot`), and new step kinds (`close_app`, `open_url`, `volume`, `media`, `mode`, `away` with `closeApps`, `close_heavy`).
- **Custom Actions 2.0:** friendly presets (`open_url`, `open_folder`, `launch_app`, `volume`, `media`) alongside classic programs/scripts, icons, categories, descriptions, in-place editing (`PUT /api/u/actions/{id}`), and direct execution from the Command Palette (`Ctrl+K`).

### MCP Server, CLI & Diagnostics
- **System Health & Diagnostics (`/api/diagnostics`):** unified runtime health snapshot (version, mode, uptime, service memory/threads/handles, helper status, database & WAL size, active streams, sensor source), exposed in **Settings → System diagnostics**, `pcc ctl doctor`, and MCP `system_diagnostics`.
- **Expanded MCP server & CLI (15 tools):** added `system_diagnostics` (`read`), `processes_list` (`read`), and graceful `windows_close` (`control`), plus `pcc ctl doctor`, `pcc ctl processes`, and `pcc ctl windows close`.
- **Notifications & Security Audit Log UX:** added instant keyword search and dynamic category filter chips (`Security`, `Power`, `Routines`, `AI agents`, `System`, `Monitoring`, `Remote desktop`, etc.) with zero horizontal overflow on mobile portrait and landscape.

### Security & Stability Hardening
- **Strict allowlist for Agent Tokens:** replaced blocklist routing in `AgentTokens.RequiredScope` with an explicit allowlist aligned with MCP/CLI primitives; routines with `close_app` or destructive/SYSTEM steps require `danger` scope.
- **Uniform password confirmation & path safety:** added `.RequireConfirm()` to `/api/u/apps/close`, `/api/routines/{id}/toggle`, and `/api/u/agents/{projects,custom}` deletes; blocked UNC (`\\server\share`) and Win32 device paths in `open-folder` and `open_folder` actions to prevent outbound SMB/NTLM leaks.
- **Stronger DPAPI, WebSocket, Proxy, Updater & Installer boundaries:** migrated TOTP secret protection to `DataProtectionScope.CurrentUser` (with legacy DB migration fallback); capped incoming Hub WebSocket messages at 64 KB with proper fragmented-frame reassembly; restricted `HelperProxy` forwarded response headers to an explicit allowlist with CSP `sandbox` on `/api/u/files/raw`; bounded update downloads and isolated Inno Setup `TEMP`/`TMP` inside the admin-only data directory; added NTFS reparse-point guards in `installer/pcc.iss`.
- **Concurrency & performance fixes:** eliminated permanent routine lockout race in `Routines.ActiveRuns`, eliminated idle 5-second SQLite polling in `Routines.Schedule` via versioned caching, fixed `SingleReader` `WaitToReadAsync` waiter fault and volatile streamer disposal race in `RemoteApi`, added mid-frame chunk flush terminator in `pcc-link.exe`, throttled WDDM PDH `GPU Engine` polling during idle/gaming, and added the `metrics_tier_ts` SQLite index.

## 1.2.0 (14 December 2026)

### MCP Server & CLI
- **Built-in Model Context Protocol server (`pcc mcp`):** zero-dependency JSON-RPC 2.0 server over stdio exposing 12 deterministic tools (`pc_status`, `pc_screenshot`, `apps_list`, `apps_launch`, `windows_list`, `windows_focus`, `media_control`, `volume_control`, `routines_list`, `routines_run`, `power_action`, `mode_set`) with structured `{ ok, action, verified, observation, elapsedMs }` responses, native JPEG image blocks for vision agents, and safe `dryRun: true` defaults on destructive power actions.
- **Deterministic CLI (`pcc ctl` & `pcc token`):** scriptable JSON control plane for shell agents and automations.
- **Loopback-only scoped Agent Tokens (`pcc_ag_*`):** SQLite-backed SHA-256 hashed tokens with `read`, `control`, and `danger` scopes, strictly limited to loopback HTTP without proxy headers (never over Tailscale, never allowed on auth/settings/token endpoints), manageable via **Settings → AI Agents & MCP** with 1-click MCP JSON copy. Ready-to-use agent skill in `docs/AGENT_SKILL.md`.

### Performance & Desktop UX
- **Instant desktop launcher (`Ctrl+Alt+Space`) & Command Palette (`Ctrl+K`):** native Windows global hotkey (`RegisterHotKey`) opens PC Control Center directly to the new fuzzy-search Command Palette covering all sections, Start menu apps, routines, media, pause, and lock.
- **Sub-80 ms window open:** background WebView2 pre-warming (`AppWindow.Prewarm`) with immediate `TrySuspendAsync()` suspension when hidden.
- **Lower IPC & UI latency:** event-driven `TaskCompletionSource` in `Helpers.DesktopOnDemand` (replacing 200 ms polling), 10-minute named-pipe pool keep-alive, and in-memory stale-while-revalidate (SWR) caching in the web UI for instant tab switching.

### Stability & Hardening
- **Zero-deadlock async webcam capture:** switched Media Foundation `Webcam` streaming to async `IMFSourceReaderCallback` with atomic COM sample ownership and clean cancellation (`DllCanUnloadNow() == 0` verified).
- **Safe process-tree control in `Runner`:** detached child processes launched by custom actions now survive normal job completion while `Stop` cleanly terminates the entire process tree via `TerminateJobObject`.
- **Deep Windows stability audit fixes:** service crash/EventLog resilience (`ServiceLog`), `dev-deploy.ps1` rollback on failure, Media/Context/Terminal/Audio/Desktop/Files/Webcam/Phone/Link concurrency & leak hardening, and missing-icon UI fallback in `/ai`.

## 1.1.0 (13 December 2026)

### Security
- **File protection hardened against 8.3 short names and NTFS links:** `ProtectSystem` now expands 8.3 short paths on the deepest existing ancestor, resolves directory junctions, symlinks and `subst` drives via `GetFinalPathNameByHandle`, and checks both the lexical and canonical paths before writing or creating folders.
- **Local sessions isolated from tailnet replay:** sessions signed in on loopback (`127.0.0.1` / `::1`) are now explicitly bound to `"local"`, preventing a copied local cookie from being replayed from a Tailscale peer or hijacked away from the local user.
- **Two-step verification (2FA) setup hardened:** `/api/auth/totp/enable` is serialized under the auth lock, re-verifies that 2FA is not already enabled, records the exact matched TOTP time step (preventing setup code replay), and clears pending setups on completion or sign-out.
- **`TailscaleProxy` process verification:** `X-Forwarded-For` validation now verifies `tailscaled.exe`'s full executable path under `Program Files\Tailscale` and creation time relative to the Tailscale service to defend against PPID reuse and lookalike binaries.
- **Uniform password confirmation on destructive actions:** deleting custom actions, deleting routines, and triggering silent `winget` app upgrades now require password confirmation; app uninstall blocks subkey traversal and respects `NoRemove`/`SystemComponent`; custom agents resolve direct `.exe` launches without `cmd.exe /c` when no shell operators are present.
- **Memory and queue bounds:** bounded remote-desktop `outbox`, `probe` payload cap, `Input.Text` length cap, bounded incomplete H.264 FU-A fragment buffering in `pcc-link.exe`, and periodic eviction of auth control-grace and refused-session caches.

### Stability & Reliability
- **Remote desktop & clipboard crash fixes:** switched `ClipboardSync` to direct Win32 clipboard APIs (eliminating crashes on empty clipboard updates and `HDESK` handle leaks caused by WinForms/OLE hidden windows); fixed teardown ordering across `RemoteApi`, `Streamer`, `AudioTap`, `Link`, and `Input`; added per-instance cancellation in `VirtualScreen`; fixed a `close of closed channel` panic in `pcc-link.exe`.
- **Virtual camera (`pcc-cam.dll`) concurrency fixes:** eliminated COM resurrection / use-after-free in `Stream::GetMediaSource()` during `Shutdown()`, added shutdown guards under `run_`, and serialized `Activate` and `Source::seen_` access.
- **Native, handle, and process cleanup:** fixed `IMFMediaBuffer` leaks in software H.264 encoding, D3D11 texture/view leaks on encoder init failures, `AutoResetEvent` and 24-bit WASAPI out-of-bounds spin loops in `AudioTap`, `Process` handle leaks in `Helpers`/`HeavyApps`/`Tray`/`Claude`/`Updates`, ConPTY resize/close races in `Terminal`, and orphan grandchild processes in `Runner` via per-job Win32 Job Objects.
- **Deadlock & hang protection:** bounded pipe draining in `Proc.Run` so detached grandchildren cannot block global locks; moved tray password reset off the STA UI thread; fixed tray sync command loss and WebView2 disposal/fallback races; added `PRAGMA busy_timeout = 5000` and moved SQLite commits outside `History`'s RAM lock.
- **Operational reliability:** persisted pause `Mode` across service restarts; pre-validated sleep/hibernate capabilities in `/api/power`; protected routines from running `shutdown`/`restart` after an earlier step failed; fixed `RemoteAccess` with empty `Peer: null` / `TailscaleIPs: null` and exact `tailscale serve` JSON parsing; fixed Wake-on-LAN `/fix` NIC-reset retries and `faststartup` without Ethernet; fixed `Updates` stuck `_installing` state and `Setup.Install` updating `binPath=` on reinstall; fixed `WindowsUpdate` concurrent install guards and `IsDownloaded` checks; fixed `Away` startup race.

### Performance & UX
- **Lower background overhead:** cached `sensor_source` and alert thresholds in `Monitor`, closed LibreHardwareMonitor when inactive, reused HWiNFO read buffers, throttled S.M.A.R.T. polling to every 15 seconds, made cleanup previews async and cancellable, and bounded concurrent STA threads in `ShellImage`.
- **Accurate remote feedback & cleaner frontend lifecycle:** preserved real helper `503` error messages in `api.ts` instead of masking them as "Remote access is paused"; fixed dual-WebSocket self-kick, WebCodecs/AudioContext/MediaStream leaks, stale auth state after logout, stuck keys/drag-lock when switching tabs in `Desktop`, `Claude.Stop` turn races, `Webcam` takeover races, `Term` infinite reconnect loops, and `Files` loading/upload states.

## 1.0.0 (12 December 2026)

### Security
- The data folder (`C:\ProgramData\PCControlCenter`) is trusted only if SYSTEM or Administrators own it. Windows lets any user create a folder there, and its creator keeps control of it: a folder planted before the first install (or after an uninstall that deleted the data), or a link, is now moved aside as `PCControlCenter.untrusted-<date>` and a fresh one is created, owned by Administrators. The folder is created with its permissions already in place, and a file inside it that a user created (such as a planted setup code) makes it untrusted too.
- The service answers only to the names of this PC (localhost, 127.0.0.1, its `*.ts.net` name or Tailscale address) and only to clients on the tailnet: a web page that points its own name at 127.0.0.1 (DNS rebinding) and a visitor from the Internet (if Tailscale Funnel is turned on) are refused.
- A session signed in from a phone or another device no longer works when its cookie is used directly on the PC.
- Running a custom action and the Windows component cleanup (irreversible) ask for the password again, as the other sensitive actions do.
- The remote desktop, the keys and Ctrl+Alt+Del sent from the phone, and writing files (upload, new folder, rename, copy, move) ask for the password too: each of them could run a program on the PC (Win+R, a file in the Startup folder). Reconnecting to the remote desktop within 10 minutes of using it does not ask again.
- The service limits the size of what the per-user helper sends it (4 MB a message).
- Port 47100 is reserved for the service in Windows (a persistent port reservation, made by the installer). No other program can listen on it, also while the service is stopped or before it starts at boot: a local user can no longer pose as PC Control Center to collect the password and the two-step code sent from the phone.
- Who the client is (`X-Forwarded-For`) is believed only when Tailscale itself sent the request: a program on the PC can no longer pose as the phone or another device.
- Terminals belong to the session that opened them. Another session, including a new sign-in from the same device, needs the password to use one; signing out (and revoking a session, or changing the password) closes its terminals and what runs in them.
- The global sign-in lock (many failures from many devices) no longer applies to devices that signed in during the last 30 days: another device of the tailnet can no longer lock the owner out. Each device keeps its own lock after repeated failures.
- Updates must be signed by the project's release key (`SHA256SUMS.txt.sig`, ECDSA P-256, a key kept off GitHub): control of the GitHub repository or its releases is no longer enough to push an installer to users. See `docs/SIGNING.md`.
- The installer runs winget from the App Installer package folder, never through the search path (a `winget.exe` in the Downloads folder could run as administrator).
- The release build pins its Inno Setup version.

## 0.9.2 (11 December 2026)

The first release since 0.8.0: it includes 0.9.0 and 0.9.1, which were not published.

### New
- **The interface is in English.** Every page, dialog, message and the tray menu; the installer follows Windows' language (English or Italian). Italian stays available: Settings → Appearance → Language. Each language is one dictionary file (`web/src/lib/locales/`), so others can be added.
- The phone as the PC's webcam (More → Devices → Webcam): Windows 11 lists it as "Phone webcam", and Discord, Zoom, Meet and the others use it like any webcam. Front or back camera, upright or sideways, with the microphone and speaker at the same time. From the PC, "Use the phone" asks the phone, where you confirm. The video goes over WebRTC inside Tailscale. Nothing to install apart from PC Control Center.
- On an unsteady network the microphone waits a little longer (up to 120 ms) instead of breaking up.

### Bug fixes
- **"Now" with a terminal or a coding agent in front:** the agent's panel could show a subagent's or a workflow's log instead of the session (its model, context and replies), and only one session at a time. It now shows the main sessions that changed in the last 30 minutes, newest first. The title names the agent at work in the terminal or the editor (Claude Code, Codex, Gemini CLI, Aider, OpenCode and others, also when installed with npm) instead of "Terminal", even when it has no log of its own or has been idle for a while. The Codex app is recognised, the Claude app is no longer counted as Claude Code, and running agents are listed by name.
- **Windows notifications shown under the wrong app:** on the "Now" screen, the list of an app's messages could show another app's notifications (WhatsApp messages under Discord, for example). The list fetched for the previous app, or for all apps, stayed on screen after the PC switched app, and an answer that arrived late replaced the right one. A list is now shown only for the app it was asked for. Notifications are also attributed by Windows' own identity of the sender (its AppUserModelID) and named as Windows names it; a notification a browser shows for a website (WhatsApp Web, Discord in the browser) belongs to that website, not to the browser. The same message from the app and its web version is shown once, and PC Control Center's own tray balloons no longer appear twice.
- **Second screen position:** Windows always put the phone to the right of the PC's monitor, wherever it really stood. The first time, the phone now asks where it is (right, left, above, below), and the monitor is placed there, touching the main one and centred on it, upright or sideways. The choice is kept on the phone and can be changed from the settings. It is a choice, not a detection: a browser cannot know where the phone physically is.
- **Second screen cleanup:** the virtual monitor could stay plugged in after the phone left. Now "Exit" unplugs it at once (about 0.5 s), a page left in the background or a closed tab unplugs it within about 10 s, a lost network within about 15 s; a quick return within 5 s finds the windows where they were. An old session can no longer unplug the monitor of a newer one, and entering again right after leaving no longer fails because the driver was still removing the previous monitor.
- **Webcam page in portrait:** the picture was cut and the exit button could end up off screen. The picture now always fits whole, upright or sideways, and the controls stay inside the screen's safe areas.
- **Phone microphone, Voice and Normal:** both sounded muffled on the iPhone while High was fine. The two lower modes went through the browser's Opus encoder and, on some phones, through call-style voice processing. All three modes now record the same untouched 48 kHz audio and differ only in how much they send: Voice 24 kHz, about 0.1 Mbit/s; Normal 48 kHz, about 0.2 Mbit/s (both with a light ADPCM compression done by PC Control Center itself); High uncompressed, about 0.8 Mbit/s. Echo and noise reduction is a separate switch ("Reduce echo and noise"), off by default.
- Phone microphone: a short network hiccup now drops only the oldest audio instead of emptying the whole buffer, and turning the speaker on or off no longer restarts the microphone.
- Phone camera preview on the Devices page: a portrait camera is no longer shown as a thin band.
- Webcam page: when the page goes to the background, the PC's camera (and its light) switches off; it starts again when the page comes back.

### Security fixes
- **Native libraries no longer unpacked into a temporary folder** (high on older Windows 10, hardening elsewhere): `pcc.exe` used to unpack its native DLLs into `%TEMP%`, where another program of the user could replace them before a copy running as administrator or as SYSTEM loaded them. They are now installed beside `pcc.exe` in Program Files.
- **Tray channel not reachable remotely** (medium): a signed-in remote session could call the channel between the service and the tray, and so make "Block remote access" and "Disconnect" requests made on the PC disappear. It now answers 404 from outside.
- **Revoked sessions lose their open connections in the portable version too** (medium): sign-out, password change, revoking a session and the PC's pause closed the remote desktop, webcam, phone devices and terminals only in the service. They now close everywhere.
- **Safe cleanup of shared temporary folders** (medium, local): the cleanup tool, which runs as SYSTEM, could be redirected by a user who swapped a folder for a link between the listing and the deletion. Every file and folder is now checked on its open handle and deleted only if it is really inside the folder being cleaned.
- Web terminal: one message is limited to 1 MB.

### Changes
- Second screen: unplugged 5 seconds after the viewer leaves (was 20).

### Known issues
- The fixes for the microphone, the webcam page and the second screen were verified on Windows 11 with an emulated phone (Edge); a test on a real iPhone and Android phone is still to be done.
- The second screen was tested with a single physical monitor; placement with several monitors is covered by unit tests only.
- The phone as a webcam needs Windows 11; the second screen needs the Parsec Virtual Display Driver.
- The installer is not code-signed: SmartScreen warns about it.

## 0.8.0 (11 December 2026)

- Second screen (Altro → Dispositivi): the phone or tablet becomes one more monitor of the PC, upright or sideways as you hold it, at 720p to 1440p. Windows move there as on any monitor, and it is unplugged by itself 20 seconds after you leave. Needs the Parsec Virtual Display Driver on the PC (`winget install Parsec.ParsecVDD`).
- A monitor turned to portrait is now streamed the right way up.
- Pause: the PC and the open pages now exchange nothing at all until the resume (no metrics, polling or pings, which also kept Tailscale awake), and the remote desktop and webcam in use are closed instead of going on streaming.
- New page Dispositivi del telefono (in Altro): the phone as the PC's microphone (needs VB-CABLE on the PC) and speaker, with their real state, and the choice of the output and microphone Windows uses.
- The PC's sound no longer goes silent on the phone when the default output changes or is unplugged.
- Remote desktop: the PC's pointer no longer disappears once Windows sends its shape (it was drawn 0 pixels wide on every device).
- Slow or crowded networks: the stream no longer settles on a fixed delay. On an emulated 2 Mbit/s link the frame round trip went from about 435 ms to about 68 ms and the frames shown from about 9 to about 25 per second. The PC drains the queue for a moment when the viewer falls behind, the bitrate can drop to 10% of the preset (was 30%), and there are no more periodic keyframes (each was a ~110 KB burst every 5 seconds).
- From another computer: your own mouse cursor takes the PC's pointer shape, so it moves with no delay. Pressing a second mouse button while one is held now reaches the PC and no button stays stuck. The back and forward side buttons work on the PC instead of leaving the remote desktop. Media keys, F13–F24 and the numpad = key are forwarded.
- Touchpad and trackpad mode: hold and lift for a right click, hold and move to drag. Three fingers: tap for a middle click, swipe up for Task View, down for the desktop, sideways to switch apps. New click lock (drag across several strokes) and precision pointer (slow, no acceleration).
- Choice of the PC's monitor when it has more than one.
- Lossy networks: remote desktop moves to WebRTC (UDP) when the browser and the network allow it, so one lost packet no longer holds up the pointer, the clicks and the picture. It stays inside Tailscale, with no STUN or TURN server; the WebSocket remains the session and takes over at once if UDP stops working. Settings › Collegamento: automatic (WebRTC unless it fails or is clearly slower), WebRTC or WebSocket.
- On-screen statistics split the delay: capture, encoding, decoding, network ping, whole frame, plus codec, resolution, how often the PC waited for the viewer, and the PC's CPU and GPU load.

## 0.7.0 (7 December 2026)

- Remote desktop on a phone: the pointer is always visible on the touchpad and in trackpad mode, at a size you can see even with a high-resolution PC (also when Windows hides it, for example with no mouse plugged in). A tap that moves slightly with the thumb still clicks, and a finger whose lift the browser never reported (rotating the phone, a system gesture) no longer turns the next taps into right clicks.
- Installer: an update that fails and puts the previous version back no longer leaves the service disabled (it keeps starting with Windows as before).
- Agenti AI works with any agent, not only Claude Code: CLIs found on the PC (Codex, Gemini CLI, Aider, OpenCode, Qwen Code, GitHub Copilot CLI, Cursor Agent, Goose, Crush, Amp) open in the web terminal with one tap, windowed AI apps (ChatGPT, Claude, Gemini, Cursor, LM Studio…) start on the PC and open the remote desktop, and you can add your own agent with a name and a command. Claude Code keeps its structured sessions with permissions and costs.
- "Fuori casa" in Alimentazione: for leaving the PC on while away without Wake-on-LAN. It switches to a low-power scheme of its own (CPU at 30% without boost, screen off after 1 minute, never sleeps), pauses monitoring and can close browsers, games and launchers. Tailscale and remote access keep working. "Torna normale" or the next restart puts the previous power scheme back.

## 0.6.0 (6 December 2026)

- Updates from the app: Impostazioni › Aggiornamenti checks GitHub once a day and installs a new version with one tap (password required). The download is checked against the release's SHA-256 checksums.
- Safer upgrades: the installer keeps a copy of the current version and its database, and puts it back if the new version does not start.
- Portable version: a zip to run without installing, with its data in the same folder (no lock screen or UAC in remote desktop, no start with Windows).
- Installer: Start menu entry, app icon, clear message when port 47100 is taken, the service can only be installed from Program Files, uninstall also removes leftover copies and downloaded installers.
- Releases are built, tested on a clean Windows machine and published by GitHub Actions, with checksums and build provenance.
- README in English and Italian, with requirements and troubleshooting.
- Full screen for the whole app: button at the bottom of the sidebar, in Altro on phones, and F11 (also in the PC window). Leaving Adesso no longer ends a full screen you chose.

## 0.5.0 (6 December 2026)

- Dependencies: Microsoft.Data.Sqlite, Microsoft.Extensions.Hosting.WindowsServices and System.Management 11.0.0.
- CI and project page: GitHub Actions checkout 7, setup-node 7, configure-pages 6, deploy-pages 5 (upload-pages-artifact stays at 4: version 5 breaks the deploy).
- 0.4.0 was never published as a release: its changes below ship in this version.

## 0.4.0 (6 December 2026)

- Starting an AI agent, messaging it and approving its commands ask for the password, like the terminal (one confirmation lasts 5 minutes).
- Routines check every step again before running it; a damaged routine no longer stops the others.
- Emptying the recycle bin asks for the password; replacing a file on upload moves the old one to the PC's recycle bin.
- Fixes: GPU memory on systems with duplicate adapters, jobs that stayed "running", Windows Update check stuck after an error, winget timeouts shown as an empty list, Store app removal errors, Tailscale status errors, terminal and encoder resources released on exit.
- Remote desktop: dead viewers time out, software decoding when there is no hardware decoder, 1 ms capture pacing, no lost button or key events.
- Interface: errors shown instead of empty or endless states, 44 px touch targets, focus kept inside sheets and viewers, quieter screen reader announcements, reduced motion stops looping animations, live data reloaded after a reconnect.
- Faster: one-hour charts grow from live samples, lighter monitoring loop, compressed and cached assets.
- Project: CI on every push (type check, build, tests, one version everywhere), Dependabot, one version source for the installer.

## 0.3.1 (4 December 2026)

- The interface no longer zooms with Ctrl+wheel, Ctrl +/- or a pinch.
- The project page shows the new interface.

## 0.3.0 (4 December 2026)

- Movable blocks on Dashboard and Adesso.
- "Riflesso" redesign: ambient room light, glass navigation, new dashboard.
- Adesso: a side screen with per-app shortcuts and a window switcher.
- Wake-on-LAN setup, connected devices, pause mode, offline screen.

## 0.2.0 (3 December 2026)

- Routines: one-tap and scheduled sequences of steps.
- Tools: Windows Update, component cleanup, more cleanup targets.
- Webcam view.
- Remote desktop: Opus audio, shared clipboard, adaptive bitrate, shortcut bar.

## 0.1.0 (3 December 2026)

- First release.
