# Distribution Kit 01 — Reddit Multi-Community Launch Strategy

> **Golden Rule:** Never cross-post identical text across subreddits. Space launches 24–72 hours apart, attach native video or screenshots directly to Reddit (native media gets 3–5× reach over bare links), disclose clearly that you are the solo open-source author, and answer every technical comment within 30 minutes of posting.

---

## 1. `r/selfhosted` (Highest-Intent Core Audience — ~600k+ members)
- **Flair:** `Self-Hosted Showcase` / `Release` (check active flair before submitting)
- **Best Posting Window:** Tuesday–Thursday, **14:00–16:00 CET** (`08:00–10:00 EST` / `13:00–15:00 UTC`)
- **Media to Attach:** Native upload of `marketing/video/out/pcc-launch-16x9.mp4` (or `marketing/graphics/social-compare-1600x900.png` if submitting as image + detailed text comment)
- **Link (with attribution):** `https://github.com/ilgrandeg1anfi1-hue/pc-control-center` + `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=selfhosted`
- **Community Rules to Respect:** Must be genuinely self-hosted (no mandatory vendor cloud), must include full architectural & security context, no AI-slop hype tone, engage in comments.

### Title
`I built a self-hosted Windows PC control center (H.264 remote desktop, 1s hardware sensors, phone as 2nd screen/webcam, routines & 15-tool MCP server) — Tailscale only, zero phone app, MIT`

### Post Body
Hey r/selfhosted,

I wanted one private web interface to check and control my home Windows PC from my phone — without TeamViewer "commercial use detected" popups, without port forwarding, and without installing five separate phone apps.

So I built **PC Control Center** (MIT, v1.3.0). It runs directly on your Windows 10/11 PC as a native .NET 10 service (`127.0.0.1:47100` only) and publishes exclusively inside your private Tailscale network (`tailscale serve`). You open it in Safari or Chrome and add it to your Home Screen as a PWA.

**What's in one installable PWA:**
- **Remote desktop:** Hardware-encoded H.264 + Opus audio via a Go WebRTC sidecar (`pcc-link.exe`) inside your tailnet (automatic WebSocket fallback). Works on the Windows lock screen, UAC prompts, and Ctrl+Alt+Del.
- **Live hardware telemetry (1s):** CPU, GPU, RAM, disks, network, temps & fans via LibreHardwareMonitor or HWiNFO, up to 30 days of local SQLite history, processes & alerts.
- **Phone as Windows hardware:** Turn your phone into a 1440p second monitor (Parsec VDD), a native Windows 11 virtual webcam (`pcc-cam.dll`, written in Zig — works in Discord/Zoom/OBS), a 48 kHz mic (VB-CABLE), or a wireless speaker.
- **Upkeep & Routines 2.0:** Windows Update, winget app upgrades, Defender scans, cleanup with sizes upfront, scheduled/boot/app-trigger routines, Away mode, files, and persistent web terminal (PowerShell/CMD/WSL).
- **Native 15-tool MCP server (`pcc mcp`) + JSON CLI (`pcc ctl`):** Connect Claude Desktop, Cursor, or VS Code locally on `127.0.0.1` loopback with scoped tokens (`read`/`control`/`danger`).

**Security & honest caveats:**
- Zero telemetry, zero vendor cloud, zero router ports.
- PBKDF2 + optional TOTP 2FA with recovery codes, password re-confirmation on sensitive actions, offline ECDSA P-256 signed updates (`SHA256SUMS.txt.sig`), and GitHub build provenance (`gh attestation verify`).
- **Caveats:** Windows 10/11 x64 only; requires Tailscale for remote access; installer is not Authenticode code-signed yet (SmartScreen warns once, checksums + build provenance provided); if you want lowest-latency game streaming, stick with Sunshine + Moonlight.

- **GitHub (MIT):** https://github.com/ilgrandeg1anfi1-hue/pc-control-center
- **Live overview & demos:** https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=selfhosted

