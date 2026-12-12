// End to end on the real PC: the phone interface (portrait) drives a target window that logs what Windows received.
// Moves the PC's pointer and types into the target window only. Usage: node remote-input.mjs <baseUrl>
import { spawn } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { launch, viewports } from '../ui/pw.mjs'
const base = process.argv[2]
const logFile = process.env.TEMP + '\\pcc-e2e-target.log'
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const read = () => { for (let i = 0; ; i++) try { return readFileSync(logFile, 'utf8') } catch (e) { if (i > 50) throw e } } // the target may be writing
const events = () => read().split('\n').filter(l => l.trim().startsWith('{')).map(l => JSON.parse(l))
let seen = 0
const mark = () => { seen = events().length }
async function waitEv(pred, ms = 4000) {
  const end = Date.now() + ms
  while (Date.now() < end) { const e = events().slice(seen).find(pred); if (e) return e; await new Promise(r => setTimeout(r, 50)) }
  return null
}
const since = () => events().slice(seen)

const target = spawn('powershell.exe', ['-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', fileURLToPath(new URL('./target.ps1', import.meta.url)), logFile], { stdio: 'ignore' })
await new Promise(r => setTimeout(r, 300))
let ready = null
for (let i = 0; i < 100 && !ready; i++) { await new Promise(r => setTimeout(r, 100)); try { ready = events().find(e => e.ev === 'ready') } catch {} }
if (!ready) { console.log('target window did not start'); process.exit(1) }
console.log('target text box at', ready.x, ready.y, ready.w + 'x' + ready.h, 'on a', ready.sw + 'x' + ready.sh, 'screen')

const b = await launch()
const vp = viewports.phone
const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
await ctx.addInitScript(() => {
  localStorage.setItem('rd.mode', 'touch'); localStorage.setItem('rd.shortcuts', '0')
  const Orig = WebSocket // the stream socket, to send what a desktop browser's mouse and keyboard would
  window.WebSocket = class extends Orig { constructor(...a) { super(...a); if (String(a[0]).includes('/ws/d/stream')) window.__rs = this } }
})
const page = await ctx.newPage()
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } }); await page.request.post(base + '/api/auth/confirm', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/desktop')
await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
// PCC_RTC=1: input goes over the WebRTC data channels (the dev server needs PCC_LINK_LOOPBACK=1)
const rtc = process.env.PCC_RTC === '1'
const onRtc = async () => (await page.locator('.state').textContent()).includes('UDP')
if (rtc) { await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('UDP'), null, { timeout: 15000 }).catch(() => {}); ok(await onRtc(), 'transport: WebRTC before the first input') }
const cdp = await ctx.newCDPSession(page)
const touch = (type, pts) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts.map(([x, y], id) => ({ x, y, id })) })
async function drag(from, to, steps = 10, ms = 20) {
  await touch('touchStart', from)
  for (let i = 1; i <= steps; i++) { await page.waitForTimeout(ms); await touch('touchMove', from.map(([x, y], k) => [x + ((to[k][0] - x) * i) / steps, y + ((to[k][1] - y) * i) / steps])) }
  await touch('touchEnd', [])
}
const pad = await page.locator('.pad').boundingBox()
const pc = { x: pad.x + pad.width / 2, y: pad.y + pad.height / 3 }
const winRow = () => page.locator('.wins li', { hasText: 'PCC E2E target' })
async function openWindows() { await page.getByRole('button', { name: 'Finestre aperte sul PC' }).click(); await winRow().waitFor({ timeout: 5000 }) }

