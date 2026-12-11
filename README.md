# PC Control Center

**Your PC stays home. You don't have to.** Control a Windows PC from your phone's browser over your Tailscale network. No open ports, no cloud account.

[![Download for Windows](https://img.shields.io/github/v/release/ilgrandeg1anfi1-hue/pc-control-center?label=Download%20for%20Windows&style=for-the-badge)](https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/latest)

**English** · [Italiano](README.it.md) · [Project page](https://ilgrandeg1anfi1-hue.github.io/pc-control-center/) · [User guide](docs/GUIDE.md)

- Remote desktop: H.264 video, Opus audio, shared clipboard, shortcut bar, touch, keyboard, lock screen and UAC
- The phone as the PC's microphone, speaker or second screen
- Webcam view, with a notice on the PC while it is open
- Live monitoring: CPU, GPU, memory, disks, network, temperatures, processes
- Routines: chained steps run with one tap, on a schedule or at boot
- Apps, files, power, Windows Update, cleanup tools, Defender scans
- Web terminal and coding-agent sessions with approvals from the phone

The interface is in Italian.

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

Requires the .NET 10 SDK, Node 22.12+ (23.6+ for `tests/context.test.mjs`, which imports TypeScript directly) and Inno Setup 6.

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

## License

MIT
