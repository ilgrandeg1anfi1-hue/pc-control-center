# PC Control Center — Final Public Launch Checklist (Ready to Execute)

All local deliverables across **Phases A–E** have been built and verified. Items marked `[EXTERNAL — REQUIRES APPROVAL]` will NOT be executed until you give explicit approval.

---

## Step 1 — Push Repository & Website Upgrades (`EXTERNAL — REQUIRES APPROVAL`)
- [ ] Review local changes: `git status` and `git diff README.md README.it.md docs/ site/`
- [ ] Commit & push upgraded `README.md`, `README.it.md`, `docs/GUIDE.md`, `docs/GUIDA.md`, `site/index.html`, `site/it/index.html`, `site/features.html`, `site/it/features.html`, `site/site.css`, `scripts/marketing/track-metrics.ps1`, and `marketing/` docs/assets to `main` (triggers GitHub Pages auto-deploy + CI).
- [ ] Update GitHub repository description & topics (`EXTERNAL`):
  ```powershell
  gh repo edit ilgrandeg1anfi1-hue/pc-control-center `
    --description "Self-hosted Windows PC control from your phone or AI agents: H.264 remote desktop, 1s sensors, 2nd screen/webcam, routines & 15-tool MCP server. MIT." `
    --add-topic mcp,mcp-server,model-context-protocol,ai-agents,windows-11
  ```
- [ ] Upload `marketing/graphics/github-social-preview-1280x640.png` in **GitHub Repo → Settings → Social preview**.

## Step 2 — Launch Execution (14-Day Coordinated Schedule)
- [ ] **Day 1 (Tue, 14:30 CET):** Submit `Show HN` + submit to Glama, Smithery, PulseMCP, MCP.so, and open `awesome-mcp-servers` PR (`marketing/distribution/02-producthunt-hn.md` & `03-directories-mcp-winget.md`).
- [ ] **Day 2 (Wed, 14:30 CET & 17:30 CET):** Post to `r/selfhosted` + publish `pcc-launch-16x9.mp4` on YouTube (`01-reddit.md` & `04-youtube-tiktok-reels.md`).
- [ ] **Day 3 (Thu, 09:01 CET / 00:01 PST):** Launch on **Product Hunt** (upload video + 5 gallery slides `ph-01`..`ph-05` + post Maker comment immediately) + X thread + LinkedIn (`02-producthunt-hn.md` & `05-discord-social-articles.md`).
- [ ] **Day 4 (Fri, 15:00 CET):** Post to `r/Tailscale` + Tailscale & Self-Hosted Discords (`01-reddit.md` & `05-discord-social-articles.md`).
- [ ] **Day 5 (Sat, 18:00 CET):** Publish `pcc-promo-9x16.mp4` + `vertical-cover-1080x1920.png` to TikTok, Instagram Reels & YouTube Shorts (`04-youtube-tiktok-reels.md`).
- [ ] **Day 6 (Sun):** Post to `r/SideProject` + submit to AlternativeTo & Selfh.st.
- [ ] **Day 8 (Tue):** Post to `r/ClaudeAI` + MCP/Claude Discords (`social-mcp-card-1600x900.png`).
- [ ] **Day 9 (Wed):** Run `wingetcreate` for `microsoft/winget-pkgs` PR + publish technical article on Dev.to/Hashnode.
- [ ] **Day 10 (Thu):** Post to `r/opensource` & `r/Windows11`.

## Step 3 — Daily Growth Monitoring
- [ ] Run `powershell -ExecutionPolicy Bypass -File scripts/marketing/track-metrics.ps1` daily to log Stars, Downloads, 14-day Views, and Top Referrers into `marketing/analytics/LATEST_REPORT.md` & `metrics-history.csv`.
- [ ] Double down on the top 2 converting channels on Day 12.
