// The feel of the app: pages that travel and follow the finger, and that can be caught half way. Fake PC, real touches (Edge).
// Usage: node gestures.mjs [group,...]   (after a build of the interface)
import assert from 'node:assert/strict'
import { api, base, connect, fingers, open, start, stop, visit } from './sample-pc.mjs'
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

groups.desk = async () => { // the remote desktop goes back with a finger too, from anywhere but what controls the PC
  const { ctx, page, sent, errors } = await connect(viewports.phone)
  const f = await fingers(ctx, page), box = s => page.locator(s).first().boundingBox()
  const right = async (r, y = r.y + r.height / 2) => { await f.drag([[90, y]], [[330, y + 4]], { steps: 8 }); await page.waitForTimeout(700); return path(page) }
  const again = async () => { await page.goto(base + '/desktop'); await page.locator('.dot.ok').waitFor({ state: 'attached' }); await page.waitForTimeout(700); sent.length = 0 }
  assert.equal(await right(await box('.surface')), '/desktop', 'the touchpad moves the pointer')
  assert.equal(await right(await box('.dock')), '/desktop', 'the keys have a slide of their own: it opens the one it ends on')
  await page.keyboard.press('Escape')
  await page.locator('.panel').waitFor({ state: 'detached' })
  await page.waitForTimeout(300)
  sent.length = 0
  assert.equal(await right(await box('.stage canvas')), '/', 'from the picture')
  assert.ok(!sent.some(m => Array.isArray(m) && m[0] === 3), 'without a click on the PC')
  await again()
  const head = await box('.head')
  assert.equal(await right(head, head.y + head.height + 6), '/', 'from the empty space')
  await again()
  // brought back it stays, and the pointer answers again
  const c = await box('.stage canvas'), y = c.y + c.height / 2
  await f.touch('touchStart', [[90, y]])
  for (const x of [110, 160, 200, 150, 110, 92]) { await f.touch('touchMove', [[x, y]]); await page.waitForTimeout(40) }
  await page.waitForTimeout(120)
  await f.touch('touchEnd', [])
  await page.waitForTimeout(700)
  assert.equal(await path(page), '/desktop')
  sent.length = 0
  const pad = await box('.surface')
  await f.drag([[120, pad.y + 60]], [[200, pad.y + 90]])
  assert.ok(sent.some(m => Array.isArray(m) && m[0] === 2), 'the touchpad still works')
  // touched directly, the picture belongs to the PC
  await page.getByRole('button', { name: 'Tocco', exact: true }).click()
  await page.waitForTimeout(700)
  assert.equal(await right(await box('.stage canvas')), '/desktop')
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
  // the title goes up into the bar, the tab bar stays as it is
  await page.locator('nav.tabs a[href="/more"]').click()
  await page.locator('.view a[href="/tools"]').click()
  await settled(page)
  const tabs = () => page.locator('nav.tabs').boundingBox(), rest = await tabs()
  await page.mouse.wheel(0, 500)
  await page.waitForTimeout(500)
  assert.equal(await page.locator('.bar.stuck .title').textContent(), 'Strumenti')
  assert.deepEqual(await tabs(), rest, 'the tab bar keeps its place and its size')
  assert.equal(await page.evaluate(() => getComputedStyle(document.documentElement).overscrollBehaviorY), 'none', 'the page does not give at its ends, or an iPhone carries the bar away with it')
  // the phone's keyboard: the bar stays behind it; without a field in use nothing the phone says of the visible area moves it or takes it away
  const seen = (height, offsetTop) => page.evaluate(([h, o]) => {
    Object.defineProperties(visualViewport, { height: { value: h, configurable: true }, offsetTop: { value: o, configurable: true } })
    visualViewport.dispatchEvent(new Event('resize'))
  }, [height, offsetTop])
  for (const [height, top] of [[500, 200], [viewports.phone.height, 300], [viewports.phone.height, -300]]) {
    await seen(height, top)
    assert.ok(await page.locator('nav.tabs').isVisible())
    assert.deepEqual(await tabs(), rest)
  }
  await seen(500, 200)
  await page.evaluate(() => { const i = document.createElement('input'); i.id = 'typed'; document.querySelector('.view').append(i); i.focus({ preventScroll: true }) })
  assert.equal(await page.locator('nav.tabs').isVisible(), false)
  await page.evaluate(() => document.querySelector('#typed').remove())
  await seen(viewports.phone.height, 0)
  assert.deepEqual(await tabs(), rest)
  // a slanted scroll is not "back"
  await f.touch('touchStart', [[150, 400]])
  for (let i = 1; i <= 6; i++) { await f.touch('touchMove', [[150 + i * 10, 400 - i * 8]]); await page.waitForTimeout(16) }
  assert.equal((await views(page)).length, 1, 'the page stays')
  await f.touch('touchEnd', [])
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
  // at its end, a finger that goes on does not lift the panel
  await page.locator('.panel .body').evaluate(n => n.scrollTo(0, n.scrollHeight))
  await f.touch('touchStart', [[200, 700]])
  for (let y = 680; y >= 400; y -= 20) await f.touch('touchMove', [[200, y]])
  assert.equal(Math.round((await panel.boundingBox()).y), Math.round(b.y), 'the panel stays in its place')
  await f.touch('touchEnd', [])
  await still(page)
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
  await f.drag([[200, y]], [[90, y]], { steps: 6 })
  await still(page)
  assert.equal(await page.locator('.acts button').count(), 2)
  assert.ok((await row.boundingBox()).x < -100)
  assert.equal(await path(page), '/tools')
  await f.drag([[60, y]], [[260, y]], { steps: 6 })
  await gone(page, '.acts')
  assert.equal(await path(page), '/tools', 'closing a row is not going back')
  // open, a touch elsewhere only closes it; the next one does what it says
  await f.drag([[200, y]], [[90, y]], { steps: 6 })
  await still(page)
  const tab = await page.locator('nav.tabs a[href="/files"]').boundingBox(), tap = async () => { await f.touch('touchStart', [[tab.x + tab.width / 2, tab.y + tab.height / 2]]); await f.touch('touchEnd', []) }
  await tap()
  await gone(page, '.acts')
  assert.equal(await path(page), '/tools', 'the touch that closes a row does nothing else')
  await tap()
  await page.waitForURL('**/files')
  await page.goBack()
  await row.waitFor(); await settled(page); await row.scrollIntoViewIfNeeded()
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
  const high = page.viewportSize().height
  assert.ok(b.y + b.height < high - 60 && b.y > high - 200 && Math.abs(at[0] - 196) < 2, `a notice comes out of the lower edge, above the tab bar, in the middle (${JSON.stringify(b)})`)
  // pulled up it resists, and goes back; held, it does not leave
  await f.touch('touchStart', [at])
  for (const d of [20, 60, 100]) { await f.touch('touchMove', [[at[0], at[1] - d]]); await page.waitForTimeout(20) }
  const pulled = b.y - (await toast.boundingBox()).y
  assert.ok(pulled > 4 && pulled < 45, `it resists (${pulled})`)
  await page.waitForTimeout(3600)
  assert.equal(await toast.count(), 1, 'held, it stays past its time')
  await f.touch('touchEnd', [])
  await f.drag([at], [[at[0], high - 2]], { steps: 2, ms: 10 })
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

  // the open windows: from the cards too the page scrolls, and none leaves its place
  await page.locator('.win').nth(1).waitFor()
  await page.waitForTimeout(500)
  const before = await page.locator('.win').count(), onPage = () => page.locator('.win').first().evaluate(n => Math.round(n.getBoundingClientRect().top + scrollY)), place = await onPage()
  let [x, y] = await middle('.win')
  await f.touch('touchStart', [[x, y]])
  for (let i = 1; i <= 6; i++) { await f.touch('touchMove', [[x, y - i * 10]]); await page.waitForTimeout(16) }
  assert.ok(await page.evaluate(() => scrollY) > 20, 'the page scrolls')
  assert.equal(await onPage(), place, 'the card does not move on it')
  await f.touch('touchEnd', [])
  // Windows lists the last one used first: the cards do not change places for that
  const names = () => page.locator('.win .app').allTextContents(), order = await names(), wins = api['/api/u/windows']
  api['/api/u/windows'] = [...wins].reverse()
  await page.waitForResponse('**/api/u/windows', { timeout: 7000 })
  await page.waitForTimeout(300)
  assert.deepEqual(await names(), order)
  api['/api/u/windows'] = wins
  // at the end of the page: up a little, or a quick flick, and the card settles back; far enough, it closes
  await page.evaluate(() => scrollTo(0, document.documentElement.scrollHeight))
  await page.waitForTimeout(300)
  ;[x, y] = await middle('.win')
  await f.drag([[x, y]], [[x, y - 130]], { steps: 6, ms: 8 })
  await page.waitForTimeout(700)
  assert.equal(closed(), 0, 'a flick closes nothing')
  assert.ok(Math.abs((await middle('.win'))[1] - y) < 2, 'the card is back in its place')
  await f.drag([[x, y + 60]], [[x, y - 160]], { steps: 12 })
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

// selectors: the drop is carried under the finger, and let go it chooses; whatever is redrawn meanwhile
groups.carry = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/power')
  const f = await fingers(ctx, page)
  const mid = async l => { const b = await l.boundingBox(); return [b.x + b.width / 2, b.y + b.height / 2] }
  await settled(page)
  // the tab bar: close to the finger all along, never the other way
  const from = await mid(page.locator('nav.tabs a[href="/more"]')), to = await mid(page.locator('nav.tabs a[href="/files"]'))
  await page.waitForTimeout(400)
  await page.evaluate(() => {
    const lens = document.querySelector('nav.tabs > .lens'), at = window.__at = []; let x = 0
    addEventListener('touchmove', e => { x = e.touches[0].clientX }, { capture: true, passive: true })
    const look = () => { const r = lens.getBoundingClientRect(); if (x) at.push([x, r.left + r.width / 2]); requestAnimationFrame(look) }
    look()
  })
  await f.touch('touchStart', [from])
  await page.waitForTimeout(700) // held first, as one does
  for (let x = from[0]; x > 90; x -= 5) { await f.touch('touchMove', [[x, from[1]]]); await page.waitForTimeout(12) }
  const run = (await page.evaluate(() => __at.splice(0))).slice(8)
  const far = run.reduce((n, [x, l]) => n + Math.abs(l - x), 0) / run.length, wrong = run.slice(1).filter(([, l], i) => l > run[i][1] + 2).length
  assert.ok(far < 16, `the drop is under the finger (${far.toFixed(1)} px away)`)
  assert.ok(wrong < 2, `and does not go back and forth (${wrong} times)`)
  await page.waitForTimeout(400)
  const [finger, drop] = (await page.evaluate(() => __at)).at(-1)
  assert.ok(Math.abs(finger - drop) < 1.5, `a finger that waits has it right under (${(drop - finger).toFixed(1)} px away)`)
  for (let x = 90; x < to[0]; x += 12) { await f.touch('touchMove', [[x, from[1]]]); await page.waitForTimeout(12) }
  await f.touch('touchMove', [to]); await f.touch('touchEnd', [])
  await settled(page)
  assert.equal(await path(page), '/files', 'let go on the files')
  // a row too long to fit: from the chosen one the drop is carried, from another it scrolls
  await page.goto(base + '/power')
  const row = page.locator('.seg', { hasText: '15 min' }), chosen = () => row.locator('[aria-pressed=true]').textContent().then(t => t.trim())
  await row.scrollIntoViewIfNeeded(); await settled(page); await page.waitForTimeout(300)
  const first = await chosen()
  await f.drag([await mid(row.getByRole('button', { name: '15 min', exact: true }))], [await mid(row.getByRole('button', { name: '1 min', exact: true }))], { steps: 8 })
  await page.waitForTimeout(500)
  assert.equal(await chosen(), first, 'a scroll chooses nothing')
  await row.evaluate(n => n.scrollTo(0, 0)); await page.waitForTimeout(100)
  await f.drag([await mid(row.locator('[aria-pressed=true]'))], [await mid(row.getByRole('button', { name: '5 min', exact: true }))], { steps: 10 })
  await page.waitForTimeout(500)
  assert.equal(await chosen(), '5 min')
  // the page pulled aside, and what was touched redrawn under the finger: it still lets go
  await page.goto(base + '/more')
  await page.locator('.view a[href="/power"]').click()
  await settled(page)
  const [x, y] = await mid(page.locator('.tile .d').first())
  await f.touch('touchStart', [[x, y]])
  for (let i = 1; i <= 8; i++) { await f.touch('touchMove', [[x + i * 8, y]]); await page.waitForTimeout(16) }
  await page.evaluate(() => { const d = document.querySelector('.view.over .tile .d'); d.replaceWith(d.cloneNode(true)) })
  for (let i = 9; i <= 30; i++) { await f.touch('touchMove', [[x + i * 8, y]]); await page.waitForTimeout(16) }
  await f.touch('touchEnd', [])
  await settled(page)
  assert.equal(await path(page), '/more')
  // held down and let go in place, the menu it opened is still there
  await page.goto(base + '/tools')
  const act = page.locator('.r-row').first()
  await act.scrollIntoViewIfNeeded(); await settled(page)
  const b = await act.boundingBox()
  await f.touch('touchStart', [[b.x + 150, b.y + b.height / 2]])
  await page.waitForTimeout(520)
  await f.touch('touchEnd', [])
  await page.waitForTimeout(500)
  assert.equal(await page.getByRole('menu').count(), 1, 'the menu stays')
  assert.deepEqual(errors, [])
  await ctx.close()
}

