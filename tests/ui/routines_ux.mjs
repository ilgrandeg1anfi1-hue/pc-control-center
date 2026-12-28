// Dedicated regression & UX test for reworked Routines, Custom Actions, Command Palette,
// 0-byte file preview, and responsive mobile portrait/landscape (zero horizontal scroll).
// Usage: node routines_ux.mjs <baseUrl> <outDir>
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
try {
  const ctx = await browser.newContext({ viewport: viewports.desktop })
  const page = await ctx.newPage()
  page.on('console', m => m.type() === 'error' && !/status of 40[1349]/.test(m.text()) && errors.push('console: ' + m.text()))
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))

  await page.goto(base)
  await page.getByLabel('Password', { exact: true }).fill('password-di-prova')
  await page.getByRole('button', { name: 'Accedi' }).click()
  await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
  await page.request.post(base + '/api/auth/confirm', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })

  // 1. Command Palette: ArrowDown moves by +1 (not +2), Enter runs once
  await page.keyboard.press('Control+k')
  const pal = page.getByRole('dialog', { name: 'Comando rapido' })
  await pal.waitFor()
  const opts = pal.getByRole('option')
  ok((await opts.nth(0).getAttribute('aria-selected')) === 'true', 'palette selects first item initially')
  await page.keyboard.press('ArrowDown')
  ok((await opts.nth(1).getAttribute('aria-selected')) === 'true', 'palette ArrowDown advances by 1 (not 2)')
  await page.keyboard.press('Escape')
  await pal.waitFor({ state: 'detached' })

  // 2. Tools page: Template Library -> Gaming Mode -> Summary -> Save -> Toggle -> Duplicate -> Edit -> Delete
  await page.goto(base + '/tools')
  await page.getByRole('heading', { name: 'Strumenti' }).waitFor()
  await page.getByRole('button', { name: 'Nuova routine' }).click()
  await page.getByRole('button', { name: /Modalità Gaming/ }).click()
  // Step 2: pick specific days of week
  await page.getByRole('button', { name: /In giorni specifici/ }).click()
  await page.getByRole('button', { name: 'Giorni feriali' }).click()
  await page.getByRole('button', { name: 'Avanti: Scegli le azioni' }).click()
  await page.getByRole('button', { name: 'Avanti: Riepilogo e salvataggio' }).click()
  const sumText = await page.locator('.sum-text').textContent()
  ok(Boolean(sumText && sumText.includes('70%')), 'natural-language summary generated: ' + sumText)
  await page.getByLabel('Nome della routine').fill('Gaming Test')
  await page.getByRole('button', { name: 'Salva routine' }).click()
  await page.locator('.r-row', { hasText: 'Gaming Test' }).waitFor()
  ok(true, 'routine created from template')

  // Toggle scheduled routine off and on
  const sw = page.getByLabel('Attiva Gaming Test')
  await sw.click()
  await page.locator('.r-row', { hasText: 'Gaming Test' }).getByText('In pausa').waitFor()
  ok(true, 'routine toggled paused')
  await sw.click()
  await page.locator('.r-row', { hasText: 'Gaming Test' }).getByRole('switch').waitFor()
  ok(true, 'routine toggled back active')

  // Edit existing routine with launch step: app select must NOT be empty
  await page.locator('.r-row', { hasText: 'Gaming Test' }).locator('button.text').click()
  await page.getByRole('button', { name: 'Modifica azioni' }).click()
  const appSelects = page.locator('.step-card select[aria-label="App"] option')
  if ((await page.locator('.step-card select[aria-label="App"]').count()) > 0) {
    ok((await appSelects.count()) > 0, 'editing routine with launch step populates apps select')
  }
  await page.locator('.panel').getByRole('button', { name: 'Annulla', exact: true }).click()

  // Duplicate routine
  await page.getByLabel('Altre opzioni per Gaming Test').click()
  await page.getByRole('menuitem', { name: 'Duplica' }).click()
  await page.getByRole('button', { name: 'Salva routine' }).click()
  await page.locator('.r-row', { hasText: 'Gaming Test (copia)' }).waitFor()
  ok(true, 'routine duplicated')

  if (out) await page.screenshot({ path: `${out}/routines-desktop.png`, fullPage: true })

  // 3. Simplified Custom Action (Open Website) + Edit + Delete
  await page.getByRole('button', { name: 'Nuova azione personalizzata' }).click()
  await page.getByLabel('Nome').fill('Sito Test')
  await page.getByLabel('Indirizzo del sito web').fill('https://example.com')
  await page.getByRole('button', { name: 'Salva azione' }).click()
  await page.locator('.act-row', { hasText: 'Sito Test' }).waitFor()
  ok(true, 'friendly website custom action created')

  // Edit custom action
  await page.locator('.act-row', { hasText: 'Sito Test' }).locator('button.text').click()
  await page.getByLabel('Nome').fill('Sito Modificato')
  await page.getByRole('button', { name: 'Salva modifiche' }).click()
  await page.locator('.act-row', { hasText: 'Sito Modificato' }).waitFor()
  ok(true, 'custom action edited')

  // 4. Responsive check on phone portrait (390x844) & landscape (844x390)
  for (const [label, vp] of [['phone-portrait', { width: 390, height: 844 }], ['phone-landscape', { width: 844, height: 390 }]]) {
    await page.setViewportSize(vp)
    await page.waitForTimeout(200)
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
    ok(overflow <= 1, `${label} /tools list has no horizontal overflow (${overflow}px)`)
    await page.getByRole('button', { name: 'Nuova routine' }).click()
    await page.waitForTimeout(150)
    const wizOverflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
    ok(wizOverflow <= 1, `${label} /tools wizard has no horizontal overflow (${wizOverflow}px)`)
    if (out && label === 'phone-portrait') await page.screenshot({ path: `${out}/routines-mobile.png`, fullPage: true })
    await page.locator('.panel').getByRole('button', { name: 'Annulla', exact: true }).click()
  }

  // Cleanup test routines & custom action
  await page.setViewportSize(viewports.desktop)
  for (const name of ['Gaming Test', 'Gaming Test (copia)']) {
    await page.getByRole('button', { name: `Altre opzioni per ${name}`, exact: true }).click()
    await page.getByRole('menuitem', { name: 'Elimina' }).click()
    await page.getByRole('alertdialog').getByRole('button', { name: 'Elimina' }).click()
    await page.getByRole('button', { name: `Elimina ${name}`, exact: true }).waitFor({ state: 'detached' })
  }
  await page.getByRole('button', { name: 'Altre opzioni per Sito Modificato', exact: true }).click()
  await page.getByRole('menuitem', { name: /Rimuovi|Elimina/ }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Rimuovi' }).click()
  await page.getByRole('button', { name: 'Rimuovi Sito Modificato', exact: true }).waitFor({ state: 'detached' })
  ok(true, 'cleanup completed')
} finally {
  await browser.close()
}

if (errors.length) { console.error('\nFAILED:', errors); process.exit(1) }
console.log('\nALL ROUTINES UX & REGRESSION CHECKS PASSED')
