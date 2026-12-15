# Publishes the release build to dist\ and compiles the installer to dist-installer\.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
# one version for everything: Pcc.csproj; the web package must match it (CI checks the rest)
$version = ([xml](Get-Content "$root\src\Pcc\Pcc.csproj")).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'Version not found in Pcc.csproj' }
if ((Get-Content "$root\web\package.json" -Raw | ConvertFrom-Json).version -ne $version) { throw "web/package.json is not $version" }
# Authenticode, off until there is a code-signing certificate (docs/SIGNING.md): PCC_SIGN_THUMBPRINT = SHA-1 thumbprint of the
# certificate in the user's store (hardware token or cloud HSM), PCC_SIGN_TIMESTAMP = the CA's RFC 3161 timestamp URL. Never a self-signed one.
$sign = $env:PCC_SIGN_THUMBPRINT
if ($sign) {
    if (-not $env:PCC_SIGN_TIMESTAMP) { throw 'PCC_SIGN_TIMESTAMP is required with PCC_SIGN_THUMBPRINT' }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object FullName | Select-Object -Last 1 -ExpandProperty FullName
    if (-not $signtool) { throw 'signtool.exe not found (Windows SDK)' }
    $signArgs = "sign /sha1 $sign /fd sha256 /tr $env:PCC_SIGN_TIMESTAMP /td sha256"
}
function Sign-File($f) { if ($sign) { & $signtool sign /sha1 $sign /fd sha256 /tr $env:PCC_SIGN_TIMESTAMP /td sha256 $f; if ($LASTEXITCODE) { throw "signing $f failed" } } }
& "$PSScriptRoot\build-cam.ps1" -Out "$root\src\cam\pcc-cam.dll" # the tests load it
dotnet test "$root\src\Pcc.Tests"
if ($LASTEXITCODE) { throw 'tests failed' } # never package a build that fails its tests
node --test "$root\tests\context.test.mjs" "$root\tests\i18n.test.mjs"
if ($LASTEXITCODE) { throw 'js unit tests failed' }
Push-Location "$root\web"; npm run check; $checkCode = $LASTEXITCODE; if (-not $checkCode) { npm run build; $code = $LASTEXITCODE } else { $code = $checkCode }; Pop-Location
if ($code) { throw 'web check or build failed' } # a failed build would ship an empty wwwroot
# publish -o does not delete old files: without this, stale hashed web assets pile up in dist and the installer
if (Test-Path "$root\dist") { Remove-Item "$root\dist" -Recurse -Force }
# native DLLs stay beside pcc.exe: packed inside, they would be unpacked into TEMP, where a program of the user could replace them before they are
# loaded by a pcc.exe running as administrator (setup, password reset) or, on older Windows 10, as SYSTEM
dotnet publish "$root\src\Pcc" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$root\dist"
if ($LASTEXITCODE) { throw 'publish failed' }
# the WebRTC link sidecar (Go): without it the remote desktop simply stays on the WebSocket
Push-Location "$root\src\link"; go test ./...; $code = $LASTEXITCODE
if (-not $code) { go build -trimpath -ldflags '-s -w' -o "$root\dist\pcc-link.exe" .; $code = $LASTEXITCODE }
Pop-Location
if ($code) { throw 'pcc-link build failed' }
Copy-Item "$root\src\cam\pcc-cam.dll" "$root\dist" # the phone as a Windows camera
foreach ($f in 'pcc.exe', 'pcc-link.exe', 'pcc-cam.dll') { Sign-File "$root\dist\$f" } # before packaging: installer and portable carry signed files
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 non trovato: winget install JRSoftware.InnoSetup' }
if ($sign) { & $iscc "/DAppVersion=$version" /DSign "/Ssigntool=`"$signtool`" $signArgs `$f" "$PSScriptRoot\pcc.iss" } # Inno signs setup and uninstaller
else { & $iscc "/DAppVersion=$version" "$PSScriptRoot\pcc.iss" }
if ($LASTEXITCODE) { throw 'installer build failed' }

# portable: the same files plus the marker that keeps data beside pcc.exe (Options.Parse)
$out = "$root\dist-installer"
$stage = "$out\portable-stage"
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
Copy-Item "$root\dist" $stage -Recurse
Set-Content "$stage\pcc.portable" 'Portable mode: data is kept in the data folder next to pcc.exe.'
Copy-Item "$PSScriptRoot\portable-readme.txt" "$stage\LEGGIMI-README.txt"
$zip = "$out\PCControlCenter-Portable-$version.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive "$stage\*" $zip
Remove-Item $stage -Recurse -Force

# checksums of this version's files, sha256sum format (the in-app updater checks the installer against it)
$files = @("PCControlCenter-Setup-$version.exe", "PCControlCenter-Portable-$version.zip")
$files | ForEach-Object { "$((Get-FileHash "$out\$_" -Algorithm SHA256).Hash.ToLower())  $_" } | Set-Content "$out\SHA256SUMS.txt" -Encoding ascii
Get-Content "$out\SHA256SUMS.txt"
if (-not $sign) { Write-Warning 'Unsigned build: SmartScreen warns and Smart App Control blocks it (docs/SIGNING.md)' }
