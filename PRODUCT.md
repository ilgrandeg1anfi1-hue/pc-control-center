# Product

<!-- impeccable:product-schema 1 -->

## Platform

web (installable PWA; used mostly from a phone, also from a tablet and a desktop browser or the PC's own WebView window)

## Users

One owner controlling their own Windows PC from their phone over Tailscale: checking whether the PC is on and busy, opening the remote desktop, launching apps, moving files, approving coding-agent actions, controlling music, pausing the service or powering the PC. Short, frequent visits from the couch, the desk or away from home. (Inferred from README and code; the user's brief of 2026-12-04 confirmed the feature set.)

## Product Purpose

Make a single personal PC feel present and controllable from any device, with no cloud account and no open ports. Success: at a glance the user knows the PC's state, and the next action (open desktop, pause, play/pause, launch) is one tap away.

## Positioning

A private control surface for one machine: live hardware telemetry, a real remote desktop (H.264 + Opus), and Windows administration in one installable web app, served by the PC itself.

## Operating Context

- Interface language: English by default, Italian selectable; every string goes through `t()`. Code and identifiers: English.
- Dark theme is the default; light and system themes exist.
- Phone portrait is the primary format; phone landscape is used for the remote desktop and for metrics side by side; desktop and tablet must be first-class too.

## Capabilities and Constraints

- Sections: Dashboard, Adesso (foreground context), Desktop (remote + webcam), App, File, Agenti AI, Strumenti, Alimentazione, Notifiche, Impostazioni, Monitor (per-metric detail, processes, sensors).
- Live metrics every second over a WebSocket: CPU, GPUs, RAM, disks/volumes, network, fans, sensors; media sessions (Spotify, browser).
- Service can be paused (monitoring and previews stop; remote desktop, files, apps stay). Power actions always require explicit confirmation.
- Backend (.NET Windows service + helpers) and its APIs are out of scope for visual work; no fake data.
- No proprietary Apple fonts may be bundled.

## Brand Commitments

- Name: PC Control Center ("PC Control" on the home screen).
- The user's brief (2026-12-04) binds the quality bar: Apple-level craft (HIG, Liquid Glass used only on the floating functional layer), semantic color, tabular figures, spring-like interruptible motion, excellent on phone portrait, phone landscape, tablet and desktop.
