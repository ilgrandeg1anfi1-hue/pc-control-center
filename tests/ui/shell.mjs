// Phase 1 UI check: setup, login, navigation, password confirm, themes and layouts. Usage: node shell.mjs <baseUrl> <setupCode> <outDir>
import { launch, viewports } from './pw.mjs'
const [base, code, out] = process.argv.slice(2)
const pw = 'password-di-prova'
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
page.on('console', m => m.type() === 'error' && !/status of 40[13]/.test(m.text()) && errors.push('console: ' + m.text())) // 401/403 are expected here
page.on('pageerror', e => errors.push('pageerror: ' + e.message))

await page.goto(base)
await page.getByLabel('Codice di configurazione').waitFor()
await page.screenshot({ path: `${out}/setup-desktop.png` })
await page.getByLabel('Codice di configurazione').fill('WRONGCOD')
await page.getByLabel(/Nuova password/).fill(pw)
await page.getByLabel('Ripeti la password').fill(pw)
await page.getByRole('button', { name: 'Configura e accedi' }).click()
ok(await page.getByRole('alert').textContent() === 'Codice non valido', 'wrong setup code rejected')
await page.getByLabel('Codice di configurazione').fill(code)
await page.getByRole('button', { name: 'Configura e accedi' }).click()
await page.getByRole('heading', { name: 'Verifica in due passaggi' }).waitFor() // wizard ends on the optional 2FA
ok(true, 'setup completes and offers 2FA')
await page.getByRole('link', { name: 'Dashboard', exact: true }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor() // dashboard (title is the PC name)

await page.getByRole('link', { name: /^Notifiche/ }).click()
await page.getByText('Configurazione iniziale completata').waitFor()
ok(true, 'notification listed')

await page.getByRole('link', { name: 'Impostazioni', exact: true }).click()
await page.getByRole('link', { name: 'Password e sessione' }).click()
await page.getByLabel(/Disconnetti dopo minuti/).fill('45')
await page.keyboard.press('Tab')
await page.getByRole('heading', { name: 'Conferma con la password' }).waitFor()
ok(true, 'sensitive action asks for password')
await page.getByLabel('Password', { exact: true }).fill(pw)
await page.getByRole('button', { name: 'Conferma' }).click()
await page.getByText('Salvato').waitFor()
ok(true, 'confirm then retry succeeds')

for (const theme of ['dark', 'light']) {
  await page.evaluate(t => { localStorage.setItem('theme', t) }, theme)
  for (const [name, vp] of Object.entries(viewports)) {
    const c = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: vp.isMobile, hasTouch: vp.hasTouch, storageState: await ctx.storageState() })
    const p = await c.newPage()
    p.on('pageerror', e => errors.push('pageerror: ' + e.message))
    await p.goto(base + '/settings')
    await p.getByRole('heading', { name: 'Impostazioni' }).waitFor()
    await p.screenshot({ path: `${out}/settings-${name}-${theme}.png` })
    if (name === 'phone') {
      ok(await p.locator('nav.tabs').isVisible(), 'phone: tab bar visible')
      await p.getByRole('link', { name: 'Altro', exact: true }).click()
      await p.getByRole('heading', { name: 'Altro' }).waitFor()
      await p.screenshot({ path: `${out}/more-phone-${theme}.png` })
    }
    if (name === 'phoneLand') ok(await p.locator('nav.side').isVisible(), 'phone landscape: rail visible')
    await c.close()
  }
}

await page.goto(base + '/settings')
await page.getByRole('button', { name: 'Esci da questo dispositivo' }).click()
await page.getByLabel('Password', { exact: true }).waitFor()
ok(true, 'logout returns to login')
await page.getByLabel('Password', { exact: true }).fill('sbagliata!!')
await page.getByRole('button', { name: 'Accedi' }).click()
ok(await page.getByRole('alert').textContent() === 'Password errata', 'wrong password rejected')
await page.getByLabel('Password', { exact: true }).fill(pw)
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Impostazioni' }).waitFor()
ok(true, 'login works and keeps the current page')

await browser.close()
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
