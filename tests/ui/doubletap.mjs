// A double tap in touch mode must reach the PC as a double click: both clicks on the same point. Usage: node doubletap.mjs <baseUrl>
// Mouse messages are recorded and dropped in the page: nothing is clicked on the PC.
import { launch, viewports } from './pw.mjs'
const base = process.argv[2]
const b = await launch()
const vp = viewports.phoneLand
const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
await ctx.addInitScript(() => {
  localStorage.setItem('rd.mode', 'touch')
  window.__sent = []
  const orig = WebSocket.prototype.send
  WebSocket.prototype.send = function (d) {
    const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null
    if (o && (o.t === 'm' || o.t === 'b')) { window.__sent.push(o); return }
    return orig.call(this, d)
  }
})
const page = await ctx.newPage()
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/desktop')
await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
const s = await page.locator('.screen').boundingBox()
const cx = s.x + s.width / 2, cy = s.y + s.height / 2
const moves = () => page.evaluate(() => window.__sent.filter(o => o.t === 'm'))
const fails = []

await page.evaluate(() => { window.__sent.length = 0 })
await page.touchscreen.tap(cx, cy); await page.waitForTimeout(150); await page.touchscreen.tap(cx + 6, cy + 5)
let m = await moves()
if (!(m.length === 2 && m[0].x === m[1].x && m[0].y === m[1].y)) fails.push('double tap 6 px apart: clicks on different points ' + JSON.stringify(m))

await page.waitForTimeout(700)
await page.evaluate(() => { window.__sent.length = 0 })
await page.touchscreen.tap(cx, cy); await page.waitForTimeout(150); await page.touchscreen.tap(cx + 80, cy)
m = await moves()
if (!(m.length === 2 && m[0].x !== m[1].x)) fails.push('two taps 80 px apart: second tap did not move ' + JSON.stringify(m))

await page.waitForTimeout(700)
await page.evaluate(() => { window.__sent.length = 0 })
await page.touchscreen.tap(cx, cy); await page.waitForTimeout(700); await page.touchscreen.tap(cx + 6, cy)
m = await moves()
if (!(m.length === 2 && m[0].x !== m[1].x)) fails.push('slow second tap: snapped to the first point ' + JSON.stringify(m))

await b.close()
console.log(fails.length ? 'FAIL\n' + fails.join('\n') : 'ok   double tap → double click on one point; far or slow taps move as before')
process.exit(fails.length ? 1 : 0)
