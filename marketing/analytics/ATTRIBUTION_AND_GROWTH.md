# Phase E — Growth Measurement, Attribution & Optimization System

> **Privacy Commitment:** PC Control Center promises **zero telemetry inside the application**. We never add tracking pixels, analytics beacons, or phone-home pings inside `pcc.exe` or the PWA. All launch measurement uses strictly **aggregate external platform analytics** + **GitHub Traffic/Release APIs** + optional privacy-first website analytics (Cloudflare Web Analytics or GoatCounter — zero cookies, GDPR-friendly, opt-in only with owner approval).

---

## 1. End-to-End Conversion Funnel & Benchmarks

| Funnel Stage | Metric | Data Source | Healthy Launch Benchmark |
|---|---|---|---|
| **1. Impressions / Views** | Video views, post views, directory impressions | Reddit Insights, TikTok/Reels/YT Studio, HN/PH | Track per post & hook angle |
| **2. Click-Through (CTR)** | Site visits + GitHub repo visits | GitHub Traffic Referrers (`track-metrics.ps1`) + optional GoatCounter/Cloudflare Web Analytics | `>= 2%` social · `>= 8%` Reddit/HN |
| **3. Evaluation** | Time on site / README scroll / Features page visits | Site analytics (optional) + GitHub Popular Content | Visitors check `#compare` & `#security` |
| **4. Activation (Download)** | `PCControlCenter-Setup-*.exe` + `Portable-*.zip` downloads | GitHub Release Asset `download_count` (`track-metrics.ps1`) | `10–25%` of unique GitHub visitors |
| **5. Advocacy & Feedback** | GitHub Stars, Forks, Issues, Discussions, comments | GitHub Repo API (`track-metrics.ps1`) | `8–15%` Star-to-Unique-Visitor ratio |

---

## 2. UTM Attribution Matrix (Use Consistently Across All External Links)

| Channel | Exact URL to Share |
|---|---|
| `r/selfhosted` | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=selfhosted` |
| `r/Tailscale` | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=tailscale` |
| `r/ClaudeAI` | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=claudeai` |
| `r/opensource` | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=opensource` |
| `r/SideProject` | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=sideproject` |
| `r/Windows11` | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=reddit&utm_medium=community&utm_campaign=launch_v130&utm_content=windows11` |
| Product Hunt | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=producthunt&utm_medium=launch&utm_campaign=launch_v130` |
| YouTube 16:9 | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=youtube&utm_medium=video&utm_campaign=launch_v130&utm_content=hero16x9` |
| X (Twitter) | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=x&utm_medium=social&utm_campaign=launch_v130` |
| LinkedIn | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=linkedin&utm_medium=social&utm_campaign=launch_v130` |
| Discord | `https://ilgrandeg1anfi1-hue.github.io/pc-control-center/?utm_source=discord&utm_medium=community&utm_campaign=launch_v130` |

> **Note for Hacker News (`Show HN`):** Never add UTM query parameters to a Hacker News submission URL — link cleanly to `https://github.com/ilgrandeg1anfi1-hue/pc-control-center` (GitHub Traffic Referrers automatically attributes `news.ycombinator.com`!).

---

## 3. Automated Daily Tracking Routine

Run once per day during Launch Weeks 1–2 (and weekly thereafter):
```powershell
pwsh scripts/marketing/track-metrics.ps1
```
This automatically updates:
- `marketing/analytics/metrics-history.csv` (time-series log for charting)
- `marketing/analytics/latest-snapshot.json` (structured snapshot)
- `marketing/analytics/LATEST_REPORT.md` (human-readable KPI dashboard + top referrers)

> **Optional Website Analytics (Zero-Cookie, Privacy-First — Awaits Owner Approval):**
> GitHub Pages does not expose server access logs. If you want exact pageview + UTM breakdown on `ilgrandeg1anfi1-hue.github.io/pc-control-center/` without cookies or personal data tracking, **GoatCounter** (free open-source, 3 KB script, zero cookies) or **Cloudflare Web Analytics** can be added to `site/` in 1 line — **only after your explicit confirmation**.

---

## 4. Weekly Optimization & Iteration Playbook

1. **High Views → Low GitHub Clicks (<2%):** Your hook or video/post CTA isn't clear enough. Test a stronger problem-first opening (*"TeamViewer blocked me again → built this MIT replacement"*) or pin the repo name in the first comment.
2. **High GitHub Visits → Low Downloads (<8%):** Inspect where visitors hesitate. Most common Windows OSS friction points:
   - *SmartScreen warning fear* → Move `gh attestation verify` and `winget install` (once merged) higher in the README.
   - *Tailscale prerequisite confusion* → Highlight "100% free personal Tailscale account, 2-minute guided setup inside Settings".
3. **High Downloads → Low Stars (<5%):** Add a non-intrusive "Enjoying PC Control Center? Star the repo to help others find it" line at the bottom of `docs/GUIDE.md` and release notes.
4. **Winner Doubling:** After Day 7, check `Referrers` in `LATEST_REPORT.md`. Whichever audience converts highest (Self-Hosted vs Tailscale vs MCP/AI Developers vs Windows Power Users) gets **3 follow-up deep-dive videos/posts** (e.g., if MCP wins, film a 30s live demo of Claude Desktop running `pc_status` + `routines_run` + `pc_screenshot` on real hardware!).
