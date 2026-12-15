# Distribution Kit 05 — Discord Communities, X/LinkedIn, Dev.to Article & 14-Day Launch Calendar

---

## 1. Discord Communities (Showcase Channels Only — Zero Unsolicited DMs!)

| Community | Target Channel | Angle | Asset |
|---|---|---|---|
| **Tailscale Official Discord** | `#showcase` / `#projects` | Tailscale-native architecture (`tailscale serve` + tailnet UDP WebRTC + Funnel warning) | `pcc-launch-16x9.mp4` or `ph-05-compare-mit-1270x760.png` |
| **Self-Hosted / r/selfhosted Discord** | `#show-and-tell` / `#projects` | Zero-cloud TeamViewer replacement + 1s hardware monitoring + MIT | `social-compare-1600x900.png` |
| **MCP / Anthropic / Claude Developers Discord** | `#mcp-servers` / `#showcase` | 15-tool `stdio` Windows MCP server (`pcc mcp`) strictly on `127.0.0.1` loopback | `social-mcp-card-1600x900.png` |
| **Svelte Official Discord** | `#showcase` | Svelte 5 installable PWA driving real-time WebRTC H.264 + 1s WebSocket telemetry | `ph-01-hero-1270x760.png` |
| **.NET / C# Discord** | `#showcase` | Single-binary .NET 10 Windows service + named pipes + Go WebRTC + Zig Win11 vcam | `github-social-preview-1280x640.png` |

### Ready-to-Paste Discord Showcase Post (Adapt 1st line per server)
```text
Hey everyone! Sharing **PC Control Center v1.3.0** — an open-source (MIT) self-hosted control plane for Windows 10/11 built with .NET 10, Go (WebRTC), Zig (Win11 virtual camera), and Svelte 5.

What it does in one zero-install phone PWA (over Tailscale only, zero open ports):
• H.264 + Opus WebRTC remote desktop (works on lock screen, UAC & Ctrl+Alt+Del)
• 1-second hardware sensors (LHM/HWiNFO) + 30-day SQLite history
• Phone as 1440p 2nd screen, Windows 11 webcam, 48 kHz mic & speaker
• Routines 2.0, Custom Actions, Command Palette (Ctrl+K), web terminal
• Built-in 15-tool `stdio` MCP server (`pcc mcp`) & JSON CLI (`pcc ctl`) strictly on `127.0.0.1` loopback

GitHub (MIT): https://github.com/ilgrandeg1anfi1-hue/pc-control-center
Overview: https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=discord&utm_medium=community&utm_campaign=launch_v130
Would appreciate any feedback or architecture critiques!
```

---

## 2. X (Twitter) Launch Thread (5 Tweets)
- **Media on Tweet 1:** Native upload of `marketing/video/out/pcc-launch-16x9.mp4`
- **Media on Tweet 3:** `marketing/graphics/social-mcp-card-1600x900.png`
- **Media on Tweet 5:** `marketing/graphics/ph-05-compare-mit-1270x760.png`

**Tweet 1:**
> I got tired of TeamViewer popups and juggling 5 apps just to control my own Windows PC.
>
> So I built **PC Control Center** (free, MIT open source):
> • H.264 WebRTC remote desktop (no phone app)
> • 1s hardware sensors + 30d history
> • Phone as 2nd monitor / webcam / mic
> • Native 15-tool MCP server
>
> All over your private Tailscale network. Zero cloud. 🧵👇

**Tweet 2:**
> Zero open ports. Zero vendor servers.
>
> The .NET 10 Windows service listens strictly on `127.0.0.1:47100` and publishes inside your Tailscale tailnet (`tailscale serve`). Open it in Safari or Chrome and Add to Home Screen.
>
> Lock screen, UAC prompts, and Ctrl+Alt+Del all work out of the box.

**Tweet 3:**
> New in v1.3.0: **Native Model Context Protocol (MCP) server (`pcc mcp`) + JSON CLI (`pcc ctl`)**.
>
> Connect Claude Desktop, Cursor, VS Code, or Antigravity to 15 typed, scoped tools (`read`, `control`, `danger`).
>
> Tokens are accepted strictly on `127.0.0.1` loopback — they can never cross Tailscale, and shutdown/restart default to `dryRun: true`.

**Tweet 4:**
> Security wasn't an afterthought:
> • PBKDF2 + TOTP 2FA + recovery codes
> • Re-auth on destructive actions + searchable Audit Log
> • Offline ECDSA P-256 signed updates (`SHA256SUMS.txt.sig`)
> • GitHub Actions build provenance (`gh attestation verify`)
> • Zero telemetry

**Tweet 5:**
> Free for home AND work under MIT. Windows 10 & 11 x64 (Installer or Portable ZIP).
>
> ⭐ GitHub: https://github.com/ilgrandeg1anfi1-hue/pc-control-center
> 🌐 Site & demos: https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=x&utm_medium=social&utm_campaign=launch_v130

---

