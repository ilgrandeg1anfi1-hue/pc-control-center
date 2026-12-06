# Security

PC Control Center controls a Windows PC with full rights, so security reports are welcome.

## Reporting a vulnerability

Use **Report a vulnerability** in this repository's Security tab (a private advisory). Please do not open a public issue for it.
Include the version (Windows Settings → Apps shows it), what an attacker needs (Tailscale network access, a signed-in session…) and the steps to reproduce.

## Supported versions

Only the latest release gets fixes.

## Design in short

- The service listens only on 127.0.0.1; it is reached from other devices through Tailscale on your private network.
- Password sign-in (PBKDF2), optional two-step verification, sign-in lockout after repeated failures.
- Sensitive actions (power, uninstalls, permanent deletes, custom actions, terminal and agents, security settings) ask for the password again.
- The tray can block remote access at once.
