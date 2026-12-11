// WebRTC transport (PCC Link) in a real browser: upgrade, routing, fallback to the WebSocket and back, A/B measurements.
// Needs a dev server started with PCC_LINK_LOOPBACK=1 and pcc-link.exe next to pcc.exe. Usage: node rtc.mjs <baseUrl> [seconds]
// Opens an animated window on the PC (tests/e2e/anim.ps1); input messages are dropped in the page on every transport.
import { spawn } from 'node:child_process'
import { fileURLToPath } from 'node:url'
process.env.PCC_RTC = '1'
const { launch, viewports } = await import('./pw.mjs')
const [server, secs = '15'] = process.argv.slice(2)
// DELAY_MS=<ms>[,<jitter>]: every page goes through a local TCP proxy that delays server-to-client bytes (order kept),
// the same one-way delay the sidecar adds with PCC_LINK_IMPAIR=delay=<ms>,jitter=<jitter>: WS and WebRTC see the same path
let base = server
if (process.env.DELAY_MS) {
  const net = await import('node:net')
  const [ms, jit = 0] = process.env.DELAY_MS.split(',').map(Number)
  const up = new URL(server)
  const proxy = net.createServer(c => {
    const s = net.connect(+up.port, up.hostname)
    // one queue drained in order: separate timers of different lengths may fire out of order
    const q = []
    let last = 0, busy = false
    const drain = () => {
      while (q.length && q[0].due <= Date.now()) c.write(q.shift().d)
      busy = q.length > 0
      if (busy) setTimeout(drain, q[0].due - Date.now())
    }
    s.on('data', d => { last = Math.max(Date.now() + ms + Math.random() * jit, last); q.push({ d, due: last }); if (!busy) { busy = true; setTimeout(drain, last - Date.now()) } })
    c.pipe(s)
    const end = () => { c.destroy(); s.destroy() }
    c.on('error', end); s.on('error', end); c.on('close', end); s.on('close', end)
  })
  await new Promise(r => proxy.listen(0, '127.0.0.1', r))
  base = `http://127.0.0.1:${proxy.address().port}`
  proxy.unref()
}
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const anim = spawn('powershell.exe', ['-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', fileURLToPath(new URL('../e2e/anim.ps1', import.meta.url)), String(3 * +secs + 90)], { stdio: 'ignore' })

const b = await launch()
const report = {}

async function open(transport) {
  const vp = viewports.phone
  const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
  await ctx.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: base })
  await ctx.addInitScript(t => {
    localStorage.setItem('rd.transport', t)
    localStorage.setItem('rd.stats', '1')
    const drop = d => { const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null; return o && ['m', 'b', 'w', 'k', 'txt'].includes(o.t) }
    const ws = WebSocket.prototype.send
    WebSocket.prototype.send = function (d) { if (!drop(d)) ws.call(this, d) }
    // __blackout: the link goes silent, and neither side of the close reaches the PC (what a dead UDP path looks like from there)
    const dc = RTCDataChannel.prototype.send
    RTCDataChannel.prototype.send = function (d) { if (!drop(d) && !window.__blackout) dc.call(this, d) }
    for (const C of [RTCDataChannel, RTCPeerConnection]) { const close = C.prototype.close; C.prototype.close = function () { if (!window.__blackout) close.call(this) } }
    window.__pcs = []
    const Orig = RTCPeerConnection
    window.RTCPeerConnection = class extends Orig { constructor(...a) { super(...a); window.__pcs.push(this) } }
  }, transport)
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  page.on('console', m => m.type() === 'error' && !/status of 40[13]/.test(m.text()) && errors.push('console: ' + m.text()))
  await page.goto(base + '/desktop')
  await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
  await page.getByRole('button', { name: 'Accedi' }).click()
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 20000 })
  return { ctx, page }
}

