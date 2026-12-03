# Helper checks that need PowerShell: desktop pipe ACL, killing the user helper.
param([string]$Action)
if ($Action -eq 'pipe') {
  $name = [IO.Directory]::GetFiles([string]::new([char]92,2) + '.' + [char]92 + 'pipe' + [char]92) | Where-Object { $_ -like '*pcc-desktop-*' } | Select-Object -First 1 | Split-Path -Leaf
  try { $p = New-Object IO.Pipes.NamedPipeClientStream('.', $name, 'InOut'); $p.Connect(1500); 'connected' } catch { $_.Exception.InnerException.GetType().Name + '|' + $_.Exception.GetType().Name }
}
if ($Action -eq 'kill-user') {
  $p = Get-CimInstance Win32_Process -Filter "Name='pcc.exe'" | Where-Object { $_.CommandLine -like '* user *' } | Select-Object -First 1
  Stop-Process -Id $p.ProcessId -Force
  "killed $($p.ProcessId)"
}
