// The feel of the app: pages that travel and follow the finger, and that can be caught half way. Fake PC, real touches (Edge).
// Usage: node gestures.mjs [group,...]   (after a build of the interface)
import assert from 'node:assert/strict'
import { base, fingers, start, stop, visit } from './sample-pc.mjs'
import { viewports } from './pw.mjs'

const only = (process.argv[2] ?? '').split(',').filter(Boolean)
const groups = {}
const views = page => page.evaluate(() => [...document.querySelectorAll('.view')].map(v => ({ x: Math.round(v.getBoundingClientRect().left), top: Math.round(v.getBoundingClientRect().top), h1: v.querySelector('h1')?.textContent.trim() })))
const settled = page => page.waitForFunction(() => document.querySelectorAll('.view').length === 1 && !document.querySelector('.view.moving') && !document.querySelector('.view').getAnimations().length)
const path = page => page.evaluate(() => decodeURIComponent(location.pathname))

groups.pages = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/more')
  const f = await fingers(ctx, page)
  await page.locator('.view a[href="/settings"]').click()
  // the new page comes from the right, the old one gives way
  await page.waitForFunction(() => { const [a, b] = [...document.querySelectorAll('.view')].map(v => v.getBoundingClientRect().left); return b > 5 && b < 380 && a < 0 }, null, { polling: 'raf' })
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth), false, 'no sideways scroll meanwhile')
  await settled(page)
  // back with the finger: it follows, and lets go where it was when the finger comes back
  await f.touch('touchStart', [[120, 400]])
  for (const x of [128, 150, 200, 250]) { await f.touch('touchMove', [[x, 402]]); await page.waitForTimeout(20) }
  let v = await views(page)
  assert.ok(v.length === 2 && Math.abs(v[1].x - (250 - 150)) < 24, `the page follows the finger (${v[1].x})`)
  assert.equal(v[0].h1, 'Altro', 'the page below is the one it came from')
  for (const x of [220, 180, 160]) { await f.touch('touchMove', [[x, 402]]); await page.waitForTimeout(20) }
  await page.waitForTimeout(120)
  await f.touch('touchEnd', [])
  await settled(page)
  assert.equal(await path(page), '/settings', 'brought back, it stays')
  // a flick is enough
  await f.drag([[120, 400]], [[240, 405]], { steps: 5, ms: 12 })
  await settled(page)
  assert.equal(await path(page), '/more')
  assert.equal(await page.evaluate(() => history.state?.from ?? null), null, 'through the history, not on top of it')
  // up and down it is a scroll, never a page
  await page.goto(base + '/settings')
  await f.drag([[200, 600]], [[230, 300]], { steps: 8 })
  assert.equal((await views(page)).length, 1)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.scroll = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/')
  await page.locator('.tile').first().waitFor()
  await settled(page)
  await page.evaluate(() => scrollTo(0, 420))
  const before = await page.locator('.tile').first().boundingBox()
  await page.locator('.tile').first().click()
  await settled(page)
  assert.equal(await path(page), '/monitor/cpu')
  assert.equal(await page.evaluate(() => scrollY), 0, 'a new page starts from its top')
  await page.getByRole('link', { name: /Indietro/ }).click()
  await settled(page)
  const after = await page.locator('.tile').first().boundingBox()
  assert.ok(Math.abs(after.y - before.y) < 3, `back where it was (${before.y} ${after.y})`)
  // the finger finds it there too
  await page.locator('.tile').first().click()
  await settled(page)
  const f = await fingers(ctx, page)
  await f.drag([[60, 700]], [[300, 700]], { steps: 8 })
  await settled(page)
  const third = await page.locator('.tile').first().boundingBox()
  assert.ok(Math.abs(third.y - before.y) < 3, `also with the finger (${before.y} ${third.y})`)
  // the title goes up into the bar, the tab bar makes room
  await page.locator('nav.tabs a[href="/more"]').click()
  await page.locator('.view a[href="/tools"]').click()
  await settled(page)
  await page.mouse.wheel(0, 500)
  await page.waitForTimeout(500)
  assert.equal(await page.locator('.bar.stuck .title').textContent(), 'Strumenti')
  assert.equal(await page.locator('nav.tabs.small').count(), 1)
  await page.mouse.wheel(0, -120)
  await page.waitForTimeout(300)
  assert.equal(await page.locator('nav.tabs.small').count(), 0)
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.quick = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/more')
  // turned round half way: the same page goes back out, and nothing is lost
  await page.locator('.view a[href="/power"]').click()
  await page.waitForTimeout(80)
  await page.getByRole('link', { name: /Indietro/ }).click()
  await settled(page)
  assert.equal(await path(page), '/more')
  // on to another page while the first is still arriving
  await page.locator('.view a[href="/tools"]').click()
  await page.waitForTimeout(60)
  await page.locator('nav.tabs a[href="/apps"]').click()
  await page.waitForTimeout(60)
  await page.locator('nav.tabs a[href="/files"]').click()
  await settled(page)
  assert.equal(await path(page), '/files')
  assert.equal((await views(page))[0].x, 0)
  // caught in flight, and sent back
  await page.locator('.view a[href^="/files/"], .view .row').first().click()
  const f = await fingers(ctx, page)
  await page.waitForTimeout(110)
  await f.drag([[100, 500]], [[350, 500]], { steps: 6, ms: 12 })
  await settled(page)
  assert.equal(await path(page), '/files')
  // the tab bar: the drop is carried to another tab
  const tab = async h => { const b = await page.locator(`nav.tabs a[href="${h}"]`).boundingBox(); return [b.x + b.width / 2, b.y + b.height / 2] }
  await f.drag([await tab('/files')], [await tab('/')], { steps: 12 })
  await page.waitForTimeout(500)
  assert.equal(await path(page), '/', 'let go on the Dashboard')
  const lens = await page.locator('nav.tabs > .lens').boundingBox(), dash = await page.locator('nav.tabs a[href="/"]').boundingBox()
  assert.ok(Math.abs(lens.x - dash.x) < 2, `the drop lies on the tab (${lens.x} ${dash.x})`)
  assert.deepEqual(errors, [])
  await ctx.close()
}

