// Several devices on the remote desktop at once: each has its own stream of the REAL screen, none disconnects another, and the same device opened twice
// goes on in the newest window. Mouse, keyboard and clipboard are dropped in the page: nothing reaches the PC.
// With "screens" two of them are also second screens of the PC, for a few seconds (Parsec Virtual Display Driver). Usage: node several.mjs <baseUrl> [screens]
import { execFileSync } from 'node:child_process'
import { guardInput, launch, signIn, streaming, viewports } from './pw.mjs'
const base = process.argv[2]
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const b = await launch()
const live = p => p.evaluate(() => /[1-9]\d* fps/.test(document.querySelector('.stats')?.textContent ?? '') && !/Riconnessione|Connessione persa/.test(document.querySelector('.rc').textContent))

const devices = []
for (const name of ['phone', 'tablet', 'laptop']) {
  const ctx = await b.newContext({ viewport: { width: 900, height: 600 } })
  await guardInput(ctx)
  const p = await ctx.newPage()
  p.on('pageerror', e => errors.push(`${name}: ${e.message}`))
  await signIn(p, base)
  const t = Date.now()
  await p.goto(base + '/desktop')
  await streaming(p)
  console.log(`     ${name}: picture after ${Date.now() - t} ms`)
  devices.push({ ctx, p })
}
await devices[0].p.waitForTimeout(3000)
for (const { p } of devices) await p.evaluate(() => window.dispatchEvent(new Event('mousemove')))
ok((await Promise.all(devices.map(d => streaming(d.p, 5000).then(() => true, () => false)))).every(Boolean), 'three devices see the screen together')

const sessions = await (await devices[0].p.request.get(base + '/api/auth/sessions')).json()
ok(sessions.filter(s => s.remote).length === 3, 'the list of devices says who is watching')

// a phone that is only a trackpad and a keyboard: connected, and nothing is captured for it until it asks for the picture
const { width, height, ...touch } = viewports.phone
const pad = await b.newContext({ viewport: { width, height }, ...touch })
await guardInput(pad)
const phone = await pad.newPage()
phone.on('pageerror', e => errors.push(`trackpad: ${e.message}`))
let frames = 0
phone.on('websocket', w => /stream/.test(w.url()) && w.on('framereceived', f => { if (typeof f.payload !== 'string' && f.payload[0] === 1) frames++ }))
await signIn(phone, base)
await phone.goto(base + '/desktop')
await streaming(phone)
await phone.getByRole('button', { name: 'Opzioni', exact: true }).tap()
await phone.locator('.panel').getByRole('button', { name: 'Controllo', exact: true }).tap()
await phone.getByLabel('Solo trackpad e tastiera').tap()
await phone.locator('.rc.bare').waitFor()
await phone.waitForTimeout(1500)
frames = 0
await phone.waitForTimeout(3000)
ok(frames === 0 && await phone.locator('.dot.ok').count() > 0, `a trackpad stays connected with no picture (${frames} frames)`)
await phone.getByRole('button', { name: 'Mostra lo schermo' }).tap()
ok(await streaming(phone, 8000).then(() => true, () => false), 'and sees the screen again when asked')
await pad.close()

// the same device in a second window
const second = await devices[1].ctx.newPage()
await second.goto(base + '/desktop')
await streaming(second)
await devices[1].p.getByText('Il desktop remoto è stato aperto in un\'altra finestra').waitFor({ timeout: 5000 })
ok(await live(devices[0].p) && await live(devices[2].p), 'a second window of a device closes only its first one')

// closed from the PC: everybody goes
await devices[2].p.request.post(base + '/api/mode', { headers: { 'X-PCC': '1' }, data: { mode: 'paused', minutes: 15 } })
for (const p of [devices[0].p, second, devices[2].p]) await p.getByText('PC Control Center è in pausa').first().waitFor({ timeout: 6000 })
ok(true, 'a pause closes them all')
await devices[2].p.request.post(base + '/api/mode', { headers: { 'X-PCC': '1' }, data: { mode: 'active' } })

