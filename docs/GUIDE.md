# PC Control Center: user guide

Control this PC from a phone or another computer through the browser: remote desktop, monitoring, apps, files, tools, agents and power. It works only on your private Tailscale network; nothing is exposed to the internet.

Requirements: Windows 10 2004 or later (x64), a free Tailscale account, Tailscale on the PC and on the phone with the same account.

An Italian version of this guide is in [GUIDA.md](GUIDA.md). The interface is in English by default; Italian can be chosen in Settings → Appearance → Language. Labels are quoted as they appear in English.

## Install

1. Run `PCControlCenter-Setup-<version>.exe` and accept the administrator prompt. The program goes to `C:\Program Files\PC Control Center` and the **PC Control Center** service starts. Options: "Start with Windows" (recommended, can be changed later in Settings → Startup) and, only when missing, Tailscale and the WebView2 Runtime, installed with winget from the official sources only if you tick them. Software already present is not touched. The last page lists what is done and what is left to do by hand.
2. At the end `http://127.0.0.1:47100` opens. The **setup code** is in the PC Control Center tray icon.
3. Enter the code and choose a password (10 characters or more). The wizard ends on two-step verification (optional).

The installer is not signed: SmartScreen shows a warning (More info, Run anyway). With **Smart App Control** on, the program will not start until it is signed.

## Access from the phone

**Settings → Phone access** has a checklist:

1. **Tailscale connected** on the PC.
2. **HTTPS certificates** on: Tailscale admin console → DNS → HTTPS Certificates (once per account). Remote desktop needs HTTPS in the browser. The PC's name is written to public Certificate Transparency logs, so rename it in Tailscale first if it is personal.
3. **Publish** the page on the Tailscale network (same as `tailscale serve --bg 47100`). Only your Tailscale devices see it.
4. On the phone open the `https://<pc-name>.<tailnet>.ts.net` address shown and add it to the Home Screen, so remote desktop runs full screen.

