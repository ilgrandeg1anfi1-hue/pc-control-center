// Full screen for the whole app: sidebar button, F11, Altro row on phones; leaving Adesso keeps a full screen the user chose.
// Usage: node fullscreen.mjs <baseUrl>   (password "password-di-prova")
import { launch, viewports } from './pw.mjs'
const [base] = process.argv.slice(2)
let fails = 0
const check = (ok, what) => { console.log(ok ? 'ok  ' : 'FAIL', what); if (!ok) fails++ }
const full = page => page.evaluate(() => !!document.fullscreenElement)
const until = async (page, want) => { for (let i = 0; i < 20 && (await full(page)) !== want; i++) await page.waitForTimeout(100); return (await full(page)) === want }

const browser = await launch()
for (const [name, vp] of [['desktop', viewports.desktop], ['phone', viewports.phone]]) {
  const ctx = await browser.newContext({ viewport: vp })
  const page = await ctx.newPage()
  page.on('pageerror', e => check(false, `${name}: page error ${e.message}`))
  await page.goto(base)
  await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.reload()
  await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()

  if (name === 'desktop') {
    await page.getByRole('button', { name: 'Schermo intero' }).click()
    check(await until(page, true), 'desktop: sidebar button enters full screen')
    check(await page.getByRole('button', { name: 'Esci da schermo intero' }).waitFor({ timeout: 3000 }).then(() => true, () => false), 'desktop: button label changes')
    await page.getByRole('link', { name: 'Adesso' }).first().click()
    await page.getByRole('link', { name: 'Dashboard' }).first().click()
    check(await until(page, true), 'desktop: leaving Adesso keeps the full screen the user chose')
    await page.getByRole('button', { name: 'Esci da schermo intero' }).click()
    check(await until(page, false), 'desktop: button leaves full screen')
    await page.keyboard.press('F11')
    check(await until(page, true), 'desktop: F11 enters full screen')
    await page.keyboard.press('F11')
    check(await until(page, false), 'desktop: F11 leaves full screen')
    // Adesso still turns on its own full screen and turns it off when left
    await page.getByRole('link', { name: 'Adesso' }).first().click()
    check(await until(page, true), 'desktop: Adesso opens in full screen')
    await page.getByRole('link', { name: 'Dashboard' }).first().click()
    check(await until(page, false), 'desktop: leaving Adesso ends its own full screen')
  } else {
    await page.getByRole('link', { name: 'Altro' }).click()
    await page.getByRole('button', { name: /^Schermo intero/ }).click()
    check(await until(page, true), 'phone: Altro row enters full screen')
    await page.getByRole('button', { name: /^Esci da schermo intero/ }).click()
    check(await until(page, false), 'phone: Altro row leaves full screen')
  }
  await ctx.close()
}
await browser.close()
console.log(fails ? `${fails} failed` : 'all ok')
process.exit(fails ? 1 : 0)
