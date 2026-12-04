# Publishes the release build to dist\ and compiles the installer to dist-installer\.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
Push-Location "$root\web"; npm run build; $code = $LASTEXITCODE; Pop-Location
if ($code) { throw 'web build failed' } # a failed build would ship an empty wwwroot
# publish -o does not delete old files: without this, stale hashed web assets pile up in dist and the installer
if (Test-Path "$root\dist") { Remove-Item "$root\dist" -Recurse -Force }
dotnet publish "$root\src\Pcc" -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o "$root\dist"
if ($LASTEXITCODE) { throw 'publish failed' }
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 non trovato: winget install JRSoftware.InnoSetup' }
& $iscc "$PSScriptRoot\pcc.iss"
if ($LASTEXITCODE) { throw 'installer build failed' }
# shortcut: the installer is unsigned; SmartScreen warns and Smart App Control blocks it until a code-signing certificate is used (signtool here).