const gone = (page, sel) => page.locator(sel).waitFor({ state: 'detached', timeout: 1500 })
const still = page => page.waitForFunction(() => !document.getAnimations().some(a => a.playState === 'running' && a.effect.getComputedTiming().iterations !== Infinity))

groups.panels = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/more')
  const f = await fingers(ctx, page), panel = page.locator('.panel')
  const open = async () => { await page.getByRole('button', { name: /Comando rapido/ }).first().click(); await panel.waitFor(); await still(page) }
  await open()
  assert.equal(await page.evaluate(() => document.activeElement.type), 'search', 'ready to type')
  const b = await panel.boundingBox()
  // it follows the finger, and goes back when it is let go early
  await f.touch('touchStart', [[200, b.y + 20]])
  for (const d of [15, 40, 80, 100]) { await f.touch('touchMove', [[200, b.y + 20 + d]]); await page.waitForTimeout(40) }
  const at = (await panel.boundingBox()).y - b.y
  assert.ok(at > 55 && at < 95, `it follows the finger (${at})`)
  await page.waitForTimeout(120)
  await f.touch('touchEnd', [])
  await still(page)
  assert.equal(Math.round((await panel.boundingBox()).y), Math.round(b.y))
  // its list scrolls; from the top, pulling goes on to the panel
  await f.drag([[200, 700]], [[200, 300]], { steps: 8 })
  assert.ok(await page.locator('.panel .body').evaluate(n => n.scrollTop > 0 && n.scrollTop > n.scrollHeight - n.clientHeight - 60), 'the list scrolls')
  assert.equal(await panel.count(), 1)
  await page.waitForTimeout(400) // its own momentum is over
  await page.locator('.panel .body').evaluate(n => n.scrollTo(0, 0))
  await f.drag([[200, 400]], [[200, 560]], { steps: 5, ms: 12 })
  await gone(page, '.panel')
  // opened again while it is leaving, it comes back
  await open()
  await page.getByRole('button', { name: 'Chiudi', exact: true }).click()
  await page.waitForTimeout(60)
  await page.evaluate(() => window.__pccOpenPalette())
  await page.waitForTimeout(700)
  assert.equal(Math.round((await panel.boundingBox()).y), Math.round(b.y), 'back in its place')
  await page.keyboard.press('Escape')
  await gone(page, '.panel')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.rows = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/tools')
  const f = await fingers(ctx, page), row = page.locator('.r-row').first()
  await row.waitFor()
  await settled(page)
  await row.scrollIntoViewIfNeeded()
  const b = await row.boundingBox(), y = b.y + b.height / 2
  // the "…" and a long press open the same menu
  await row.getByRole('button', { name: /Altre opzioni/ }).click()
  const menu = page.getByRole('menu')
  await menu.waitFor()
  const names = await menu.getByRole('menuitem').allTextContents()
  assert.deepEqual(names.map(n => n.trim()), ['Esegui', 'Modifica', 'Duplica', 'Elimina'])
  await page.mouse.click(20, 200)
  await gone(page, '[role=menu]')
  await f.touch('touchStart', [[b.x + 150, y]])
  await menu.waitFor()
  await still(page)
  // without lifting, the finger slides onto an entry
  const edit = await menu.getByRole('menuitem', { name: 'Modifica' }).boundingBox()
  await f.touch('touchMove', [[edit.x + 40, edit.y + 5]]); await f.touch('touchMove', [[edit.x + 40, edit.y + 20]])
  await f.touch('touchEnd', [])
  await page.getByRole('dialog', { name: 'Modifica routine' }).waitFor()
  await page.getByRole('button', { name: 'Annulla' }).click()
  await gone(page, '.panel')
  // to the left it shows what can be done, a touch elsewhere puts it back
  await f.drag([[240, y]], [[130, y]], { steps: 6 })
  await still(page)
  assert.equal(await page.locator('.acts button').count(), 2)
  assert.ok((await row.boundingBox()).x < -100)
  assert.equal(await path(page), '/tools')
  await f.drag([[60, y]], [[260, y]], { steps: 6 })
  await gone(page, '.acts')
  assert.equal(await path(page), '/tools', 'closing a row is not going back')
  assert.equal((await row.boundingBox()).x, b.x)
  // all the way: the last one, which still asks
  await f.drag([[232, y]], [[2, y]], { steps: 8 })
  const ask = page.getByRole('alertdialog')
  await ask.waitFor()
  await still(page)
  await f.drag([[196, 420]], [[196, 620]], { steps: 5, ms: 12 })
  await gone(page, '[role=alertdialog]')
  assert.equal(await row.count(), 1, 'pulled away, the question is a no')
  assert.deepEqual(errors, [])
  await ctx.close()
}

