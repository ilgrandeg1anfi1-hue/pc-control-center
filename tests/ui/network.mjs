// Remote desktop on a slow, then unstable network (Chromium network emulation). Usage: node network.mjs <baseUrl> [seconds]
// Opens a small animated window on the PC for the duration (tests/e2e/anim.ps1). Watches the stream only; mouse/keyboard messages are dropped in the page, so nothing reaches the PC.
// Pass: the frame round trip stays bounded (no delay piling up), and the view comes back after each drop.
import { spawn } from 'node:child_process'
import { fileURLToPath } from 'node:url'
import { launch, viewports } from './pw.mjs'
const [base, secs = 25] = process.argv.slice(2)
// steady screen activity, so runs can be compared (a still desktop sends almost nothing)
const anim = spawn('powershell.exe', ['-NoProfile', '-STA', '-ExecutionPolicy', 'Bypass', '-File', fileURLToPath(new URL('../e2e/anim.ps1', import.meta.url)), String(+secs + 40)], { stdio: 'ignore' })
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const b = await launch()
const vp = viewports.phoneLand
const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
await ctx.addInitScript(() => {
  localStorage.setItem('rd.quality', 'medium')
  window.__net = []; window.__bytes = []
  const Orig = WebSocket
  window.WebSocket = class extends Orig {
    constructor(...a) {
      super(...a)
      if (!String(a[0]).includes('/ws/d/stream')) return
      this.addEventListener('message', e => {
        if (typeof e.data === 'string') { if (e.data.includes('"net"')) window.__net.push(JSON.parse(e.data)) }
        else if (new Uint8Array(e.data)[0] === 1) window.__bytes.push({ at: performance.now(), n: e.data.byteLength, key: new Uint8Array(e.data)[1] === 1 })
      })
    }
  }
  const send = Orig.prototype.send
  Orig.prototype.send = function (d) {
    const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null
    if (o && ['m', 'b', 'w', 'k', 'txt'].includes(o.t)) return
    return send.call(this, d)
  }
})
const page = await ctx.newPage()
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } }); await page.request.post(base + '/api/auth/confirm', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
const cdp = await ctx.newCDPSession(page)
await cdp.send('Network.enable')
// a mediocre mobile link: 2 Mbit/s down, 1 up, 80 ms each way
const slow = { offline: false, latency: 80, downloadThroughput: 2_000_000 / 8, uploadThroughput: 1_000_000 / 8 }
await cdp.send('Network.emulateNetworkConditions', slow)
await page.goto(base + '/desktop')
await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 30000 })
await page.evaluate(() => { window.__net = []; window.__bytes = [] })
await page.waitForTimeout(secs * 1000)
const { net, bytes } = await page.evaluate(() => ({ net: window.__net, bytes: window.__bytes }))
const rtt = net.slice(3).map(n => n.rtt), sorted = [...rtt].sort((x, y) => x - y) // steady state: the first 3 s are the start and the bitrate finding the link
const pct = p => sorted[Math.min(sorted.length - 1, Math.floor(sorted.length * p))]
const half = Math.floor(rtt.length / 2), avg = a => a.reduce((x, y) => x + y, 0) / Math.max(1, a.length)
const keys = bytes.filter(f => f.key)
console.log(`slow link ${secs}s: ${bytes.length} frames, ${keys.length} keyframes (${keys.map(k => Math.round(k.n / 1024) + ' KB').join(', ')}), ` +
  `rtt p50 ${pct(0.5)} ms, p95 ${pct(0.95)} ms, max ${sorted.at(-1)} ms; target kbps ${net.map(n => n.kbps).join(' ')}`)
console.log('rtt per second (after the first 3):', rtt.join(' '))
ok(rtt.length > secs / 2, `slow link: PC kept reporting (${rtt.length} samples)`)
ok(pct(0.95) < 800, `slow link: frame round trip p95 ${pct(0.95)} ms < 800 ms`)
ok(avg(rtt.slice(half)) < Math.max(400, 2 * avg(rtt.slice(0, half))), `slow link: no delay piling up (first half ${Math.round(avg(rtt.slice(0, half)))} ms, second half ${Math.round(avg(rtt.slice(half)))} ms)`)

// unstable: three 3 s drops; each time the view must come back by itself
for (let i = 1; i <= 3; i++) {
  await cdp.send('Network.emulateNetworkConditions', { ...slow, offline: true })
  await page.waitForTimeout(3000)
  await cdp.send('Network.emulateNetworkConditions', slow)
  const t = Date.now()
  const back = await page.waitForFunction(() => document.querySelector('.remote')?.textContent?.includes('fps') && !/Connessione persa|Riconnessione/.test(document.querySelector('.remote').textContent), null, { timeout: 20000 }).then(() => Date.now() - t, () => null)
  ok(back !== null, `drop ${i}: live again ${back ?? '>20000'} ms after the network returns`)
}
await b.close()
try { anim.kill() } catch {}
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
