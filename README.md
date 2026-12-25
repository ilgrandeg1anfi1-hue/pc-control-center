<div align="center">

<picture><source media="(prefers-color-scheme: dark)" srcset="site/logo.svg"><img src="docs/media/logo-on-light.svg" width="72" alt=""></picture>

# PC Control Center

**Your PC stays home. You don't have to.**<br>
Control your Windows PC from your phone or AI agents: live remote desktop, hardware sensors, apps, files, power, and a native **Model Context Protocol (MCP) server** (`pcc mcp`).<br>
It runs on the PC itself and answers only on your private Tailscale network (and strictly `127.0.0.1` loopback for MCP/CLI tokens).

[![Latest release](https://img.shields.io/github/v/release/ilgrandeg1anfi1-hue/pc-control-center?label=release&color=0066cc)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)
[![MIT licence](https://img.shields.io/badge/licence-MIT-30d158)](LICENSE)
[![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-1d2028)](#requirements)
[![MCP Server](https://img.shields.io/badge/MCP-stdio%20server%20(15%20tools)-6f42c1)](#model-context-protocol-mcp-server)
[![CI](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/actions/workflows/ci.yml/badge.svg)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/actions/workflows/ci.yml)

**[Download for Windows](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** · [MCP Server](#model-context-protocol-mcp-server) · [Website](https://ilgrandeg1anfi1-hue.github.io/pc-control-center/) · [User guide](docs/GUIDE.md) · [Agent skill](docs/AGENT_SKILL.md) · [Italiano](README.it.md)

<a href="https://ilgrandeg1anfi1-hue.github.io/pc-control-center/"><img src="docs/media/readme-hero.jpg" alt="PC Control Center: the live dashboard of a Windows PC on a monitor and on a phone" width="900"></a>

</div>

## See it work

Real recordings of the app controlling a real PC, nothing mocked up.

<table>
  <tr>
    <td width="30%" valign="top"><img src="docs/media/demo-phone.webp" alt="On a phone: the dashboard with the PC's live screen, then Open desktop and taps on the PC" width="100%"></td>
    <td valign="top">
      <img src="docs/media/demo-remote.webp" alt="Remote desktop on a phone held sideways: taps open pages of a website on the PC" width="100%"><br><br>
      <img src="docs/media/demo-monitor.webp" alt="The monitor in a desktop browser: graphics card load and temperature updating every second" width="100%">
    </td>
  </tr>
</table>

## Why PC Control Center

- **One app for the whole PC.** Remote desktop, hardware monitor, phone-as-device, Windows upkeep, routines, files and a terminal usually take five apps and five accounts. Here they share one page, served by the PC.
- **Private by design.** No open ports, no account with us, no server of ours in the middle. The page exists only on your Tailscale network.
- **Nothing to install on the phone.** It is a web app: open it in any modern browser and add it to the Home Screen.
- **Agent-native by default.** Built-in `stdio` MCP server (`pcc mcp`, 15 tools) and JSON CLI (`pcc ctl`) with scoped loopback-only tokens for Claude Desktop, Cursor, VS Code, and Antigravity.
- **Free, with no catch.** MIT licence, including for work. No subscription, no "personal use only" clause.

## Features

<table>
  <tr>
    <td width="50%" valign="top">
      <h3>Remote desktop</h3>
      Hardware-encoded H.264 with Opus audio, over WebRTC inside your tailnet with a WebSocket fallback. Touch, trackpad gestures, mouse, keyboard and a shortcut bar. Ctrl+Alt+Del, the lock screen and UAC prompts, shared clipboard.<br><br>
      <img src="site/media/remote-land.webp" alt="The PC's desktop on a phone held sideways" width="100%">
    </td>
    <td width="50%" valign="top">
      <h3>Live monitoring</h3>
      CPU, GPU, memory, disks, network, temperatures and fans every second, from LibreHardwareMonitor or HWiNFO. Up to 30 days of history, processes and alerts. Notifications on the phone, also with the app closed: an agent that has finished or needs you, a program you follow that closes, high temperatures, full disks.<br><br>
      <img src="site/media/monitor.webp" alt="An hour of graphics card load and temperature" width="100%">
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>The phone as a device of the PC</h3>
      Second screen (Parsec VDD), webcam (Windows 11), microphone (VB-CABLE) and speaker. Each shows up in Windows like any other device.<br><br>
      <img src="site/media/devices.webp" alt="Phone devices: microphone quality and speaker" width="60%">
    </td>
    <td valign="top">
      <h3>Now</h3>
      A side screen that follows the app in front on the PC, with its notifications and shortcuts, and names the coding agent at work in the terminal.<br><br>
      <img src="site/media/now.webp" alt="The Now screen on a phone" width="60%">
    </td>
  </tr>
  <tr>
    <td valign="top">
      <h3>Upkeep, routines and tools</h3>
      Windows Update, app updates through winget, Defender scans, graphics driver, cleanup with sizes shown first, and System Diagnostics. **Routines 2.0** (4-step wizard, templates, schedules, boot and app triggers, live step-by-step progress), **Custom Actions 2.0**, and a global **Command Palette (`Ctrl+K`)**.<br><br>
      <img src="site/media/tools.webp" alt="Windows Update and the cleanup list with sizes" width="100%">
    </td>
    <td valign="top">
      <h3>Power, files, apps, agents</h3>
      Shut down, restart, sleep and lock, also on a timer; guided Wake-on-LAN; away mode. Files with previews and uploads. Apps, Start menu, startup programs, media, and searchable security audit log. Claude Code sessions with phone approvals, Codex / Gemini CLI / Aider / custom agents, and a web terminal (PowerShell, CMD, WSL).<br><br>
      <img src="site/media/power.webp" alt="Power actions on a phone" width="48%"> <img src="site/media/ai.webp" alt="AI agents on a phone" width="48%">
    </td>
  </tr>
</table>

The interface is in English, with Italian available in Settings. It is an installable PWA that works in portrait, landscape, on tablets and in any desktop browser, in dark or light.

## Model Context Protocol (MCP) Server

PC Control Center includes a built-in **Model Context Protocol (MCP) server** over `stdio` (`pcc mcp`, JSON-RPC 2.0, protocol `2024-11-05`, implemented in [`src/Pcc/Agents/McpServer.cs`](src/Pcc/Agents/McpServer.cs)) and a deterministic JSON CLI (`pcc ctl`, [`src/Pcc/Agents/ControlCli.cs`](src/Pcc/Agents/ControlCli.cs)).

AI clients such as **Claude Desktop**, **Cursor**, **VS Code**, and **Antigravity** can connect locally to inspect hardware sensors, capture desktop screenshots, launch/focus apps, control media and volume, run routines, and manage power state deterministically with zero cloud relay.

### Quick setup

1. Open **Settings → AI Agents & MCP** (or run `pcc token create <name> --scopes read,control --save`) to create a scoped local token (`pcc_ag_...`).
2. Add the MCP server to your client configuration (e.g. `claude_desktop_config.json`, `.cursor/mcp.json`, or `~/.gemini/config/mcp_config.json`):

```json
{
  "mcpServers": {
    "pc-control-center": {
      "command": "C:\\Program Files\\PC Control Center\\pcc.exe",
      "args": ["mcp"],
      "env": {
        "PCC_TOKEN": "pcc_ag_YOUR_TOKEN_HERE"
      }
    }
  }
}
```

### Exposed MCP tools (15)

| Tool | Scope | Description |
|---|---|---|
| `pc_status` | `read` | Live CPU, GPU, RAM, disk, network, temperatures, uptime, active foreground window, pause mode, and power capabilities. |
| `pc_screenshot` | `read` | Live JPEG desktop screenshot returned as MCP image content for visual verification. |
| `system_diagnostics` | `read` | Service health diagnostics: version, uptime, memory/threads/handles, helper status, database size, active streams, and sensor engine. |
| `processes_list` | `read` | Lists running Windows processes sorted by CPU and memory usage (optional `query` and `limit`). |
| `apps_list` | `read` | Lists launchable Start menu applications (optional `query` filter). |
| `apps_launch` | `control` | Launches a Start menu application by ID or name substring and verifies its window appeared. |
| `windows_list` | `read` | Lists open desktop windows with numeric handle, title, and process name. |
| `windows_focus` | `control` | Focuses an open window by numeric `handle` or `title` substring. |
| `windows_close` | `control` | Gracefully closes an open desktop window (`WM_CLOSE`) by `handle` or `title` substring and verifies closure. |
| `media_control` | `control` | Inspects or controls active Windows media playback (`status`, `play`, `pause`, `toggle`, `next`, `prev`). |
| `volume_control` | `control` | Reads or sets master audio `level` (0–100) and `muted` state. |
| `routines_list` | `read` | Lists saved PC Control Center routines with ID, name, schedule, and steps. |
| `routines_run` | `control` | Executes a saved routine by ID or name (optional `wait: true` polling). |
| `power_action` | `control` / `danger` | Controls power state (`lock`, `sleep`, `hibernate`, `restart`, `shutdown`, `cancel`). Destructive `shutdown`/`restart` default to `dryRun: true` unless `dryRun: false` is explicitly passed. |
| `mode_set` | `control` | Switches PC Control Center between `active` and `paused` mode. |

### MCP security boundaries

- Scoped Bearer tokens (`read`, `control`, `danger`) are accepted **strictly on `127.0.0.1` loopback** without proxy headers and can never cross Tailscale.
- Agent tokens cannot modify passwords, TOTP, settings, or other tokens.
- See [`docs/AGENT_SKILL.md`](docs/AGENT_SKILL.md) for the recommended `Observe → Act → Verify` agent protocol.

## How it works

```mermaid
flowchart LR
  P["Phone, tablet or browser<br/>(the PWA)"] -- "HTTPS inside your tailnet<br/>WireGuard, end to end" --> T["Tailscale on the PC<br/>tailscale serve"]
  T --> S["pcc.exe service<br/>127.0.0.1:47100 only"]
  P -. "remote desktop video and input<br/>WebRTC over UDP, tailnet addresses only" .-> L["pcc-link.exe"]
  L --- S
  S --- H["Helpers in the user and console sessions<br/>apps, files, capture, input, audio"]
```

Nothing listens on your router or the internet, and there is no PC Control Center server. On its own it only asks GitHub for updates, once a day. Notifications with the app closed are off until you turn them on: they then travel, encrypted, through your browser's push service (Apple, Google, Mozilla or Microsoft).

## How it compares

| | PC Control Center | TeamViewer, AnyDesk | Chrome Remote Desktop | RustDesk | Unified Remote | KDE Connect |
|---|---|---|---|---|---|---|
| On the phone | browser, nothing to install | app | app | app | app | app |
| See and control the screen | yes | yes | yes | yes | paid version | not listed (remote mouse and keyboard) |
| Where the traffic goes | your Tailscale network only | vendor servers broker it | Google servers broker it | public relay or your own server | your local network | your local network |
| Account | Tailscale (free) | vendor account | Google account | none | not stated | none, devices pair |
| Hardware sensors and history | built in | paid add-on (TeamViewer) | not listed | not listed | not listed | not listed |
| Phone as PC device (2nd screen, webcam, mic) | built in | not listed | not listed | not listed | not listed | not listed |
| Routines, upkeep and power | built in (wizard, schedules, app triggers) | through screen; wake/restart on some plans | through screen | through screen | power and wake remotes | custom commands |
| Native AI / MCP server & CLI | built in (`pcc mcp`, 15 tools, loopback only) | not listed | not listed | not listed | not listed | not listed |
| Source code | open (MIT) | closed | closed | open (AGPL-3.0) | closed | open (GPL) |
| Free to use | home and work | personal, non-commercial only | yes | yes | basic version | yes |
| Computers it controls | Windows 10/11 | Windows, macOS, Linux | Windows, macOS, Linux | Windows, macOS, Linux | Windows, macOS, Linux | Linux, Windows, macOS |

Checked on each vendor's own website in December 2026; "not listed" means we found no such feature there. Choose another tool if you need to help other people's computers, control a Mac or Linux machine, stream games at the lowest latency (Sunshine and Moonlight are made for that) or want a fully supported commercial product. PC Control Center is a one-person project for your own PC.

## Requirements

| | Minimum | Recommended |
|---|---|---|
| Windows | 10 version 2004, x64 | 11, x64 |
| Memory | 4 GB | 8 GB |
| Disk | 250 MB | 500 MB |
| Graphics | any | GPU with a hardware H.264 encoder (NVIDIA, AMD, Intel) for smooth remote desktop |
| Phone access | [Tailscale](https://tailscale.com/download) on the PC and the phone, same account, HTTPS certificates on | same |
| Window on the PC | – (the browser is used) | Microsoft Edge WebView2 Runtime (already on Windows 11) |

Nothing else is needed: the .NET runtime is inside the program.

Optional, for single features:

| Feature | Needs on the PC |
|---|---|
| Phone as a second screen | [Parsec Virtual Display Driver](https://github.com/nomi-san/parsec-vdd) (`winget install Parsec.ParsecVDD`) |
| Phone as the PC's microphone | [VB-CABLE](https://vb-audio.com/Cable/) |
| Phone as a webcam | Windows 11 (the virtual camera API is not in Windows 10) |
| Temperatures and fans on some boards | HWiNFO with "Shared Memory Support" |

## Install

| Download | Best for | Direct link |
|---|---|---|
| **Windows Installer** (`~70 MB`) | Daily use: Windows service, lock screen & UAC access, auto-start, signed in-app updates | **[Download Setup `.exe`](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** |
| **Portable ZIP** (`~70 MB`) | Trying it out without installing (no service, no UAC/lock screen capture) | **[Download Portable `.zip`](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** |

1. Open **[Releases](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** and download `PCControlCenter-Setup-<version>.exe`.
2. Run it. Windows asks for administrator rights (the program runs as a Windows service).
3. Optional ticks install Tailscale and WebView2 if they are missing (from the official winget sources).
4. At the end the browser opens `http://127.0.0.1:47100`. Enter the setup code shown by the PC Control Center icon in the notification area, then choose a password.
5. From the phone: Settings › Access from the phone shows the address to open over Tailscale. Add it to the Home Screen.

The installer is not signed yet: SmartScreen shows "Windows protected your PC". Choose **More info › Run anyway**. Smart App Control blocks unsigned programs entirely; on those PCs it has to be turned off to install.

Running it again repairs or upgrades the install; there is never a second copy.

### Portable version

`PCControlCenter-Portable-<version>.zip`: extract it anywhere and run `pcc.exe`. A window shows the address and the setup code, and the browser opens. Data stays in the `data` folder next to `pcc.exe`, so the whole folder can move to another PC.

Limits, because there is no Windows service: it stops when its window closes and does not start with Windows; remote desktop cannot see the lock screen or UAC prompts; some sensors and system tools need `pcc.exe` started as administrator; no in-app updates. The service can never be installed from a portable folder (a SYSTEM service must run from a folder only administrators can change).

### Updates

The installed version checks GitHub once a day. **Settings › Updates** shows a new version with its notes; **Install** asks for the password, downloads the installer, checks it against the release's `SHA256SUMS.txt`, whose signature must match the project's release key, and runs it. The connection drops for about a minute. New versions also install by themselves, with the same checks, when nobody has used the PC for 10 minutes and no remote desktop, job, terminal or full-screen app is running; the switch is in the same place.

Settings, password and history are kept. Before upgrading, the installer saves the current version and its database; if the new version does not start, it puts them back and the app reports it. Downloading a newer setup from Releases and running it does the same.

### Uninstall

Windows Settings › Apps › PC Control Center › Uninstall. It removes the service, its processes, the Start menu entry and the program files. It then asks whether to delete settings, password and history too: **No** (the default) keeps them for a later reinstall.

Silent uninstall: `unins000.exe /VERYSILENT` keeps the data; add `/PURGE` to delete it.

### Where things are

| What | Where |
|---|---|
| Program | `C:\Program Files\PC Control Center` |
| Settings, password hash, history, update log | `C:\ProgramData\PCControlCenter` (readable by SYSTEM and administrators only) |
| The PC window's browser data | `%LOCALAPPDATA%\PCControlCenter` |
| Portable | the `data` folder next to `pcc.exe` |

## Security

- The service listens only on `127.0.0.1:47100`; other devices reach it through `tailscale serve` on your private tailnet. While a remote desktop session is open, `pcc-link.exe` also receives UDP on the PC's Tailscale addresses only; one firewall rule allows it, from tailnet addresses only. Nothing is opened on the router or to the Internet.
- Password (PBKDF2), optional two-step verification with recovery codes, lockout after repeated failures. A device can be remembered, and use Face ID, a fingerprint or Windows Hello in place of the password. Sensitive actions (power, uninstalls, permanent deletes, terminal and agents, writing files) ask for it again. The remote desktop needs only the sign-in.
- Signed-in devices are listed and can be revoked; the tray icon blocks all remote access in one click; a warning appears if Tailscale Funnel could expose the page.
- Releases are built by GitHub Actions from this repository, with `SHA256SUMS.txt` and [build provenance](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations): `gh attestation verify PCControlCenter-Setup-<version>.exe --repo ilgrandeg1anfi1-hue/pc-control-center`.
- Reporting a vulnerability: [SECURITY.md](SECURITY.md).

## Privacy

- No telemetry, analytics or crash reports are sent anywhere. On its own it only checks for updates once a day, through the GitHub API (releases of this repository).
- Notifications with the app closed are optional. The PC encrypts them for your device; the push service of its browser (Apple, Google, Mozilla or Microsoft) carries them and sees when they are sent and how long they are, not what they say.
- Metrics history, events and settings stay in `C:\ProgramData\PCControlCenter` on the PC.
- Opening the PC's webcam, the remote desktop or the phone's devices shows a notice on the PC and is written to the app's event history.
- Audio, video and the phone's camera travel between your devices inside your tailnet; they are not recorded.

## FAQ

<details><summary><b>Why do I need Tailscale?</b></summary>

It connects your phone to your PC privately, without opening ports on your router, on home Wi-Fi or mobile data alike. A free personal account is enough; use the same one on the PC and the phone.
</details>

<details><summary><b>Does the phone need an app?</b></summary>

No. Any modern browser on iPhone or Android opens it; add it to the Home Screen and it runs full screen.
</details>

<details><summary><b>How much data does the remote desktop use?</b></summary>

At 720p, about 1 to 1.5 GB an hour. The quality adapts to the network.
</details>

<details><summary><b>What doesn't the remote desktop show?</b></summary>

DRM-protected video shows black and some games in exclusive full screen can't be captured. With several monitors you choose which one to see.
</details>

<details><summary><b>Anything to know on iPhone?</b></summary>

Sound starts after a tap and stops when the screen locks or you switch app. Add the page to the Home Screen so the desktop runs full screen.
</details>

## Troubleshooting

| Problem | What to do |
|---|---|
| "Windows protected your PC" | More info › Run anyway (the installer is not signed). |
| Setup says port 47100 is in use | Another program uses it. Find it with `netstat -ano \| findstr :47100` (last column = process id), close it and run the setup again. |
| The page at `http://127.0.0.1:47100` does not open | Services › PC Control Center must be *Running*. If it does not start, run the setup again. The error is in Event Viewer › Windows Logs › Application, or printed by `pcc.exe install` from an administrator prompt in the program folder. |
| Lost setup code | Notification-area icon › Setup code, or as administrator: `"C:\Program Files\PC Control Center\pcc.exe" setup-code`. |
| Forgot the password | Notification-area icon › Reset password (asks for administrator rights; also turns off two-step verification). |
| The phone cannot reach the PC | Tailscale signed in with the same account on both, HTTPS certificates enabled in the Tailscale admin console, then Settings › Access from the phone › Publish. |
| Temperatures or fans missing | Install HWiNFO with "Shared Memory Support", or start the portable version as administrator. |
| The window opens in the browser | Install the WebView2 Runtime (setup option, or `winget install Microsoft.EdgeWebView2Runtime`). |
| An update failed | The previous version is back automatically. Details in `C:\ProgramData\PCControlCenter\updates\update.log`; download the setup from Releases and run it. |

Questions and bugs: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues).

## Roadmap

What is known to be next, from the [changelog](CHANGELOG.md)'s open points. Not promises, no dates.

- [ ] Test the 0.9 microphone, webcam page and second screen on a real iPhone and Android phone (verified so far on an emulated phone)
- [ ] Second screen placement with several physical monitors (covered by unit tests only)
- [ ] A code-signed installer, so SmartScreen stops warning
- [ ] More interface languages (each one is a single dictionary file in `web/src/lib/locales/`)

## Build

Requires the .NET 10 SDK, Node 22.12+ (23.6+ for `tests/context.test.mjs`, which imports TypeScript directly), Go (version in `src/link/go.mod`) for the WebRTC sidecar `pcc-link.exe`, [Zig](https://ziglang.org/) for the virtual camera `pcc-cam.dll` (`installer/build-cam.ps1`) and Inno Setup 6.

```bash
cd web && npm ci && npm run build   # frontend -> src/Pcc/wwwroot
cd src/Pcc && dotnet build          # backend
pwsh installer/build.ps1            # tests + single-file publish + installer + portable zip + SHA256SUMS.txt in dist-installer/
```

Development instance on port 47199 with throwaway data:

```bash
source tests/dev.sh && start fresh
api $B/api/metrics
stop
```

## Architecture

One executable, `pcc.exe`, runs in several roles:

- `service`: Windows service (LocalSystem), Kestrel on `127.0.0.1:47100`, auth, monitoring, power, system tools, updates
- `user`: helper in the signed-in user's session (apps, files, media, terminal, tray)
- `desktop`: SYSTEM helper in the console session (capture, input, audio, secure desktop)
- `run`: everything in one process as the current user (development and the portable version)

Helpers listen on named pipes restricted to SYSTEM. `pcc-link.exe` (Go) carries the remote desktop over WebRTC. The frontend is Svelte 5 + Vite in `web/`; the website is static HTML in `site/`, published by the Pages workflow.

## Tests

| What | Command |
|---|---|
| Unit | `cd src/Pcc.Tests && dotnet test` |
| Frontend types | `cd web && npm run check` |
| UI (Playwright) | `node tests/ui/<monitor\|remote\|system\|files\|agents\|totp>.mjs <base> <shots-dir>` |
| Installer (elevated) | `pwsh installer/test-install.ps1` (upgrade, restore, uninstall, reinstall; keeps the data) |
| Installed service | `bash tests/integration/service.sh -` |
| Security | `bash tests/integration/security.sh` |

## Releasing

1. Set the new version in `src/Pcc/Pcc.csproj`, `web/package.json` (and `npm install --package-lock-only`), `site/index.html`, `site/it/index.html` and `.github/ISSUE_TEMPLATE/bug.yml` (CI checks they match).
2. Add a `## <version> (<date>)` section at the top of `CHANGELOG.md`: it becomes the release notes.
3. Commit, push to `main`, wait for CI.
4. `git tag v<version> && git push origin v<version>`.

The **Release** workflow builds, tests the installer on a clean Windows runner (upgrade from the latest release, restore after a failed upgrade, uninstall, purge, portable) and creates a draft release with the installer, the portable zip and `SHA256SUMS.txt` ready for offline signing ([docs/SIGNING.md](docs/SIGNING.md)) before publishing. Installed copies see a published release within a day. Run the workflow by hand (Actions › Release › Run workflow) to build and test without publishing.

## Contributing

Bug reports and ideas: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues) (templates ask for the version and the steps). Pull requests are welcome; keep them small, run the unit tests and `npm run check`, and describe how you tested on a real PC. Security problems go through [SECURITY.md](SECURITY.md), not public issues.

## License

MIT. Third-party components and their licenses: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Not affiliated with Microsoft, Tailscale, Anthropic or the other products named here.
