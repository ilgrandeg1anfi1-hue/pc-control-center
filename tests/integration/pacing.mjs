// Remote desktop frame pacing: with a window animating on the PC, a 30 fps stream must deliver frames about every 33 ms.
// At the default 15.6 ms Windows timer tick the capture loop's short sleeps stretched that to 47 ms (21 fps).
// Opens a small always-on-top window with a moving box for a few seconds. Usage: node pacing.mjs <baseUrl> <cookieValue>
import { spawn } from 'node:child_process'
import { writeFileSync } from 'node:fs'
const [base, cookie] = process.argv.slice(2)
const script = process.env.TEMP + '\\pcc-pacing-anim.ps1'
writeFileSync(script, `Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object System.Windows.Forms.Form
$f.Text = 'PCC pacing'; $f.StartPosition = 'Manual'; $f.Location = New-Object System.Drawing.Point(40, 40); $f.Size = New-Object System.Drawing.Size(500, 300); $f.TopMost = $true
$p = New-Object System.Windows.Forms.Panel; $p.Size = New-Object System.Drawing.Size(60, 60); $p.BackColor = 'Red'; $f.Controls.Add($p)
$sw = [Diagnostics.Stopwatch]::StartNew()
$t = New-Object System.Windows.Forms.Timer; $t.Interval = 1
$t.Add_Tick({ $p.Left = [int](($sw.ElapsedMilliseconds / 3) % 400); if ($sw.Elapsed.TotalSeconds -gt 16) { $f.Close() } })
$t.Start()
[System.Windows.Forms.Application]::Run($f)
`)
const anim = spawn('powershell.exe', ['-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', script], { stdio: 'ignore' })
await new Promise(r => setTimeout(r, 4000))

await fetch(base + '/api/auth/confirm', { method: 'POST', headers: { Cookie: 'pcc_session=' + cookie, 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ password: process.env.PCC_PASSWORD ?? 'password-di-prova' }) }) // the remote desktop asks for the password
const ws = new WebSocket(base.replace(/^http/, 'ws') + '/ws/d/stream', { headers: { Cookie: 'pcc_session=' + cookie } })
ws.binaryType = 'arraybuffer'
const arrivals = []
let t0 = 0
ws.onopen = () => { t0 = performance.now(); ws.send(JSON.stringify({ t: 'cfg', maxW: 1920, maxH: 1080, fps: 30, kbps: 5000, audio: false })) }
ws.onmessage = e => {
  if (typeof e.data === 'string' || new Uint8Array(e.data)[0] !== 1) return
  if (performance.now() - t0 > 1000) arrivals.push(performance.now()) // past the startup
  ws.send(JSON.stringify({ t: 'ack', ts: new DataView(e.data).getFloat64(2, true) + 0.001 }))
}
await new Promise(r => setTimeout(r, 9000))
ws.close(); anim.kill()
const gaps = arrivals.slice(1).map((t, i) => t - arrivals[i]).sort((a, b) => a - b)
const p50 = gaps.length ? Math.round(gaps[Math.floor(gaps.length / 2)]) : NaN
console.log(`30 fps stream over a moving window: ${gaps.length + 1} frames in 8 s, median gap ${p50} ms`)
const ok = p50 <= 40
console.log(ok ? 'ALL OK' : 'FAIL')
process.exit(ok ? 0 : 1)
