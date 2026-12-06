// Phase 6 UI check: Tools (no real cleanup or scan; a harmless custom action is added, run and removed) and AI page
// (web terminal with cmd; the Claude form is only opened, no session is started).
// Usage: node agents.mjs <baseUrl> <outDir> (password: password-di-prova). Screenshots may show real paths: delete after review.
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
const ctx = await browser.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
page.on('console', m => m.type() === 'error' && !/status of 40[1349]/.test(m.text()) && errors.push('console: ' + m.text()))
page.on('pageerror', e => errors.push('pageerror: ' + e.message))

await page.goto(base)
await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
await page.getByRole('button', { name: 'Accedi' }).click()
await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
await page.request.post(base + '/api/auth/confirm', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })

// ---- Tools
await page.goto(base + '/tools')
await page.getByRole('heading', { name: 'Strumenti' }).waitFor()
await page.locator('.row.clean .amount b').first().filter({ hasNotText: 'Calcolo' }).waitFor({ timeout: 60000 })
ok((await page.locator('.row.clean').count()) >= 3, 'cleanup targets shown')
await page.locator('.row.clean').getByRole('button', { name: 'Pulisci' }).and(page.locator(':enabled')).first().click()
ok(await page.getByRole('alertdialog').getByText(/Verranno eliminati \d+ file/).isVisible(), 'cleanup confirm shows size')
await page.getByRole('alertdialog').getByRole('button', { name: 'Annulla' }).click()
await page.getByText('Microsoft Defender').waitFor({ timeout: 30000 })
ok(await page.getByRole('button', { name: 'Analisi rapida' }).isVisible(), 'defender scan offered')
ok(await page.getByText(/Driver \d/).first().isVisible(), 'GPU driver shown')

await page.getByRole('button', { name: "Aggiungi un'azione" }).click()
await page.getByLabel('Nome').fill('pcc-ui-test')
await page.getByLabel('Programma').fill('cmd.exe')
await page.getByLabel('Argomenti').fill('/c echo eco-{input}')
await page.getByRole('button', { name: 'Aggiungi', exact: true }).click()
await page.getByText('pcc-ui-test').waitFor()
page.once('dialog', d => d.accept('prova'))
await page.locator('.row', { hasText: 'pcc-ui-test' }).getByRole('button', { name: 'Esegui' }).click()
const sheet = page.getByRole('dialog', { name: 'pcc-ui-test' })
await sheet.getByText('eco-prova').waitFor({ timeout: 15000 })
await sheet.getByText('Completata').waitFor({ timeout: 15000 })
ok(true, 'custom action output streamed into the job sheet')
await page.screenshot({ path: `${out}/tools.png` })
await sheet.getByRole('button', { name: 'Chiudi' }).click()
await page.getByLabel('Rimuovi pcc-ui-test').click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Rimuovi' }).click()
await page.getByLabel('Rimuovi pcc-ui-test').waitFor({ state: 'detached' })
ok(true, 'custom action removed')

// routine with a harmless pause step: created, run, removed
await page.getByRole('button', { name: 'Nuova routine' }).click()
await page.getByLabel('Nome').fill('pcc-ui-routine')
await page.getByLabel('Aggiungi un passo').selectOption('wait')
await page.locator('.step input[type=number]').fill('1')
await page.getByRole('button', { name: 'Salva' }).click()
await page.getByText('pcc-ui-routine').waitFor()
await page.getByLabel('Esegui pcc-ui-routine').click()
const rs = page.getByRole('dialog', { name: 'Routine: pcc-ui-routine' })
await rs.waitFor()
// dev mode runs every job in one runner (scope "user"), so the sheet opened for a system job does not follow it: check the API
let routineDone = false
for (let i = 0; i < 20 && !routineDone; i++) {
  await page.waitForTimeout(500)
  const list = await (await page.request.get(base + '/api/jobs')).json()
  routineDone = list.some(j => j.title === 'Routine: pcc-ui-routine' && j.status === 'done')
}
ok(routineDone, 'routine created and run')
await rs.getByRole('button', { name: 'Chiudi' }).click()
await page.getByLabel('Elimina pcc-ui-routine').click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Elimina' }).click()
await page.getByLabel('Elimina pcc-ui-routine').waitFor({ state: 'detached' })
ok(true, 'routine removed')

// ---- AI: terminal
await page.goto(base + '/ai')
await page.getByRole('heading', { name: 'Agenti AI' }).waitFor()
await page.getByRole('button', { name: 'Terminale' }).click()
await page.getByLabel('Shell').selectOption('cmd')
await page.getByRole('button', { name: 'Apri' }).click()
await page.locator('.xterm-rows').getByText(/Microsoft Windows/).waitFor({ timeout: 15000 })
await page.locator('.xterm').click()
await page.keyboard.type('echo pcc-term-%USERNAME%-ok')
await page.keyboard.press('Enter')
await page.locator('.xterm-rows').getByText(/^pcc-term-.+-ok$/).waitFor({ timeout: 10000 })
ok(true, 'terminal runs commands')
await page.reload()
await page.locator('.xterm-rows').getByText(/^pcc-term-.+-ok$/).waitFor({ timeout: 10000 })
ok(true, 'terminal survives reload (replay)')
await page.screenshot({ path: `${out}/terminal.png` })
await page.getByRole('button', { name: 'Chiudi terminale' }).click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Chiudi' }).click()
await page.getByText(/Apri un terminale/).waitFor()
ok(true, 'terminal closed')

// ---- AI: agents (form only)
await page.getByRole('button', { name: 'Agenti' }).click()
await page.getByRole('button', { name: 'Nuova sessione' }).click()
ok(await page.getByLabel('Richiesta').isVisible(), 'new session form')
ok(!(await page.getByRole('button', { name: 'Avvia' }).isEnabled()), 'start disabled without a prompt')

// phone layout
await page.setViewportSize(viewports.phone)
await page.getByRole('button', { name: 'Terminale' }).click()
ok(await page.getByRole('button', { name: 'Apri' }).isVisible(), 'terminal toolbar fits the phone')
await page.screenshot({ path: `${out}/ai-phone.png` })

await browser.close()
console.log(errors.length ? `FAILED (${errors.length})\n` + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