try {
  // 1. switch the foreground window from the windows panel, both ways
  const front = async (title, w) => { mark(); await openWindows(); await page.locator('.wins li', { hasText: title }).locator('button.win').click(); return waitEv(e => e.ev === 'activated' && e.w === w) }
  ok(await front('PCC E2E target', 'main'), 'windows panel: tapped window comes to the front on the PC')
  ok(await front('PCC E2E other', 'other'), 'windows panel: another one')
  ok(await front('PCC E2E target', 'main'), 'windows panel: and back to the first one')
  await page.waitForTimeout(300)

  // 2. direct tap on the picture: a left click on that exact point of the PC
  const P = { x: ready.x + 220, y: ready.y + 90 }
  const scr = await page.locator('.screen').boundingBox() // measured now: the page slides in when it opens
  mark(); await page.touchscreen.tap(scr.x + (P.x / (ready.sw - 1)) * scr.width, scr.y + (P.y / (ready.sh - 1)) * scr.height)
  const d = await waitEv(e => e.ev === 'down')
  ok(d && d.b === 'Left' && Math.abs(d.x - P.x) <= 6 && Math.abs(d.y - P.y) <= 6, `tap on the picture: left click at ${d?.x},${d?.y} (aimed ${P.x},${P.y})`)
  ok(await waitEv(e => e.ev === 'up' && e.b === 'Left'), 'tap: button released')

  // 3. touchpad: a slow 60 px swipe moves the pointer right, precisely
  mark(); await drag([[pc.x, pc.y]], [[pc.x + 60, pc.y]], 20, 25)
  await page.waitForTimeout(300)
  const mv = since().filter(e => e.ev === 'move')
  const moved = mv.length ? mv.at(-1).x - P.x : 0
  ok(moved > 40 && moved < 200, `touchpad: slow 60 px swipe moved the PC pointer ${moved} px`)
  ok(!since().some(e => e.ev === 'down'), 'touchpad: moving does not click')

  // 4. two fingers up on the touchpad: the text box scrolls down
  mark(); await drag([[pc.x - 30, pc.y + 120], [pc.x + 30, pc.y + 120]], [[pc.x - 30, pc.y - 40], [pc.x + 30, pc.y - 40]], 8, 15)
  await page.waitForTimeout(900)
  const wh = since().filter(e => e.ev === 'wheel')
  ok(wh.length > 2 && wh.every(e => e.d < 0), `touchpad: two-finger scroll reaches the app (${wh.length} wheel events, total ${wh.reduce((a, e) => a + e.d, 0)})`)

  // 5. two-finger tap: right click; Esc from the key row closes the menu
  mark(); await touch('touchStart', [[pc.x - 30, pc.y], [pc.x + 30, pc.y]]); await page.waitForTimeout(80); await touch('touchEnd', [])
  ok(await waitEv(e => e.ev === 'down' && e.b === 'Right'), 'touchpad: two-finger tap = right click on the PC')
  await page.getByRole('button', { name: 'Tastiera' }).click()
  await page.waitForTimeout(300)
  await page.locator('.rowkeys button', { hasText: 'Esc' }).click()
  await page.waitForTimeout(300)

  // 6. soft keyboard: Ctrl latched + a, then words with an autocorrection, ⌫ and Invio
  const setVal = (v, type = 'insertText') => page.evaluate(([v, type]) => { const k = document.querySelector('.kbd'); k.value = v; k.dispatchEvent(new InputEvent('input', { inputType: type, bubbles: true })) }, [v, type])
  const val = () => page.evaluate(() => document.querySelector('.kbd').value)
  mark()
  await page.getByRole('button', { name: 'Ctrl', exact: true }).click()
  await setVal((await val()) + 'a')
  const ka = await waitEv(e => e.ev === 'key' && e.k === 'A')
  ok(ka && ka.ctrl, 'modifiers: Ctrl latched + "a" = Ctrl+A on the PC')
  let v = await val()
  for (const ch of 'ciao teh ') { v += ch; await setVal(v); await page.waitForTimeout(15) }
  await setVal(v.slice(0, -4) + 'the ', 'insertReplacementText')
  ok(await waitEv(e => e.ev === 'text' && e.s.endsWith('ciao the ')), 'keyboard: "ciao teh " autocorrected to "ciao the " on the PC')
  await setVal((await val()).slice(0, -1), 'deleteContentBackward')
  ok(await waitEv(e => e.ev === 'text' && e.s.endsWith('ciao the')), 'keyboard: ⌫ deletes on the PC')
  await page.keyboard.press('Enter')
  await setVal((await val()) + 'à€')
  ok(await waitEv(e => e.ev === 'text' && e.s.endsWith('ciao the\r\nà€')), 'keyboard: Invio and accented/symbol characters')

  // 7. shortcut bar: "Seleziona tutto"
  mark()
  await page.getByRole('button', { name: 'Tasti', exact: true }).click()
  await page.locator('.shortcuts').getByRole('button', { name: 'Modifica', exact: true }).click()
  await page.locator('.shortcuts button', { hasText: 'Seleziona tutto' }).click()
  const sa = await waitEv(e => e.ev === 'key' && e.k === 'A')
  ok(sa && sa.ctrl, 'shortcut bar: "Seleziona tutto" = Ctrl+A')
  await page.getByRole('button', { name: 'Tasti', exact: true }).click()
  await page.getByRole('button', { name: 'Tastiera' }).click()

  // 8. touchpad left key held + finger moving = drag (text selection)
  const pad2 = await page.locator('.pad').boundingBox()
  const lk = await page.locator('.pad-keys button').first().boundingBox()
  const L = [lk.x + 40, lk.y + lk.height / 2], f0 = [pad2.x + pad2.width / 2, pad2.y + 60]
  mark()
  await touch('touchStart', [L]); await page.waitForTimeout(60)
  await touch('touchStart', [L, f0])
  for (let i = 1; i <= 10; i++) { await page.waitForTimeout(25); await touch('touchMove', [L, [f0[0] + i * 6, f0[1] + i * 2]]) }
  await touch('touchEnd', [L]); await page.waitForTimeout(40); await touch('touchEnd', [])
  await page.waitForTimeout(300)
  const dr = since()
  ok(dr.find(e => e.ev === 'down')?.b === 'Left' && dr.some(e => e.ev === 'move' && e.b === 'Left') && dr.some(e => e.ev === 'up' && e.b === 'Left'), 'touchpad: left key held + finger = drag with the button down')

  // 9. windows panel: maximize, minimize, restore by tapping it
  mark(); await openWindows(); await winRow().getByRole('button', { name: /^Ingrandisci/ }).click()
  ok(await waitEv(e => e.ev === 'state' && e.s === 'Maximized'), 'windows panel: maximize')
  mark(); await winRow().getByRole('button', { name: /^Riduci a icona/ }).click()
  ok(await waitEv(e => e.ev === 'state' && e.s === 'Minimized'), 'windows panel: minimize')
  mark(); await winRow().locator('button.win').click()
  ok(await waitEv(e => e.ev === 'state' && e.s !== 'Minimized'), 'windows panel: a minimized window is restored when tapped')

  // 10. PC volume from the settings, then put back
  const vol0 = await (await page.request.get(base + '/api/d/volume')).json()
  if (vol0?.level !== undefined) {
    await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
    const want = vol0.level > 0 ? vol0.level - 1 : 1
    await page.locator('#vol').evaluate((el, w) => { el.value = String(w); el.dispatchEvent(new Event('input', { bubbles: true })) }, want)
    await page.waitForTimeout(700)
    const vol1 = await (await page.request.get(base + '/api/d/volume')).json()
    ok(vol1.level === want, `settings: PC volume set from the phone (${vol0.level} → ${vol1.level})`)
    await page.request.post(base + '/api/d/volume', { headers: { 'X-PCC': '1' }, data: { level: vol0.level, muted: vol0.muted } })
    await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
  } else console.log('skip volume: no audio device')

  // 11. a desktop browser's side buttons and extra keys reach Windows as such
  const raw = o => page.evaluate(o => window.__rs.send(JSON.stringify(o)), o)
  await page.locator('.wins li', { hasText: 'PCC E2E target' }).count() || await openWindows()
  await page.locator('.wins li', { hasText: 'PCC E2E target' }).locator('button.win').click()
  await page.waitForTimeout(300)
  mark()
  await raw({ t: 'm', x: (ready.x + 300) / (ready.sw - 1), y: (ready.y + 120) / (ready.sh - 1) })
  for (const b of [3, 4]) { await raw({ t: 'b', b, d: true }); await raw({ t: 'b', b, d: false }) }
  const xb = await waitEv(e => e.ev === 'down' && e.b === 'XButton2')
  ok(since().some(e => e.ev === 'down' && e.b === 'XButton1') && xb, 'mouse: back and forward buttons reach Windows as XButton1/XButton2')
  mark(); await raw({ t: 'k', c: 'F13', d: true }); await raw({ t: 'k', c: 'F13', d: false })
  ok(await waitEv(e => e.ev === 'key' && e.k === 'F13'), 'keyboard: F13 reaches Windows')

  // 12. close from the windows panel
  mark(); await openWindows(); await winRow().getByRole('button', { name: /^Chiudi/ }).click()
  ok(await waitEv(e => e.ev === 'closing'), 'windows panel: close')
  if (rtc) ok(await onRtc(), 'transport: still WebRTC at the end (no fallback during the run)')
} finally {
  await b.close()
  try { target.kill() } catch {}
}
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
