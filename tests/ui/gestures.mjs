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
  await page.locator('.view a[href="/settings"]').click()
  await settled(page)
  await page.mouse.wheel(0, 500)
  await page.waitForTimeout(500)
  assert.equal(await page.locator('.bar.stuck .title').textContent(), 'Impostazioni')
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

await start()
let failed = 0
await Promise.all(Object.entries(groups).filter(([n]) => !only.length || only.includes(n)).map(async ([name, run]) => {
  try { await run(); console.log('ok   ' + name) } catch (e) { failed++; console.log('FAIL ' + name + '\n' + (e.stack ?? e)) }
}))
await stop()
process.exit(failed ? 1 : 0)