**This device** tells whether the phone reaches the PC directly or through a relay. A relay (common on mobile data) makes remote desktop slower; if it stays on a relay, forwarding UDP port 41641 on the home router to this PC (Tailscale's own encrypted port) can give a direct connection. Prefer it to UPnP, which lets any program on the PC open ports.

The remote desktop chooses its **connection** by itself: WebRTC, or the WebSocket when WebRTC drops or is clearly slower. Both travel inside Tailscale. Options → Other shows the path and copies a report of what was measured.

## Security

- Password sign-in. With **Remember this device** on (it is, except on the PC itself) the password is asked once: the device stays signed in until you disconnect it in Settings, or do not use it for 90 days. A remembered phone opens the PC without asking anything, so keep its screen lock on. With it off, a new sign-in is needed after 30 minutes idle (configurable), after 12 hours in any case, and when the browser is closed.
- **Face ID, fingerprint or Windows Hello**: offered after the first password on a device that has one (not on the PC itself), or Settings → Session. It then takes the place of the password on that device, to confirm and to sign in; the password still works.
- Sensitive actions ask for the password again: power, uninstalls, permanent deletes, custom actions, starting and messaging AI agents and approving their commands, security changes, uploading, renaming, copying and moving files. One confirmation lasts 5 minutes. The remote desktop does not ask: whoever has a signed-in device in hand can use the PC.
- **Two-step verification (recommended)**: Settings → Two-step verification → Enable. Scan the QR code with an authenticator app and keep the 8 **recovery codes**. The other devices are signed out when you turn it on.
- Too many wrong attempts lock sign-in for a while and raise a notification.
- **Forgotten password**: on the PC, tray icon → Reset password (needs administrator). It also turns off two-step verification and shows a new setup code.
- **Block remote access**: tray icon → Block remote access. Open sessions close at once and nobody can connect until you unblock it.
- **Connected devices**: Settings → Connected devices lists the signed-in devices; "Disconnect" (with the password) signs out one of them or all the others, and deletes their Face ID or fingerprint: to get back in they need the password.
- Turning off two-step verification needs a code from the app or a recovery code.
- If Settings shows "Tailscale Funnel is on", the page may be reachable from the Internet: turn it off with `tailscale funnel reset` and publish the page again.
- The file manager does not change Windows, Program Files, other users' profiles or the service data (can be turned off in Settings → Files).

## Features

- **Dashboard and monitoring**: CPU, GPU, memory, disks, network, temperatures, processes, history and alerts. CPU temperatures come from HWiNFO (when sensor sharing is on) or LibreHardwareMonitor.
- **Block layout**: on the Dashboard (Edit layout, at the bottom) and in Now (pencil icon) drag any block to any position, or move it with the arrows. The layout is saved on that device, separately for portrait and landscape; Restore restores the default.
- **Remote desktop**: H.264 video (hardware encoder when available), audio, keyboard, mouse and touch, Ctrl+Alt+Del, lock screen and UAC prompts, volume, resolution (reverts after 15 seconds unless confirmed).
  - On a phone: **Trackpad** (the picture above, a touchpad below) or **Touch** (tap on the picture; hold and move to aim with a lens). Left, wheel, right and **Drag** are always in view; in Touch they choose what the next touch does.
  - **Actions**: send files to the PC's Download folder and paste them, get the files selected in Explorer, paste and copy text, a picture of the screen, open a link, dictate, hear the PC, and your own shortcuts (hold one to change them).
- **Apps**: open windows, Start menu, installed apps and uninstall, winget updates, startup programs, media controls, Discord links.
- **Webcam**: the PC webcam live, from the remote desktop (Options → Other).
- **Phone devices** (More → Devices): the phone as the PC's speaker and microphone, and the choice of the output and microphone Windows uses. The microphone needs [VB-CABLE](https://vb-audio.com/Cable/) on the PC (install it and restart): then choose "CABLE Output" in Discord or elsewhere. The phone must stay unlocked with the page open. Installing VB-CABLE may change Windows' default output: set it back from this page.
- **Phone webcam** (More → Devices → Webcam): the phone's camera becomes a real Windows 11 webcam, "Phone webcam", to choose in Discord, Zoom, Meet and other programs. Turn the switch on from the phone; or press "Use the phone" on the PC and confirm on the phone, which must have PC Control Center open. Front or back camera, upright or sideways. The phone must stay unlocked with the page open. Microphone quality: Voice uses little data (about 0.1 Mbit/s), Normal sounds full (about 0.2 Mbit/s), High is not compressed (about 0.8 Mbit/s); all three record the same untouched sound. "Reduce echo and noise" turns on the phone's echo and noise reduction, useful with the speaker on.
- **Second screen** (More → Devices): the phone or tablet becomes one more monitor of the PC, upright or sideways as you hold it; its size is in Options. The first time, tap where the phone stands next to the PC (right, left, above, below) and Windows puts it there; change it under the gear. "Exit" unplugs it at once; leaving the page in the background or losing the network unplugs it within about 15 seconds. It needs the Parsec driver on the PC: `winget install Parsec.ParsecVDD`.
- **Several devices at once**: up to four use the remote desktop together, each with its own picture; with a fifth, the one that has been there longest is closed. Phone and tablet can each be one more monitor. With **Options → Control → Trackpad and keyboard only** a phone shows no picture and moves the pointer on every monitor: for when you look at the PC, a TV, or a tablet used as a second screen.
- **Share** (More → Share): text and links to the PC and back, files to the folder you choose there (Download at first), without opening the remote desktop. On Android the installed app is in the share menu of the other apps; on an iPhone Tailscale's own entry sends files to Download with nothing to set up, and a shortcut, which the page explains step by step, uses your folder and takes text too.
- **Files**: search by name in the whole PC or in a folder, browse, previews, upload and download, rename, copy and move, recycle bin.
- **Tools**: cleanup of temporary files and shader caches with size preview, antivirus status and Defender scans, graphics driver, **Custom Actions 2.0** (URL, folder, app, volume, media presets or custom scripts, editable in place), and task history with live output.
- **Routines 2.0** (Tools → Routines): 4-step wizard with ready-made templates and live step-by-step progress. Chain actions (open/close app, open URL, volume, media, custom action, cleanup, Windows updates, Defender scan, pause, away mode, power) and run by one tap, schedule (`daily`, `weekdays`, `weekends`, `weekly`), at boot, or on app start/exit.
- **Command Palette (`Ctrl+K`)**: quick keyboard launcher for navigation, apps, routines, and custom actions from any page.
- **Notifications & Audit Log**: live search and category filter chips (Security, Power, Routines, AI agents, System, Monitoring, Remote desktop).
- **Notifications with the app closed**: More → Notifications → "Also with the app closed", on each device that should get them. They tell you when an AI agent has finished or needs you, a program you follow closes, the PC gets too hot, a disk is nearly full, a routine fails, or somebody signs in from a new device or is locked out. The device must be remembered; on an iPhone or iPad the app must be on the Home Screen. While they are on, the PC reads its temperatures also with no page open.
- **Tell me when it closes**: the bell next to a program in Apps → Open windows or Monitor → Processes. Useful for a long export, a render or a download. Store apps and folders do not have it: Windows keeps their program running after the window is closed.
- **System Diagnostics** (Settings → System diagnostics): runtime health snapshot showing version, uptime, service memory/threads/handles, helper status, database size, active streams, and sensor engine (`pcc ctl doctor` from CLI).
- **MCP Server & CLI (`pcc mcp` / `pcc ctl`)**: built-in `stdio` Model Context Protocol server exposing 15 tools (`read`, `control`, `danger` scopes) strictly over `127.0.0.1` loopback for Claude Desktop, Cursor, VS Code, and Antigravity. Create scoped local tokens in **Settings → AI Agents & MCP**. See [AGENT_SKILL.md](AGENT_SKILL.md).
- **Agents**: any agent. CLIs found on the PC (Codex, Gemini CLI, Aider, OpenCode, Copilot CLI…) and your own agents (name + command) open in the web terminal; windowed AI apps (ChatGPT, Claude, Gemini, Cursor…) start on the PC and open the remote desktop. Claude Code also has sessions with permission requests approved from the phone, per-project profiles, session history and resume. A web **terminal** (PowerShell, Command Prompt, WSL, interactive CLIs) that keeps running when the page closes.
- **Power**: shut down and restart (also scheduled), sleep, hibernate when enabled, lock.
- **Away mode** (Power): for leaving the PC on while you are away, when Wake-on-LAN is not available. A low-power scheme of its own (CPU at 30% without boost, screen off after 1 minute, never sleeps), pause, and optionally browsers, games and launchers closed. Remote access keeps working, slower. "Back to normal" or the next restart restores the previous power scheme.
- **Pause** (Dashboard → Pause, or the tray icon): for 15 minutes, 1 hour, 2 hours or until resumed. Monitoring, charts and network traffic stop, the remote desktop, webcam and phone devices in use are closed, and the service uses almost no CPU (the remote desktop starts again if you open it). Sign-in, power and routines keep working. It resumes by itself when the time is up and after every restart.
- **Window on the PC**: double-click the tray icon (needs the WebView2 Runtime, otherwise the browser opens). Closing it keeps it in the tray.

## Wake-on-LAN

A PC that is off cannot run the site, and a browser cannot send the "magic packet": the router (FRITZ!Box) sends it. Power → Remote power-on checks the requirements, fixes the Windows ones (only after you confirm, and they can be undone) and lists the ones to do by hand:

1. **BIOS** (ASUS): Advanced → APM Configuration → "Power On By PCI-E" Enabled and "ErP Ready" Disabled.
2. **FRITZ!Box**: Home Network → Network → edit the PC → enable Wake on LAN and "Always assign this network device the same IPv4 address".
3. **From outside home**: the FRITZ!Box opens only from the home network. Internet → Permit Access → VPN (WireGuard) → add the phone and import the configuration into the WireGuard app.
4. Run the two **tests** (from sleep and from shutdown): the feature shows "Ready" only after a test succeeded.

To power on from outside: turn on the FRITZ!Box VPN, open `http://192.168.178.1` → Home Network → the PC → "Start computer", then switch back to Tailscale. If the PC does not answer, the site (kept on the phone) shows the same steps and waits up to 4 minutes: it shows "On" only when the PC really answers, otherwise it lists the likely causes. On iPhone only one VPN can be on at a time.

## Updates and portable version

Settings → Updates shows a new version and installs it after the password; settings and data stay, and if the new version does not start the previous one comes back. Without installing: the portable zip on the Releases page (fewer features). Details in the [README](../README.md#updates).

## Uninstall

Windows Settings → Apps → PC Control Center → Uninstall. You are asked whether to delete settings, password and history (`C:\ProgramData\PCControlCenter`). Uninstalling restores the Windows policy changed for Ctrl+Alt+Del.

## Known limits

- x64 only; remote desktop shows one monitor at a time.
- DRM-protected content shows black; some exclusive full-screen games may not be captured.
- iPhone: audio starts after a tap and stops when the screen locks or the app goes to the background.
- Remote desktop data use: about 1–1.5 GB per hour at 720p.
- Agents: permission requests, costs and history are for Claude Code only. Other agents run interactively in the terminal or as apps in the remote desktop.
- Claude Code approvals use the Agent SDK control protocol, which is not a documented CLI API: a Claude Code update may need an adjustment.