## 3. LinkedIn Launch Post (Builder / Engineering Story)
- **Media:** Upload `marketing/video/out/pcc-launch-16x9.mp4` natively (LinkedIn rewards native video; place GitHub link in first comment or end of post).
- **Copy:**
```text
Over the past weeks, I built and shipped PC Control Center v1.3.0 — an open-source (MIT) self-hosted control plane for Windows 10/11.

The engineering goal was simple: replace 5 fragmented tools (remote desktop, hardware monitoring, phone webcam/2nd display, Windows upkeep, and local AI automation) with one private surface that requires zero vendor cloud, zero open router ports, and zero phone app.

Under the hood:
→ Single-binary .NET 10 Windows service bound strictly to 127.0.0.1:47100 with privilege-separated console & user helpers over SYSTEM-restricted named pipes
→ Go WebRTC sidecar (Pion) for hardware-encoded H.264 + Opus inside Tailscale
→ Zig Windows 11 virtual camera DLL (MFCreateVirtualCamera) so your phone acts as a native PC webcam
→ Svelte 5 installable PWA for iOS, Android, tablet & desktop
→ Native 15-tool stdio MCP server (pcc mcp) & JSON CLI (pcc ctl) for deterministic local AI agent workflows (Claude Desktop, Cursor, VS Code)
→ 226+ automated tests, offline ECDSA P-256 signed updates, and GitHub build provenance attestations

Free and MIT-licensed for both home and work.

Repository: https://github.com/ilgrandeg1anfi1-hue/pc-control-center
Live overview: https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=linkedin&utm_medium=social&utm_campaign=launch_v130

#OpenSource #Windows #SelfHosted #Tailscale #MCP #DotNet #Svelte #SoftwareEngineering
```

---

## 4. Technical Deep-Dive Article Outline (Dev.to / Hashnode / Medium)
- **Title:** *How I Built a Zero-Cloud Windows Control Plane & 15-Tool MCP Server in .NET 10, Go, Zig, and Svelte 5*
- **Tags:** `#opensource`, `#windows`, `#mcp`, `#selfhosted`, `#tailscale`
- **Structure (1,200–1,600 words):**
  1. Why existing remote tools broke down for personal Windows machines (commercial popups, cloud relays, 5 separate apps).
  2. Architecture diagram: `pcc.exe` (`service` / `user` / `desktop` roles) + `pcc-link.exe` (Go Pion WebRTC) + `pcc-cam.dll` (Zig virtual camera) + Svelte 5 PWA.
  3. Hardening loopback + Tailscale (`127.0.0.1` persistent port reservation, `tailscaled.exe` path validation, DNS rebinding protection, offline ECDSA update verification).
  4. Designing a safe local MCP server (`pcc mcp`, `read`/`control`/`danger` allowlist, `Observe → Act → Verify`, `dryRun: true` defaults).
  5. Honest limitations & what's next (v1.4.0 automatic updates, code signing).

---

## 5. Coordinated 14-Day Master Launch Calendar

| Day | Channel(s) | Exact Action | Goal |
|---|---|---|---|
| **Day 0 (Prep)** | GitHub & Website | Push Phase A & B upgrades, update GitHub repo description/topics + Social Preview image (`github-social-preview-1280x640.png`), run baseline `track-metrics.ps1` | High-converting landing & repo |
| **Day 1 (Tue)** | **Show HN** (14:30 CET) + **MCP Directories** (Glama, Smithery, PulseMCP, MCP.so, `awesome-mcp-servers` PR) | Submit Show HN + post technical comment within 60s; submit to all 5 MCP directories | First developer/star wave + evergreen MCP SEO |
| **Day 2 (Wed)** | **r/selfhosted** (14:30 CET) + **YouTube** (17:30 CET) | Upload 16:9 launch video natively on both; engage all comments | Core self-hosted adoption & downloads |
| **Day 3 (Thu)** | **Product Hunt** (09:01 CET / 00:01 PST) + **X Thread** + **LinkedIn** | Full Product Hunt launch day with 5 gallery slides + video + maker comment | Peak visibility & backlinks |
| **Day 4 (Fri)** | **r/Tailscale** (15:00 CET) + **Tailscale & Self-Hosted Discords** | Tailscale-specific architecture post + Discord `#showcase` posts | High-conversion Tailscale users |
| **Day 5 (Sat)** | **TikTok + Instagram Reels + YouTube Shorts** (18:00 CET) | Publish 9:16 video (`pcc-promo-9x16.mp4`) + safe-zone cover + comment hook | Viral top-of-funnel discovery |
| **Day 6 (Sun)** | **r/SideProject** + **AlternativeTo** + **Selfh.st** | Builder story post + submit directory listings | Evergreen discovery |
| **Day 8 (Tue)** | **r/ClaudeAI** (15:30 CET) + **MCP/Claude Discords** | MCP-focused post (`social-mcp-card-1600x900.png`) + `AGENT_SKILL.md` link | AI developer adoption |
| **Day 9 (Wed)** | **winget-pkgs PR** + **Dev.to / Hashnode Article** | Submit `wingetcreate` manifest PR + publish technical deep-dive | Zero-friction install & SEO |
| **Day 10 (Thu)** | **r/opensource** + **r/Windows11** | Open-source & phone-as-Win11-webcam showcase | Broad Windows user wave |
| **Day 12–14** | **Analytics Review** | Run `track-metrics.ps1`, inspect top referrers, double down on top 2 converting channels, ship quick UX fixes from real user Issues | Compounding retention loop |