groups.notices = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/power')
  const f = await fingers(ctx, page), toast = page.locator('.toast')
  let status = 403
  await page.route('**/api/power', r => r.request().method() === 'GET' ? r.fallback() : r.fulfill({ status, contentType: 'application/json', body: '{"error":"confirm"}' }))
  await page.route('**/api/auth/confirm', r => { const right = r.request().postDataJSON().password === 'giusta'; if (right) status = 200; return r.fulfill({ status: right ? 200 : 403, contentType: 'application/json', body: right ? '{}' : '{"error":"Wrong password"}' }) })
  await page.getByRole('button', { name: /Sospendi/ }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Sospensione' }).click()
  const box = page.getByRole('dialog', { name: 'Conferma con la password' })
  await box.locator('input').fill('sbagliata')
  await still(page)
  const x = (await box.boundingBox()).x
  await page.keyboard.press('Enter')
  await page.waitForFunction(x => Math.abs(document.querySelector('.dlg').getBoundingClientRect().x - x) > 4, x, { polling: 'raf' }) // it shakes its head
  await box.getByRole('alert').waitFor()
  await box.locator('input').fill('giusta')
  await page.keyboard.press('Enter')
  await gone(page, '.dlg')
  await toast.waitFor()
  await still(page)
  const b = await toast.boundingBox(), at = [b.x + b.width / 2, b.y + b.height / 2]
  assert.ok(b.y < 20 && Math.abs(at[0] - 196) < 2, 'a notice comes out of the top, in the middle')
  // pulled down it resists, and goes back; held, it does not leave
  await f.touch('touchStart', [at])
  for (const d of [20, 60, 100]) { await f.touch('touchMove', [[at[0], at[1] + d]]); await page.waitForTimeout(20) }
  const pulled = (await toast.boundingBox()).y - b.y
  assert.ok(pulled > 4 && pulled < 45, `it resists (${pulled})`)
  await page.waitForTimeout(3600)
  assert.equal(await toast.count(), 1, 'held, it stays past its time')
  await f.touch('touchEnd', [])
  await f.drag([at], [[at[0], 2]], { steps: 2, ms: 10 })
  await gone(page, '.toast')
  assert.deepEqual(errors, [])
  await ctx.close()
}

