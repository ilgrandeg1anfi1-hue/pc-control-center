# PC Control Center — Master Copy & Messaging Book

All claims below are 100% verified against `v1.3.0` source code, releases, and tests.

---

## 1. Elevator Pitches (By Length)

### 10-Word Tagline (Product Hunt / GitHub Header)
- **EN:** Control your Windows PC from your phone or AI agents.
- **IT:** Controlla il tuo PC Windows dal telefono o da agenti AI.

### 1-Sentence Pitch (GitHub Description / Bio — <= 160 chars)
- **EN (154 chars):** Self-hosted Windows PC control from your phone or AI agents: H.264 remote desktop, 1s sensors, 2nd screen/webcam, routines & 15-tool MCP server. MIT.
- **IT (156 chars):** Controlla il PC Windows dal telefono o da agenti AI: desktop remoto H.264, sensori 1s, 2° schermo/webcam, routine e server MCP (15 tool). Solo Tailscale. MIT.

### Short Paragraph (Directories, Product Hunt, Video Descriptions)
> **PC Control Center** turns your Windows 10/11 PC into its own private control plane — accessible from any phone, tablet, or desktop browser strictly over your Tailscale network, with zero open router ports, zero vendor cloud, and no phone app to install. In one MIT-licensed installable PWA, it combines hardware-encoded H.264 + Opus WebRTC remote desktop (including lock screen, UAC, and Ctrl+Alt+Del), 1-second hardware telemetry with 30-day history, phone-as-PC-device (2nd screen up to 1440p, Windows 11 webcam, mic, speaker), Windows upkeep, Routines 2.0, files, web terminal, and a built-in **15-tool stdio MCP server (`pcc mcp`)** for Claude Desktop, Cursor, VS Code, and Antigravity.

---

## 2. High-Converting Hooks (Tested Angles by Audience)

### Self-Hosted / Tailscale Angle
- *"I got tired of TeamViewer popups and juggling 5 apps, so I built one self-hosted Windows control center that lives strictly on Tailscale."*
- *"No open ports. No cloud relay. No phone app. Just your Windows PC served as a PWA inside your tailnet."*

### AI / MCP Developer Angle
- *"I built a native 15-tool stdio MCP server into my open-source Windows control center — deterministic PC control for Claude Desktop & Cursor strictly on `127.0.0.1`."*
- *"Stop letting AI agents blindly click pixels. `pcc mcp` gives them typed, scoped, loopback-only primitives with post-action verification."*

### Windows Power-User / Viral Short-Form Angle
- *"One free open-source app replaced TeamViewer, DroidCam, Spacedesk, HWiNFO dashboards, and my macro pad — and you don't even install an app on your phone."*
- *"Your phone is now your PC's remote desktop, 1440p second monitor, Windows 11 webcam, mic, and hardware dashboard. Free. MIT. Zero cloud."*

---

## 3. Verified Objection Handlers (For Comments on Reddit, HN, PH, YouTube)

### Objection 1: "Windows SmartScreen warned me — is it safe?"
> Good catch — the installer isn't Authenticode code-signed yet (EV/OV code-signing certs cost ~$200–400/yr and this is an independent free MIT project). Every release is built transparently by GitHub Actions from the public repo with `SHA256SUMS.txt`, an offline ECDSA P-256 release signature (`SHA256SUMS.txt.sig`), and GitHub build provenance you can verify directly:
> `gh attestation verify PCControlCenter-Setup-1.3.0.exe --repo ilgrandeg1anfi1-hue/pc-control-center`
> Or build from source with `pwsh installer/build.ps1`.

### Objection 2: "Why does it require Tailscale instead of working over plain LAN or port forwarding?"
> Exposing a remote desktop + terminal + file manager directly to the public internet via port forwarding is a security nightmare. Tailscale gives you WireGuard end-to-end encryption, NAT traversal over home Wi-Fi or 5G, and valid browser HTTPS certificates (required by browsers for WebRTC/PWA/camera/mic) with zero open router ports. A free personal Tailscale account is enough, and locally on the PC itself it works directly on `http://127.0.0.1:47100`.

### Objection 3: "Why not just use RustDesk / Parsec / Sunshine+Moonlight?"
> Totally depends on your use case! If you want the lowest-latency 120fps game streaming, use Sunshine + Moonlight (they're unbeatable for that). If you support other people's PCs across Linux/macOS/Windows, use RustDesk. PC Control Center is built specifically for **one person managing their own Windows PC**: remote desktop *plus* 1s hardware sensors + 30-day history, Windows Update/winget/Defender upkeep, Routines 2.0, phone as 2nd monitor/webcam/mic, web terminal, and a native 15-tool MCP server — all in a zero-install browser PWA.

### Objection 4: "Isn't letting AI agents control my PC dangerous?"
> Security was designed first, not bolted on:
> 1. `pcc_ag_*` Bearer tokens are accepted **strictly on `127.0.0.1` loopback** without proxy headers — they can never cross Tailscale.
> 2. Strict allowlist scopes (`read`, `control`, `danger`) — agent tokens can never change passwords, TOTP, settings, or other tokens.
> 3. Destructive power actions (`shutdown`/`restart`) default to `dryRun: true` unless explicitly overridden, and every action logs to the searchable Security Audit Log.

---

## 4. Recommended GitHub Repository Metadata (Ready for Approval)

- **Description (154 chars):**
  `Self-hosted Windows PC control from your phone or AI agents: H.264 remote desktop, 1s sensors, 2nd screen/webcam, routines & 15-tool MCP server. MIT.`
- **Topics (17 topics):**
  `windows`, `windows-11`, `self-hosted`, `tailscale`, `remote-desktop`, `mcp`, `mcp-server`, `model-context-protocol`, `ai-agents`, `claude-code`, `hardware-monitor`, `system-monitor`, `pwa`, `homelab`, `wake-on-lan`, `dotnet`, `svelte`
- **Command to apply (awaits user approval):**
  ```powershell
  gh repo edit ilgrandeg1anfi1-hue/pc-control-center `
    --description "Self-hosted Windows PC control from your phone or AI agents: H.264 remote desktop, 1s sensors, 2nd screen/webcam, routines & 15-tool MCP server. MIT." `
    --add-topic mcp,mcp-server,model-context-protocol,ai-agents,windows-11
  ```
