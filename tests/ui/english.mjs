// The interface in English: every page, its tabs and segmented choices, desktop and phone, signed in and out. Fails on any
// visible text, aria-label, title or placeholder that reads as Italian. Text that comes from Windows itself (app names,
// notifications, file names, the PC's own language) is not the interface: it is listed as a warning, not a failure.
// Usage: node english.mjs <baseUrl>   (password "password-di-prova")
import { guardInput, launch, viewports } from './pw.mjs'
process.env.PCC_LANG = 'en'
const [base] = process.argv.slice(2)
const pages = ['/', '/monitor', '/desktop', '/apps', '/files', '/ai', '/tools', '/power', '/notifications', '/settings', '/more', '/now', '/devices', '/webcam']
const italian = /[àèéìòù]|\b(il|lo|gli|della|delle|degli|nella|sul|sulla|alla|dal|dalla|non|per|con|una|sono|questo|già|più|nessun[oa]?|errore|impossibile|chiudi|annulla|salva|apri|esci|accesso|riprova|attendi|impostazioni|aggiorna|cerca|avvia|spegni|riavvia)\b/i
const failures = [], warnings = []

// texts of the interface: the page's text nodes and labelling attributes, minus regions that show the PC's own data
const collect = () => {
  const skip = el => el.closest('pre, code, .mono, .xterm, .note, .win, .ellipsis, .media .title, .media .line, input, textarea')
  const out = []
  const w = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
  for (let n; (n = w.nextNode());) { const s = n.textContent.trim(); if (s && !skip(n.parentElement) && n.parentElement.checkVisibility?.()) out.push(s) }
  for (const el of document.querySelectorAll('[aria-label], [title], [placeholder]'))
    for (const a of ['aria-label', 'title', 'placeholder']) { const s = el.getAttribute(a); if (s) out.push(s) }
  const data = []
  for (const el of document.querySelectorAll('.note, .win, .ellipsis, .media .title, .media .line')) { const s = el.textContent.trim(); if (s) data.push(s) }
  return { out, data }
}

const browser = await launch()
for (const fmt of ['desktop', 'phone']) {
  const vp = viewports[fmt]
  const ctx = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: vp.isMobile, hasTouch: vp.hasTouch })
  await guardInput(ctx)
  const page = await ctx.newPage()
  page.on('pageerror', e => failures.push(`${fmt} pageerror: ${e.message}`))
  // names of the PC's apps, as Windows gives them in its own language: data, wherever they are shown
  let apps = [], titles = []
  const pcData = s => titles.some(n => s.includes(n)) || apps.some(n => s === n || s.endsWith(' ' + n) || s.startsWith(n + ' '))
  const check = async where => {
    const { out, data } = await page.evaluate(collect)
    for (const s of new Set(out)) if (italian.test(s)) (pcData(s) ? warnings : failures).push(`${fmt} ${where}${pcData(s) ? ' (PC data)' : ''}: ${s.slice(0, 100)}`)
    for (const s of new Set(data)) if (italian.test(s)) warnings.push(`${fmt} ${where} (PC data): ${s.slice(0, 80)}`)
  }
  await page.goto(base)
  await page.waitForTimeout(800)
  await check('sign-in')
  await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.reload()
  await page.locator('.shell').waitFor()
  for (const u of ['/api/u/apps/start', '/api/u/apps']) apps.push(...(await (await page.request.get(base + u, { headers: { 'X-PCC': '1' } })).json()).map(a => a.name ?? a.Name).filter(Boolean))
  titles = (await (await page.request.get(base + '/api/u/windows', { headers: { 'X-PCC': '1' } })).json()).map(w => w.title.replace(/^[^\p{L}\p{N}]+/u, '')).filter(Boolean) // without the sign a terminal keeps changing
  for (const p of pages) {
    await page.evaluate(p => { history.pushState(null, '', p); dispatchEvent(new PopStateEvent('popstate')) }, p)
    await page.waitForTimeout(p === '/desktop' ? 2500 : 1200)
    await check(p)
    // every tab / segmented choice of the page, one at a time (the ones that only change what is shown)
    const tabs = await page.locator('[role=tablist] button, .tabs button').all()
    for (const [i, tab] of tabs.entries()) {
      if (!(await tab.isVisible().catch(() => false))) continue
      await tab.click().catch(() => {})
      await page.waitForTimeout(700)
      await check(`${p} tab ${i}`)
    }
  }
  await ctx.close()
}
await browser.close()
for (const w of [...new Set(warnings)]) console.log('warn', w)
if (failures.length) { for (const f of [...new Set(failures)]) console.log('FAIL', f); process.exit(1) }
console.log('ok   english: every page in English')