// with reduced motion nothing travels: pages and panels are simply there, with a fade
groups.reduced = async () => {
  const { ctx, page, errors } = await visit({ ...viewports.phone, reducedMotion: 'reduce' }, '/more')
  await page.locator('.view a[href="/settings"]').click()
  await page.waitForFunction(() => document.querySelector('.view h1')?.textContent === 'Impostazioni')
  assert.equal((await views(page)).length, 1)
  assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('.view')).animationName), 'fade-in')
  await page.evaluate(() => window.__pccOpenPalette())
  await page.locator('.panel').waitFor()
  assert.equal(await page.evaluate(() => getComputedStyle(document.querySelector('.panel')).translate), 'none')
  await page.keyboard.press('Escape')
  await gone(page, '.panel')
  await page.goto(base + '/settings/appearance')
  const theme = page.getByRole('group', { name: 'Tema' })
  await theme.getByRole('button', { name: 'Chiaro' }).click()
  const [l, c] = [await theme.locator('.lens').boundingBox(), await theme.getByRole('button', { name: 'Chiaro' }).boundingBox()]
  assert.ok(Math.abs(l.x - c.x) < 1)
  assert.deepEqual(errors, [])
  await ctx.close()
}

// what acts on the PC or on a file: only a movement meant does it, and what was not meant goes back
groups.things = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/apps')
  const f = await fingers(ctx, page), sent = []
  page.on('request', r => { if (r.method() === 'POST') sent.push(new URL(r.url()).pathname + (r.postData() ?? '')) })
  const middle = async s => { const b = await page.locator(s).first().boundingBox(); return [b.x + b.width / 2, b.y + b.height / 2] }
  const closed = () => sent.filter(s => s.includes('windows/close')).length

  // the open windows: up a little, or a quick flick, and the card settles back; far enough, it closes
  await page.locator('.win').nth(1).waitFor()
  await page.waitForTimeout(500)
  const before = await page.locator('.win').count()
  let [x, y] = await middle('.win')
  await f.drag([[x, y]], [[x, y - 60]], { steps: 4, ms: 8 })
  await page.waitForTimeout(700)
  assert.equal(closed(), 0, 'a flick closes nothing')
  assert.ok(Math.abs((await middle('.win'))[1] - y) < 2, 'the card is back in its place')
  await f.drag([[x, y]], [[x, y - 170]], { steps: 10 })
  await page.waitForFunction(n => document.querySelectorAll('.win').length < n, before)
  assert.equal(closed(), 1)
  // and with buttons
  await page.waitForTimeout(700)
  await page.locator('.win .opts').first().click()
  await page.getByRole('menuitem', { name: 'Chiudi' }).click()
  await page.waitForFunction(n => document.querySelectorAll('.win').length < n, before - 1)
  assert.equal(closed(), 2)

  // a picture: sideways to the next, down to close, and it can be caught
  await page.goto(base + '/files/' + encodeURIComponent('C:\\Users\\x\\Download'))
  await page.getByRole('button', { name: /^foto-mare/ }).click()
  const viewer = page.locator('.viewer')
  await viewer.waitFor()
  await page.waitForTimeout(700)
  await f.drag([[200, 400]], [[205, 450]], { steps: 12, ms: 24 })
  await page.waitForTimeout(500)
  assert.equal(await viewer.count(), 1, 'let go too early, it stays')
  await f.drag([[300, 400]], [[60, 402]], { steps: 8 })
  await page.waitForFunction(() => document.querySelector('.viewer')?.getAttribute('aria-label') !== 'foto-mare.jpg')
  await page.waitForTimeout(500)
  await f.drag([[200, 200]], [[205, 480]], { steps: 10 })
  await page.waitForFunction(() => !document.querySelector('.viewer'))

  // "slide to power off": a tap or half the way sends nothing
  await page.goto(base + '/power')
  const off = () => sent.filter(s => s.startsWith('/api/power')).length
  await page.locator('.tile').first().click()
  await page.locator('.knob').waitFor()
  await page.waitForTimeout(600)
  ;[x, y] = await middle('.knob')
  await f.tap([[x, y]])
  await f.drag([[x, y]], [[x + 130, y]], { steps: 4, ms: 8 })
  await page.waitForTimeout(500)
  assert.equal(off(), 0, 'only the whole way counts')
  await f.drag([[x, y]], [[x + 260, y]], { steps: 10 })
  await page.waitForFunction(() => !document.querySelector('.slide'))
  await page.waitForTimeout(200)
  assert.equal(off(), 1)
  assert.deepEqual(errors, [])
  await ctx.close()
}

