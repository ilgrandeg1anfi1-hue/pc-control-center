// The phone as a second monitor, on the real PC: needs the Parsec Virtual Display Driver. The virtual display is plugged in, filled with a
// test window, turned and unplugged; mouse and keyboard messages are dropped in the page. Usage: node extra.mjs <baseUrl> [outDir]
import { spawn, execFileSync } from 'node:child_process'
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
let fails = 0
const ok = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) fails++ }
const ps = s => execFileSync('powershell.exe', ['-NoProfile', '-Command', 'Add-Type -AssemblyName System.Windows.Forms; ' + s], { encoding: 'utf8' }).trim()
const screens = () => ps('[Windows.Forms.Screen]::AllScreens | % { "$($_.DeviceName.Trim([char]0)) $($_.Bounds.Width)x$($_.Bounds.Height) $($_.Primary)" }').split(/\r?\n/)

const before = screens()
console.log('before:', before.join(' | '))
const b = await launch()
const land = viewports.phoneLand, port = viewports.phone
const ctx = await b.newContext({ viewport: { width: land.width, height: land.height }, isMobile: true, hasTouch: true })
await ctx.addInitScript(() => {
  window.__info = []
  const Orig = WebSocket
  window.WebSocket = class extends Orig {
    constructor(...a) { super(...a); this.addEventListener('message', e => { if (typeof e.data === 'string' && /"t":"(info|extra-error)"/.test(e.data)) window.__info.push(JSON.parse(e.data)) }) }
  }
  const send = Orig.prototype.send
  Orig.prototype.send = function (d) {
    const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null
    if (o && ['m', 'b', 'w', 'k', 'txt', 'clip'].includes(o.t)) return
    return send.call(this, d)
  }
})
const page = await ctx.newPage()
page.on('pageerror', e => { ok(false, 'pageerror: ' + e.message) })
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/devices')
const open = page.getByRole('region', { name: 'Secondo schermo' }).getByRole('button', { name: 'Apri' })
await page.waitForTimeout(1000)
if (await open.isDisabled()) { console.log('SKIPPED: no virtual display driver on this PC'); await b.close(); process.exit(0) }
const streaming = async (w, h, ms = 12000) => {
  try { await page.waitForFunction(([w, h]) => { const i = window.__info.at(-1); return i?.extra && i.srcW === w && i.srcH === h }, [w, h], { timeout: ms }); return true }
  catch { console.log('     last:', JSON.stringify(await page.evaluate(() => window.__info.at(-1)))); return false }
}
const canvas = (w, h) => page.waitForFunction(([w, h]) => { const c = document.querySelector('.screen canvas'); return c.width === w && c.height === h }, [w, h], { timeout: 8000 }).then(() => true, () => false)
const t0 = Date.now()
await open.click()
ok(await streaming(1280, 720), `landscape: a 1280x720 second monitor is streamed (${Date.now() - t0} ms)`)
ok(await canvas(1280, 720), 'and painted')
const during = screens()
console.log('during:', during.join(' | '))
const dev = during.find(s => !before.some(x => x.split(' ')[0] === s.split(' ')[0]))?.split(' ')[0]
ok(during.length === before.length + 1 && during.find(s => s.endsWith('True')) === before.find(s => s.endsWith('True')), 'Windows sees one more monitor; the main one is unchanged')

// a window only on that monitor: a red top-left corner tells which way up the picture is
const win = spawn('powershell.exe', ['-NoProfile', '-STA', '-Command', `Add-Type -AssemblyName System.Windows.Forms, System.Drawing
$f = New-Object Windows.Forms.Form; $f.FormBorderStyle = 'None'; $f.StartPosition = 'Manual'; $f.BackColor = 'White'; $f.ShowInTaskbar = $false; $f.TopMost = $true
$p = New-Object Windows.Forms.Panel; $p.BackColor = 'Red'; $f.Controls.Add($p)
$t = New-Object Windows.Forms.Timer; $t.Interval = 300; $t.Add_Tick({ $s = [Windows.Forms.Screen]::AllScreens | ? { $_.DeviceName.Trim([char]0) -eq '${dev}' }
  if ($s) { $f.Bounds = $s.Bounds; $p.SetBounds(0, 0, $s.Bounds.Width / 4, $s.Bounds.Height / 4) } }); $t.Start()
$e = New-Object Windows.Forms.Timer; $e.Interval = 60000; $e.Add_Tick({ $f.Close() }); $e.Start(); [Windows.Forms.Application]::Run($f)`], { stdio: 'ignore' })
const corners = () => page.evaluate(() => {
  const c = document.querySelector('.screen canvas'), g = c.getContext('2d')
  return [[0.1, 0.1], [0.9, 0.1], [0.1, 0.9], [0.9, 0.9]].map(([x, y]) => { const d = g.getImageData(c.width * x, c.height * y, 1, 1).data; return d[0] > 180 && d[1] < 90 ? 'R' : 'w' }).join('')
})
await page.waitForTimeout(4000)
ok(await corners() === 'Rwww', `landscape: the right way up (${await corners()})`)
if (out) await page.screenshot({ path: `${out}/extra-landscape.png` })

await page.setViewportSize({ width: port.width, height: port.height })
ok(await streaming(720, 1280), 'turned: the monitor becomes 720x1280')
ok(await canvas(720, 1280), 'and painted at full size')
await page.waitForTimeout(3000)
ok(await corners() === 'Rwww', `portrait: the right way up (${await corners()})`)
ok(await page.locator('.pad').count() === 0, 'portrait: no touchpad, the monitor takes the screen')
if (out) await page.screenshot({ path: `${out}/extra-portrait.png` })

await page.setViewportSize({ width: land.width, height: land.height })
ok(await streaming(1280, 720), 'turned back')
// a reload is a new session: the same monitor must still be there
await page.reload()
ok(await streaming(1280, 720), 'after a reconnection')
ok(screens().some(s => s.startsWith(dev + ' ')), 'the monitor was not unplugged meanwhile')
await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
await page.getByRole('button', { name: '1920×1080' }).click()
ok(await streaming(1920, 1080), 'resolution chosen: 1920x1080')
win.kill()
await page.evaluate(() => localStorage.removeItem('rd.extra'))
await page.goto(base + '/devices')
let gone = 0
for (let i = 0; i < 20 && !gone; i++) { await page.waitForTimeout(2000); if (screens().length === before.length) gone = (i + 1) * 2 }
ok(gone, `left: the monitor is unplugged (within about ${gone} s)`)
ok(screens().join() === before.join(), 'the PC\'s monitors are as before')
await b.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
