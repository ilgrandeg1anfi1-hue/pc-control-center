# Steady screen activity for stream measurements: a window redrawn 30 times a second (moving bars and changing text).
# Usage: powershell -STA -File anim.ps1 [seconds]
param([int]$Seconds = 60)
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.Text = 'PCC stream load'; $f.StartPosition = 'Manual'; $f.Location = New-Object System.Drawing.Point(80, 80); $f.Size = New-Object System.Drawing.Size(960, 640); $f.TopMost = $true
$p = New-Object System.Windows.Forms.PictureBox; $p.Dock = 'Fill'; $f.Controls.Add($p)
$bmp = New-Object System.Drawing.Bitmap(944, 600); $g = [System.Drawing.Graphics]::FromImage($bmp)
$font = New-Object System.Drawing.Font('Consolas', 18); $script:n = 0; $start = Get-Date
$t = New-Object System.Windows.Forms.Timer; $t.Interval = 33
$t.Add_Tick({
  $script:n++
  $g.Clear([System.Drawing.Color]::FromArgb(20, 24, 32))
  for ($i = 0; $i -lt 8; $i++) {
    $x = (($script:n * (6 + $i * 3)) % 1100) - 150
    $g.FillRectangle((New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, (40 * $i) % 255, 120, 255 - 30 * $i))), $x, 20 + $i * 70, 150, 50)
  }
  $g.DrawString("frame $($script:n)  $(Get-Date -Format HH:mm:ss.fff)", $font, [System.Drawing.Brushes]::White, 20, 560)
  $p.Image = $bmp; $p.Invalidate()
  if (((Get-Date) - $start).TotalSeconds -gt $Seconds) { $f.Close() }
})
$f.Add_Shown({ $t.Start() })
[System.Windows.Forms.Application]::Run($f)
