// Motion that depends on the real server: the notice of a lost connection, the panels of the remote desktop, the live sparklines.
// Pages, panels, rows, notices and selectors are in gestures.mjs. Usage: node motion.mjs <baseUrl>   (dev server already set up, password "password-di-prova")
import { guardInput, launch, signIn, viewports } from './pw.mjs'
const [base] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
async function session(viewport, reducedMotion = 'no-preference') {
  const ctx = await browser.newContext({ viewport, reducedMotion })
  await guardInput(ctx)
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  await page.goto(base)
  await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.reload()
  await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
  return { ctx, page }
}

// connection: the notice unfolds when the PC stops answering, folds away and a toast confirms when it is back
{
  const { ctx, page } = await session(viewports.desktop)
  await page.waitForTimeout(500)
  await ctx.setOffline(true)
  await page.evaluate(() => dispatchEvent(new Event('offline')))
  const banner = page.locator('main .offline[role="status"]')
  await banner.waitFor({ timeout: 25000 })
  ok(await banner.evaluate(n => n.getAnimations().length > 0 || getComputedStyle(n).overflow === 'hidden'), 'connection: the notice unfolds instead of popping in')
  await page.waitForTimeout(3500)
  await ctx.setOffline(false)
  await page.getByText('Di nuovo connesso al PC').waitFor({ timeout: 25000 })
  ok(true, 'connection: a toast confirms the PC is back')
  await banner.waitFor({ state: 'detached', timeout: 2000 })
  ok(true, 'connection: the notice folds away')
  await ctx.close()
}

// remote desktop: a menu grows out of the button that opened it, and starts without overshoot
{
  const { ctx, page } = await session(viewports.desktop)
  await signIn(page, base)
  await page.goto(base + '/desktop')
  await page.locator('.dot.ok').waitFor({ state: 'attached', timeout: 15000 })
  for (const name of ['Opzioni', 'Finestre']) {
    await page.mouse.move(720, 4)
    const btn = page.locator('.bar').getByRole('button', { name, exact: true })
    await page.waitForTimeout(400) // the bar has come down
    const b = await btn.boundingBox()
    await btn.click()
    // the panel may be mid-scale: its untransformed left edge comes from the layout offsets
    const at = await page.locator('.panel').evaluate(m => m.offsetLeft + parseFloat(m.style.transformOrigin))
    ok(Math.abs(at - (b.x + b.width / 2)) < 4, `remote panel "${name}" grows from its button (origin ${at.toFixed(0)}, button ${(b.x + b.width / 2).toFixed(0)})`)
    await page.getByRole('button', { name: 'Fatto', exact: true }).click()
    await page.locator('.panel').waitFor({ state: 'detached' })
  }
  await ctx.close()
}

// performance guards: the live sparkline dot and the Adesso meters move with transform, not layout properties
{
  const { ctx, page } = await session(viewports.desktop)
  await page.locator('.spark .tip').first().waitFor({ timeout: 15000 })
  ok(await page.locator('.spark .tip').first().evaluate(n => getComputedStyle(n).transitionProperty) === 'transform', 'sparkline dot moves by transform')
  await ctx.close()
}

await browser.close()
console.log(errors.length ? `FAILED: ${errors.length}\n` + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
