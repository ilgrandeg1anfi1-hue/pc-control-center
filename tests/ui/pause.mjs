// Pause from the dashboard: the PC stops sending metrics, the UI says so on every page, "Riprendi" brings everything back.
// Usage: node pause.mjs <baseUrl> <outDir>   (password "password-di-prova"). Leaves the service active.
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
let fails = 0
const check = (ok, what) => { console.log(ok ? 'ok  ' : 'FAIL', what); if (!ok) fails++ }

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.phone })
const page = await ctx.newPage()
let metrics = 0, sockets = new Set(), frames = 0
page.on('websocket', ws => { if (!ws.url().includes('/ws')) return; sockets.add(ws); ws.on('close', () => sockets.delete(ws)); ws.on('framereceived', () => frames++) })
page.on('websocket', ws => ws.url().endsWith('/ws') && ws.on('framereceived', f => { if (String(f.payload).startsWith('{"type":"metrics"')) metrics++ }))
await page.goto(base)
await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.reload()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()

await page.getByRole('button', { name: 'Metti in pausa' }).click()
await page.waitForTimeout(700) // the page ignores a second quick tap for 600 ms (Dashboard.svelte)
await page.getByRole('button', { name: '15 min' }).click()
await page.getByRole('heading', { name: 'In pausa', exact: true }).waitFor()
check(await page.getByText(/Riprende da solo alle \d{2}:\d{2}/).isVisible(), 'paused: auto-resume time shown')
check(!(await page.locator('.tile').count()), 'paused: no stale metric tiles')
await page.waitForTimeout(1500)
frames = 0
let requests = 0
page.on('request', () => requests++)
await page.waitForTimeout(12000)
check(frames === 0 && requests === 0, `paused: 12 s of complete silence (${frames} frames, ${requests} requests)`)
check(sockets.size === 1 && [...sockets][0].url().includes('idle=1'), `paused: one silent socket (${[...sockets].map(s => s.url())})`)
check(!(await page.locator('.offline:not(.paused)').count()), 'paused: the PC is not reported offline')
await page.screenshot({ path: `${out}/pause-dashboard.png` })

await page.getByRole('link', { name: 'Altro' }).click()
await page.getByRole('link', { name: /Notifiche/ }).click()
check(await page.getByText(/PC in pausa/).isVisible(), 'paused: banner on other pages')

// a second device sees the same state (it comes from the PC, not from this browser)
const other = await ctx.newPage()
await other.goto(base)
await other.getByRole('heading', { name: 'In pausa', exact: true }).waitFor({ timeout: 10000 }).then(() => check(true, 'paused: same state on another tab'), () => check(false, 'paused: same state on another tab'))
await other.close()

await page.getByRole('button', { name: 'Riprendi' }).click()
await page.getByText(/PC in pausa/).waitFor({ state: 'detached', timeout: 5000 }).then(() => check(true, 'resumed: banner gone'), () => check(false, 'resumed: banner gone'))
await page.getByRole('link', { name: 'Dashboard' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
metrics = 0
await page.waitForTimeout(4000)
check(metrics >= 2, `resumed: metrics flowing again (${metrics} in 4 s)`)
check(sockets.size === 1 && ![...sockets][0].url().includes('idle'), `resumed: one normal socket (${[...sockets].map(s => s.url())})`)
await page.locator('.tile').first().waitFor().then(() => check(true, 'resumed: metric tiles back'), () => check(false, 'resumed: metric tiles back'))

await browser.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