// one layer over another, and gestures that must not reach what is under them
groups.layers = async () => {
  const sent = [], watch = page => page.on('request', r => { if (r.method() === 'POST') sent.push(new URL(r.url()).pathname) })
  const count = s => sent.filter(u => u.includes(s)).length
  {
    const { ctx, page, errors } = await visit(viewports.desktop, '/tools')
    watch(page)
    // the right button: one click, one run
    await page.locator('.r-row').first().click({ button: 'right' })
    await page.getByRole('menu').waitFor()
    await still(page)
    const run = await page.getByRole('menuitem', { name: 'Esegui' }).boundingBox()
    await page.mouse.move(run.x + 20, run.y + 10, { steps: 5 })
    await page.mouse.down(); await page.mouse.up()
    await page.waitForTimeout(400)
    assert.equal(count('/run'), 1, 'run once')
    // Escape is for the layer on top; a draft is not thrown away without asking
    await page.getByRole('button', { name: 'Nuova azione personalizzata' }).click()
    await page.locator('.panel').getByLabel('Nome').fill('bozza')
    await page.keyboard.press('Escape')
    const ask = page.getByRole('alertdialog')
    await ask.waitFor()
    await page.keyboard.press('Escape')
    await gone(page, '[role=alertdialog]')
    assert.equal(await page.locator('.panel').getByLabel('Nome').inputValue(), 'bozza', 'the draft is still there')
    await page.keyboard.press('Escape')
    await ask.getByRole('button', { name: 'Scarta' }).click()
    await gone(page, '.panel')
    // nothing written: it just closes
    await page.getByRole('button', { name: 'Nuova azione personalizzata' }).click()
    await page.locator('.panel').waitFor()
    await page.keyboard.press('Escape')
    await gone(page, '.panel')
    assert.deepEqual(errors, [])
    await ctx.close()
  }
  {
    const { ctx, page, errors } = await visit(viewports.phone, '/more')
    watch(page)
    const f = await fingers(ctx, page)
    // a menu opened while the page is still coming in stays open when it lands
    await page.locator('.view a[href="/tools"]').click()
    await page.waitForFunction(() => document.querySelector('.view.moving .r-row button[aria-haspopup]'))
    await page.evaluate(() => document.querySelector('.r-row button[aria-haspopup]').click())
    await settled(page)
    await page.waitForTimeout(300)
    assert.equal(await page.getByRole('menu').count(), 1, 'the menu outlives the arrival of its page')
    await page.keyboard.press('Escape')
    await gone(page, '[role=menu]')
    // held down, then let go right on the picture of an entry
    const b = await page.locator('.r-row').first().boundingBox()
    await f.touch('touchStart', [[b.x + 150, b.y + b.height / 2]])
    await page.getByRole('menu').waitFor()
    await still(page)
    const pic = await page.getByRole('menuitem', { name: 'Modifica' }).locator('svg').boundingBox(), [px, py] = [pic.x + pic.width / 2, pic.y + pic.height / 2]
    await f.touch('touchMove', [[px, py - 6]]); await f.touch('touchMove', [[px, py]])
    await f.touch('touchEnd', [])
    await page.locator('.panel').waitFor()
    await still(page)
    // a swipe on the dark around a panel is not "back"
    await f.drag([[80, 20]], [[330, 22]], { steps: 6 })
    await page.waitForTimeout(400)
    assert.equal(await path(page), '/tools')
    // an upload that ends after its folder was left and opened again
    await page.route('**/api/u/files/upload**', async r => { await new Promise(d => setTimeout(d, 2500)); await r.fulfill({ json: { path: 'x' } }) })
    const dir = 'C:\\Users\\x\\Download'
    await page.goto(base + '/files/' + encodeURIComponent(dir))
    const progetti = page.getByRole('button', { name: /^Progetti/ })
    await progetti.waitFor()
    await page.locator('input[type=file]').setInputFiles({ name: 'nuovo.txt', mimeType: 'text/plain', buffer: Buffer.from('x') })
    await page.locator('.uploads').waitFor()
    await progetti.click()
    await settled(page)
    await page.getByRole('link', { name: /Indietro/ }).click()
    await settled(page)
    const again = page.waitForRequest(r => r.url().includes('/api/u/files/list'), { timeout: 6000 })
    assert.ok(decodeURIComponent((await again).url()).includes('Download'), 'the folder is read again')
    assert.deepEqual(errors, [])
    await ctx.close()
  }
  {
    // on a tablet the cards fill the page: up is how it scrolls, not how a program is closed
    const { ctx, page, errors } = await visit({ ...viewports.ipad, hasTouch: true }, '/apps')
    watch(page)
    const f = await fingers(ctx, page), b = await page.locator('.win').first().boundingBox()
    await f.drag([[b.x + 60, b.y + 170]], [[b.x + 60, b.y + 10]], { steps: 10 })
    await page.waitForTimeout(500)
    assert.equal(count('windows/close'), 0)
    // settings that could not be read are not invented
    await page.route('**/api/monitor/settings', r => r.fulfill({ status: 500, contentType: 'application/json', body: '{"error":"no"}' }))
    await page.goto(base + '/settings/monitoring')
    await page.getByRole('alert').waitFor()
    assert.equal(await page.locator('.page input').count(), 0)
    assert.deepEqual(errors.filter(e => !/500/.test(e)), [])
    await ctx.close()
  }
}

await start()
let failed = 0
for (const [name, run] of Object.entries(groups).filter(([n]) => !only.length || only.includes(n))) { // one at a time: a flick is a matter of milliseconds
  try { await run(); console.log('ok   ' + name) } catch (e) { failed++; console.log('FAIL ' + name + '\n' + (e.stack ?? e)) }
}
await stop()
process.exit(failed ? 1 : 0)