if (process.argv[3] === 'screens') {
  const monitors = () => execFileSync('powershell.exe', ['-NoProfile', '-Command', 'Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.Screen]::AllScreens | % { "$($_.DeviceName.Trim([char]0)) $($_.Bounds.X),$($_.Bounds.Y) $($_.Bounds.Width)x$($_.Bounds.Height)" }']).toString().trim().split(/\r?\n/)
  const until = async f => { for (let i = 0; i < 25; i++) { if (f(monitors())) return true; await new Promise(r => setTimeout(r, 300)) } return false }
  const before = monitors()
  const sized = (now, w, h) => now.some(m => m.endsWith(` ${w}x${h}`) && !before.includes(m))
  for (const [i, { p }] of devices.slice(0, 2).entries()) {
    await p.evaluate(h => localStorage.setItem('rd.extra', h), ['720', '900'][i])
    await p.goto(base + '/desktop/extra')
    await streaming(p)
    if (i) continue
    // a process that ends without taking its monitor away, as in a crash: the one of the device above keeps the driver awake, so it stays
    execFileSync('powershell.exe', ['-NoProfile', '-Command', `Add-Type -Namespace V -Name D -MemberDefinition '
      [DllImport("cfgmgr32.dll", CharSet=CharSet.Unicode)] public static extern int CM_Get_Device_Interface_ListW(ref Guid id, string d, [Out] char[] b, int n, uint f);
      [DllImport("kernel32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr CreateFileW(string p, uint a, uint s, IntPtr x, uint m, uint f, IntPtr t);
      [DllImport("kernel32.dll")] public static extern bool DeviceIoControl(IntPtr h, uint c, byte[] i, int n, byte[] o, int on, out int r, IntPtr v);'
      $id = [guid]'00b41627-04c4-429e-a26e-0265cf50c8fa'; $b = [char[]]::new(1024); [void][V.D]::CM_Get_Device_Interface_ListW([ref]$id, [NullString]::Value, $b, 1024, 0)
      $h = [V.D]::CreateFileW((-join $b).Split([char]0)[0], 3221225472, 3, 0, 3, 0, 0); $r = 0; $o = [byte[]]::new(4); [void][V.D]::DeviceIoControl($h, 0x22E004, [byte[]]::new(32), 32, $o, 4, [ref]$r, 0)
      $v = [IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting('Local\\pcc-virtual-screens').CreateViewAccessor(); $v.Write([long]$o[0] * 4, [int]$PID); $v.Dispose()`])
    ok(await until(now => now.length === before.length + 2), 'a monitor left behind by a process that crashed')
  }
  ok(await until(now => sized(now, 1280, 720) && sized(now, 1600, 900)), 'each second screen has the size its device asked for')
  const both = monitors()
  ok(both.length === before.length + 2 && before.every(m => both.includes(m)) && new Set(both.map(m => m.split(' ')[1])).size === both.length, `two second screens, side by side: ${both.join(' | ')}`)
  // the page sends its settings again to turn the sound on, and when it comes back: the monitors stay where they are
  await devices[0].p.reload()
  await streaming(devices[0].p)
  ok(monitors().join() === both.join(), 'a device that comes back finds its screen where it was')
  await devices[0].p.goto(base + '/')
  ok(await until(now => now.length === before.length + 1 && sized(now, 1600, 900)), `one leaves, the other stays: ${monitors().join(' | ')}`)
  ok(await streaming(devices[1].p, 6000).then(() => true, () => false), 'and goes on')
  await devices[1].p.goto(base + '/')
  ok(await until(now => now.join() === before.join()), 'and then the PC is as before')
}

await b.close()
console.log(errors.length ? 'ERRORS\n' + errors.join('\n') : 'OK')
process.exit(errors.length ? 1 : 0)
