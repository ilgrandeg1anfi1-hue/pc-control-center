# Distribution Kit 03 — High-Intent Directories, MCP Registries, Awesome Lists & Winget

These channels deliver **compounding evergreen organic traffic** long after launch week — especially MCP directories (huge 2026 search volume for Windows MCP servers) and `winget` (cuts install friction to a single command!).

---

## 1. MCP Server Directories (Priority: P0 — Submit on Day 1)

| Directory | URL | Submission Method | Category / Tags |
|---|---|---|---|
| **Glama MCP** | `https://glama.ai/mcp/servers` | Submit GitHub URL directly | `Windows`, `System Control`, `Hardware Monitoring`, `Local`, `MIT` |
| **Smithery** | `https://smithery.ai/` | Connect GitHub repo | `Desktop Automation`, `Windows`, `MCP stdio` |
| **PulseMCP** | `https://www.pulsemcp.com/servers` | Submit server form | `Windows Control`, `System Diagnostics`, `Local` |
| **MCP.so** | `https://mcp.so/` | Submit GitHub URL | `OS Automation`, `Windows` |
| **punkpeye/awesome-mcp-servers** | `https://github.com/punkpeye/awesome-mcp-servers` | Pull Request to `README.md` | Section: `System & OS Automation` |
| **modelcontextprotocol/servers** | `https://github.com/modelcontextprotocol/servers` | Pull Request (Community Servers) | Community `stdio` servers |

### Ready-to-Paste PR Line for `awesome-mcp-servers`
```markdown
- [ilgrandeg1anfi1-hue/pc-control-center](https://github.com/ilgrandeg1anfi1-hue/pc-control-center) 📇 🏠 🪟 - Self-hosted Windows 10/11 control plane with a built-in 15-tool `stdio` MCP server (`pcc mcp`) for live hardware sensors, desktop screenshots, window/app/media/volume control, routines, diagnostics, and dry-run-safe power actions (strictly `127.0.0.1` loopback, MIT).
```
*(Verify exact emoji legend in target `README.md` before opening PR.)*

---

## 2. Software & Self-Hosted Directories (Priority: P0–P1)

| Platform | URL | Positioning / Exact Entry |
|---|---|---|
| **AlternativeTo** | `https://alternativeto.net/` | Submit **PC Control Center** as free, MIT open-source Windows alternative to: **TeamViewer**, **AnyDesk**, **Chrome Remote Desktop**, **RustDesk**, **Unified Remote**, **Spacedesk**, **DroidCam**. |
| **awesome-selfhosted** | `https://github.com/awesome-selfhosted/awesome-selfhosted` | Check eligibility criteria (open-source, self-hosted, single-host Windows tool — verify repo stars/age requirements before opening PR so it isn't auto-closed!). |
| **awesome-windows** | `https://github.com/Awesome-Windows/Awesome` | PR under `Remote Desktop` or `System Utilities`: concise 1-line description + MIT badge. |
| **OpenAlternative / Selfh.st** | `https://selfh.st/apps/` & `https://openalternative.co/` | Submit via web form (Selfh.st weekly newsletter reaches 20k+ self-hosters!). |
| **MajorGeeks / Softpedia / FossHub** | Submit v1.3.0 release URL + SHA256SUMS | Drives high-intent Windows utility downloaders searching for TeamViewer alternatives. |

---

## 3. Windows Package Manager (`microsoft/winget-pkgs`) — Priority: P0

Having `winget install ilgrandeg1anfi1-hue.PCControlCenter` (or `PCControlCenter.PCControlCenter`) boosts GitHub conversion dramatically for Windows power users, Redditors, and HN readers.

### How to Submit Cleanly (Zero Manual YAML Errors)
Use the official Microsoft tool `wingetcreate` once `v1.3.0` is live:
```powershell
winget install Microsoft.WingetCreate
wingetcreate new https://github.com/ilgrandeg1anfi1-hue/pc-control-center/releases/download/v1.3.0/PCControlCenter-Setup-1.3.0.exe
```
Suggested manifest metadata:
- **PackageIdentifier:** `PCControlCenter.PCControlCenter` (or `ilgrandeg1anfi1-hue.PCControlCenter`)
- **Publisher:** `PC Control Center`
- **PackageName:** `PC Control Center`
- **License:** `MIT`
- **LicenseUrl:** `https://github.com/ilgrandeg1anfi1-hue/pc-control-center/blob/main/LICENSE`
- **ShortDescription:** `Control your Windows PC from your phone or AI agents over Tailscale (remote desktop, 1s hardware sensors, routines, 15-tool MCP server).`
- **InstallerType:** `inno` (silent switches: `/VERYSILENT /SUPPRESSMSGBOXES /NORESTART`)
- **Tags:** `remote-desktop`, `tailscale`, `hardware-monitor`, `self-hosted`, `mcp`, `mcp-server`, `pwa`, `windows-service`, `open-source`

> Note: Submitting a PR to `microsoft/winget-pkgs` is an external GitHub action — wait for explicit owner approval before running `wingetcreate submit`.
