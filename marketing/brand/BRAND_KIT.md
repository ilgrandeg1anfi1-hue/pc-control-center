# PC Control Center — Brand Identity & Messaging Kit

## 1. Brand Core
- **Product Name:** PC Control Center (PWA Home Screen short name: `PC Control`)
- **Category:** Self-Hosted Windows Remote Control, Hardware Telemetry & Agent-Native MCP Server
- **Primary Tagline (EN):** *Your PC stays home. You don't have to.*
- **Primary Tagline (IT):** *Il PC resta a casa. Tu no.*
- **Secondary / AI-Era Tagline (EN):** *One private control plane for your Windows PC — from your phone or your AI agents.*
- **Secondary / AI-Era Tagline (IT):** *Un unico centro di controllo privato per il tuo PC Windows — dal telefono o dai tuoi agenti AI.*
- **License & Price:** Free and open source (MIT — home and work). No subscription, no telemetry, no vendor cloud.

---

## 2. Visual Identity System ("Notte")

### Color Palette
| Token | Hex | Role | Usage Rule |
|---|---|---|---|
| `--bg` (Notte) | `#0e1015` | Primary background | Default dark canvas for web, graphics, and video |
| `--surface` | `#15171d` | Elevated panels & cards | Bento tiles, feature cards, table backgrounds |
| `--raise` | `#1d2028` | Interactive surfaces & chips | Buttons, code blocks, active badges |
| `--rim` | `#2a2e38` | Subtle borders | 1px dividers, device frames |
| `--rim-hi` | `#3a3f4b` | Highlighted borders | Interactive borders, secondary CTA outlines |
| `--fog` | `#eceef2` | Primary headings & ink | Headlines, metrics, primary UI labels |
| `--text` | `#c9ced8` | Body copy | Paragraphs, descriptions |
| `--dim` | `#a0a8b6` | Secondary & muted text | Metadata, captions, footnotes |
| `--signal` | `#0a84ff` | Primary action accent | Interactive highlights, chart lines, data flow |
| `--signal-deep` | `#0066cc` | Filled primary buttons | One filled blue CTA per viewport |
| `--live` | `#30d158` | Live / Online / Verified | **Reserved strictly** for "On", "Live", checkmarks, MIT badge |
| `--amber` | `#ffb340` | Caution / Highlight | Temperature spikes, warnings, accent sparklines |
| `--glow` | `#7cc4ff` | Ambient highlights & links | Radial backdrop glow behind hero devices, links |
| `--mcp` | `#8b5cf6` | MCP / AI Agent badge | Used sparingly to distinguish MCP protocol packets & tools |

### Typography
- **Display & UI Font:** `Geist` (`site/fonts/geist-latin.woff2`), weights 400 / 500 / 600 / 700.
  - Display headlines: tight tracking (`-0.04em` to `-0.045em`), tight leading (`0.96` to `1.04`), `text-wrap: balance`.
  - Numbers & live telemetry: always `font-feature-settings: "tnum" 1` (tabular figures so metrics never jitter).
- **Technical / Code Font:** `Cascadia Code`, `ui-monospace`, `Consolas`, monospace — used for `127.0.0.1:47100`, `pcc mcp`, `pcc ctl`, JSON-RPC payloads, and verification commands.

### Logo Usage
- **Dark backgrounds:** `site/logo.svg` (monitor outline `#f3f4f6`, telemetry pulse `#0a84ff`, live status dot `#30d158`).
- **Light backgrounds:** `docs/media/logo-on-light.svg`.
- **Clearspace:** Minimum clearspace equal to 50% of the logo height on all four sides. Never stretch, recolor the green live dot, or add heavy drop shadows.

---

## 3. Voice & Tone Guidelines
- **Confident, concise, radically honest.** Speak like a senior systems engineer showing real work to peers — never like a generic SaaS landing page.
- **Show, don't claim.** Replace adjectives ("blazing fast", "revolutionary", "enterprise-grade") with verifiable facts ("H.264 hardware-encoded WebRTC inside Tailscale", "listens only on `127.0.0.1:47100`", "15 stdio MCP tools with `read`/`control`/`danger` scopes", "ECDSA P-256 signed updates + GitHub build provenance").
- **Acknowledge trade-offs upfront.** Explicitly state: Windows 10/11 x64 only, requires free Tailscale account for remote phone access, unsigned installer triggers SmartScreen once (with `gh attestation verify` proof), Sunshine+Moonlight is better for low-latency gaming. Technical communities (HN, `r/selfhosted`, `r/Tailscale`) reward honesty with trust and stars.

---

## 4. Visual Production Rules (Screenshots, Graphics, Video)
1. **Real UI first:** Every mockup must frame genuine PC Control Center interfaces, real live telemetry, or real MCP/CLI outputs — never fake filler widgets.
2. **High-impact screen content:** Never show the app's own FAQ page inside a remote desktop demo. Show relatable, instantly readable PC workloads (live GPU/CPU telemetry, VS Code / terminal / AI agent running, music/Spotify, Routines 2.0 wizard, Command Palette `Ctrl+K`, remote desktop controlling real apps).
3. **Zero empty dashes (`–`):** Always verify telemetry cards show real values (or cleanly highlight GPU/RAM/Disk/Network/Temp sensors that are active on the host).
4. **Short-form 9:16 Safe Zones (TikTok / Reels / Shorts):**
   - Keep critical text, titles, and device focal points within `Y: 220px` to `Y: 1460px` (out of `1920px` height) and `X: 70px` to `X: 900px` (leaving right-edge room for Like/Comment/Share buttons and bottom `>= 420px` room for captions/UI chrome).
5. **Motion Language:** Apple-like exponential ease-out (`cubic-bezier(.16, 1, .3, 1)`), crisp cuts on audio beats, zero cheesy PowerPoint dissolves or slow static slideshows.
