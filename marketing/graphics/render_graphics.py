import base64
import os
from pathlib import Path
from playwright.sync_api import sync_playwright

ROOT = Path(r"C:\Users\ilgra\.gemini\antigravity\scratch\pc-control-center")
SITE = ROOT / "site"
OUT = ROOT / "marketing" / "graphics"
VERIFY = OUT / "_verify"
OUT.mkdir(parents=True, exist_ok=True)
VERIFY.mkdir(parents=True, exist_ok=True)


def data_uri(path: Path, mime: str) -> str:
    b64 = base64.b64encode(path.read_bytes()).decode("ascii")
    return f"data:{mime};base64,{b64}"


FONT_URI = data_uri(SITE / "fonts" / "geist-latin.woff2", "font/woff2")
LOGO_URI = data_uri(SITE / "logo.svg", "image/svg+xml")
IMG_DESK = data_uri(SITE / "media" / "desk-dashboard.webp", "image/webp")
IMG_PHONE = data_uri(SITE / "media" / "phone-dashboard.webp", "image/webp")
IMG_REMOTE = data_uri(SITE / "media" / "remote-land.webp", "image/webp")
IMG_MONITOR = data_uri(SITE / "media" / "monitor.webp", "image/webp")
IMG_DEVICES = data_uri(SITE / "media" / "devices.webp", "image/webp")
IMG_NOW = data_uri(SITE / "media" / "now.webp", "image/webp")
IMG_TOOLS = data_uri(SITE / "media" / "tools.webp", "image/webp")
IMG_AI = data_uri(SITE / "media" / "ai.webp", "image/webp")

BASE_CSS = f"""
@font-face {{
  font-family: 'Geist';
  font-weight: 100 900;
  src: url('{FONT_URI}') format('woff2');
}}
* {{ box-sizing: border-box; margin: 0; padding: 0; }}
html, body {{
  width: 100%; height: 100%; overflow: hidden;
  background: #0e1015; color: #eceef2;
  font-family: 'Geist', system-ui, -apple-system, sans-serif;
  font-feature-settings: "tnum" 1;
  -webkit-font-smoothing: antialiased;
}}
.canvas {{
  position: relative; width: 100%; height: 100%;
  background: radial-gradient(900px 560px at 78% 44%, rgba(10,132,255,0.22), transparent 65%),
              radial-gradient(620px 440px at 14% 88%, rgba(48,209,88,0.10), transparent 65%),
              #0e1015;
  overflow: hidden;
}}
.grid-bg {{
  position: absolute; inset: 0;
  background-image: linear-gradient(rgba(255,255,255,0.025) 1px, transparent 1px),
                    linear-gradient(90deg, rgba(255,255,255,0.025) 1px, transparent 1px);
  background-size: 48px 48px;
  mask-image: radial-gradient(ellipse at center, black 30%, transparent 82%);
  pointer-events: none;
}}
.brand {{
  display: inline-flex; align-items: center; gap: 12px; white-space: nowrap; flex-shrink: 0;
  font-size: 20px; font-weight: 600; letter-spacing: -0.02em; color: #eceef2;
}}
.brand img {{ width: 34px; height: 30px; }}
.pill {{
  display: inline-flex; align-items: center; gap: 8px;
  padding: 7px 14px; border-radius: 999px;
  background: rgba(255,255,255,0.05); border: 1px solid #2a2e38;
  font-size: 14px; font-weight: 500; color: #c9ced8;
}}
.pill--blue {{ background: rgba(10,132,255,0.14); border-color: rgba(10,132,255,0.42); color: #7cc4ff; }}
.pill--purple {{ background: rgba(139,92,246,0.16); border-color: rgba(139,92,246,0.42); color: #c4b5fd; }}
.pill--green {{ background: rgba(48,209,88,0.14); border-color: rgba(48,209,88,0.38); color: #86efac; }}
.dot {{ width: 8px; height: 8px; border-radius: 50%; background: #30d158; box-shadow: 0 0 10px #30d158; }}
.frame-desk {{
  background: #0a0c10; padding: 8px; border-radius: 18px;
  border: 1px solid #3a3f4b;
  box-shadow: 0 30px 80px rgba(0,0,0,0.68), 0 0 0 1px rgba(255,255,255,0.04) inset;
}}
.frame-desk img {{ display: block; width: 100%; height: auto; border-radius: 11px; }}
.frame-phone {{
  background: #07080b; padding: 8px; border-radius: 34px;
  border: 1.5px solid #434957;
  box-shadow: 0 28px 70px rgba(0,0,0,0.78), 0 0 0 1px rgba(255,255,255,0.06) inset;
}}
.frame-phone img {{ display: block; width: 100%; height: auto; border-radius: 26px; }}
.mono {{ font-family: 'Cascadia Code', Consolas, ui-monospace, monospace; }}
"""


