// Phase 4 UI check (read-only: no power action, launch, close or uninstall is performed).
// Usage: node system.mjs <baseUrl> <outDir> (password: password-di-prova). Screenshots show real app names: delete after review.
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
page.on('console', m => m.type() === 'error' && !/status of 40[134]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))

await page.goto(base)
await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()

await page.goto(base + '/apps')
await page.getByRole('heading', { name: 'App', exact: true }).waitFor()
await page.waitForTimeout(1500)
const media = await page.locator('.media').count()
ok(media > 0, 'media card shown')
ok((await page.getByLabel(/Chiudi /).count()) > 0, 'open windows listed with close buttons')
await page.screenshot({ path: `${out}/apps-open.png` })

await page.getByRole('button', { name: 'Avvia' }).click()
await page.locator('.launch .app').first().waitFor({ timeout: 30000 })
ok((await page.locator('.launch .app').count()) > 20, 'start menu apps listed')
await page.waitForTimeout(1500)
ok(await page.locator('.launch img').first().evaluate(i => i.complete && i.naturalWidth > 0), 'app icon loaded')
await page.getByLabel('Cerca app').fill('edge')
ok((await page.locator('.launch .app').count()) >= 1, 'search filters start apps')
await page.screenshot({ path: `${out}/apps-start.png` })

await page.getByRole('button', { name: 'Installate' }).click()
await page.getByText(/\d+ app/).waitFor({ timeout: 30000 })
ok((await page.getByLabel(/Disinstalla /).count()) > 10, 'installed apps listed with uninstall')
await page.screenshot({ path: `${out}/apps-installed.png` })

await page.getByRole('button', { name: "All'avvio" }).click()
await page.locator('.badge').first().waitFor({ timeout: 30000 })
ok((await page.locator('.row .badge').count()) > 0, 'startup items listed')

await page.getByRole('button', { name: 'Aggiornamenti' }).click()
await page.getByRole('button', { name: 'Controlla aggiornamenti' }).click()
await page.getByRole('button', { name: 'Controlla di nuovo' }).waitFor({ timeout: 200000 })
ok((await page.getByRole('button', { name: 'Aggiorna', exact: true }).count()) + (await page.getByText('sono aggiornate').count()) > 0, 'winget updates listed')
await page.screenshot({ path: `${out}/apps-updates.png` })

await page.route('**/api/power', r => r.request().method() === 'POST' ? r.abort() : r.continue()) // whatever the page does, this PC stays on
await page.goto(base + '/power')
await page.getByRole('heading', { name: 'Alimentazione' }).waitFor()
for (const t of ['Spegni', 'Riavvia', 'Blocca']) ok(await page.getByRole('button', { name: t }).isVisible(), `power tile ${t}`)
await page.getByText(/[0-9A-F]{2}(:[0-9A-F]{2}){5}/).first().waitFor({ timeout: 30000 })
ok(true, 'MAC address shown for router WoL')
// the confirm dialog opens and is cancelled: nothing is sent
await page.getByRole('button', { name: 'Riavvia' }).click()
await page.getByRole('alertdialog').waitFor()
ok(await page.getByRole('alertdialog').getByText(/Riavvio/).first().isVisible(), 'restart asks for confirmation')
await page.getByRole('alertdialog').getByRole('button', { name: 'Annulla' }).click()
await page.screenshot({ path: `${out}/power.png`, fullPage: true })

const vp = viewports.phone
const c = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true, storageState: await ctx.storageState() })
for (const path of ['/apps', '/power', '/']) {
  const p = await c.newPage()
  p.on('pageerror', e => errors.push('pageerror: ' + e.message))
  await p.goto(base + path)
  await p.waitForTimeout(2500)
  ok(!(await p.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), `phone ${path}: no horizontal overflow`)
  await p.screenshot({ path: `${out}/phone${path.replace(/\//g, '-') || '-home'}.png`, fullPage: true })
  await p.close()
}

await browser.close()
console.log(errors.length ? `FAILED (${errors.length})\n` + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
