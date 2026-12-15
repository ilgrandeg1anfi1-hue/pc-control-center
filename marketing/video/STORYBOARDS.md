# PC Control Center — Commercial Video Storyboards & Production Specs

## 1. Master Production Specs

| Spec | Video 1 — Hero Commercial (`16:9`) | Video 2 — Short-Form Promo (`9:16`) |
|---|---|---|
| **Output File** | `marketing/video/out/pcc-launch-16x9.mp4` | `marketing/video/out/pcc-promo-9x16.mp4` |
| **Resolution** | `1920 × 1080` (Full HD 16:9) | `1080 × 1920` (Full HD 9:16) |
| **Duration** | `52.0 seconds` (target 45–60s) | `32.0 seconds` (target 25–40s) |
| **Frame Rate** | `30 fps` (exact 1:1 lock with real app MP4 captures) | `30 fps` |
| **Video Codec** | H.264 High Profile (`yuv420p`, CRF 17, `faststart`) | H.264 High Profile (`yuv420p`, CRF 17, `faststart`) |
| **Audio** | 48 kHz Stereo AAC 256 kbps, mastered to `-14 LUFS` (120 BPM) | 48 kHz Stereo AAC 256 kbps, mastered to `-14 LUFS` (120 BPM) |
| **Primary Channels** | GitHub, Product Hunt, YouTube, Website, Reddit, LinkedIn, X | TikTok, Instagram Reels, YouTube Shorts |

---

## 2. Video 1 — 16:9 Hero Commercial Shotlist (52.0s @ 120 BPM)

| Scene | Time | Real Footage / Visuals | On-Screen Kinetic Copy | Audio & SFX Cue |
|---|---|---|---|---|
| **01 · Cold Hook** | `0.0–5.0s` | 5 fragmented tool pills collapse into a unified glowing core → PC Control Center logo lockup | *Stop juggling 5 apps to control 1 PC.* / **PC Control Center** | Filtered riser → deep sub-impact drop on beat 5 (2.5s) |
| **02 · Dual-Device Reveal** | `5.0–11.5s` | 3D-framed desktop playing real `hero-desk.mp4` + floating phone playing real `hero-phone.mp4` | *Your PC stays home. You don't have to.* · `Zero phone app` · `Tailscale only` | Groove enters (warm Cm9 synth pad + subtle 120 BPM kick) |
| **03 · Remote Desktop** | `11.5–19.0s` | Landscape phone playing real `demo-remote.mp4` (touch taps controlling real Windows PC) | *Hardware H.264 + Opus Audio* · `WebRTC UDP` · `Lock Screen & UAC` · `Ctrl+Alt+Del` | Whoosh transition + 3 subtle glass UI clicks on badge pops |
| **04 · Live Telemetry** | `19.0–26.0s` | Full desktop monitor playing real `demo-monitor.mp4` (live RTX 2060 load & temp chart) | *Every hardware sensor, every second.* · `30-Day History` · `LHM & HWiNFO` | Clean cut on beat + soft pulse swell |
| **05 · Phone as PC Hardware** | `26.0–33.5s` | Split stage: real `demo-now.mp4` live side screen + real `devices.webp` + 4 snapping hardware cards | *Your phone becomes part of your PC.* · `1440p 2nd Screen` · `Win 11 Webcam` · `48 kHz Mic` · `Speaker` | Beat-synced 4-click cadence for device cards |
| **06 · Native MCP Server** | `33.5–41.5s` | Animated terminal running `pcc ctl status --json` & `pcc mcp` returning real verified telemetry + 15 scoped tools | *Native 15-Tool MCP Server.* · `Claude · Cursor · VS Code` · `127.0.0.1 Loopback Only` | Harmonic shift + subtle mechanical key ticks |
| **07 · Zero-Cloud Security** | `41.5–47.0s` | Animated WireGuard packet stream (`Phone Browser` → `Tailscale` → `127.0.0.1:47100`) | *Zero open ports. Zero vendor cloud.* · `TOTP 2FA` · `Signed Updates` · `Zero Telemetry` | Atmospheric pad lift + clean whoosh |
| **08 · End Card CTA** | `47.0–52.0s` | Brand lockup + pulsing live green dot + GitHub URL + MIT badge | *Free. Open Source. MIT.* · `v1.3.0 · Windows 10 & 11` · `github.com/ilgrandeg1anfi1-hue/pc-control-center` | Final chord resolve + clean sub-tail fade |

---

## 3. Video 2 — 9:16 Short-Form Promo Shotlist (32.0s @ 120 BPM)

*Safe-zone box strictly enforced: `Y: 220px–1460px`, `X: 64px–920px` (leaving bottom 460px clear for TikTok/Reels captions & right 160px clear for engagement icons).*

| Scene | Time | Real Footage / Visuals | On-Screen Kinetic Copy | Audio & SFX Cue |
|---|---|---|---|---|
| **01 · Pattern Interrupt** | `0.0–2.5s` | 5 tool badges crossed out & sucked into glowing logo | *One FREE open-source app replaced 5 tools on my PC.* | Instant sub-hit + riser |
| **02 · Remote Desktop** | `2.5–9.0s` | Large phone playing real `hero-phone.mp4` transitioning to landscape `demo-remote.mp4` | *Full H.264 Remote Desktop.* / `No phone app · Runs in Safari & Chrome` | Punchy 120 BPM beat drops in |
| **03 · Sensors + Phone Hardware** | `9.0–15.0s` | Real `demo-monitor.mp4` live GPU chart + 4 snapping pills (`2nd Screen`, `Webcam`, `Mic`, `Speaker`) | *1s Live Sensors + Phone as 2nd Screen & Win 11 Webcam.* | 4 crisp snap clicks on beat |
| **04 · AI Agent MCP Server** | `15.0–22.0s` | Animated terminal executing `pcc mcp` (`pc_status`, `routines_run`) + `Claude` / `Cursor` / `VS Code` chips | *Built-in 15-Tool MCP Server for AI Agents.* / `Strictly 127.0.0.1 loopback` | Subtle typing ticks + violet pulse |
| **05 · Zero Cloud Proof** | `22.0–27.0s` | Animated Tailscale WireGuard tunnel (`Phone` → `127.0.0.1:47100`) | *No TeamViewer. No cloud. No open ports.* | Whoosh + warm chord lift |
| **06 · CTA + Comment Hook** | `27.0–32.0s` | Logo lockup + MIT badge + GitHub repo + comment prompt | *PC Control Center v1.3.0 · Free & MIT* · `TeamViewer or Self-Hosted? 👇` | Clean final hit & decay |
