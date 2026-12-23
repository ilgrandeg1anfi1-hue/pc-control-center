#Requires -Version 7.0
# Release signing key: what lets the app tell a real update from one an attacker uploaded to GitHub.
# The private key never goes to GitHub (no secret, no Actions): keep it offline, encrypted with a passphrase.
#
#   pwsh installer/sign-release.ps1 -NewKey -Key D:\pcc-release-key.pem
#       once: creates the key (asks for a passphrase) and prints the public key to paste into Updates.SigningKey (src/Pcc/Core/Updates.cs)
#   pwsh installer/sign-release.ps1 -Tag v1.0.0 -Key D:\pcc-release-key.pem
#       for each release: the workflow publishes it as a draft; this downloads its files, checks the build provenance and
#       the checksums, signs SHA256SUMS.txt, uploads SHA256SUMS.txt.sig and publishes the release.
param([string]$Key, [switch]$NewKey, [string]$Tag, [string]$Repo = 'ilgrandeg1anfi1-hue/pc-control-center')
$ErrorActionPreference = 'Stop'
if (-not $Key) { throw '-Key <path of the private key> is required' }

if ($NewKey) {
    if (Test-Path $Key) { throw "$Key exists: never overwrite a release key" }
    $p1 = Read-Host 'Passphrase' -AsSecureString; $p2 = Read-Host 'Passphrase again' -AsSecureString
    $a = [Net.NetworkCredential]::new('', $p1).Password; $b = [Net.NetworkCredential]::new('', $p2).Password
    if ($a -ne $b -or $a.Length -lt 12) { throw 'Passphrases differ or are shorter than 12 characters' }
    $k = [Security.Cryptography.ECDsa]::Create([Security.Cryptography.ECCurve+NamedCurves]::nistP256)
    $pbe = [Security.Cryptography.PbeParameters]::new([Security.Cryptography.PbeEncryptionAlgorithm]::Aes256Cbc, [Security.Cryptography.HashAlgorithmName]::SHA256, 600000)
    Set-Content -Path $Key -Value $k.ExportEncryptedPkcs8PrivateKeyPem($a, $pbe) -NoNewline
    "Key written to $Key (keep a second offline copy: a lost key means users must reinstall by hand to get the next key)."
    "Public key for Updates.SigningKey:"
    [Convert]::ToBase64String($k.ExportSubjectPublicKeyInfo())
    exit 0
}

if (-not $Tag) { throw '-Tag vX.Y.Z is required' }
$v = $Tag.TrimStart('v')
$dir = Join-Path ([IO.Path]::GetTempPath()) "pcc-sign-$v-$([guid]::NewGuid().ToString('n').Substring(0, 8))"
New-Item -ItemType Directory $dir | Out-Null
gh release download $Tag --repo $Repo --dir $dir --pattern 'PCControlCenter-*' --pattern 'SHA256SUMS.txt'
if ($LASTEXITCODE) { throw 'Download failed' }
$sums = Join-Path $dir 'SHA256SUMS.txt'
# what is signed must be what the workflow built from this repository, and the list must match the files
foreach ($f in "PCControlCenter-Setup-$v.exe", "PCControlCenter-Portable-$v.zip") {
    gh attestation verify (Join-Path $dir $f) --repo $Repo
    if ($LASTEXITCODE) { throw "$f has no valid build provenance: not signing" }
    $hash = (Get-FileHash (Join-Path $dir $f) -Algorithm SHA256).Hash.ToLower()
    if (-not (Get-Content $sums | Where-Object { $_.Trim() -match "^$hash\s+\*?$([regex]::Escape($f))$" })) { throw "SHA256SUMS.txt does not match $f" }
}
# nothing else gets signed: a second line for the installer would let another file pass for it
if (@(Get-Content $sums | Where-Object { $_.Trim() }).Count -ne 2) { throw 'SHA256SUMS.txt has more lines than the two files: not signing' }
$pass = [Net.NetworkCredential]::new('', (Read-Host 'Key passphrase' -AsSecureString)).Password
$k = [Security.Cryptography.ECDsa]::Create()
$k.ImportFromEncryptedPem((Get-Content $Key -Raw), $pass)
$sig = [Convert]::ToBase64String($k.SignData([IO.File]::ReadAllBytes($sums), [Security.Cryptography.HashAlgorithmName]::SHA256))
Set-Content -Path "$sums.sig" -Value $sig -NoNewline
gh release upload $Tag "$sums.sig" --repo $Repo --clobber
if ($LASTEXITCODE) { throw 'Upload failed' }
gh release edit $Tag --repo $Repo --draft=false --latest
if ($LASTEXITCODE) { throw 'Publishing failed' }
"Signed and published $Tag. Public key fingerprint: $(([Security.Cryptography.SHA256]::HashData($k.ExportSubjectPublicKeyInfo()) | ForEach-Object ToString x2) -join '')"