def page_html(body: str, extra_css: str = "") -> str:
    return f"<!doctype html><html><head><meta charset='utf-8'><style>{BASE_CSS}{extra_css}</style></head><body>{body}</body></html>"


GRAPHICS = [
    # 1. GitHub Social Preview (1280x640)
    (
        "github-social-preview-1280x640.png",
        1280,
        640,
        page_html(
            f"""
<div class="canvas">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:grid;grid-template-columns:1.05fr 0.95fr;height:100%;padding:52px 56px;align-items:center;gap:28px;">
    <div style="display:flex;flex-direction:column;gap:20px;">
      <div class="brand"><img src="{LOGO_URI}"/><span>PC Control Center</span><span class="pill pill--green" style="margin-left:6px;padding:4px 11px;font-size:13px;">v1.3.0 · MIT</span></div>
      <h1 style="font-size:56px;line-height:0.98;letter-spacing:-0.045em;font-weight:700;">Your PC stays home.<br><span style="color:#7cc4ff;">You don't have to.</span></h1>
      <p style="font-size:20px;line-height:1.45;color:#c9ced8;max-width:490px;">Control your Windows PC from your phone or AI agents: H.264 remote desktop, live hardware sensors, phone as 2nd screen/webcam, Routines 2.0, and a native 15-tool MCP server.</p>
      <div style="display:flex;flex-wrap:wrap;gap:10px;margin-top:6px;">
        <span class="pill pill--blue"><span class="dot" style="background:#0a84ff;box-shadow:none"></span>Tailscale Only · Zero Open Ports</span>
        <span class="pill pill--purple">Native MCP Server (15 tools)</span>
        <span class="pill"><span class="dot"></span>Zero Cloud · Free MIT</span>
      </div>
    </div>
    <div style="position:relative;height:100%;display:flex;align-items:center;">
      <div class="frame-desk" style="width:600px;transform:translateX(22px) translateY(-10px);">
        <img src="{IMG_MONITOR}"/>
      </div>
      <div class="frame-phone" style="position:absolute;left:-14px;bottom:14px;width:198px;">
        <img src="{IMG_PHONE}"/>
      </div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 2. Product Hunt Slide 1: Hero Overview (1270x760)
    (
        "ph-01-hero-1270x760.png",
        1270,
        760,
        page_html(
            f"""
<div class="canvas">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:grid;grid-template-columns:1fr 1.05fr;height:100%;padding:56px 60px;align-items:center;gap:34px;">
    <div style="display:flex;flex-direction:column;gap:22px;">
      <div class="brand"><img src="{LOGO_URI}"/><span>PC Control Center</span></div>
      <h1 style="font-size:62px;line-height:0.96;letter-spacing:-0.045em;font-weight:700;">One private control plane for your Windows PC.</h1>
      <p style="font-size:21px;line-height:1.48;color:#c9ced8;">Replace 5 separate apps &amp; subscriptions with one self-hosted PWA served directly from your PC over Tailscale.</p>
      <div style="display:grid;grid-template-columns:1fr 1fr;gap:12px;margin-top:8px;">
        <div style="padding:14px 16px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:16px;font-weight:600;color:#eceef2;">No phone app</div><div style="font-size:13.5px;color:#a0a8b6;margin-top:3px;">Installable iOS &amp; Android PWA</div></div>
        <div style="padding:14px 16px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:16px;font-weight:600;color:#eceef2;">Zero open ports</div><div style="font-size:13.5px;color:#a0a8b6;margin-top:3px;">127.0.0.1 + Tailscale WireGuard</div></div>
        <div style="padding:14px 16px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:16px;font-weight:600;color:#eceef2;">15-tool MCP server</div><div style="font-size:13.5px;color:#a0a8b6;margin-top:3px;">Claude, Cursor, VS Code ready</div></div>
        <div style="padding:14px 16px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:16px;font-weight:600;color:#30d158;">100% Free · MIT</div><div style="font-size:13.5px;color:#a0a8b6;margin-top:3px;">Home &amp; work, signed updates</div></div>
      </div>
    </div>
    <div style="position:relative;height:100%;display:flex;align-items:center;justify-content:center;">
      <div class="frame-desk" style="width:620px;transform:translateX(26px) translateY(-18px);"><img src="{IMG_DESK}"/></div>
      <div class="frame-phone" style="position:absolute;left:0;bottom:24px;width:214px;"><img src="{IMG_PHONE}"/></div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 3. Product Hunt Slide 2: Remote Desktop (1270x760)
    (
        "ph-02-remote-desktop-1270x760.png",
        1270,
        760,
        page_html(
            f"""
<div class="canvas">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:flex;flex-direction:column;height:100%;padding:50px 60px;justify-content:space-between;">
    <div style="display:flex;justify-content:space-between;align-items:flex-start;gap:24px;">
      <div>
        <span class="pill pill--blue">01 · WebRTC Remote Desktop</span>
        <h1 style="font-size:50px;line-height:1.02;letter-spacing:-0.04em;margin-top:14px;font-weight:700;">Hardware H.264 + Opus audio,<br>right in your phone's browser.</h1>
      </div>
      <div class="brand" style="opacity:0.85;"><img src="{LOGO_URI}"/><span>v1.3.0</span></div>
    </div>
    <div style="display:flex;align-items:center;justify-content:center;gap:28px;margin:10px 0;">
      <div class="frame-phone" style="width:760px;border-radius:36px;padding:10px;">
        <img src="{IMG_REMOTE}" style="border-radius:26px;"/>
      </div>
      <div style="display:flex;flex-direction:column;gap:14px;width:340px;">
        <div style="padding:16px 18px;border-radius:16px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:16px;">Lock screen &amp; UAC prompts</div><div style="font-size:14px;color:#a0a8b6;margin-top:4px;">Runs as a Windows service — send Ctrl+Alt+Del and unlock remotely.</div></div>
        <div style="padding:16px 18px;border-radius:16px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:16px;">WebRTC UDP inside Tailscale</div><div style="font-size:14px;color:#a0a8b6;margin-top:4px;">Direct peer link with instant WebSocket fallback. Zero STUN/TURN cloud.</div></div>
        <div style="padding:16px 18px;border-radius:16px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:16px;">Trackpad gestures &amp; clipboard</div><div style="font-size:14px;color:#a0a8b6;margin-top:4px;">Three-finger swipes, click lock, shortcut bar, and two-way clipboard sync.</div></div>
      </div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 4. Product Hunt Slide 3: Sensors + Phone as Hardware (1270x760)
    (
        "ph-03-sensors-devices-1270x760.png",
        1270,
        760,
        page_html(
            f"""
<div class="canvas">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:grid;grid-template-columns:1.15fr 0.85fr;height:100%;padding:50px 56px;gap:32px;align-items:center;">
    <div style="display:flex;flex-direction:column;gap:18px;">
      <span class="pill pill--green" style="width:fit-content;">02 · Live Telemetry &amp; Phone Hardware</span>
      <h1 style="font-size:48px;line-height:1.02;letter-spacing:-0.04em;font-weight:700;">Every sensor every second.<br>And your phone becomes PC hardware.</h1>
      <div class="frame-desk" style="width:100%;margin-top:6px;"><img src="{IMG_MONITOR}"/></div>
      <div style="display:flex;gap:10px;flex-wrap:wrap;">
        <span class="pill">30-day SQLite history</span>
        <span class="pill">LibreHardwareMonitor &amp; HWiNFO</span>
        <span class="pill">Threshold alerts</span>
      </div>
    </div>
    <div style="display:flex;flex-direction:column;gap:16px;align-items:center;">
      <div class="frame-phone" style="width:270px;"><img src="{IMG_DEVICES}"/></div>
      <div style="display:grid;grid-template-columns:1fr 1fr;gap:10px;width:100%;">
        <div style="padding:12px 14px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:15px;">2nd Screen</div><div style="font-size:12.5px;color:#a0a8b6;">Up to 1440p (Parsec VDD)</div></div>
        <div style="padding:12px 14px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:15px;">Win 11 Webcam</div><div style="font-size:12.5px;color:#a0a8b6;">Discord, Zoom, OBS ready</div></div>
        <div style="padding:12px 14px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:15px;">Microphone</div><div style="font-size:12.5px;color:#a0a8b6;">48 kHz via VB-CABLE</div></div>
        <div style="padding:12px 14px;border-radius:14px;background:#15171d;border:1px solid #2a2e38;"><div style="font-weight:600;font-size:15px;">PC Speaker</div><div style="font-size:12.5px;color:#a0a8b6;">Live Opus audio stream</div></div>
      </div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 5. Product Hunt Slide 4: Native MCP Server (1270x760)
    (
        "ph-04-mcp-server-1270x760.png",
        1270,
        760,
        page_html(
            f"""
<div class="canvas" style="background:radial-gradient(820px 540px at 78% 34%, rgba(139,92,246,0.22), transparent 65%), radial-gradient(640px 460px at 18% 85%, rgba(10,132,255,0.16), transparent 65%), #0e1015;">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:grid;grid-template-columns:1.02fr 0.98fr;height:100%;padding:50px 58px;gap:34px;align-items:center;">
    <div style="display:flex;flex-direction:column;gap:18px;">
      <span class="pill pill--purple" style="width:fit-content;">03 · Agent-Native MCP Server + CLI</span>
      <h1 style="font-size:50px;line-height:1.0;letter-spacing:-0.04em;font-weight:700;">Give Claude, Cursor &amp; VS Code deterministic PC control.</h1>
      <p style="font-size:19px;line-height:1.48;color:#c9ced8;">Built-in <span class="mono" style="color:#c4b5fd;">pcc mcp</span> (stdio JSON-RPC 2.0) and <span class="mono" style="color:#7cc4ff;">pcc ctl</span> CLI with 15 tools and scoped local tokens.</p>
      <div style="padding:20px 22px;border-radius:18px;background:#0a0c10;border:1px solid #2a2e38;font-size:14.5px;line-height:1.65;" class="mono">
        <div style="color:#a0a8b6;margin-bottom:6px;">// claude_desktop_config.json / .cursor/mcp.json</div>
        <div>&#123; <span style="color:#7cc4ff;">"mcpServers"</span>: &#123;</div>
        <div style="padding-left:16px;"><span style="color:#7cc4ff;">"pc-control-center"</span>: &#123;</div>
        <div style="padding-left:32px;"><span style="color:#7cc4ff;">"command"</span>: <span style="color:#86efac;">"C:\\Program Files\\PC Control Center\\pcc.exe"</span>,</div>
        <div style="padding-left:32px;"><span style="color:#7cc4ff;">"args"</span>: [<span style="color:#86efac;">"mcp"</span>],</div>
        <div style="padding-left:32px;"><span style="color:#7cc4ff;">"env"</span>: &#123; <span style="color:#7cc4ff;">"PCC_TOKEN"</span>: <span style="color:#86efac;">"pcc_ag_..."</span> &#125;</div>
        <div style="padding-left:16px;">&#125;</div>
        <div>&#125; &#125;</div>
      </div>
      <div style="font-size:14.5px;color:#a0a8b6;"><span style="color:#30d158;font-weight:600;">Loopback-only security:</span> Tokens work strictly on <span class="mono" style="color:#eceef2;">127.0.0.1</span>, never cross Tailscale, and destructive power defaults to <span class="mono" style="color:#ffb340;">dryRun: true</span>.</div>
    </div>
    <div style="display:flex;flex-direction:column;gap:14px;background:#15171d;border:1px solid #2a2e38;border-radius:24px;padding:28px;">
      <div style="display:flex;justify-content:space-between;align-items:center;">
        <div style="font-size:19px;font-weight:600;">15 Scoped Tools</div>
        <span class="mono" style="font-size:13px;color:#a0a8b6;">Observe → Act → Verify</span>
      </div>
      <div style="display:grid;grid-template-columns:1fr 1fr;gap:9px;" class="mono">
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>pc_status</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>pc_screenshot</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>system_diagnostics</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>processes_list</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>apps_list</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>windows_list</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>routines_list</span><span style="color:#7cc4ff;">read</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>apps_launch</span><span style="color:#86efac;">ctrl</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>windows_focus</span><span style="color:#86efac;">ctrl</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>windows_close</span><span style="color:#86efac;">ctrl</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>media_control</span><span style="color:#86efac;">ctrl</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>volume_control</span><span style="color:#86efac;">ctrl</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>routines_run</span><span style="color:#86efac;">ctrl</span></div>
        <div style="padding:10px 12px;border-radius:10px;background:#1d2028;font-size:13.5px;display:flex;justify-content:space-between;"><span>mode_set</span><span style="color:#86efac;">ctrl</span></div>
        <div style="grid-column:1 / -1;padding:10px 12px;border-radius:10px;background:rgba(255,179,64,0.12);border:1px solid rgba(255,179,64,0.3);font-size:13.5px;display:flex;justify-content:space-between;"><span>power_action (dryRun: true default)</span><span style="color:#ffb340;">danger</span></div>
      </div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 6. Product Hunt Slide 5: Honest Comparison (1270x760)
    (
        "ph-05-compare-mit-1270x760.png",
        1270,
        760,
        page_html(
            f"""
<div class="canvas">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:flex;flex-direction:column;height:100%;padding:48px 56px;justify-content:space-between;">
    <div style="display:flex;justify-content:space-between;align-items:flex-end;">
      <div>
        <span class="pill pill--green">04 · Zero Cloud · MIT Open Source</span>
        <h1 style="font-size:48px;line-height:1.02;letter-spacing:-0.04em;margin-top:12px;font-weight:700;">Built for your own Windows PC — not a SaaS funnel.</h1>
      </div>
      <div class="brand"><img src="{LOGO_URI}"/><span>PC Control Center</span></div>
    </div>
    <div style="background:#15171d;border:1px solid #2a2e38;border-radius:20px;overflow:hidden;">
      <table style="width:100%;border-collapse:collapse;font-size:15.5px;">
        <thead>
          <tr style="border-bottom:1px solid #2a2e38;background:#1a1d26;">
            <th style="text-align:left;padding:15px 18px;color:#a0a8b6;">Capability</th>
            <th style="text-align:left;padding:15px 18px;background:rgba(10,132,255,0.16);color:#fff;">PC Control Center</th>
            <th style="text-align:left;padding:15px 18px;color:#c9ced8;">TeamViewer / AnyDesk</th>
            <th style="text-align:left;padding:15px 18px;color:#c9ced8;">RustDesk</th>
            <th style="text-align:left;padding:15px 18px;color:#c9ced8;">Chrome RD</th>
          </tr>
        </thead>
        <tbody>
          <tr style="border-bottom:1px solid #232732;"><td style="padding:13px 18px;font-weight:500;">Phone client</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#fff;font-weight:600;">Browser PWA (no app)</td><td style="padding:13px 18px;color:#a0a8b6;">Native app</td><td style="padding:13px 18px;color:#a0a8b6;">Native app</td><td style="padding:13px 18px;color:#a0a8b6;">Native app</td></tr>
          <tr style="border-bottom:1px solid #232732;"><td style="padding:13px 18px;font-weight:500;">Traffic route</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#86efac;font-weight:600;">Your Tailscale only</td><td style="padding:13px 18px;color:#a0a8b6;">Vendor cloud relay</td><td style="padding:13px 18px;color:#a0a8b6;">Public or self-hosted relay</td><td style="padding:13px 18px;color:#a0a8b6;">Google servers</td></tr>
          <tr style="border-bottom:1px solid #232732;"><td style="padding:13px 18px;font-weight:500;">1s hardware sensors + history</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#86efac;font-weight:600;">Built in (30 days)</td><td style="padding:13px 18px;color:#ffb340;">Paid add-on</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td></tr>
          <tr style="border-bottom:1px solid #232732;"><td style="padding:13px 18px;font-weight:500;">Phone as 2nd screen / cam / mic</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#86efac;font-weight:600;">Built in</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td></tr>
          <tr style="border-bottom:1px solid #232732;"><td style="padding:13px 18px;font-weight:500;">Routines, Updates &amp; Upkeep</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#86efac;font-weight:600;">Built in (wizard + winget)</td><td style="padding:13px 18px;color:#a0a8b6;">Via screen / paid plans</td><td style="padding:13px 18px;color:#a0a8b6;">Via screen</td><td style="padding:13px 18px;color:#a0a8b6;">Via screen</td></tr>
          <tr style="border-bottom:1px solid #232732;"><td style="padding:13px 18px;font-weight:500;">Native AI / MCP Server &amp; CLI</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#c4b5fd;font-weight:600;">Built in (15 tools, loopback)</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td><td style="padding:13px 18px;color:#6c7382;">Not listed</td></tr>
          <tr><td style="padding:13px 18px;font-weight:500;">License &amp; Work Use</td><td style="padding:13px 18px;background:rgba(10,132,255,0.09);color:#86efac;font-weight:600;">MIT · Free home &amp; work</td><td style="padding:13px 18px;color:#ffb340;">Closed · Non-commercial</td><td style="padding:13px 18px;color:#a0a8b6;">AGPL-3.0</td><td style="padding:13px 18px;color:#a0a8b6;">Closed · Google acct</td></tr>
        </tbody>
      </table>
    </div>
    <div style="display:flex;justify-content:space-between;align-items:center;font-size:15px;color:#a0a8b6;">
      <span>Windows 10/11 x64 · Offline ECDSA P-256 signed updates · GitHub build provenance</span>
      <span class="mono" style="color:#7cc4ff;">github.com/ilgrandeg1anfi1-hue/pc-control-center</span>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 7. Social Compare Infographic (1600x900 for Reddit/X/LinkedIn)
    (
        "social-compare-1600x900.png",
        1600,
        900,
        page_html(
            f"""
<div class="canvas">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:grid;grid-template-columns:1fr 1fr;height:100%;padding:64px 72px;gap:48px;align-items:center;">
    <div style="display:flex;flex-direction:column;gap:22px;">
      <div class="brand" style="font-size:24px;"><img src="{LOGO_URI}" style="width:40px;height:35px;"/><span>PC Control Center</span><span class="pill pill--green" style="font-size:15px;">MIT · v1.3.0</span></div>
      <h1 style="font-size:66px;line-height:0.97;letter-spacing:-0.045em;font-weight:700;">Stop installing 5 apps to control 1 PC.</h1>
      <p style="font-size:23px;line-height:1.45;color:#c9ced8;">Self-hosted on your Windows PC. Accessible only over your private Tailscale network. Zero cloud accounts. Zero open ports.</p>
      <div style="display:flex;flex-direction:column;gap:12px;margin-top:6px;">
        <div style="display:flex;align-items:center;gap:14px;font-size:20px;"><span class="dot"></span><span><b>WebRTC H.264 Remote Desktop</b> (UAC, Lock Screen, Opus Audio)</span></div>
        <div style="display:flex;align-items:center;gap:14px;font-size:20px;"><span class="dot"></span><span><b>1s Live Hardware Sensors</b> (CPU/GPU/Temps + 30-day history)</span></div>
        <div style="display:flex;align-items:center;gap:14px;font-size:20px;"><span class="dot"></span><span><b>Phone = 2nd Screen, Webcam, Mic &amp; Speaker</b></span></div>
        <div style="display:flex;align-items:center;gap:14px;font-size:20px;"><span class="dot" style="background:#8b5cf6;box-shadow:0 0 10px #8b5cf6;"></span><span><b>Native 15-Tool MCP Server</b> (Claude Desktop, Cursor, VS Code)</span></div>
      </div>
      <div class="mono" style="margin-top:8px;font-size:18px;color:#7cc4ff;">github.com/ilgrandeg1anfi1-hue/pc-control-center</div>
    </div>
    <div style="position:relative;height:100%;display:flex;align-items:center;justify-content:center;">
      <div class="frame-desk" style="width:680px;transform:translateX(20px) translateY(-56px);"><img src="{IMG_TOOLS}"/></div>
      <div class="frame-phone" style="position:absolute;left:10px;bottom:28px;width:236px;"><img src="{IMG_NOW}"/></div>
      <div class="frame-phone" style="position:absolute;right:0;bottom:14px;width:360px;border-radius:26px;"><img src="{IMG_REMOTE}" style="border-radius:18px;"/></div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 8. Social MCP Developer Card (1600x900 for r/ClaudeAI, HN, X)
    (
        "social-mcp-card-1600x900.png",
        1600,
        900,
        page_html(
            f"""
<div class="canvas" style="background:radial-gradient(960px 600px at 76% 42%, rgba(139,92,246,0.24), transparent 65%), radial-gradient(640px 440px at 18% 82%, rgba(10,132,255,0.16), transparent 65%), #0e1015;">
  <div class="grid-bg"></div>
  <div style="position:relative;z-index:2;display:grid;grid-template-columns:1.05fr 0.95fr;height:100%;padding:64px 72px;gap:48px;align-items:center;">
    <div style="display:flex;flex-direction:column;gap:22px;">
      <div class="brand" style="font-size:22px;"><img src="{LOGO_URI}" style="width:38px;height:33px;"/><span>PC Control Center</span><span class="pill pill--purple" style="font-size:15px;">stdio MCP Server</span></div>
      <h1 style="font-size:64px;line-height:0.98;letter-spacing:-0.045em;font-weight:700;">Deterministic Windows control for local AI agents.</h1>
      <p style="font-size:22px;line-height:1.45;color:#c9ced8;">Stop relying on brittle screenshot-clicking scripts. Expose 15 verified primitives over <span class="mono" style="color:#c4b5fd;">pcc mcp</span> &amp; <span class="mono" style="color:#7cc4ff;">pcc ctl</span> strictly on <span class="mono" style="color:#86efac;">127.0.0.1</span>.</p>
      <div style="display:flex;gap:12px;flex-wrap:wrap;">
        <span class="pill pill--blue">Claude Desktop</span>
        <span class="pill pill--blue">Cursor</span>
        <span class="pill pill--blue">VS Code</span>
        <span class="pill pill--blue">Antigravity</span>
      </div>
      <div class="mono" style="font-size:18px;color:#7cc4ff;margin-top:8px;">pcc token create claude --scopes read,control --save</div>
    </div>
    <div style="display:flex;flex-direction:column;gap:16px;">
      <div style="background:#0a0c10;border:1px solid #2a2e38;border-radius:20px;padding:24px 26px;font-size:16px;line-height:1.65;" class="mono">
        <div style="color:#a0a8b6;margin-bottom:8px;">$ pcc ctl status --json</div>
        <div>&#123;</div>
        <div style="padding-left:18px;"><span style="color:#7cc4ff;">"ok"</span>: <span style="color:#86efac;">true</span>, <span style="color:#7cc4ff;">"verified"</span>: <span style="color:#86efac;">true</span>,</div>
        <div style="padding-left:18px;"><span style="color:#7cc4ff;">"cpu"</span>: &#123; <span style="color:#7cc4ff;">"load"</span>: <span style="color:#ffb340;">14.2</span> &#125;,</div>
        <div style="padding-left:18px;"><span style="color:#7cc4ff;">"gpu"</span>: &#123; <span style="color:#7cc4ff;">"name"</span>: <span style="color:#86efac;">"RTX 2060"</span>, <span style="color:#7cc4ff;">"tempC"</span>: <span style="color:#ffb340;">41</span> &#125;,</div>
        <div style="padding-left:18px;"><span style="color:#7cc4ff;">"mode"</span>: <span style="color:#86efac;">"active"</span>, <span style="color:#7cc4ff;">"elapsedMs"</span>: <span style="color:#ffb340;">28</span></div>
        <div>&#125;</div>
      </div>
      <div style="display:grid;grid-template-columns:1fr 1fr 1fr;gap:12px;">
        <div style="padding:18px;border-radius:16px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:32px;font-weight:700;color:#7cc4ff;">7</div><div style="font-size:14px;color:#a0a8b6;">read tools</div></div>
        <div style="padding:18px;border-radius:16px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:32px;font-weight:700;color:#86efac;">7</div><div style="font-size:14px;color:#a0a8b6;">control tools</div></div>
        <div style="padding:18px;border-radius:16px;background:#15171d;border:1px solid #2a2e38;"><div style="font-size:32px;font-weight:700;color:#ffb340;">1</div><div style="font-size:14px;color:#a0a8b6;">danger (dryRun)</div></div>
      </div>
    </div>
  </div>
</div>
""",
        ),
    ),
    # 9. Vertical Safe-Zone Cover (1080x1920 for TikTok / Reels / Shorts)
    (
        "vertical-cover-1080x1920.png",
        1080,
        1920,
        page_html(
            f"""
<div class="canvas" style="background:radial-gradient(760px 640px at 50% 42%, rgba(10,132,255,0.28), transparent 65%), radial-gradient(640px 540px at 50% 78%, rgba(139,92,246,0.16), transparent 65%), #0e1015;">
  <div class="grid-bg"></div>
  <!-- Safe zone: top >= 230px, bottom >= 430px, right >= 150px -->
  <div style="position:relative;z-index:2;height:100%;padding:230px 92px 440px 76px;display:flex;flex-direction:column;justify-content:space-between;">
    <div style="display:flex;flex-direction:column;gap:22px;">
      <div style="display:flex;gap:12px;align-items:center;">
        <span class="pill pill--green" style="font-size:20px;padding:10px 18px;"><span class="dot"></span>OPEN SOURCE · MIT</span>
        <span class="pill pill--purple" style="font-size:20px;padding:10px 18px;">MCP + TAILSCALE</span>
      </div>
      <h1 style="font-size:84px;line-height:0.95;letter-spacing:-0.045em;font-weight:800;">Control your<br><span style="color:#7cc4ff;">Windows PC</span><br>from anywhere.</h1>
      <p style="font-size:30px;line-height:1.35;color:#c9ced8;">No TeamViewer. No cloud.<br>No phone app to install.</p>
    </div>
    <div style="position:relative;height:660px;display:flex;align-items:center;justify-content:center;">
      <div class="frame-desk" style="width:820px;transform:translateY(-90px);"><img src="{IMG_MONITOR}"/></div>
      <div class="frame-phone" style="position:absolute;right:18px;bottom:10px;width:270px;"><img src="{IMG_PHONE}"/></div>
    </div>
  </div>
</div>
""",
        ),
    ),
]


def main():
    with sync_playwright() as p:
        browser = p.chromium.launch(channel="msedge")
        for filename, w, h, html in GRAPHICS:
            page = browser.new_page(viewport={"width": w, "height": h}, device_scale_factor=1)
            page.set_content(html, wait_until="load")
            page.evaluate("() => document.fonts.ready")
            out_path = OUT / filename
            page.screenshot(path=str(out_path), type="png")
            page.close()
            print(f"RENDERED: {out_path.name} ({w}x{h})")

        # Also create updated 1200x630 JPG OG share card (and save in marketing/graphics/)
        page = browser.new_page(viewport={"width": 1200, "height": 630}, device_scale_factor=1)
        page.set_content(GRAPHICS[0][3], wait_until="load")
        page.evaluate("() => document.fonts.ready")
        og_path = OUT / "og-share-1200x630.jpg"
        page.screenshot(path=str(og_path), type="jpeg", quality=92)
        page.close()
        print(f"RENDERED: {og_path.name} (1200x630)")

        # Visual verification of upgraded site/index.html (#mcp) and site/features.html
        for name, rel, vp, scroll_sel in [
            ("site-home-mcp-desktop.png", "index.html", {"width": 1440, "height": 900}, "#mcp"),
            ("site-features-desktop.png", "features.html", {"width": 1440, "height": 900}, None),
            ("site-features-mobile.png", "features.html", {"width": 390, "height": 844}, None),
        ]:
            page = browser.new_page(viewport=vp, device_scale_factor=1)
            page.goto((SITE / rel).as_uri(), wait_until="load")
            page.evaluate("() => document.fonts.ready")
            if scroll_sel:
                page.locator(scroll_sel).scroll_into_view_if_needed()
                page.wait_for_timeout(150)
            overflow = page.evaluate("() => document.documentElement.scrollWidth - window.innerWidth")
            vpath = VERIFY / name
            page.screenshot(path=str(vpath))
            page.close()
            print(f"VERIFIED: {name} ({vp['width']}x{vp['height']}) horizontal_overflow={overflow}px")

        browser.close()


if __name__ == "__main__":
    main()
