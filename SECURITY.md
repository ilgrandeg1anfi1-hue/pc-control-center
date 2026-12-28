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
- **Since 1.9.0 a device can be remembered** ("Remember this device", on by default): it stays signed in until it is disconnected in Settings, or not used for 90 days. Its cookie works only from the Tailscale device that signed in. The PC itself is never remembered: a program of its user could copy a cookie kept on its disk.
- **Face ID, a fingerprint or Windows Hello (WebAuthn, since 1.9.0) can take the place of the password**, to confirm and to sign in. Not on the PC itself, where the key would belong to every program and user. Adding one takes the password, and the code when two-step verification is on; from then on it replaces both, because it needs the device and its owner. The PC keeps only the public key and accepts it only from the Tailscale device that added it, so a key that Apple or Google copy to another device does not work there. Disconnecting the device in Settings, changing the password or turning on two-step verification from another device, and resetting the password on the PC delete it.
- **Notifications with the app closed (since 1.9.0) are off until you turn them on**, on each remembered device. The PC encrypts them for that device (RFC 8291) and hands them to its browser's push service: Apple, Google, Mozilla or Microsoft, and no other address. That service cannot read them; it sees when they are sent, how long they are, the PC's public IP address and, as the contact of the sender, the address of this repository. They show on the lock screen like those of any app. Signing the device out stops them.
- **The key for sharing from an iPhone (since 1.9.0) is off until you make it**, with the password, on the device that will use it. It works only from that Tailscale device and opens one address: files go to Download, where none is ever replaced, and text to the clipboard. It reads nothing and does not sign in. It stops when remote access is blocked, and is deleted by disconnecting the device, by changing the password from another one and by resetting it on the PC.
- What Android shares with the app is put aside on the phone and sent only after a tap, because any website could hand something to that page.
- Sensitive actions (power, uninstalls, permanent deletes, custom actions, terminal and agents, security settings) ask for the password (or Face ID and the like) again; one confirmation lasts 5 minutes.
- So does writing files (upload, new folder, rename, copy, move: a file in the Startup folder or a PowerShell profile runs at the next sign-in). The permission lasts 10 minutes and each upload renews it, so that a long queue does not stop halfway. Browsing, downloading and the recycle bin do not ask, but PC Control Center's own data folders are closed to the file manager.
- What a closed terminal or agent session printed is kept in the activity list and needs the password to be read. Agent tokens cannot read it, nor the output of custom actions.
- **Since 1.5.3 the remote desktop, keys and Ctrl+Alt+Del do not ask for the password again.** A signed-in session therefore controls the whole PC, everything above included: treat an unlocked phone with PC Control Center open, and a session cookie, like the password. A remembered phone is a key to the PC: it needs a screen lock. Sessions of the other devices end after the idle time chosen in Settings, or 12 hours at most; Settings › Connected devices signs one out at once, and stops the files it is downloading or uploading.
- A call with the PC starts only when somebody on the other side answers by hand, rings on the PC and is written to the event log. The service passes on the connection data; sound and pictures go straight between the two devices, encrypted (WebRTC). It ends by itself within a minute if either side disappears or is signed out.
- A terminal can be used only by the session that opened it, or by another one after the password; signing out closes it.
- Updates are installed only if signed by the release key, which is kept off GitHub (`docs/SIGNING.md`). The installer is not Authenticode-signed yet.
- The tray can block remote access at once.

## Known limits

- Anyone who can run programs as an administrator on the PC controls it anyway, PC Control Center included.
- A program running as the Windows user who manages Tailscale may be able to change `tailscale serve` and send the phone elsewhere. Check Settings → Remote access if the page looks wrong.
