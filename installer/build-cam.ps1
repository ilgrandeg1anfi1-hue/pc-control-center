# Compiles the virtual camera (src\cam\pcc-cam.cpp) with Zig's C++ compiler: winget install zig.zig
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
$zig = (Get-Command zig -ErrorAction SilentlyContinue).Source
if (-not $zig) { $zig = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\zig.zig_*\*\zig.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName }
if (-not $zig) { throw 'Zig non trovato: winget install zig.zig' }
& $zig c++ -target x86_64-windows-gnu -O2 -s -shared -fno-exceptions -fno-rtti -Wall -Wextra -Wno-unused-parameter -Wno-dll-attribute-on-redeclaration `
  "$PSScriptRoot\..\src\cam\pcc-cam.cpp" -o $Out -lmfplat -lmfuuid -lole32 -luuid
if ($LASTEXITCODE) { throw 'pcc-cam build failed' }
# zig also leaves an import library and debug data beside the DLL
$base = [IO.Path]::ChangeExtension($Out, $null).TrimEnd('.')
Remove-Item "$base.lib", "$base.pdb" -ErrorAction SilentlyContinue
