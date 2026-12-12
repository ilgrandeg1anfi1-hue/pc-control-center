# Signing

PC Control Center uses two separate signatures. They protect different things.

## 1. Update signature (in place)

The in-app updater installs a new version only if all of these hold:

1. The installer and `SHA256SUMS.txt` come from this repository's release downloads.
2. `SHA256SUMS.txt.sig` is a valid ECDSA P-256 signature of the exact bytes of `SHA256SUMS.txt`. It is checked against the public key compiled into the app (`Updates.SigningKey` in `src/Pcc/Core/Updates.cs`).
3. The installer's SHA-256 matches the signed list, under the expected file name. The version is part of the name, so an older signed installer cannot be passed off as a newer one.

The private key never goes to GitHub: it is not a repository secret and is not used by Actions. Someone who takes over the GitHub account, a token or the release workflow can publish files. They cannot produce a signature the app accepts. A missing, altered or foreign signature, or a build without a key, refuses the update with a clear message. The user can still download the release page by hand.

### One-time setup (maintainer)

```powershell
pwsh installer/sign-release.ps1 -NewKey -Key <path on an offline drive>\pcc-release-key.pem
```

The script asks for a passphrase of at least 12 characters, encrypts the key with it (PKCS#8, AES-256, PBKDF2 600,000 rounds) and prints the public key. Paste the public key into `Updates.SigningKey`, then commit. Keep two offline copies of the key file. If the key is lost, users must install the next version by hand. If the key leaks, publish a version with a new key and say so in the release notes.

The current release key's public key SHA-256 fingerprint is `06e011910b964c73292fc959deb6722fa6cc10b8b05c0c57a277deda7ab43171`. The signing script prints it after every signature, so you can check that it used the right key.

### Each release

1. Push the tag. The workflow builds, tests and attests the files, then creates the release as a **draft**. The app's check (`/releases/latest`) does not see drafts.
2. `pwsh installer/sign-release.ps1 -Tag vX.Y.Z -Key <path>\pcc-release-key.pem`. The script downloads the draft's files and checks their build provenance (`gh attestation verify`). It checks `SHA256SUMS.txt` against the files, signs it, uploads `SHA256SUMS.txt.sig` and publishes the release.

Limits:
- Versions up to 0.9.2 do not check signatures. Their update to 1.0.0 still relies on the SHA-256 alone; from 1.0.0 on, every update is signed.
- The maintainer's PC is now part of the chain: signing what an attacker built is prevented only by the provenance check in step 2.

## 2. Authenticode (not available yet)

The installer and the executables are **not** Authenticode-signed. SmartScreen warns on download, and Smart App Control blocks unsigned files. A self-signed certificate is not a solution for public distribution: Windows does not trust it, and asking users to trust it would be worse than no signature.

Needed to sign:
- A code-signing certificate from a CA trusted by Windows. Since June 2023 the private key must live on certified hardware (a USB token or a cloud HSM). Alternatively, use Microsoft's Azure Trusted Signing, which needs a verified identity.
- `signtool.exe` from the Windows SDK on the build machine (or a signing step that can reach the token or HSM).
- The CA's RFC 3161 timestamp URL.

The build is ready for it. With `PCC_SIGN_THUMBPRINT`, the certificate's SHA-1 thumbprint in the user's store, and `PCC_SIGN_TIMESTAMP` set, `installer/build.ps1` signs the following before packaging: `pcc.exe`, `pcc-link.exe` and `pcc-cam.dll`. Inno Setup signs the setup and the uninstaller it writes (`SignTool`, `SignedUninstaller` in `installer/pcc.iss`). Without these variables the build prints a warning and stays unsigned. The hook has not been run yet: there is no certificate to try it with.

CI note: a hardware-token certificate cannot sign in GitHub Actions. Either sign locally after downloading the draft (as with the update signature), or use a cloud HSM or Trusted Signing with its own GitHub action. Sign before `SHA256SUMS.txt` is computed: signing changes the file hashes.
