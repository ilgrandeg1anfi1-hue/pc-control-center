# PC Control Center

**Your PC stays home. You don't have to.** Control a Windows PC from your phone's browser over your Tailscale network. No open ports, no cloud account.

- Remote desktop: H.264 video, Opus audio, shared clipboard, shortcut bar, touch, keyboard, lock screen and UAC
- Webcam view, with a notice on the PC while it is open
- Live monitoring: CPU, GPU, memory, disks, network, temperatures, processes
- Routines: chained steps run with one tap, on a schedule or at boot
- Apps, files, power, Windows Update, cleanup tools, Defender scans
- Web terminal and coding-agent sessions with approvals from the phone

The interface is in Italian. Project page: https://ilgrandeg1anfi1-hue.github.io/pc-control-center/ · User guide: [docs/GUIDE.md](docs/GUIDE.md).

## Requirements

- Windows 10 2004 or later, x64
- Tailscale on the PC and on the phone, same account, HTTPS certificates enabled

## Install

Download `PCControlCenter-Setup-<version>.exe` from [Releases](../../releases) and run it. The setup code is shown by the tray icon; open `http://127.0.0.1:47100`, enter it and choose a password.

The installer is not signed: SmartScreen will warn, and Smart App Control blocks it.

## Build

Requires the .NET 10 SDK, Node 22.12+ (23.6+ for `tests/context.test.mjs`, which imports TypeScript directly) and Inno Setup 6.

```bash
cd web && npm install && npm run build   # frontend -> src/Pcc/wwwroot
cd src/Pcc && dotnet build               # backend
pwsh installer/build.ps1                 # single-file publish + installer in dist-installer/
```

Development instance on port 47199 with throwaway data:

```bash
source tests/dev.sh && start fresh
api $B/api/metrics
stop
```

## Architecture

One executable, `pcc.exe`, runs in several roles:

- `service`: Windows service (LocalSystem), Kestrel on `127.0.0.1:47100`, auth, monitoring, power, system tools
- `user`: helper in the signed-in user's session (apps, files, media, terminal, tray)
- `desktop`: SYSTEM helper in the console session (capture, input, audio, secure desktop)

Helpers listen on named pipes restricted to SYSTEM. The frontend is Svelte 5 + Vite in `web/`.

## Tests

| What | Command |
|---|---|
| Unit | `cd src/Pcc.Tests && dotnet test` |
| Frontend types | `cd web && npm run check` |
| UI (Playwright) | `node tests/ui/<monitor\|remote\|system\|files\|agents\|totp>.mjs <base> <shots-dir>` |
| Installed service | `bash tests/integration/service.sh -` |
| Security | `bash tests/integration/security.sh` |

## License

MIT
