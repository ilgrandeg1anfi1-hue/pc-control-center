# Security

PC Control Center controls a Windows PC with full rights, so security reports are welcome.

## Reporting a vulnerability

Use **Report a vulnerability** in this repository's Security tab (a private advisory). Please do not open a public issue for it.
Include the version (Windows Settings → Apps shows it), what an attacker needs (Tailscale network access, a signed-in session…) and the steps to reproduce.

## Supported versions

Only the latest release gets fixes.

## Design in short

- The service listens only on 127.0.0.1; it is reached from other devices through Tailscale on your private network. It answers only to this PC's own names and to tailnet clients (no DNS rebinding, nothing through Tailscale Funnel).
- Port 47100 is reserved for the service in Windows: no other program can listen on it, even while the service is stopped.
- The client's tailnet address is believed only from Tailscale itself; sessions are bound to the device that signed in.
- Password sign-in (PBKDF2), optional two-step verification, sign-in lockout after repeated failures (per device; devices that signed in recently are not affected by the global lock).
- Sensitive actions (power, uninstalls, permanent deletes, custom actions, terminal and agents, security settings) ask for the password again; one confirmation lasts 5 minutes.
- So does everything that can run a program on the PC: the remote desktop, keys and Ctrl+Alt+Del sent from the phone, and writing files (upload, new folder, rename, copy, move: a file in the Startup folder or a PowerShell profile runs at the next sign-in). After the remote desktop is used, reconnecting to it within 10 minutes does not ask again. Browsing, downloading and the recycle bin do not ask.
- A signed-in session still sees the PC (screen preview, files, history): treat a session cookie like the password.
- A terminal can be used only by the session that opened it, or by another one after the password; signing out closes it.
- Updates are installed only if signed by the release key, which is kept off GitHub (`docs/SIGNING.md`). The installer is not Authenticode-signed yet.
- The tray can block remote access at once.

## Known limits

- Anyone who can run programs as an administrator on the PC controls it anyway, PC Control Center included.
- A program running as the Windows user who manages Tailscale may be able to change `tailscale serve` and send the phone elsewhere. Check Settings → Remote access if the page looks wrong.
