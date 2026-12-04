// Visual tour: every page × 4 formats × 2 themes. Saves screenshots for review and fails on console, page or 5xx errors.
// Usage: node tour.mjs <baseUrl> <outDir> [pages, e.g. dashboard,settings] [format]   (password "password-di-prova")
import { launch, viewports } from './pw.mjs'
const [base, out, only, fmtOnly] = process.argv.slice(2)
const pages = ['/', '/monitor', '/desktop', '/apps', '/files', '/ai', '/tools', '/power', '/notifications', '/settings', '/more', '/now']
const errors = []

const browser = await launch()
for (const [fmt, vp] of Object.entries(viewports)) {
  if (fmtOnly && fmt !== fmtOnly) continue
  for (const theme of ['dark', 'light']) {
    const ctx = await browser.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: vp.isMobile, hasTouch: vp.hasTouch, deviceScaleFactor: 2 })
    await ctx.addInitScript(t => localStorage.setItem('theme', t), theme)
    const page = await ctx.newPage()
    page.on('console', m => m.type() === 'error' && errors.push(`${fmt}/${theme} console: ${m.text()}`))
    page.on('pageerror', e => errors.push(`${fmt}/${theme} pageerror: ${e.message}`))
    page.on('response', r => r.status() >= 500 && errors.push(`${fmt}/${theme} ${r.status()} ${r.url()}`))
    await page.goto(base)
    await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
    await page.reload()
    await page.locator('.shell').waitFor()
    for (const p of pages) {
      const name = p === '/' ? 'dashboard' : p.slice(1)
      if (only && !only.split(',').includes(name)) continue
      await page.evaluate(p => { history.pushState(null, '', p); dispatchEvent(new PopStateEvent('popstate')) }, p)
      await page.waitForTimeout(p === '/desktop' ? 2500 : 1200)
      await page.screenshot({ path: `${out}/tour-${fmt}-${theme}_${name}.png` })
    }
    await ctx.close()
  }
}
await browser.close()
for (const e of errors) console.log('FAIL', e)
console.log(errors.length ? `\n${errors.length} errors` : 'ALL OK')
process.exit(errors.length ? 1 : 0)