Happy to answer any questions about the architecture (C# + Go WebRTC + Zig virtual camera + Svelte 5) or security model!

---

## 2. `r/Tailscale` (Hyper-Targeted High-Conversion Audience)
- **Best Posting Window:** Wednesday or Friday, **15:00–17:00 CET** (`09:00–11:00 EST`)
- **Media to Attach:** `marketing/video/out/pcc-launch-16x9.mp4` or `marketing/graphics/ph-05-compare-mit-1270x760.png`
- **Community Rules:** Tailscale-relevant project showcase; explain how `tailscale serve`, WireGuard UDP peer routing, and Funnel warnings are handled.

### Title
`Built an open-source Windows control center designed specifically around tailscale serve + tailnet-only WebRTC (MIT)`

### Post Body
Since I already run Tailscale on my phone and my Windows PC, I stopped fighting port forwarding and cloud remote-desktop relays and built **PC Control Center** directly around Tailscale.

**How it uses Tailscale:**
- The Windows service binds **strictly to `127.0.0.1:47100`** (with a persistent Windows port reservation and Host/Origin checks against DNS rebinding).
- Settings → Phone access walks through `tailscale serve --bg 47100` over HTTPS so the PWA works full-screen on iOS/Android with zero phone app.
- Remote desktop uses a Go WebRTC sidecar (`pcc-link.exe`) over UDP strictly on your Tailscale addresses (no STUN/TURN servers), falling back automatically to WebSocket if needed.
- Actively checks for and warns you if **Tailscale Funnel** is enabled so you never accidentally expose the PC to the public internet.
- Verifies `X-Forwarded-For` strictly against the real `tailscaled.exe` process path under `Program Files\Tailscale`.

Beyond remote desktop (H.264 + Opus + lock screen/UAC), it bundles 1s hardware sensors (30-day history), phone as a 1440p 2nd screen / Windows 11 webcam / mic, Windows Update + winget upkeep, Routines 2.0, web terminal, and a loopback-only 15-tool MCP server (`pcc mcp`).

Repo (MIT, free for home & work): https://github.com/ilgrandeg1anfi1-hue/pc-control-center
Website: https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=tailscale

Would love feedback from other Tailscale users — especially on multi-device tailnet setups and direct-vs-DERP performance!

---

## 3. `r/ClaudeAI` & `r/LocalLLaMA` (AI Agents & MCP Wave)
- **Best Posting Window:** Monday or Thursday, **15:30–17:30 CET** (`09:30–11:30 EST`)
- **Media to Attach:** `marketing/graphics/social-mcp-card-1600x900.png` (or `marketing/video/out/pcc-promo-9x16.mp4`)
- **Community Rules:** Show real config/tools, explain security boundaries clearly (AI communities care deeply about prompt-injection / destructive action blast radius!).

### Title (`r/ClaudeAI`)
`I added a native 15-tool stdio MCP server to my open-source Windows PC control app — deterministic local control for Claude Desktop & Cursor (strictly 127.0.0.1, MIT)`

### Post Body
Instead of having local AI agents blindly click pixels or spawn brittle PowerShell one-liners, I built a native **Model Context Protocol (MCP)** server (`pcc mcp`, stdio JSON-RPC 2.0) and JSON CLI (`pcc ctl`) directly into **PC Control Center** (MIT, Windows 10/11).

**What Claude Desktop / Cursor / VS Code can do deterministically:**
- **Read (`read` scope):** `pc_status` (live CPU/GPU/RAM/temps/foreground window), `pc_screenshot` (JPEG image content for visual verification), `system_diagnostics`, `processes_list`, `apps_list`, `windows_list`, `routines_list`.
- **Control (`control` scope):** `apps_launch` (verifies window appeared), `windows_focus`, `windows_close` (graceful `WM_CLOSE`), `media_control`, `volume_control`, `routines_run` (with optional `wait: true`), `mode_set`.
- **Danger (`danger` scope):** `power_action` (`lock`, `sleep`, `hibernate`, `restart`, `shutdown` — destructive actions default to `dryRun: true`).

**Security boundaries built in:**
1. Scoped `pcc_ag_*` Bearer tokens are accepted **strictly on `127.0.0.1` loopback** with zero proxy headers — they can never cross Tailscale.
2. Strict allowlist enforcement: agent tokens can never modify passwords, 2FA, settings, or other tokens.
3. Every action returns a structured verification envelope (`ok`, `verified`, `observation`, `elapsedMs`) and logs to the searchable Security Audit Log.

Bonus: you also get a full Tailscale PWA to monitor Claude Code sessions and approve tool prompts from your phone, plus remote desktop, live sensors, and phone-as-2nd-screen/webcam.

- GitHub & MCP setup: https://github.com/ilgrandeg1anfi1-hue/pc-control-center#model-context-protocol-mcp-server
- Agent operating skill (`Observe → Act → Verify`): https://github.com/ilgrandeg1anfi1-hue/pc-control-center/blob/main/docs/AGENT_SKILL.md

---

## 4. `r/opensource` & `r/SideProject`
- **Best Posting Window:** Saturday (`r/SideProject` "Share Saturday" or weekday morning `r/opensource`), **15:00 CET**
- **Media to Attach:** `marketing/video/out/pcc-launch-16x9.mp4`
- **Community Rules:** `r/opensource` requires OSI-approved license (MIT ✓) and direct repo link; `r/SideProject` appreciates the builder story & technical stack.

### Title (`r/opensource`)
`PC Control Center v1.3.0 (MIT) — Control your Windows PC from your phone browser or local AI agents (WebRTC remote desktop, 1s hardware sensors, phone as 2nd monitor/webcam, 15-tool MCP server)`

### Title (`r/SideProject`)
`I built a single-binary (.NET 10 + Go + Zig + Svelte 5) self-hosted control center for Windows PCs — replaces TeamViewer, DroidCam, Spacedesk & HWMonitor, MIT open source`

### Key Story Angle for `r/SideProject`
Highlight the real engineering journey: one executable (`pcc.exe`) running as Windows service + user/desktop helpers + Go WebRTC sidecar + Zig Windows 11 virtual camera + Svelte 5 PWA, 226+ automated tests, GitHub Actions CI + offline ECDSA P-256 signed updates, and radical transparency on trade-offs.

---

## 5. `r/Windows11` (Windows Power-User Angle)
- **Best Posting Window:** Sunday or Tuesday, **15:00 CET** (check rule on self-promotion/app showcase days — `r/Windows11` allows open-source app showcases when free and clearly disclosed as developer).
- **Media to Attach:** `marketing/graphics/ph-03-sensors-devices-1270x760.png` or `marketing/video/out/pcc-promo-9x16.mp4`

### Title
`[Open Source] I made a free MIT app that lets your phone act as a Windows 11 webcam, 1440p 2nd monitor, H.264 remote desktop, and live GPU/CPU sensor dashboard — with zero app installed on the phone`
