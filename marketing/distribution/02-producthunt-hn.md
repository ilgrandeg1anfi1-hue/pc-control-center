# Distribution Kit 02 — Product Hunt & Hacker News (`Show HN`)

---

## PART 1 — Product Hunt Launch Kit

### Listing Metadata
- **Product Name:** PC Control Center
- **Tagline (58 chars / max 60):** `Self-hosted Windows remote desktop, sensors & MCP server`
- **Alternative Tagline (55 chars):** `Control your Windows PC from your phone or AI agents`
- **Website URL:** `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=producthunt&utm_medium=launch&utm_campaign=launch_v130`
- **GitHub Link:** `https://github.com/ilgrandeg1anfi1-hue/pc-control-center`
- **Pricing:** Free · Open Source (MIT)
- **Topics (choose 3):** `Open Source`, `Developer Tools`, `Productivity` (alt: `Artificial Intelligence`, `Windows`)
- **Best Launch Time:** Tuesday, Wednesday, or Thursday at **00:01 PST** (`09:01 CET`) so it gets the full 24-hour leaderboard cycle!

### Short Description (246 chars / max 260)
> Control your Windows 10/11 PC from any phone browser over your private Tailscale network — no phone app, no cloud, no open ports. H.264 WebRTC remote desktop, 1s hardware sensors, phone as 2nd screen/webcam, Routines 2.0, and a 15-tool MCP server. MIT.

### Gallery Assets (Upload in Exact Order)
1. **Video (Hero):** `marketing/video/out/pcc-launch-16x9.mp4` (YouTube link or direct upload)
2. **Slide 1:** `marketing/graphics/ph-01-hero-1270x760.png` — *One private control plane for your Windows PC — zero phone app, zero open ports, MIT.*
3. **Slide 2:** `marketing/graphics/ph-02-remote-desktop-1270x760.png` — *Hardware H.264 + Opus WebRTC remote desktop with lock screen, UAC & Ctrl+Alt+Del.*
4. **Slide 3:** `marketing/graphics/ph-03-sensors-devices-1270x760.png` — *1s live hardware telemetry (30-day history) + phone as 1440p 2nd screen, Win 11 webcam & mic.*
5. **Slide 4:** `marketing/graphics/ph-04-mcp-server-1270x760.png` — *Built-in 15-tool stdio MCP server & JSON CLI strictly on 127.0.0.1 loopback.*
6. **Slide 5:** `marketing/graphics/ph-05-compare-mit-1270x760.png` — *Zero-cloud comparison vs TeamViewer, AnyDesk, RustDesk & Chrome Remote Desktop.*
- **Thumbnail (240×240):** `site/apple-touch-icon.png` (or square export of `site/logo.svg` on `#0e1015`).

### Maker's First Comment (Post immediately at 00:02 PST!)
> Hey Product Hunt! 👋
>
> I'm the solo creator of **PC Control Center**, a free MIT-licensed app that turns your Windows 10/11 PC into its own private control plane.
>
> **Why I built it:**
> I kept juggling five different tools to manage my own PC from the couch or away from home — a remote desktop app (with commercial-use nags), a hardware monitor, a phone webcam app, a virtual display driver UI, and scripts for Windows updates. None of them felt private, cohesive, or ready for local AI agents.
>
> **What makes v1.3.0 different:**
> - **Zero phone app, zero cloud, zero open ports:** The service binds strictly to `127.0.0.1:47100` and publishes only inside your Tailscale network (`tailscale serve`). Open it in Safari/Chrome and Add to Home Screen.
> - **Real Windows-service remote desktop:** Hardware H.264 + Opus over tailnet-only WebRTC (`pcc-link.exe` in Go), works on the lock screen, UAC prompts, and Ctrl+Alt+Del.
> - **Phone becomes PC hardware:** 1440p second screen (Parsec VDD), native Windows 11 webcam (`pcc-cam.dll` in Zig), 48 kHz microphone (VB-CABLE), and wireless speaker.
> - **Agent-Native MCP Server (`pcc mcp`) + CLI (`pcc ctl`):** 15 typed, scoped (`read`/`control`/`danger`) tools for Claude Desktop, Cursor, VS Code, and Antigravity — locked strictly to `127.0.0.1` loopback.
> - **Hardened & verifiable:** PBKDF2 + TOTP 2FA, offline ECDSA P-256 signed updates (`SHA256SUMS.txt.sig`), and GitHub build provenance (`gh attestation verify`).
>
> **Honest trade-offs:** Windows 10/11 x64 only; requires a free Tailscale account for remote phone access; the installer isn't code-signed yet so SmartScreen asks once (full checksums + build provenance on every release).
>
> I'll be here all day answering questions, taking feature requests, and diving into the .NET 10 / Go / Zig / Svelte 5 architecture!

