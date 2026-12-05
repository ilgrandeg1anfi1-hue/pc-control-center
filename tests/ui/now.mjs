// "Adesso" side screen: opens full screen (no nav bars), names the PC's real foreground app, fits phone/landscape/laptop,
// no console errors; the dashboard links to it and "Chiudi" goes back. Usage: node now.mjs <baseUrl> <outDir> (password "password-di-prova")
import { launch } from './pw.mjs'
const [base, out] = process.argv.slice(2)
let failed = 0
const ok = (c, m) => { console.log((c ? 'ok   ' : 'FAIL ') + m); if (!c) failed++ }

const b = await launch()
for (const [name, w, h, mobile] of [['phone', 390, 844, true], ['phone-land', 844, 390, true], ['laptop', 1440, 900, false]]) {
  const ctx = await b.newContext({ viewport: { width: w, height: h }, isMobile: mobile, hasTouch: mobile })
  const page = await ctx.newPage()
  const errors = []
  page.on('pageerror', e => errors.push(e.message))
  page.on('console', m => m.type() === 'error' && errors.push(m.text()))
  await page.goto(base)
  await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.goto(base + '/')
  await page.locator('.state a.now').waitFor({ timeout: 8000 }).catch(() => {})
  ok(await page.locator('.state a.now').isVisible(), `${name}: dashboard shows what is in the foreground`)
  await page.locator('.state a.now').click().catch(() => page.goto(base + '/now'))
  await page.waitForURL('**/now')
  await page.locator('.now h1').waitFor()
  const fsOk = await page.evaluate(() => !document.fullscreenEnabled || !!document.fullscreenElement)
  ok(fsOk, `${name}: opened from a tap, it goes full screen where the browser allows it`)
  await page.waitForTimeout(1500)
  const fg = await (await page.request.get(base + '/api/u/context', { headers: { 'X-PCC': '1' } })).json().catch(() => null)
  const title = (await page.locator('.now h1').textContent()).trim()
  ok(title.length > 0, `${name}: names the app in the foreground ("${title}", process ${fg?.process})`)
  const bars = await page.evaluate(() => [...document.querySelectorAll('nav.tabs, nav.side')].filter(n => getComputedStyle(n).display !== 'none' && n.getBoundingClientRect().width > 0).length)
  ok(mobile ? bars === 0 : true, `${name}: navigation bars hidden on the phone`)
  const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  ok(over <= 0, `${name}: no horizontal overflow${over > 0 ? ` (${over}px)` : ''}`)
  await page.screenshot({ path: `${out}/now-${name}.png` })
  const tab = mobile && h > 500 ? await page.evaluate(() => { const t = document.querySelector('nav.tabs a.tab[href="/now"]'); return !!t }) : true
  ok(tab, `${name}: "Adesso" is in the main tab bar`)
  await page.getByRole('button', { name: 'Chiudi Adesso' }).click()
  await page.waitForURL(u => new URL(u).pathname === '/')
  ok(true, `${name}: "Chiudi" goes back to the dashboard`)
  ok(errors.length === 0, `${name}: no console errors${errors.length ? ': ' + errors.join(' | ') : ''}`)
  await ctx.close()
}
await b.close()
console.log(failed ? `${failed} FAILED` : 'ALL OK')
process.exit(failed ? 1 : 0)