// nothing moves by itself under the finger, and nothing covers what is to be touched
groups.places = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/monitor/cpu', () => {
    const at = window.__tall = [], look = () => { const c = document.querySelector('.chart'); if (c) at.push(c.offsetHeight); requestAnimationFrame(look) }
    look()
  })
  await page.locator('.chart canvas').waitFor()
  await page.waitForTimeout(300)
  const tall = [...new Set(await page.evaluate(() => __tall))]
  assert.ok(Math.max(...tall) - Math.min(...tall) < 40, `the chart has its place before it comes (${tall})`)
  // a label that takes another width (the font has arrived) moves the drop with it
  await page.goto(base + '/monitor/sensors')
  const last = page.locator('.view [aria-selected=true], .view .seg [aria-pressed=true]').first()
  await last.waitFor(); await settled(page)
  await page.evaluate(() => { document.querySelector('.view .seg > :not(.lens)').textContent += ' e altro' })
  await page.waitForTimeout(600)
  const chosen = await last.boundingBox(), drop = await page.locator('.view .seg > .lens').first().boundingBox()
  assert.ok(Math.abs(drop.x - chosen.x) < 2, `the drop is still on the choice (${drop.x} ${chosen.x})`)
  // blocks being arranged: one pressed near the edge of the screen does not run away by itself, and the bar that ends it is in sight from anywhere
  await page.goto(base + '/')
  await page.locator('.arrange').click()
  await page.waitForTimeout(600)
  const grip = page.locator('.grip').nth(2), layout = () => page.locator('[data-block]').evaluateAll(all => all.map(n => n.dataset.block)), blocks = await layout()
  await grip.evaluate(n => scrollBy(0, n.getBoundingClientRect().top - 30))
  const g = await grip.boundingBox(), at = await page.evaluate(() => scrollY)
  await grip.dispatchEvent('pointerdown', { button: 0, clientX: g.x + 20, clientY: g.y + 10 })
  await page.waitForTimeout(400)
  await page.evaluate(() => dispatchEvent(new PointerEvent('pointerup')))
  assert.equal(await page.evaluate(() => scrollY), at, 'the page stays')
  assert.deepEqual(await layout(), blocks)
  await page.evaluate(() => scrollTo(0, 900))
  await page.waitForTimeout(500)
  assert.equal(await page.locator('.bar .title').isVisible(), false, 'the title of the page does not lie over its buttons')
  await page.getByRole('button', { name: 'Fine' }).click({ timeout: 2000 })
  assert.equal(await page.locator('.editbar').count(), 0)
  assert.deepEqual(errors, [])
  await ctx.close()
  // lying down, the short rail says where one is also for the sections it has no room for
  const land = await visit(viewports.phoneLand, '/power')
  await settled(land.page)
  await land.page.waitForTimeout(300)
  const lens = await land.page.locator('.side .pane').boundingBox(), more = await land.page.locator('.side a[href="/more"]').boundingBox()
  assert.ok(lens && Math.abs(lens.y - more.y) < 3 && lens.height > 20, 'the drop lies on "More"')
  await land.ctx.close()
  // a job that writes all the time: its output runs by itself, until a finger goes up to read
  let ws
  const job = await open(viewports.phone, '/tools', s => (ws = s)), up = await fingers(job.ctx, job.page)
  await settled(job.page)
  const write = append => ws.send(JSON.stringify({ type: 'job', data: { id: 7, scope: 'system', kind: 'x', title: 'Prova', started: Date.now(), status: 'running', exitCode: null, append } }))
  await job.page.route('**/api/jobs/7', r => r.fulfill({ json: { id: 7, scope: 'system', kind: 'x', title: 'Prova', started: 1, status: 'running', exitCode: null, output: 'riga\n'.repeat(90) } }))
  write('')
  await job.page.getByRole('button', { name: /^Prova/ }).first().click()
  await job.page.locator('.panel').waitFor(); await still(job.page)
  const timer = setInterval(() => write('ancora\n'), 60), left = () => job.page.locator('.panel .body').evaluate(n => n.scrollHeight - n.clientHeight - n.scrollTop)
  await job.page.waitForTimeout(400)
  assert.ok(await left() < 30, 'the end of the output is in sight')
  await up.drag([[200, 400]], [[200, 640]], { steps: 15, ms: 20 })
  await job.page.waitForTimeout(400)
  clearInterval(timer)
  assert.ok(await left() > 150, 'the finger reads further up, and is left alone')
  await job.ctx.close()
}

