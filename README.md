# PC Control Center

**Your PC stays home. You don't have to.** Control a Windows PC from your phone's browser over your Tailscale network. No open ports, no cloud account.

[![Download for Windows](https://img.shields.io/github/v/release/ilgrandeg1anfi1-hue/pc-control-center?label=Download%20for%20Windows&style=for-the-badge)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)

**English** · [Italiano](README.it.md) · [Project page](https://ilgrandeg1anfi1-hue.github.io/pc-control-center/) · [User guide](docs/GUIDE.md)

- Remote desktop: H.264 video, Opus audio, shared clipboard, shortcut bar, touch, keyboard, lock screen and UAC
- The phone as the PC's microphone, speaker, webcam or second screen
- Webcam view, with a notice on the PC while it is open
- Live monitoring: CPU, GPU, memory, disks, network, temperatures, processes
- Routines: chained steps run with one tap, on a schedule or at boot
- Apps, files, power, Windows Update, cleanup tools, Defender scans
- Web terminal and coding-agent sessions with approvals from the phone

The interface is in English, with Italian available in Settings.

## Why PC Control Center

Most remote-access tools do one thing: show the screen. PC Control Center is for the person who leaves a Windows PC at home and wants all of it from the phone: the desktop, but also what the PC is doing, its power, its apps and files, and the phone's own microphone, camera and screen lent to the PC.

| | PC Control Center | TeamViewer, AnyDesk | Chrome Remote Desktop | RustDesk | Sunshine + Moonlight |
|---|---|---|---|---|---|
| On the phone | the browser, nothing to install | app | app | app | app |
| Where the traffic goes | your own Tailscale network only | vendor's servers broker the connection | Google's servers broker the connection | vendor's or your own relay | direct, or your own VPN |
| Account needed | Tailscale only | vendor account | Google account | none, or your own server | none |
| Source code | open (MIT) | closed | closed | open (AGPL-3.0) | open (GPL-3.0) |
| Beyond the screen | monitoring, routines, power, files, apps, Windows Update, terminal, AI agents; phone as microphone, speaker, webcam, second screen | file transfer, management features (paid plans) | file transfer | file transfer, address book | low-latency game streaming |
| PC side | Windows 10/11 only | Windows, macOS, Linux | Windows, macOS, Linux | Windows, macOS, Linux | Windows, Linux, macOS |

Choose another tool if you need to help other people's computers, control a Mac or Linux machine, or a fully supported commercial product. PC Control Center is a one-person project for your own PC.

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

1. Open **[Releases](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)** and download `PCControlCenter-Setup-<version>.exe`.
2. Run it. Windows asks for administrator rights (the program runs as a Windows service).
3. Optional ticks install Tailscale and WebView2 if they are missing (from the official winget sources).
4. At the end the browser opens `http://127.0.0.1:47100`. Enter the setup code shown by the PC Control Center icon in the notification area, then choose a password.
5. From the phone: Impostazioni › Accesso dal telefono shows the address to open over Tailscale.

The installer is not signed yet: SmartScreen shows "Windows protected your PC". Choose **More info › Run anyway**. Smart App Control blocks unsigned programs entirely; on those PCs it has to be turned off to install.

Running it again repairs or upgrades the install; there is never a second copy.

## Portable version

`PCControlCenter-Portable-<version>.zip`: extract it anywhere and run `pcc.exe`. A window shows the address and the setup code, and the browser opens. Data stays in the `data` folder next to `pcc.exe`, so the whole folder can move to another PC.

Limits, because there is no Windows service: it stops when its window closes and does not start with Windows; remote desktop cannot see the lock screen or UAC prompts; some sensors and system tools need `pcc.exe` started as administrator; no in-app updates. The service can never be installed from a portable folder (a SYSTEM service must run from a folder only administrators can change).

## Updates

The installed version checks GitHub once a day. **Impostazioni › Aggiornamenti** shows a new version with its notes; **Installa** asks for the password, downloads the installer, checks it against the release's `SHA256SUMS.txt` and runs it. The connection drops for about a minute.

Settings, password and history are kept. Before upgrading, the installer saves the current version and its database; if the new version does not start, it puts them back and the app reports it. Downloading a newer setup from Releases and running it does the same.

## Uninstall

Windows Settings › Apps › PC Control Center › Uninstall. It removes the service, its processes, the Start menu entry and the program files. It then asks whether to delete settings, password and history too: **No** (the default) keeps them for a later reinstall.

Silent uninstall: `unins000.exe /VERYSILENT` keeps the data; add `/PURGE` to delete it.

## Where things are

| What | Where |
|---|---|
| Program | `C:\Program Files\PC Control Center` |
| Settings, password hash, history, update log | `C:\ProgramData\PCControlCenter` (readable by SYSTEM and administrators only) |
| The PC window's browser data | `%LOCALAPPDATA%\PCControlCenter` |
| Portable | the `data` folder next to `pcc.exe` |

## Security

- The service listens only on `127.0.0.1:47100`; other devices reach it through `tailscale serve` on your private tailnet. While a remote desktop session is open, `pcc-link.exe` also receives UDP on the PC's Tailscale addresses only; one firewall rule allows it, from tailnet addresses only. Nothing is opened on the router or to the Internet.
- Password (PBKDF2), optional two-step verification, lockout after repeated failures; sensitive actions ask for the password again.
- Releases are built by GitHub Actions from this repository, with `SHA256SUMS.txt` and [build provenance](https://docs.github.com/actions/security-for-github-actions/using-artifact-attestations): `gh attestation verify PCControlCenter-Setup-<version>.exe --repo ilgrandeg1anfi1-hue/pc-control-center`.
- Reporting a vulnerability: [SECURITY.md](SECURITY.md).

## Privacy

- No telemetry, analytics or crash reports are sent anywhere. The only outgoing request of its own is the daily update check to the GitHub API (releases of this repository).
- Metrics history, events and settings stay in `C:\ProgramData\PCControlCenter` on the PC.
- Opening the PC's webcam, the remote desktop or the phone's devices shows a notice on the PC and is written to the app's event history.
- Audio, video and the phone's camera travel between your devices inside your tailnet; they are not recorded.

## Troubleshooting

| Problem | What to do |
|---|---|
| "Windows protected your PC" | More info › Run anyway (the installer is not signed). |
| Setup says port 47100 is in use | Another program uses it. Find it with `netstat -ano \| findstr :47100` (last column = process id), close it and run the setup again. |
| The page at `http://127.0.0.1:47100` does not open | Services › PC Control Center must be *Running*. If it does not start, run the setup again. The error is in Event Viewer › Windows Logs › Application, or printed by `pcc.exe install` from an administrator prompt in the program folder. |
| Lost setup code | Notification-area icon › Codice di configurazione, or as administrator: `"C:\Program Files\PC Control Center\pcc.exe" setup-code`. |
| Forgot the password | Notification-area icon › Reimposta password (asks for administrator rights; also turns off two-step verification). |
| The phone cannot reach the PC | Tailscale signed in with the same account on both, HTTPS certificates enabled in the Tailscale admin console, then Impostazioni › Accesso dal telefono › Pubblica. |
| Temperatures or fans missing | Install HWiNFO with "Shared Memory Support", or start the portable version as administrator. |
| The window opens in the browser | Install the WebView2 Runtime (setup option, or `winget install Microsoft.EdgeWebView2Runtime`). |
| An update failed | The previous version is back automatically. Details in `C:\ProgramData\PCControlCenter\updates\update.log`; download the setup from Releases and run it. |

Questions and bugs: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues).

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

## Releasing

1. Set the new version in `src/Pcc/Pcc.csproj`, `web/package.json` (and `npm install --package-lock-only`), `site/index.html`, `site/it/index.html` and `.github/ISSUE_TEMPLATE/bug.yml` (CI checks they match).
2. Add a `## <version> (<date>)` section at the top of `CHANGELOG.md`: it becomes the release notes.
3. Commit, push to `main`, wait for CI.
4. `git tag v<version> && git push origin v<version>`.

The **Release** workflow builds, tests the installer on a clean Windows runner (upgrade from the latest release, restore after a failed upgrade, uninstall, purge, portable) and publishes the release with the installer, the portable zip and `SHA256SUMS.txt`. Installed copies see it within a day. Run the workflow by hand (Actions › Release › Run workflow) to build and test without publishing.

## Architecture

One executable, `pcc.exe`, runs in several roles:

- `service`: Windows service (LocalSystem), Kestrel on `127.0.0.1:47100`, auth, monitoring, power, system tools, updates
- `user`: helper in the signed-in user's session (apps, files, media, terminal, tray)
- `desktop`: SYSTEM helper in the console session (capture, input, audio, secure desktop)
- `run`: everything in one process as the current user (development and the portable version)

Helpers listen on named pipes restricted to SYSTEM. The frontend is Svelte 5 + Vite in `web/`.

## Tests

| What | Command |
|---|---|
| Unit | `cd src/Pcc.Tests && dotnet test` |
| Frontend types | `cd web && npm run check` |
| UI (Playwright) | `node tests/ui/<monitor\|remote\|system\|files\|agents\|totp>.mjs <base> <shots-dir>` |
| Installer (elevated) | `pwsh installer/test-install.ps1` (upgrade, restore, uninstall, reinstall; keeps the data) |
| Installed service | `bash tests/integration/service.sh -` |
| Security | `bash tests/integration/security.sh` |

## Contributing

Bug reports and ideas: [Issues](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/issues) (templates ask for the version and the steps). Pull requests are welcome; keep them small, run the unit tests and `npm run check`, and describe how you tested on a real PC. Security problems go through [SECURITY.md](SECURITY.md), not public issues.

## License

MIT. Third-party components and their licenses: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
