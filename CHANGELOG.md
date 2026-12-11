# Changelog

## 0.8.0 (11 December 2026)

- Second screen (Altro → Dispositivi): the phone or tablet becomes one more monitor of the PC, upright or sideways as you hold it, at 720p to 1440p. Windows move there as on any monitor, and it is unplugged by itself 20 seconds after you leave. Needs the Parsec Virtual Display Driver on the PC (`winget install Parsec.ParsecVDD`).
- A monitor turned to portrait is now streamed the right way up.
- Pause: the PC and the open pages now exchange nothing at all until the resume (no metrics, polling or pings, which also kept Tailscale awake), and the remote desktop and webcam in use are closed instead of going on streaming.
- New page Dispositivi del telefono (in Altro): the phone as the PC's microphone (needs VB-CABLE on the PC) and speaker, with their real state, and the choice of the output and microphone Windows uses.
- The PC's sound no longer goes silent on the phone when the default output changes or is unplugged.
- Remote desktop: the PC's pointer no longer disappears once Windows sends its shape (it was drawn 0 pixels wide on every device).
- Slow or crowded networks: the stream no longer settles on a fixed delay. On an emulated 2 Mbit/s link the frame round trip went from about 435 ms to about 68 ms and the frames shown from about 9 to about 25 per second. The PC drains the queue for a moment when the viewer falls behind, the bitrate can drop to 10% of the preset (was 30%), and there are no more periodic keyframes (each was a ~110 KB burst every 5 seconds).
- From another computer: your own mouse cursor takes the PC's pointer shape, so it moves with no delay. Pressing a second mouse button while one is held now reaches the PC and no button stays stuck. The back and forward side buttons work on the PC instead of leaving the remote desktop. Media keys, F13–F24 and the numpad = key are forwarded.
- Touchpad and trackpad mode: hold and lift for a right click, hold and move to drag. Three fingers: tap for a middle click, swipe up for Task View, down for the desktop, sideways to switch apps. New click lock (drag across several strokes) and precision pointer (slow, no acceleration).
- Choice of the PC's monitor when it has more than one.
- Lossy networks: remote desktop moves to WebRTC (UDP) when the browser and the network allow it, so one lost packet no longer holds up the pointer, the clicks and the picture. It stays inside Tailscale, with no STUN or TURN server; the WebSocket remains the session and takes over at once if UDP stops working. Settings › Collegamento: automatic (WebRTC unless it fails or is clearly slower), WebRTC or WebSocket.
- On-screen statistics split the delay: capture, encoding, decoding, network ping, whole frame, plus codec, resolution, how often the PC waited for the viewer, and the PC's CPU and GPU load.

## 0.7.0 (7 December 2026)

- Remote desktop on a phone: the pointer is always visible on the touchpad and in trackpad mode, at a size you can see even with a high-resolution PC (also when Windows hides it, for example with no mouse plugged in). A tap that moves slightly with the thumb still clicks, and a finger whose lift the browser never reported (rotating the phone, a system gesture) no longer turns the next taps into right clicks.
- Installer: an update that fails and puts the previous version back no longer leaves the service disabled (it keeps starting with Windows as before).
- Agenti AI works with any agent, not only Claude Code: CLIs found on the PC (Codex, Gemini CLI, Aider, OpenCode, Qwen Code, GitHub Copilot CLI, Cursor Agent, Goose, Crush, Amp) open in the web terminal with one tap, windowed AI apps (ChatGPT, Claude, Gemini, Cursor, LM Studio…) start on the PC and open the remote desktop, and you can add your own agent with a name and a command. Claude Code keeps its structured sessions with permissions and costs.
- "Fuori casa" in Alimentazione: for leaving the PC on while away without Wake-on-LAN. It switches to a low-power scheme of its own (CPU at 30% without boost, screen off after 1 minute, never sleeps), pauses monitoring and can close browsers, games and launchers. Tailscale and remote access keep working. "Torna normale" or the next restart puts the previous power scheme back.

## 0.6.0 (6 December 2026)

- Updates from the app: Impostazioni › Aggiornamenti checks GitHub once a day and installs a new version with one tap (password required). The download is checked against the release's SHA-256 checksums.
- Safer upgrades: the installer keeps a copy of the current version and its database, and puts it back if the new version does not start.
- Portable version: a zip to run without installing, with its data in the same folder (no lock screen or UAC in remote desktop, no start with Windows).
- Installer: Start menu entry, app icon, clear message when port 47100 is taken, the service can only be installed from Program Files, uninstall also removes leftover copies and downloaded installers.
- Releases are built, tested on a clean Windows machine and published by GitHub Actions, with checksums and build provenance.
- README in English and Italian, with requirements and troubleshooting.
- Full screen for the whole app: button at the bottom of the sidebar, in Altro on phones, and F11 (also in the PC window). Leaving Adesso no longer ends a full screen you chose.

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
