# PC Control Center: user guide

Control this PC from a phone or another computer through the browser: remote desktop, monitoring, apps, files, tools, agents and power. It works only on your private Tailscale network; nothing is exposed to the internet.

Requirements: Windows 10 2004 or later (x64), a free Tailscale account, Tailscale on the PC and on the phone with the same account.

An Italian version of this guide is in [GUIDA.md](GUIDA.md).

## Install

1. Run `PCControlCenter-Setup-<version>.exe` and accept the administrator prompt. The program goes to `C:\Program Files\PC Control Center` and the **PC Control Center** service starts with Windows.
2. At the end `http://127.0.0.1:47100` opens. The **setup code** is in the PC Control Center tray icon.
3. Enter the code and choose a password (10 characters or more). The wizard ends on two-step verification (optional).

The installer is not signed: SmartScreen shows a warning (More info, Run anyway). With **Smart App Control** on, the program will not start until it is signed.

## Access from the phone

**Settings → Phone access** has a checklist:

1. **Tailscale connected** on the PC.
2. **HTTPS certificates** on: Tailscale admin console → DNS → HTTPS Certificates (once per account). Remote desktop needs HTTPS in the browser. The PC's name is written to public Certificate Transparency logs, so rename it in Tailscale first if it is personal.
3. **Publish** the page on the Tailscale network (same as `tailscale serve --bg 47100`). Only your Tailscale devices see it.
4. On the phone open the `https://<pc-name>.<tailnet>.ts.net` address shown and add it to the Home Screen, so remote desktop runs full screen.

**This device** tells whether the phone reaches the PC directly or through a relay. A relay (common on mobile data) makes remote desktop slower; enabling UPnP on the home router usually gives a direct connection.

## Security

- Password sign-in; a new sign-in is required after 30 minutes idle (configurable) and after 12 hours in any case. The cookie does not survive closing the browser.
- Sensitive actions ask for the password again: power, uninstalls, permanent deletes, custom actions, agent projects, security changes.
- **Two-step verification (recommended)**: Settings → Two-step verification → Turn on. Scan the QR code with an authenticator app and keep the 8 **recovery codes**.
- Too many wrong attempts lock sign-in for a while and raise a notification.
- **Forgotten password**: on the PC, tray icon → Reset password (needs administrator). It also turns off two-step verification and shows a new setup code.
- **Pause**: tray icon → Pause remote access (15 minutes, 1 hour or until resumed). Open sessions close at once.
- The file manager does not change Windows, Program Files, other users' profiles or the service data (can be turned off in Settings → Files).

## Features

- **Dashboard and monitoring**: CPU, GPU, memory, disks, network, temperatures, processes, history and alerts. CPU temperatures come from HWiNFO (when sensor sharing is on) or LibreHardwareMonitor.
- **Remote desktop**: H.264 video (hardware encoder when available), audio, keyboard, mouse and touch, Ctrl+Alt+Del, lock screen and UAC prompts, volume, resolution (reverts after 15 seconds unless confirmed).
- **Apps**: open windows, Start menu, installed apps and uninstall, winget updates, startup programs, media controls.
- **Files**: browse, previews, upload and download, rename, copy and move, recycle bin.
- **Tools**: cleanup of temporary files and shader caches with size preview, antivirus status and Defender scans, graphics driver, custom actions, task history with live output.
- **Agents**: Claude Code sessions with permission requests approved from the phone, per-project profiles, session history and resume. A web **terminal** (PowerShell, Command Prompt, WSL, interactive CLIs) that keeps running when the page closes.
- **Power**: shut down and restart (also scheduled), sleep, hibernate when enabled, lock.

## Wake-on-LAN

A PC that is off cannot receive commands: you need an always-on device on the same network. Power → Remote power-on shows the MAC address and the network adapter state. Once:

1. **BIOS/UEFI**: enable "Power On By PCI-E" (or "Wake on LAN") and disable ErP/EuP.
2. **Windows**: keep "Magic Packet" enabled in the adapter's advanced properties. Fast startup can prevent wake from shutdown; the page shows whether it is on.
3. **Router**: use the router's Wake-on-LAN feature with the PC's MAC address, or a WoL app on an always-on device in the LAN.

## Uninstall

Windows Settings → Apps → PC Control Center → Uninstall. You are asked whether to delete settings, password and history (`C:\ProgramData\PCControlCenter`). Uninstalling restores the Windows policy changed for Ctrl+Alt+Del.

## Known limits

- One monitor; x64 only.
- DRM-protected content shows black; some exclusive full-screen games may not be captured.
- iPhone: audio starts after a tap and stops when the screen locks or the app goes to the background.
- Remote desktop data use: about 1–1.5 GB per hour at 720p.
- Claude Code approvals use the Agent SDK control protocol, which is not a documented CLI API.
