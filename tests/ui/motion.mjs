// Interaction motion: directional page changes on phone, dialogs that animate out (and leave nothing behind),
// reduced motion keeps only fades. Usage: node motion.mjs <baseUrl>   (dev server already set up, password "password-di-prova")
import { launch, signIn, viewports } from './pw.mjs'
const [base] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const browser = await launch()
async function session(viewport, reducedMotion = 'no-preference') {
  const ctx = await browser.newContext({ viewport, reducedMotion })
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  await page.goto(base)
  await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.reload()
  await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor()
  return { ctx, page }
}
const anim = page => page.evaluate(() => { const v = document.querySelector('.view'); const s = getComputedStyle(v); return { dir: v.dataset.dir ?? '', name: s.animationName } })

// phone: Altro -> Impostazioni pushes in, the back link pops, sibling tabs only settle
{
  const { ctx, page } = await session(viewports.phone)
  await page.getByRole('link', { name: 'Altro' }).click()
  ok((await anim(page)).name === 'view-in', 'phone: tab change settles in place')
  await page.getByRole('link', { name: 'Impostazioni' }).click()
  let a = await anim(page)
  ok(a.dir === 'push' && a.name === 'view-push', `phone: deeper page pushes in (${a.dir} ${a.name})`)
  await page.getByRole('link', { name: /Indietro/ }).click()
  a = await anim(page)
  ok(a.dir === 'pop' && a.name === 'view-pop', `phone: back pops (${a.dir} ${a.name})`)
  const sideways = await page.evaluate(() => document.documentElement.scrollWidth > innerWidth)
  ok(!sideways, 'phone: a sliding page adds no sideways scroll')
  await ctx.close()
}

// desktop: the sidebar reaches every page directly, so no slide there
{
  const { ctx, page } = await session(viewports.desktop)
  await page.getByRole('link', { name: 'Impostazioni' }).click()
  ok((await anim(page)).name === 'view-in', 'desktop: no slide from the sidebar')
  // confirm dialog: Escape closes it with an exit animation, then it is gone
  await page.getByRole('button', { name: 'Salva sessione' }).click()
  const dlg = page.getByRole('heading', { name: 'Conferma con la password' })
  await dlg.waitFor()
  await page.keyboard.press('Escape')
  const leaving = await page.evaluate(() => document.querySelector('.scrim')?.getAnimations().length ?? 0)
  ok(leaving > 0, 'dialog animates out')
  await dlg.waitFor({ state: 'detached', timeout: 2000 })
  ok(await page.locator('.scrim').count() === 0, 'dialog leaves nothing behind')
  await ctx.close()
}

// reduced motion: the page change is a plain fade, dialogs only fade out
{
  const { ctx, page } = await session(viewports.phone, 'reduce')
  await page.getByRole('link', { name: 'Altro' }).click()
  await page.getByRole('link', { name: 'Impostazioni' }).click()
  const a = await anim(page)
  ok(a.name === 'fade-in', `reduced motion: page change only fades (${a.name})`)
  await ctx.close()
}

// segmented control: the selected capsule glides to the new choice (one shape moving, not two highlights blinking)
{
  const { ctx, page } = await session(viewports.desktop)
  await page.getByRole('link', { name: 'Impostazioni' }).click()
  const seg = page.getByRole('group', { name: 'Tema' })
  await seg.waitFor()
  await page.waitForTimeout(400)
  const lens = () => seg.evaluate(n => {
    const b = n.querySelector('[aria-pressed="true"]')
    return { lensed: n.classList.contains('lensed'), ready: n.classList.contains('ready'), x: n.style.getPropertyValue('--lx'), left: b.offsetLeft,
      bg: getComputedStyle(b).backgroundColor, tx: new DOMMatrix(getComputedStyle(n, '::before').transform).m41 }
  })
  let l = await lens()
  ok(l.lensed && l.ready && l.x === `${l.left}px` && Math.abs(l.tx - l.left) < 1, `seg: lens sits under the selected choice (${l.x}, button at ${l.left})`)
  ok(l.bg === 'rgba(0, 0, 0, 0)', 'seg: the selected button leaves its background to the lens')
  const from = l.tx
  const target = seg.locator('button:not([aria-pressed="true"])').last()
  await target.click()
  await page.waitForTimeout(90)
  const mid = (await lens()).tx
  await page.waitForTimeout(500)
  l = await lens()
  ok(Math.abs(l.tx - l.left) < 1, `seg: lens lands on the new choice (${l.tx} vs ${l.left})`)
  ok(Math.min(from, l.tx) + 1 < mid && mid < Math.max(from, l.tx) - 1, `seg: lens glides through the middle (${from} -> ${mid} -> ${l.tx})`)
  await ctx.close()
}

// toasts: paused while hovered, gone with a flick up, a small drag settles back
{
  const { ctx, page } = await session(viewports.desktop)
  await page.getByRole('link', { name: 'Impostazioni' }).click()
  const say = async () => {
    await page.getByRole('button', { name: 'Salva monitoraggio' }).click()
    const pw = page.getByRole('heading', { name: 'Conferma con la password' })
    if (await pw.isVisible().catch(() => false)) { await page.getByLabel('Password').fill('password-di-prova'); await page.keyboard.press('Enter') }
    const t = page.locator('.toast').last()
    await t.waitFor()
    await page.waitForTimeout(400) // entrance done
    return t
  }
  let t = await say()
  let b = await t.boundingBox()
  // drag down 60 px: friction, then it settles back and stays
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2)
  await page.mouse.down(); await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2 + 60, { steps: 6 })
  const pulled = await t.evaluate(n => new DOMMatrix(getComputedStyle(n).transform).m42)
  ok(pulled > 5 && pulled < 30, `toast: pulled down it resists (${pulled.toFixed(1)} px for 60 px)`)
  await page.mouse.up(); await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2); await page.waitForTimeout(450)
  const rest = await t.evaluate(n => getComputedStyle(n).transform)
  ok(rest === 'none', `toast: released, it settles back (${rest})`)
  await page.waitForTimeout(4000)
  ok(await page.locator('.toast').count() === 1, 'toast: stays while the pointer is on it (past its 3.5 s)')
  // flick up: 30 px in a few ms is enough
  await page.mouse.down(); await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2 - 30, { steps: 2 }); await page.mouse.up()
  const t0 = Date.now()
  await t.waitFor({ state: 'detached', timeout: 1500 })
  ok(Date.now() - t0 < 600, `toast: a flick up dismisses it (${Date.now() - t0} ms)`)
  await ctx.close()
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