// one layer over another, and gestures that must not reach what is under them
groups.layers = async () => {
  const sent = [], watch = page => page.on('request', r => { if (r.method() === 'POST') sent.push(new URL(r.url()).pathname) })
  const count = s => sent.filter(u => u.includes(s)).length
  {
    const { ctx, page, errors } = await visit(viewports.desktop, '/tools')
    watch(page)
    // the right button: one click, one run; the page does not scroll away from under the menu
    await page.locator('.r-row').first().click({ button: 'right' })
    await page.getByRole('menu').waitFor()
    await still(page)
    const down = await page.evaluate(() => scrollY)
    await page.mouse.move(300, 850); await page.mouse.wheel(0, 300)
    await page.waitForTimeout(300)
    assert.equal(await page.evaluate(() => scrollY), down)
    const run = await page.getByRole('menuitem', { name: 'Esegui' }).boundingBox()
    await page.mouse.move(run.x + 20, run.y + 10, { steps: 5 })
    await page.mouse.down(); await page.mouse.up()
    await page.waitForTimeout(400)
    assert.equal(count('/run'), 1, 'run once')
    // opened by the right button, chosen from the keyboard
    await page.locator('.r-row').first().click({ button: 'right' })
    await page.getByRole('menuitem', { name: 'Modifica' }).press('Enter')
    await page.locator('.panel').waitFor({ timeout: 3000 })
    await page.keyboard.press('Escape')
    await gone(page, '.panel')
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

// Android's back button closes what is on top, and only then goes back. __back does what Chrome does there: it asks the last watcher still active
groups.back = async () => {
  const android = () => {
    const all = [], Real = window.CloseWatcher
    window.CloseWatcher = class extends Real { constructor(o) { super(o); all.push(this) } }
    window.__back = () => {
      for (const w of [...all].reverse()) { let done = false; w.addEventListener('close', () => { done = true }); w.requestClose(); if (done) return 'closed' }
      history.back()
      return 'back'
    }
  }
  const { ctx, page, errors } = await visit(viewports.phone, '/more', android)
  const f = await fingers(ctx, page), back = () => page.evaluate(() => __back())
  const closes = async (what, selector, at) => {
    await page.locator(selector).first().waitFor()
    await page.waitForTimeout(500)
    assert.equal(await back(), 'closed', `${what}: the back button is for it`)
    await gone(page, selector)
    assert.equal(await path(page), at, `${what}: the page stays`)
  }
  await page.getByRole('button', { name: /^Comando rapido/ }).locator('visible=true').first().click()
  await closes('quick command', '[role=dialog]', '/more')
  await page.locator('.view a[href="/power"]').click()
  await settled(page)
  await page.locator('.view button', { hasText: 'Spegni' }).first().click()
  await closes('question', '[role=alertdialog]', '/power')
  assert.equal(await back(), 'back', 'nothing open: the page before')
  await page.waitForURL('**/more')
  await page.goto(base + '/apps')
  const b = await page.locator('.win').first().boundingBox()
  await f.touch('touchStart', [[b.x + 60, b.y + 90]]); await page.waitForTimeout(600); await f.touch('touchEnd', [])
  await closes('menu', '[role=menu]', '/apps')
  await page.goto(base + '/files/' + encodeURIComponent('C:\\Users\\x\\Download'))
  const at = await path(page)
  await page.locator('.view .row', { hasText: '.jpg' }).first().click()
  await closes('file', '.viewer', at)
  // a draft asks before it is lost: back again answers no, and the draft is still there
  await page.goto(base + '/tools')
  await page.getByRole('button', { name: 'Nuova routine' }).first().click()
  await page.locator('[role=dialog]').waitFor(); await page.waitForTimeout(500)
  await page.locator('[role=dialog] .body button', { hasText: 'Modalità Studio' }).first().click()
  await page.waitForTimeout(300)
  assert.equal(await back(), 'closed')
  await page.locator('[role=alertdialog]').waitFor(); await page.waitForTimeout(500)
  assert.equal(await back(), 'closed')
  await gone(page, '[role=alertdialog]')
  assert.equal(await page.locator('[role=dialog]').count(), 1, 'the draft stays')
  assert.equal(await path(page), '/tools')
  assert.deepEqual(errors, [])
  await ctx.close()
  // a browser without it (Safari, and the swipe from its edge) goes back at once: nothing stays open over another page
  const old = await visit(viewports.phone, '/more', () => { delete window.CloseWatcher })
  await old.page.locator('.view a[href="/power"]').click()
  await settled(old.page)
  await old.page.locator('.view button', { hasText: 'Spegni' }).first().click()
  await old.page.locator('[role=alertdialog]').waitFor()
  await old.page.goBack()
  await gone(old.page, '[role=alertdialog]')
  assert.equal(await path(old.page), '/more')
  await old.ctx.close()
}

// what a chart says must be what was measured
groups.charts = async () => {
  const { ctx, page, errors } = await visit(viewports.phone, '/more', () => {
    const cut = window.__cut = [], said = window.__said = [], draw = CanvasRenderingContext2D.prototype.fillText
    CanvasRenderingContext2D.prototype.fillText = function (s, x, y, ...r) { said.push(s); const m = this.getTransform(); if (this.textAlign === 'right' && m.e + x - this.measureText(s).width < 0) cut.push(s); return draw.call(this, s, x, y, ...r) }
  })
  const end = Math.floor(Date.now() / 1000), history = (key, points) => page.route(`**/api/metrics/history?key=${key}&**`, r => r.fulfill({ json: points }))
  const every = v => Array.from({ length: 360 }, (_, i) => [end - 3600 + i * 10, v])
  for (const k of ['net.rx', 'net.tx', 'disk.read', 'disk.write']) await history(k, every(1.249e8))
  for (const at of ['net', 'disk']) {
    await page.goto(base + '/monitor/' + at)
    await page.waitForFunction(() => __said.some(s => /[1-9].*\/s/.test(s)))
    assert.deepEqual(await page.evaluate(() => __cut), [], `${at}: the whole scale can be read`)
  }
  // no temperature: no scale made up for it
  await history('cpu.temp', []); await history('cpu.load', every(40))
  await page.goto(base + '/monitor/cpu')
  await page.waitForFunction(() => __said.includes('100%'))
  await page.waitForTimeout(300)
  // the sample PC then sends one, live: the scale comes with it, and it is the real one
  assert.deepEqual(await page.evaluate(() => __said.filter(s => /^[01]°$/.test(s))), [])
  // nothing recorded for half an hour: the line stops
  const holed = every(50).filter((_, i) => i < 90 || i > 270)
  await history('gpu0.load', holed); await history('gpu0.temp', holed)
  await page.goto(base + '/monitor/gpu0')
  await page.waitForFunction(() => __said.includes('100%'))
  await page.waitForTimeout(500)
  const ink = await page.evaluate(() => {
    const c = document.querySelector('.chart canvas'), o = document.querySelector('.chart .u-over').getBoundingClientRect(), b = c.getBoundingClientRect(), k = c.width / b.width
    return [0.12, 0.5, 0.88].map(at => { const d = c.getContext('2d').getImageData(Math.round((o.left - b.left + o.width * at) * k), 0, 1, Math.round((o.bottom - b.top) * k)).data; let n = 0; for (let i = 0; i < d.length; i += 4) if (d[i + 3] > 150 && Math.max(d[i], d[i + 1], d[i + 2]) - Math.min(d[i], d[i + 1], d[i + 2]) > 60) n++; return n })
  })
  assert.ok(ink[0] > 0 && ink[2] > 0, `the line is there where it was measured (${ink})`)
  assert.equal(ink[1], 0, 'and is not where it was not')
  // the list of commands keeps to its panel
  await page.goto(base + '/more')
  await page.getByRole('button', { name: /^Comando rapido/ }).locator('visible=true').first().click()
  await page.locator('[role=option]').first().waitFor()
  assert.ok(await page.evaluate(() => { const b = document.querySelector('[role=dialog] .body'); return b.scrollWidth <= b.clientWidth }), 'nothing goes past the side')
  assert.deepEqual(errors, [])
  await ctx.close()
}

await start()
let failed = 0
for (const [name, run] of Object.entries(groups).filter(([n]) => !only.length || only.includes(n))) { // one at a time: a flick is a matter of milliseconds
  try { await run(); console.log('ok   ' + name) } catch (e) { failed++; console.log('FAIL ' + name + '\n' + (e.stack ?? e)) }
}
await stop()
process.exit(failed ? 1 : 0)