---

## PART 2 — Hacker News (`Show HN`) Launch Kit

> **HN Culture Rule:** Zero marketing buzzwords, zero emojis, zero exclamation marks. Link directly to the GitHub repository (not a marketing landing page). Post a calm, deeply technical maker comment within 60 seconds.

- **Best Posting Window:** Tuesday–Thursday, **14:00–16:00 CET** (`08:00–10:00 EST` / `13:00–15:00 UTC`)
- **URL to Submit:** `https://github.com/ilgrandeg1anfi1-hue/pc-control-center`
- **Title (79 chars — fits HN 80-char limit cleanly!):**
  `Show HN: PC Control Center – Self-hosted Windows remote, sensors, and MCP (MIT)`

### Maker's First Comment (Post immediately after submission)
> Hi HN,
>
> I built PC Control Center (MIT, Windows 10/11 x64) because I wanted one self-hosted surface to inspect and control my own Windows PC from a phone browser — and more recently from local AI agents — without vendor cloud relays, port forwarding, or five separate utilities.
>
> A few architectural notes that might be interesting here:
>
> 1. **Single binary, privilege-separated roles:** `pcc.exe` (.NET 10) runs as a LocalSystem Windows service listening strictly on `127.0.0.1:47100` (with a persistent HTTP port reservation so unprivileged local processes cannot squat on it), talking over SYSTEM-restricted named pipes to a console-session helper (DXGI/capture, input, secure desktop/UAC, WASAPI audio) and a user-session helper (Start menu apps, files, ConPTY terminal, tray).
> 2. **Tailnet-only transport:** The Svelte 5 PWA is published via `tailscale serve` (HTTPS inside your tailnet, no open router ports, active warning if Tailscale Funnel is enabled). Remote desktop uses a small Go WebRTC sidecar (`src/link/`, Pion) bound only to Tailscale UDP addresses with hardware H.264 + Opus and automatic WebSocket fallback.
> 3. **Phone as Windows hardware:** Using Parsec VDD for a virtual 2nd monitor, VB-CABLE for mic routing, and a small Zig DLL (`pcc-cam.dll`) implementing Windows 11's `MFCreateVirtualCamera` API so the phone camera shows up as a standard webcam in Discord/Zoom/OBS.
> 4. **Loopback-only MCP server (`pcc mcp`) + JSON CLI (`pcc ctl`):** 15 tools (`read`, `control`, `danger` scopes) over stdio JSON-RPC 2.0. Bearer tokens (`pcc_ag_*`) are strictly rejected if any proxy header is present or if the peer is not `127.0.0.1`, so remote tailnet sessions and local agent tokens stay isolated. Destructive power actions default to `dryRun: true`.
> 5. **Supply chain & hardening:** PBKDF2 + TOTP 2FA, canonical path checks against 8.3 short names/junctions in the file manager, GitHub Actions release builds with `gh attestation verify` build provenance, and offline ECDSA P-256 signatures (`SHA256SUMS.txt.sig`) checked by the in-app updater before running any upgrade.
>
> Honest limitations: Windows x64 only; not a replacement for Sunshine/Moonlight for high-fps gaming; the Inno Setup installer isn't Authenticode-signed yet (SmartScreen warns once).
>
> Happy to answer technical questions or hear security critiques — the repo has 226+ tests and a `SECURITY.md`.
