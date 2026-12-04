// PC off → the interface still opens (service worker) → "Accendi" → waits → only the PC's real answer counts as on.
// Usage: node offline.mjs <baseUrl> "<command that stops the server>" "<command that starts it>"   (password "password-di-prova")
import { execSync } from 'node:child_process'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { launch, viewports } from './pw.mjs'
const [base, stopCmd, startCmd] = process.argv.slice(2)
// Git for Windows' launcher sets up its own PATH; the bare bash.exe a Windows process finds does not
const sh = c => execSync(c, { stdio: 'ignore', shell: process.platform === 'win32' ? 'C:/Program Files/Git/bin/bash.exe' : 'bash' })
let fails = 0
const check = (ok, what) => { console.log(ok ? 'ok  ' : 'FAIL', what); if (!ok) fails++ }

const browser = await launch()
const vp = viewports.phone
const ctx = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
const page = await ctx.newPage()
await page.goto(base)
await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.reload()
await page.locator('.shell').waitFor()
await page.evaluate(() => navigator.serviceWorker.ready)
await page.reload() // now controlled by the service worker, which caches what it serves
await page.locator('.shell').waitFor()
await page.waitForTimeout(1500)

// 1. PC off while the page is open: banner with "Accendi", then the guide
sh(stopCmd)
await page.locator('.offline button', { hasText: 'Accendi' }).waitFor({ timeout: 20000 }).then(() => check(true, 'open page: banner offers "Accendi"'), () => check(false, 'open page: banner offers "Accendi"'))

// 2. reopening the site with the PC off: the cached interface explains the state
await page.reload()
const off = page.getByText('Spento o non raggiungibile')
await off.waitFor({ timeout: 20000 }).then(() => check(true, 'reload while off: offline screen from the cache'), () => check(false, 'reload while off: offline screen from the cache'))
await page.screenshot({ path: join(tmpdir(), 'pcc-offline-1.png') })

// 3. guide, then waiting: never "on" while the server is down
await page.getByRole('button', { name: 'Accendi' }).click()
await page.getByRole('button', { name: 'Ho avviato il PC' }).click()
check(await page.getByText('In attesa del PC').isVisible(), 'waking: waiting state shown')
await page.waitForTimeout(8000)
check(!(await page.locator('.shell').count()) && await page.getByText('In attesa del PC').isVisible(), 'server down for 8 s: still waiting, nothing claims it is on')
await page.screenshot({ path: join(tmpdir(), 'pcc-offline-2.png') })

// 4. the PC answers: straight to the remote desktop
sh(startCmd)
await page.waitForURL(/\/desktop$/, { timeout: 30000 }).then(() => check(true, 'PC answers: remote desktop opens'), () => check(false, 'PC answers: remote desktop opens'))
await page.locator('.remote').waitFor({ timeout: 15000 }).then(() => check(true, 'remote desktop view shown'), () => check(false, 'remote desktop view shown'))

// 5. timeout: after 4 minutes without an answer, the likely causes (clock fast-forwarded)
sh(stopCmd)
await page.close()
const p2 = await ctx.newPage() // same context: same service worker cache
await p2.clock.install()
await p2.goto(base).catch(() => {})
await p2.getByText('Spento o non raggiungibile').waitFor({ timeout: 20000 }).catch(() => {})
if (await p2.getByRole('button', { name: 'Accendi' }).count()) {
  await p2.getByRole('button', { name: 'Accendi' }).click()
  await p2.getByRole('button', { name: 'Ho avviato il PC' }).click()
  await p2.clock.runFor('04:10')
  await p2.getByText('Il PC non ha risposto').waitFor({ timeout: 10000 }).then(() => check(true, 'after 4 min: failure with causes'), () => check(false, 'after 4 min: failure with causes'))
} else check(false, 'after 4 min: offline screen did not load')
sh(startCmd)

await browser.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
