// The phone as a second monitor, on the real PC: needs the Parsec Virtual Display Driver. The virtual display is plugged in, filled with a
// test window, turned and unplugged; mouse and keyboard messages are dropped in the page. Usage: node extra.mjs <baseUrl> [outDir]
import { spawn, execFileSync } from 'node:child_process'
import { guardInput, launch, signIn, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
let fails = 0
const ok = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) fails++ }
// DPI aware: real pixels, as Windows places the monitors
const ps = s => execFileSync('powershell.exe', ['-NoProfile', '-Command', `Add-Type -Namespace U -Name D -MemberDefinition '[DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr v);'; [void][U.D]::SetProcessDpiAwarenessContext(-4); Add-Type -AssemblyName System.Windows.Forms; ` + s], { encoding: 'utf8' }).trim()
const screens = () => ps('[Windows.Forms.Screen]::AllScreens | % { $b = $_.Bounds; "$($_.DeviceName.Trim([char]0)) $($b.Width)x$($b.Height)@$($b.X),$($b.Y) $($_.Primary)" }').split(/\r?\n/)
/** Waits for the monitors to be as before: seconds, or 0 if it never happens. */
const gone = async (t0, ms) => { while (Date.now() - t0 < ms) { if (screens().join() === before.join()) return (Date.now() - t0) / 1000; await new Promise(r => setTimeout(r, 200)) } return 0 }

const before = screens()
console.log('before:', before.join(' | '))
const b = await launch()
const land = viewports.phoneLand, port = viewports.phone
const ctx = await b.newContext({ viewport: { width: land.width, height: land.height }, isMobile: true, hasTouch: true })
await guardInput(ctx)
await ctx.addInitScript(() => {
  window.__info = []
  const Orig = WebSocket
  window.WebSocket = class extends Orig {
    constructor(...a) { super(...a); this.addEventListener('message', e => { if (typeof e.data === 'string' && /"t":"(info|extra-error)"/.test(e.data)) window.__info.push(JSON.parse(e.data)) }) }
  }
})
const page = await ctx.newPage()
page.on('pageerror', e => { ok(false, 'pageerror: ' + e.message) })
await page.goto(base); await signIn(page, base)
await page.goto(base + '/devices')
const open = page.getByRole('region', { name: 'Secondo schermo' }).getByRole('button', { name: 'Apri' })
await page.waitForTimeout(1000)
if (await open.isDisabled()) { console.log('SKIPPED: no virtual display driver on this PC'); await b.close(); process.exit(0) }
const streaming = async (w, h, ms = 12000) => {
  try { await page.waitForFunction(([w, h]) => { const i = window.__info.at(-1); return i?.extra && i.srcW === w && i.srcH === h }, [w, h], { timeout: ms }); return true }
  catch { console.log('     last:', JSON.stringify(await page.evaluate(() => window.__info.at(-1)))); return false }
}
const canvas = (w, h) => page.waitForFunction(([w, h]) => { const c = document.querySelector('.stage canvas'); return c.width === w && c.height === h }, [w, h], { timeout: 8000 }).then(() => true, () => false)
const leave = async () => {
  const done = page.getByRole('button', { name: 'Fatto', exact: true }), exit = page.getByRole('button', { name: 'Esci', exact: true })
  if (await done.isVisible()) { await done.click(); await page.locator('.panel').waitFor({ state: 'detached' }) }
  if (!await exit.isVisible()) await page.getByRole('button', { name: 'Opzioni', exact: true }).click() // on its side the way out is in the options
  await exit.click()
}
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
  const c = document.querySelector('.stage canvas'), g = c.getContext('2d')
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
ok(await page.locator('.surface').count() === 0, 'portrait: no touchpad, the monitor takes the screen')
if (out) await page.screenshot({ path: `${out}/extra-portrait.png` })

// the side of the PC's monitor it stands on: asked once, then kept
const main = before.find(s => s.endsWith('True')).match(/(\d+)x(\d+)@/).slice(1).map(Number)
const at = () => screens().find(s => s.startsWith(dev + ' '))?.match(/(\d+)x(\d+)@(-?\d+),(-?\d+)/).slice(1).map(Number)
const others = () => screens().filter(s => !s.startsWith(dev + ' ')).join()
const options = async () => { await page.getByRole('button', { name: 'Opzioni', exact: true }).click(); await page.locator('.panel').getByRole('button', { name: 'Immagine', exact: true }).click() }
const side = async name => {
  if (!await page.getByRole('group', { name: 'Lato del monitor del PC' }).isVisible()) await options()
  await page.getByRole('group', { name: 'Lato del monitor del PC' }).getByRole('button', { name }).click()
  await page.waitForTimeout(2500)
  return at()
}
if (out) await page.screenshot({ path: `${out}/extra-place.png` })
if (before.length === 1) {
  for (const turn of ['portrait', 'landscape']) {
    const v = turn === 'portrait' ? port : land
    await page.setViewportSize({ width: v.width, height: v.height })
    await streaming(...(turn === 'portrait' ? [720, 1280] : [1280, 720]))
    for (const [name, want] of [['Sinistra', (w, h) => [-w, (main[1] - h) / 2]], ['Sopra', (w, h) => [(main[0] - w) / 2, -h]], ['Sotto', (w, h) => [(main[0] - w) / 2, main[1]]], ['Destra', (w, h) => [main[0], (main[1] - h) / 2]], ['Sinistra', (w, h) => [-w, (main[1] - h) / 2]]]) {
      const [w, h, x, y] = await side(name), e = want(w, h)
      ok(x === e[0] && y === e[1], `${turn}, ${name}: at ${x},${y} (expected ${e})`)
    }
    ok(others() === before.join(), `${turn}: the PC's own monitor did not move`)
    // a click on the phone lands on the monitor, wherever it is: checked where input is mapped (tests drop the real input)
    await page.waitForTimeout(500)
    ok(await corners() === 'Rwww', `${turn}: still the right picture on the left side (${await corners()})`)
  }
  await page.setViewportSize({ width: port.width, height: port.height })
  ok(await streaming(720, 1280), 'on the left, turned')
  await page.waitForTimeout(800)
  ok(at()[2] === -720, `and still touching the monitor (${at()})`)
}

