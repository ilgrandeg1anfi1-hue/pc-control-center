// A quick second tap right after a page change must not be lost (View Transitions used to swallow it). Usage: node taps.mjs <baseUrl>
import { launch } from './pw.mjs'
const base = process.argv[2]
const b = await launch(); const ctx = await b.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true }); const page = await ctx.newPage()
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } }); await page.reload()
await page.locator('nav.tabs').waitFor()
let lost = 0
for (let i = 0; i < 10; i++) {
  await page.evaluate(() => { history.pushState(null, '', '/'); dispatchEvent(new PopStateEvent('popstate')) }); await page.waitForTimeout(700)
  const apps = await page.locator('nav.tabs a.tab[href="/apps"]').boundingBox(), files = await page.locator('nav.tabs a.tab[href="/files"]').boundingBox()
  await page.mouse.click(apps.x + apps.width / 2, apps.y + apps.height / 2)
  await page.waitForTimeout(120) // a quick second tap, as a person would do
  await page.mouse.click(files.x + files.width / 2, files.y + files.height / 2)
  await page.waitForTimeout(700)
  if (!page.url().endsWith('/files')) lost++
}
console.log(lost ? 'FAIL second tap lost ' + lost + ' of 10' : 'ok   second tap after a page change: 10 of 10 delivered')
await b.close()
process.exit(lost ? 1 : 0)