const state = p => p.locator('.state').textContent()
async function summary(page) {
  await page.evaluate(() => navigator.clipboard.writeText(''))
  await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
  await page.getByRole('button', { name: 'Copia report della connessione' }).click()
  await page.waitForFunction(async () => (await navigator.clipboard.readText()).length > 0, null, { timeout: 5000 })
  const r = JSON.parse(await page.evaluate(() => navigator.clipboard.readText()))
  await page.keyboard.press('Escape').catch(() => {})
  await page.mouse.click(5, 5).catch(() => {})
  return r
}

// 1. WebSocket only (reference)
{
  const { ctx, page } = await open('ws')
  await page.waitForTimeout(+secs * 1000)
  const r = await summary(page)
  ok(!(await state(page)).includes('UDP'), 'rd.transport=ws: no WebRTC')
  ok(r.link.rtc === null, 'rd.transport=ws: summary has no rtc part')
  report.ws = r
  await ctx.close()
}

// 2. Automatic: upgrades to WebRTC
{
  const { ctx, page } = await open('auto')
  const t0 = Date.now()
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('UDP'), null, { timeout: 15000 }).catch(() => {})
  ok((await state(page)).includes('UDP'), `auto: upgraded to WebRTC (${Date.now() - t0} ms after the first frame)`)
  await page.waitForTimeout(+secs * 1000)
  const r = await summary(page)
  ok(r.link.transport.includes('WebRTC'), 'auto: report says WebRTC')
  ok(r.stats.fps > 0, `auto: frames painted over WebRTC (${r.stats.fps} fps)`)
  ok(r.link.rtc && r.link.rtc.n > 5, `auto: WebRTC heartbeats answered (${r.link.rtc?.n})`)
  report.rtc = r

  // 3. the peer dies: back on the WebSocket without a new session, video keeps coming
  await page.evaluate(() => window.__pcs.forEach(pc => pc.close()))
  await page.waitForFunction(() => !document.querySelector('.state')?.textContent?.includes('UDP'), null, { timeout: 5000 }).catch(() => {})
  ok(!(await state(page)).includes('UDP'), 'fallback: back on the WebSocket')
  const before = await page.evaluate(() => document.querySelector('.screen canvas')?.width)
  await page.waitForTimeout(2500)
  ok(/[1-9]\d* fps/.test(await state(page)), `fallback: video continues on the WebSocket (${await state(page)})`)
  ok(before > 0, 'fallback: picture kept')
  // 4. retried after ~5 s
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('UDP'), null, { timeout: 15000 }).catch(() => {})
  ok((await state(page)).includes('UDP'), 'retry: back on WebRTC')
  const r2 = await summary(page)
  ok(r2.stats.fps > 0, `retry: frames painted (${r2.stats.fps} fps)`)

  // 4b. UDP dies silently: the PC must move the video to the WebSocket as soon as this side gives up, not on its own 3 s timeout
  await page.evaluate(() => { window.__blackout = true })
  await page.waitForFunction(() => !document.querySelector('.state')?.textContent?.includes('UDP'), null, { timeout: 5000 }).catch(() => {})
  await page.waitForTimeout(1500)
  ok(!(await state(page)).includes('UDP') && /[1-9]\d* fps/.test(await state(page)), `blackout: video back on the WebSocket within 1.5 s (${await state(page)})`)
  await page.evaluate(() => { window.__blackout = false; window.__pcs.forEach(pc => pc.close()) })

  // 4c. messages the data channel cannot carry, or that must stay in order with the clipboard, go on the WebSocket
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('UDP'), null, { timeout: 30000 }).catch(() => {})
  await page.evaluate(() => {
    window.__ws = []
    const p = WebSocket.prototype.send
    WebSocket.prototype.send = function (d) { const t = JSON.parse(d).t; window.__ws.push(t); if (t !== 'clip') p.call(this, d) } // the PC's clipboard stays as it is
    window.__dc = []
    const q = RTCDataChannel.prototype.send
    RTCDataChannel.prototype.send = function (d) { window.__dc.push(JSON.parse(d).t); q.call(this, d) }
  })
  ok((await state(page)).includes('UDP'), 'paste: on WebRTC')
  await page.evaluate(() => navigator.clipboard.writeText('x'))
  await page.getByRole('button', { name: 'Tasti', exact: true }).click()
  await page.getByRole('button', { name: 'Incolla', exact: true }).click()
  await page.waitForTimeout(600)
  const ws = await page.evaluate(() => window.__ws.filter(t => t !== 'ping').join()), dcKeys = await page.evaluate(() => window.__dc.filter(t => t === 'k').length)
  ok(ws === 'clip,k,k,k,k' && !dcKeys, `paste: text and Ctrl+V in order on the WebSocket (${ws}; ${dcKeys} keys on WebRTC)`)

  // 4d. the choice in the settings menu: applied at once, both ways
  const choose = async name => {
    await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
    await page.getByRole('group', { name: 'Collegamento' }).getByRole('button', { name, exact: true }).click()
    await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
  }
  const udp = (on, ms) => page.waitForFunction(on => !!document.querySelector('.state')?.textContent?.includes('UDP') === on, on, { timeout: ms }).then(() => true, () => false)
  await choose('WebSocket')
  ok(await udp(false, 3000), 'choice: WebSocket leaves WebRTC')
  await page.waitForTimeout(7000)
  ok(!(await state(page)).includes('UDP') && /[1-9]\d* fps/.test(await state(page)), `choice: stays on the WebSocket, video running (${await state(page)})`)
  await choose('WebRTC')
  ok(await udp(true, 8000), 'choice: WebRTC comes back')

  // 4e. WebRTC much slower than the WebSocket (its heartbeats held 600 ms): automatic leaves it, "WebRTC" keeps it
  await page.evaluate(() => {
    const p = RTCDataChannel.prototype.send
    RTCDataChannel.prototype.send = function (d) { if (String(d).includes('"ping"')) setTimeout(() => { try { p.call(this, d) } catch {} }, 600); else p.call(this, d) }
  })
  await page.waitForTimeout(16000)
  ok((await state(page)).includes('UDP'), 'slow WebRTC: kept when chosen')
  await choose('Automatico')
  ok(await udp(false, 25000), 'slow WebRTC: automatic goes back to the WebSocket')
  await page.waitForTimeout(12000)
  ok(!(await state(page)).includes('UDP'), 'slow WebRTC: automatic does not flap back')
  const r3 = await summary(page)
  ok(/lento/.test(r3.link.rtcEnd), `slow WebRTC: the report says why (${r3.link.rtcEnd})`)

  // 5. signing out ends the stream (and so the peer)
  await page.evaluate(() => fetch('/api/auth/logout', { method: 'POST', headers: { 'X-PCC': '1' } }))
  await page.waitForTimeout(4000)
  ok(await page.evaluate(() => window.__pcs.every(pc => pc.connectionState !== 'connected' || pc.signalingState === 'closed')) || !(await state(page)).includes('UDP'),
    'logout: WebRTC link closed')
  await ctx.close()
}
await b.close()
try { anim.kill() } catch {}

const row = (k, r) => r && console.log(`${k}: ping p50 ${r.link.rtt.p50} p95 ${r.link.rtt.p95} jitter ${r.link.rtt.jitter} · frame p50 ${r.link.frame.p50} p95 ${r.link.frame.p95} · open ${r.link.open} first ${r.link.first} · ${r.stats.fps} fps ${r.stats.kbps} kbit/s` +
  (r.link.rtc ? ` · UDP p50 ${r.link.rtc.p50} p95 ${r.link.rtc.p95} jitter ${r.link.rtc.jitter} loss ${r.link.rtc.loss}% open ${r.link.rtc.openMs} ms` : ''))
row('WS ', report.ws)
row('RTC', report.rtc)
console.log(errors.length ? `${errors.length} FAIL` : 'ALL OK')
process.exit(errors.length ? 1 : 0)
