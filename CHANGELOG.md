# Changelog

## 0.5.0 (6 December 2026)

- Dependencies: Microsoft.Data.Sqlite, Microsoft.Extensions.Hosting.WindowsServices and System.Management 11.0.0.
- CI and project page: GitHub Actions checkout 7, setup-node 7, configure-pages 6, deploy-pages 5 (upload-pages-artifact stays at 4: version 5 breaks the deploy).
- 0.4.0 was never published as a release: its changes below ship in this version.

## 0.4.0 (6 December 2026)

- Starting an AI agent, messaging it and approving its commands ask for the password, like the terminal (one confirmation lasts 5 minutes).
- Routines check every step again before running it; a damaged routine no longer stops the others.
- Emptying the recycle bin asks for the password; replacing a file on upload moves the old one to the PC's recycle bin.
- Fixes: GPU memory on systems with duplicate adapters, jobs that stayed "running", Windows Update check stuck after an error, winget timeouts shown as an empty list, Store app removal errors, Tailscale status errors, terminal and encoder resources released on exit.
- Remote desktop: dead viewers time out, software decoding when there is no hardware decoder, 1 ms capture pacing, no lost button or key events.
- Interface: errors shown instead of empty or endless states, 44 px touch targets, focus kept inside sheets and viewers, quieter screen reader announcements, reduced motion stops looping animations, live data reloaded after a reconnect.
- Faster: one-hour charts grow from live samples, lighter monitoring loop, compressed and cached assets.
- Project: CI on every push (type check, build, tests, one version everywhere), Dependabot, one version source for the installer.

## 0.3.1 (4 December 2026)

- The interface no longer zooms with Ctrl+wheel, Ctrl +/- or a pinch.
- The project page shows the new interface.

## 0.3.0 (4 December 2026)

- Movable blocks on Dashboard and Adesso.
- "Riflesso" redesign: ambient room light, glass navigation, new dashboard.
- Adesso: a side screen with per-app shortcuts and a window switcher.
- Wake-on-LAN setup, connected devices, pause mode, offline screen.

## 0.2.0 (3 December 2026)

- Routines: one-tap and scheduled sequences of steps.
- Tools: Windows Update, component cleanup, more cleanup targets.
- Webcam view.
- Remote desktop: Opus audio, shared clipboard, adaptive bitrate, shortcut bar.

## 0.1.0 (3 December 2026)

- First release.
