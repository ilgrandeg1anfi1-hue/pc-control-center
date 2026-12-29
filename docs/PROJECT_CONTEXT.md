# PC Control Center — Project Context & Architecture Map

> Compact orientation map for AI agents. Read only the sections relevant to your task.

## 1. Product & Runtime Topology
Self-hosted, local-first Windows 10/11 PC control & monitoring PWA (phone-first over Tailscale, plus desktop/WebView2). Zero cloud accounts, zero open ports.

**Process Architecture (Windows):**
1. **`pcc.exe` Service (Session 0, SYSTEM):** HTTP/WebSocket server (`Server.cs`), SQLite (`Db.cs`), auth/sessions/TOTP, hardware sampling, routines scheduler, updates, helper orchestration.
2. **`pcc.exe` Desktop Helper (Session 1, SYSTEM):** DXGI Desktop Duplication + GDI fallback screen capture, H.264 NVENC/SW encoding, input injection (`SendInput`), display/volume control. Started on the first `/api/d` or `/ws/d` request, stopped after 2 idle minutes. A process can capture a monitor only once, so each device after the first on the remote desktop gets one more of these (`Desktops.cs`, four in all), ended a minute after it leaves.
3. **`pcc.exe` User Helper (Session 1, Logged-on User):** Tray icon, WebView2 local window, user-session app launching, media sessions, toast notifications, webcam/virtual camera.
4. **`pcc-link.exe` (`src/link/`, Go):** Optional WebRTC DataChannel sidecar for low-latency remote desktop streaming (WebSocket remains control plane & fallback).
5. **`pcc-cam.dll` (`src/cam/`, C++):** Virtual camera filter for phone-as-webcam.
6. **`pcc mcp` / `pcc ctl`:** Native stdio MCP server (15 tools) and deterministic CLI backed by least-privilege loopback agent tokens.

## 2. Repository & Module Map

