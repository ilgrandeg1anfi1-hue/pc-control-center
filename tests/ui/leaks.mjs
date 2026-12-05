// Per page: console errors, page errors and API requests in 10 s of idle; then a soak of in-app page changes comparing
// JS heap, DOM nodes and event listeners after a forced GC (CDP). Read-only (Strumenti and Desktop are left out: one scans
// the disk for cleanup on every visit, the other streams the screen). Usage: node leaks.mjs <baseUrl> [rounds=200]
import { launch, viewports } from './pw.mjs'
const [base, roundsArg] = process.argv.slice(2)
const rounds = +(roundsArg ?? 200)
let failed = 0
const ok = (c, m) => { console.log((c ? 'ok   ' : 'FAIL ') + m); if (!c) failed++ }

const b = await launch()
const ctx = await b.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
const errors = []
page.on('pageerror', e => errors.push(`${page.url()}: ${e.message}`))
page.on('console', m => m.type() === 'error' && errors.push(`${page.url()}: ${m.text()}`))
const reqs = new Map()
page.on('request', r => { const u = new URL(r.url()); if (u.pathname.startsWith('/api/')) reqs.set(u.pathname, (reqs.get(u.pathname) ?? 0) + 1) })
await page.goto(base)
await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/')
await page.locator('.shell').waitFor()

const pages = [['Dashboard', '/'], ['Monitor', '/monitor/cpu'], ['App', '/apps'], ['File', '/files'], ['Agenti AI', '/ai'], ['Alimentazione', '/power'], ['Notifiche', '/notifications'], ['Impostazioni', '/settings']]
for (const [name, path] of pages) {
  await page.goto(base + path)
  await page.locator('.shell').waitFor()
  await page.waitForTimeout(1500)
  reqs.clear()
  await page.waitForTimeout(10000)
  console.log(`info ${name}: ${[...reqs].map(([k, v]) => `${k}×${v}`).join(', ') || 'no requests'} in 10 s idle`)
}
ok(errors.length === 0, `no console or page errors${errors.length ? ':\n  ' + errors.join('\n  ') : ''}`)

// soak: page changes through the sidebar, as a user does (no reloads)
const cdp = await ctx.newCDPSession(page)
await cdp.send('Performance.enable')
const sample = async () => {
  await cdp.send('HeapProfiler.collectGarbage')
  const m = Object.fromEntries((await cdp.send('Performance.getMetrics')).metrics.map(x => [x.name, x.value]))
  return { heap: m.JSHeapUsedSize / 1048576, nodes: m.Nodes, listeners: m.JSEventListeners }
}
// Monitor has no sidebar entry: it opens from the dashboard's CPU tile, which comes right before it
const nav = ['Dashboard', 'Monitor', 'App', 'File', 'Agenti AI', 'Alimentazione', 'Notifiche', 'Impostazioni']
const link = name => name === 'Monitor' ? page.locator('a.tile[href="/monitor/cpu"]') : page.locator('nav.side').getByRole('link', { name, exact: true })
const visit = async i => { await link(nav[i % nav.length]).click(); await page.waitForTimeout(120) }
for (let i = 0; i < 24; i++) await visit(i) // warm up: chunks, caches, first renders
await page.waitForTimeout(1500)
const first = await sample()
for (let i = 0; i < rounds; i++) await visit(i)
await page.waitForTimeout(1500)
const last = await sample()
const f = (s) => `heap ${s.heap.toFixed(1)} MB, ${s.nodes} nodes, ${s.listeners} listeners`
console.log(`info after warm-up: ${f(first)}`)
console.log(`info after ${rounds} page changes: ${f(last)}`)
ok(last.heap - first.heap < 3, `heap does not grow with page changes (${(last.heap - first.heap).toFixed(2)} MB)`)
ok(last.listeners - first.listeners < 50, `event listeners do not pile up (${last.listeners - first.listeners})`)
await b.close()
console.log(failed ? `${failed} FAILED` : 'ALL OK')
process.exit(failed ? 1 : 0)
