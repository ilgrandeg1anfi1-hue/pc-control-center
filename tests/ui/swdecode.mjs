// Remote desktop on a browser without hardware H.264 decoding (old phones, blocklisted GPUs, 4K beyond the chip's level):
// the picture must still appear, decoded in software. Edge is started with GPU video decoding disabled.
// Watches the stream only; input messages are dropped in the page. Usage: node swdecode.mjs <baseUrl>
import { chromium } from './pw.mjs'
const base = process.argv[2]
const b = await chromium.launch({ channel: 'msedge', headless: true, args: ['--disable-accelerated-video-decode'] })
const ctx = await b.newContext({ viewport: { width: 393, height: 852 }, isMobile: true, hasTouch: true })
await ctx.addInitScript(() => {
  const send = WebSocket.prototype.send
  WebSocket.prototype.send = function (d) { const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null; if (o && ['m', 'b', 'w', 'k', 'txt', 'clip'].includes(o.t)) return; return send.call(this, d) }
})
const page = await ctx.newPage()
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
const hw = await page.evaluate(() => VideoDecoder.isConfigSupported({ codec: 'avc1.42e028', hardwareAcceleration: 'prefer-hardware' }).then(r => r.supported))
console.log('hardware decoding available in this browser:', hw)
const t0 = Date.now()
await page.goto(base + '/desktop')
const painted = await page.waitForFunction(() => document.querySelector('.screen canvas')?.width > 300, null, { timeout: 15000 }).then(() => Date.now() - t0, () => null)
console.log(painted ? `ok   picture painted with software decoding, ${painted} ms after navigation` : 'FAIL no picture without hardware decoding')
await b.close()
process.exit(painted ? 0 : 1)
