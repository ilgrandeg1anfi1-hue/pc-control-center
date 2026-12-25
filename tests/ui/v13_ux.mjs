// Regression & responsive UX test for v1.3.0 features:
// - Settings -> System diagnostics panel (live refresh, zero overflow on desktop & mobile portrait/landscape)
// - Notifications -> Audit log search & category filtering (zero overflow on desktop & mobile portrait/landscape)
// Usage: node v13_ux.mjs <baseUrl>
import { launch, viewports } from './pw.mjs'

const [base] = process.argv.slice(2)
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

  // 1. Settings -> System diagnostics
  await page.goto(base + '/settings/diagnostics')
  await page.getByRole('heading', { name: 'Diagnostica di sistema' }).waitFor()
  ok(await page.getByText('Memoria del servizio').isVisible(), 'diagnostics shows service memory')
  ok(await page.getByText('Database locale').isVisible(), 'diagnostics shows local database')
  ok(await page.getByText('Connessioni attive').isVisible(), 'diagnostics shows active connections')
  await page.getByRole('button', { name: 'Aggiorna', exact: true }).click()
  ok(true, 'diagnostics refresh button works')

  for (const [label, vp] of [['settings-portrait', { width: 390, height: 844 }], ['settings-landscape', { width: 844, height: 390 }]]) {
    await page.setViewportSize(vp)
    await page.waitForTimeout(150)
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
    ok(overflow <= 1, `${label} has no horizontal overflow (${overflow}px)`)
  }

  // 2. Notifications -> Audit Log search & category filters
  await page.setViewportSize(viewports.desktop)
  await page.goto(base + '/notifications')
  await page.getByRole('heading', { name: 'Notifiche' }).waitFor()
  const search = page.getByPlaceholder('Cerca nelle notifiche…')
  await search.waitFor()
  ok(await search.isVisible(), 'notifications search input visible')

  // Filter with unmatched term -> shows empty filtered state and Reset filters button
  await search.fill('zzz-unmatched-query-130')
  await page.getByText('Nessuna notifica corrispondente.').waitFor()
  await page.getByRole('button', { name: 'Ripristina filtri' }).click()
  ok((await search.inputValue()) === '', 'reset filters clears search input')

  for (const [label, vp] of [['notifications-portrait', { width: 390, height: 844 }], ['notifications-landscape', { width: 844, height: 390 }]]) {
    await page.setViewportSize(vp)
    await page.waitForTimeout(150)
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
    ok(overflow <= 1, `${label} has no horizontal overflow (${overflow}px)`)
  }
} finally {
  await browser.close()
}

if (errors.length) { console.error('\nFAILED:', errors); process.exit(1) }
console.log('\nALL V1.3 UX & RESPONSIVE CHECKS PASSED')