await page.setViewportSize({ width: land.width, height: land.height })
ok(await streaming(1280, 720), 'turned back')
// a reload is a new session: the same monitor must still be there
await page.reload()
ok(await streaming(1280, 720), 'after a reconnection')
ok(screens().some(s => s.startsWith(dev + ' ')), 'the monitor was not unplugged meanwhile')
if (before.length === 1) ok(at()[2] === -1280, `and is still on the left (${at()})`)
await options()
await page.getByRole('button', { name: '1920×1080' }).click()
ok(await streaming(1920, 1080), 'resolution chosen: 1920x1080')
win.kill()
await page.evaluate(() => localStorage.removeItem('rd.extra'))

// the monitor goes by itself (seen once): the page must not go on with the PC's own screen, and the monitor comes back
await page.evaluate(() => { window.__info = [] })
ps(`Add-Type -Namespace V -Name D -MemberDefinition '
  [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] public static extern int CM_Get_Device_Interface_ListW(ref Guid id, string d, [Out] char[] b, int n, uint f);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr CreateFileW(string p, uint a, uint s, IntPtr x, uint m, uint f, IntPtr t);
  [DllImport("kernel32.dll")] public static extern bool DeviceIoControl(IntPtr h, uint c, byte[] i, int n, byte[] o, int on, out int r, IntPtr v);'
  $id = [guid]'00b41627-04c4-429e-a26e-0265cf50c8fa'; $b = [char[]]::new(1024); [void][V.D]::CM_Get_Device_Interface_ListW([ref]$id, [NullString]::Value, $b, 1024, 0)
  $h = [V.D]::CreateFileW((-join $b).Split([char]0)[0], 3221225472, 3, 0, 3, 0, 0); $r = 0; [void][V.D]::DeviceIoControl($h, 0x22A008, [byte[]]::new(32), 32, [byte[]]::new(4), 4, [ref]$r, 0)`)
let seen = 0 // the first look may still find the one that is going
for (let i = 0; i < 30 && seen < 4; i++) { seen = screens().length > before.length ? seen + 1 : 0; await page.waitForTimeout(500) }
ok(seen === 4 && await streaming(1920, 1080), 'the monitor taken away comes back')
ok(await page.evaluate(() => window.__info.every(i => i.extra)), 'and the main screen was never shown in its place')

// every way of going away: the monitor goes too, and the PC's monitors are as before
const enter = async () => { await page.goto(base + '/devices'); await open.click(); return await streaming(1280, 720) && !!at() }
await leave()
let s = await gone(Date.now(), 10000)
ok(s && s < 4, `"Esci": unplugged at once (${s} s)`)
for (let i = 0; i < 3; i++) { // open and leave, quickly
  ok(await enter(), `cycle ${i + 1}: back`)
  await leave()
}
s = await gone(Date.now(), 10000)
ok(s, `and gone after the last one (${s} s)`)

ok(await enter(), 'the phone goes to another app')
const hide = h => page.evaluate(h => { for (const [k, v] of [['hidden', h], ['visibilityState', h ? 'hidden' : 'visible']]) Object.defineProperty(document, k, { configurable: true, get: () => v }); document.dispatchEvent(new Event('visibilitychange')) }, h)
await hide(true); await page.waitForTimeout(2000); await hide(false); await page.waitForTimeout(6000)
ok(at(), 'a moment only: the monitor stays')
await hide(true)
s = await gone(Date.now(), 30000)
ok(s && s < 14, `for longer: unplugged (${s} s)`)
await page.evaluate(() => { window.__info = [] })
await hide(false)
ok(await streaming(1280, 720), 'the app in front again: the monitor is back')

// the network dies without a word: nothing more goes either way, the socket stays open
await page.evaluate(() => { WebSocket.prototype.send = () => {} })
await page.context().setOffline(true)
await page.evaluate(() => { window.WebSocket = class { static CONNECTING = 0; static OPEN = 1; readyState = 0; send() {} close() {} } }).catch(() => {})
s = await gone(Date.now(), 40000)
ok(s && s < 16, `network lost: unplugged (${s} s)`)
await page.context().setOffline(false)

// one that leaves must not take away the monitor of the one that has just come
ok(await enter(), 'another device takes over')
const two = await ctx.newPage()
await two.goto(base + '/desktop/extra')
await two.waitForFunction(() => window.__info.at(-1)?.extra, null, { timeout: 12000 })
await page.waitForTimeout(1500)
await leave()
await page.waitForTimeout(9000)
ok(at(), 'the first one leaves: the monitor stays with the second')
await two.close()
s = await gone(Date.now(), 20000)
ok(s && s < 10, `its tab is closed: unplugged (${s} s)`)
ok(screens().join() === before.join(), 'the PC\'s monitors are as before')
await b.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