### Backend (`src/Pcc/`, .NET 10 `net10.0-windows10.0.19041.0`)
| Area | Files | Responsibility |
|---|---|---|
| **Entry / Host** | `Program.cs`, `Server.cs`, `Modules.cs`, `HelperHost.cs`, `Setup.cs`, `Tray.cs`, `Window.cs` | CLI dispatch, HTTP/WS routing, helper host, first-run setup, tray/WebView2 |
| **Core** | `Db.cs`, `Desktops.cs`, `Diagnostics.cs`, `Events.cs`, `Helpers.cs`, `Hub.cs`, `Mode.cs`, `Native.cs`, `PortGuard.cs`, `Proc.cs`, `Push.cs`, `RemoteAccess.cs`, `ServiceLog.cs`, `Updates.cs` | SQLite/WAL, `/api/diagnostics`, audit log, Web Push (`web/src/lib/push.svelte.ts`, `web/public/sw.js`), helper IPC pipes, WS broadcast hub, Active/Paused mode, ECDSA P-256 + SHA-256 updater |
| **Auth** | `AuthApi.cs`, `Sessions.cs`, `Passwords.cs`, `Totp.cs`, `LoginLimiter.cs`, `AgentTokens.cs`, `Nodes.cs`, `TailscaleProxy.cs`, `Passkeys.cs`, `ShareKeys.cs` | Cookie/session auth, remembered devices, WebAuthn (`web/src/lib/passkey.svelte.ts`), DPAPI TOTP, rate limiting, `read`/`control`/`danger` loopback agent scopes, Host/Origin/Tailnet checks |
| **Remote** | `RemoteApi.cs`, `Streamer.cs`, `Desk.cs`, `GdiCapture.cs`, `Encoder.cs`, `RateControl.cs`, `Input.cs` (what `SendInput` takes, the table of the keys), `Audio.cs`, `Clipboard.cs`, `Display.cs`, `Link.cs`, `VirtualScreen.cs`, `Control/` (v1.5 binary input engine) | DXGI→D3D11→H.264 pipeline, GDI stall/off-monitor fallback, input/audio/clipboard, WebRTC bridge |
| **Monitoring** | `MonitorApi.cs`, `Monitor.cs`, `Sampler.cs`, `Sensors.cs`, `History.cs`, `Watch.cs` ("tell me when it closes") | 1 Hz CPU/GPU/RAM/disk/net/fan telemetry (LibreHardwareMonitor + HWiNFO), SQLite tiered history |
| **Apps** | `AppsApi.cs`, `Launcher.cs`, `Installed.cs`, `HeavyApps.cs`, `Media.cs`, `Context.cs`, `Toasts.cs`, `Webcam.cs`, `Winget.cs`, `ShellImage.cs`, `WindowApp.cs` (name and icon of a window's app) | Start apps, windows, processes, media sessions, winget updates, webcam |
| **Jobs & Automation** | `Routines.cs`, `Runner.cs`, `Tools.cs`, `WindowsUpdate.cs` | Routines 2.0 scheduler/triggers, Custom Actions 2.0, background job runner |
| **Agents & Terminal** | `AgentsApi.cs`, `McpServer.cs`, `ControlCli.cs`, `AgentClient.cs`, `Claude.cs`, `Terminal.cs` | 15 MCP tools, `pcc ctl`, web terminal (ConPTY), coding-agent session bridge |
| **Power & Files & Devices** | `PowerApi.cs`, `Away.cs`, `Wake.cs`, `FilesApi.cs`, `FileClipboard.cs` (files on the clipboard), `Phone.cs`, `Calls.cs`, `PhoneCamera.cs`, `VirtualCamera.cs`, `AudioDevices.cs`, `H264Decoder.cs` | Sleep/shutdown/WoL LAN broadcast/Away mode, sandboxed file manager, phone mic/speaker/camera, call signalling (media page to page over WebRTC, `web/src/lib/call.svelte.ts`) |

### Frontend (`web/`, Svelte 5 + TypeScript + Vite)
- **Pages (`web/src/pages/`):** `Dashboard`, `Now`, `Desktop`, `DesktopPreview`, `Apps`, `Files`, `Ai`, `Tools`, `Power`, `Notifications`, `Settings`, `Monitor`, `Devices`, `Call`, `Webcam`, `Shell`, `More`, `AuthScreen`.
- **Core Lib (`web/src/lib/`):** `state.svelte.ts` (WS/telemetry store), `api.ts`, `confirm.svelte.ts` (`.RequireConfirm()` password prompt handler), `remote.ts` + `rtc.ts` (WebCodecs/canvas), `remote-control/` (v1.5 gestures, protocol and UI), `i18n.ts` + `locales/it.json` (EN+IT), `Routines.svelte`, `CustomActions.svelte`, `CommandPalette.svelte`, `WakeSetup.svelte`, `Offline.svelte`.

### Tests, Sidecar & Packaging
- **Unit/Security Tests:** `src/Pcc.Tests/` (xUnit), `src/link/*_test.go`, `tests/*.test.mjs`.
- **UI/E2E Tests:** `tests/ui/*.mjs` (Playwright), `tests/integration/*`, `tests/e2e/*`.
- **Packaging & CI:** `installer/pcc.iss`, `installer/build.ps1`, `.github/workflows/ci.yml`, `scripts/mcp-proxy/server.mjs` (Glama/Docker stdio bridge).

## 3. Non-Negotiable Invariants
- **Security:** Destructive/privileged endpoints must enforce `.RequireConfirm()` and emit audit events (`Events.Add`). Reject UNC (`\\`) and Win32 device (`\\.\`, `\\?\`) paths on local folder/file actions. Keep `AgentTokens` strictly least-privilege (`read`/`control`/`danger`) and loopback-only.
- **UX & i18n:** Dark theme default, mobile portrait primary (0 px horizontal overflow, >=44 px tap targets), EN + IT parity verified by `tests/i18n.test.mjs`.
- **Version Parity:** CI enforces identical version string across `src/Pcc/Pcc.csproj`, `web/package.json`, `site/index.html`, `site/it/index.html`, `.github/ISSUE_TEMPLATE/bug.yml`.
