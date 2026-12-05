# Input target for the remote desktop end-to-end test: a window that logs, one JSON line each, what really reached Windows.
# Usage: powershell -STA -File target.ps1 <logFile>
param([string]$Log)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDPIAware();'
[W.U]::SetProcessDPIAware() | Out-Null # physical pixels, like the stream
Set-Content -Path $Log -Value '' -Encoding UTF8
function Write-Ev($o) { for ($i = 0; $i -lt 20; $i++) { try { [IO.File]::AppendAllText($Log, ($o | ConvertTo-Json -Compress) + "`n"); return } catch { Start-Sleep -Milliseconds 5 } } }
$f = New-Object System.Windows.Forms.Form
$f.Text = 'PCC E2E target'; $f.StartPosition = 'Manual'; $f.Location = New-Object System.Drawing.Point(160, 120); $f.Size = New-Object System.Drawing.Size(900, 560); $f.TopMost = $true
$t = New-Object System.Windows.Forms.TextBox
$t.Multiline = $true; $t.ScrollBars = 'Vertical'; $t.Dock = 'Fill'; $t.Font = New-Object System.Drawing.Font('Consolas', 14)
$t.Text = (1..300 | ForEach-Object { "riga $_" }) -join "`r`n"
$f.Controls.Add($t)
$script:lastMove = 0
$t.Add_MouseDown({ param($s, $e) $p = [System.Windows.Forms.Cursor]::Position; Write-Ev @{ ev = 'down'; b = "$($e.Button)"; x = $p.X; y = $p.Y } })
$t.Add_MouseUp({ param($s, $e) Write-Ev @{ ev = 'up'; b = "$($e.Button)" } })
$t.Add_MouseMove({ param($s, $e) $n = [Environment]::TickCount; if ($n - $script:lastMove -gt 40) { $script:lastMove = $n; $p = [System.Windows.Forms.Cursor]::Position; Write-Ev @{ ev = 'move'; x = $p.X; y = $p.Y; b = "$($e.Button)" } } })
$t.Add_MouseWheel({ param($s, $e) Write-Ev @{ ev = 'wheel'; d = $e.Delta } })
$t.Add_KeyDown({ param($s, $e) Write-Ev @{ ev = 'key'; k = "$($e.KeyCode)"; ctrl = $e.Control; shift = $e.Shift; alt = $e.Alt } })
$t.Add_TextChanged({ $s = $t.Text.Substring(0, $t.SelectionStart); Write-Ev @{ ev = 'text'; s = $s.Substring([Math]::Max(0, $s.Length - 40)) } }) # the text just before the caret, where typing lands
$f.Add_Activated({ Write-Ev @{ ev = 'activated'; w = 'main' } })
# a second window, to check that the windows panel really switches the foreground window
$g = New-Object System.Windows.Forms.Form
$g.Text = 'PCC E2E other'; $g.StartPosition = 'Manual'; $g.Location = New-Object System.Drawing.Point(700, 300); $g.Size = New-Object System.Drawing.Size(420, 260)
$g.Add_Activated({ Write-Ev @{ ev = 'activated'; w = 'other' } })
$f.Add_Resize({ Write-Ev @{ ev = 'state'; s = "$($f.WindowState)" } })
$f.Add_FormClosing({ Write-Ev @{ ev = 'closing' } })
$f.Add_Shown({
  $r = $t.RectangleToScreen($t.ClientRectangle)
  $sb = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
  Write-Ev @{ ev = 'ready'; x = $r.X; y = $r.Y; w = $r.Width; h = $r.Height; sw = $sb.Width; sh = $sb.Height }
  $f.TopMost = $false
  $g.Show()
})
[System.Windows.Forms.Application]::Run($f)
