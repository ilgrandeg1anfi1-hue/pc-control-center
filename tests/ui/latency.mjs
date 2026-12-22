// Remote desktop latency and resilience measurements on a phone viewport. Usage: node latency.mjs <baseUrl>
// Watches the stream only; mouse/keyboard messages are dropped in the page, so nothing reaches the PC.
import { guardInput, launch, signIn, viewports } from './pw.mjs'
const base = process.argv[2]
const b = await launch()
const vp = viewports.phone
const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
await guardInput(ctx)
await ctx.addInitScript(() => {
  window.__ws = []
  const Orig = WebSocket
  // per-stage timing of the first frame, ms since the page started loading
  window.__t = {}
  const mark = k => { window.__t[k] ??= Math.round(performance.now()) }
  window.WebSocket = class extends Orig {
    constructor(...a) {
      super(...a); window.__ws.push(this)
      if (!String(a[0]).includes('/ws/d/stream')) return
      mark('wsCreated'); this.addEventListener('open', () => mark('wsOpen'))
      this.addEventListener('message', e => { if (typeof e.data === 'string') { if (e.data.includes('"info"')) mark('info') } else if (new Uint8Array(e.data)[0] === 1) mark('firstVideo') })
    }
  }
})
const page = await ctx.newPage()
await page.goto(base); await signIn(page, base)
const t0 = Date.now()
await page.goto(base + '/desktop')
await page.waitForFunction(() => document.querySelector('.stage canvas')?.width > 300, null, { timeout: 15000 })
console.log('first frame after navigation:', Date.now() - t0, 'ms')
console.log('first frame stages (ms since page load):', JSON.stringify(await page.evaluate(() => ({ ...window.__t, painted: Math.round(performance.now()) }))))
// frame round trip (capture on the PC → painted in the browser → ack back) as reported by the PC, sampled for 10 s
const rtts = [], fps = []
for (let i = 0; i < 10; i++) {
  await page.waitForTimeout(1000)
  const s = await page.evaluate(() => document.querySelector('.stats')?.textContent ?? '')
  const m = /(?:frame completo|fotogramma completo|full frame)\D*(\d+) ms/.exec(s); if (m) rtts.push(+m[1])
  const f = /(\d+) fps/.exec(s); if (f) fps.push(+f[1])
}
const avg = a => a.length ? Math.round(a.reduce((x, y) => x + y, 0) / a.length) : NaN
console.log('frame round trip avg', avg(rtts), 'ms; samples', rtts.join(' '))
console.log('fps avg', avg(fps), '; samples', fps.join(' '))
// silent network loss: the socket stays "open" but nothing arrives (Wi-Fi → 4G switch, tunnel)
const cdp = await ctx.newCDPSession(page)
await cdp.send('Network.enable')
await cdp.send('Network.emulateNetworkConditions', { offline: true, latency: 0, downloadThroughput: 0, uploadThroughput: 0 })
const off = Date.now()
const noticed = await page.waitForFunction(() => /Connessione|Riconnessione|instabile/i.test(document.querySelector('.rc')?.textContent ?? ''), null, { timeout: 20000 }).then(() => Date.now() - off, () => null)
console.log('network loss noticed after', noticed ?? '>20000', 'ms')
await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 0, downloadThroughput: -1, uploadThroughput: -1 })
const on = Date.now()
const back = await page.waitForFunction(() => document.querySelector('.stats')?.textContent?.includes('fps') && !/Connessione persa|Riconnessione/.test(document.querySelector('.rc').textContent), null, { timeout: 30000 }).then(() => Date.now() - on, () => null)
console.log('live again after network returns:', back ?? '>30000', 'ms')
// server restart: the socket closes, the client retries with backoff
await b.close()
