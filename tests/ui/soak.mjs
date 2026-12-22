// Long use on a phone: N minutes of touchpad, scroll, magnifier and menus, with input dropped in the page (nothing reaches the PC).
// Reports fps, round trip, JS heap and DOM size over time, and any reconnection. Usage: node soak.mjs <baseUrl> [minutes=5]
import { guardInput, launch, signIn, streaming, viewports } from './pw.mjs'
const base = process.argv[2], minutes = +(process.argv[3] ?? 5)
const b = await launch()
const vp = viewports.phone
const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
await guardInput(ctx)
// the dev server acts on the real PC: a touch on an open menu (resolution, a window's «Chiudi») must not run. Read-only requests pass
const posts = []
await ctx.route('**/api/**', r => { const q = r.request(), u = new URL(q.url()).pathname; if (q.method() === 'GET' || u.startsWith('/api/auth/')) return r.continue(); posts.push(u); return r.fulfill({ json: {} }) })
const page = await ctx.newPage()
const errors = []
page.on('pageerror', e => errors.push(e.message))
await page.goto(base); await signIn(page, base)
await page.goto(base + '/desktop')
await streaming(page)
const cdp = await ctx.newCDPSession(page)
await cdp.send('Performance.enable')
const touch = (type, pts) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts.map(([x, y], id) => ({ x, y, id })) })
const pad = await page.locator('.surface').boundingBox()
const c = [pad.x + pad.width / 2, pad.y + pad.height / 2]
let lost = 0
const sample = async () => {
  const m = Object.fromEntries((await cdp.send('Performance.getMetrics')).metrics.map(x => [x.name, x.value]))
  const st = await page.locator('.stats').textContent().catch(() => '')
  if (await page.locator('.overlay').isVisible().catch(() => false)) lost++
  return { heapMB: +(m.JSHeapUsedSize / 1e6).toFixed(1), nodes: m.Nodes, listeners: m.JSEventListeners, state: st.trim() }
}
const first = await sample(); console.log('start', JSON.stringify(first))
const end = Date.now() + minutes * 60000
let n = 0, last = first
while (Date.now() < end) {
  n++
  await touch('touchStart', [c]); for (let i = 1; i <= 8; i++) await touch('touchMove', [[c[0] + Math.sin(n + i) * 40, c[1] + Math.cos(n + i) * 40]]); await touch('touchEnd', [])
  await touch('touchStart', [[c[0] - 30, c[1]], [c[0] + 30, c[1]]]); for (let i = 1; i <= 5; i++) await touch('touchMove', [[c[0] - 30, c[1] - i * 12], [c[0] + 30, c[1] - i * 12]]); await touch('touchEnd', [])
  if (n % 10 === 0) { await page.locator('.dock').getByRole('button', { name: 'Opzioni' }).click(); await page.waitForTimeout(400); await page.getByRole('button', { name: 'Fatto', exact: true }).click(); await page.locator('.panel').waitFor({ state: 'detached' }) }
  await page.waitForTimeout(400)
  if (n % 60 === 0) { last = await sample(); console.log(`${Math.round((Date.now() - end) / 60000 + minutes)} min`, JSON.stringify(last)) }
}
await cdp.send('HeapProfiler.collectGarbage').catch(() => {})
last = await sample()
console.log('end', JSON.stringify(last), 'gestures', n, 'overlay seen', lost, 'page errors', errors.length, 'actions blocked', posts.join(' ') || 0)
const ok = last.heapMB < first.heapMB * 2 + 10 && last.nodes < first.nodes * 1.5 + 200 && lost === 0 && !errors.length && last.state.includes('fps')
console.log(ok ? 'ALL OK' : 'CHECK')
await b.close()
process.exit(ok ? 0 : 1)
