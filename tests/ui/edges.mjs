// Phones of every size, with notch and home bar: controls reachable and away from the system's gesture zones, every corner of the PC
// visible and clickable, a turn that leaves nothing pressed. Fake PC. Usage: node edges.mjs
import { buttons, connect, fingers, start, stop, take } from './fake-pc.mjs'
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const phones = [
  { name: 'small-land', width: 640, height: 280 },
  { name: 'android-land', width: 780, height: 330 },
  { name: 'iphone-land', width: 844, height: 340, safe: { l: 47, r: 47, b: 21 }, notch: 162, tall: 390 },
  { name: 'big-land', width: 932, height: 430, safe: { l: 59, r: 59, b: 21 }, notch: 126 },
  { name: 'cutout-land', width: 800, height: 360, safe: { l: 32 }, notch: 30 },
  { name: 'portrait', width: 390, height: 844, safe: { t: 47, b: 34 } },
  { name: 'small-portrait', width: 360, height: 740 },
  { name: 'tiny-portrait', width: 320, height: 568 },
]
const open = (vp, mode = 'touch') => connect({ width: vp.width, height: vp.height, isMobile: true, hasTouch: true }, ({ safe, mode }) => {
  localStorage.setItem('rd.control', JSON.stringify({ mode }))
  // env(safe-area-inset-*) cannot be emulated: the app reads it only through these variables
  addEventListener('DOMContentLoaded', () => { for (const [k, v] of Object.entries(safe)) document.documentElement.style.setProperty('--safe-' + k, v + 'px') })
}, { safe: vp.safe ?? {}, mode })
/** The controls that are covered at their centre, or too near an edge. On its side, the notch is only halfway up the phone (tall: with the browser's bar above the page):
 *  over and under it the room at the sides can be used. */
const audit = (page, vp) => page.evaluate(async ({ height, notch = 0, tall = height }) => {
  await Promise.all([...document.querySelectorAll('.foot, .corner')].flatMap(e => e.getAnimations()).map(a => a.finished)) // the keys are still coming in
  const css = getComputedStyle(document.documentElement), px = k => parseFloat(css.getPropertyValue('--safe-' + k)) || 0
  return [...document.querySelectorAll('.head button, .dock button, .corner button')].flatMap(e => {
    const r = e.getBoundingClientRect(), name = e.getAttribute('aria-label') || e.textContent.trim(), out = []
    if (!e.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2))) out.push(name + ' covered')
    const middle = height - tall / 2, beside = !!notch && (r.bottom < middle - notch / 2 || r.y > middle + notch / 2)
    if (r.x < Math.max(10, beside ? 0 : px('l')) || innerWidth - r.right < Math.max(10, beside ? 0 : px('r')) || r.y < px('t') + 5 || innerHeight - r.bottom < Math.max(10, px('b'))) out.push(name + ' near an edge')
    return out
  })
}, vp)
const corner = (page, u, v) => page.locator('.stage canvas').evaluate((c, [u, v]) => { const r = c.getBoundingClientRect(); return [r.x + u * r.width, r.y + v * r.height] }, [u, v])

async function phone(vp) {
  for (const mode of ['touch', 'mouse']) {
    const { ctx, page, sent } = await open(vp, mode)
    const bad = await audit(page, vp)
    ok(!bad.length, `${vp.name} ${mode}: every control reachable ${bad.join(', ')}`)
    const f = await fingers(ctx, page), stage = await page.locator('.stage').boundingBox()
    const mid = [stage.x + stage.width / 2, stage.y + stage.height / 2]
    // the whole picture, not zoomed: no control over it, and a tap on its edges reaches the last pixels
    const lost = await page.evaluate(() => {
      const c = document.querySelector('.stage canvas').getBoundingClientRect()
      return [...document.querySelectorAll('.head > *, .corner')].filter(e => {
        const r = e.getBoundingClientRect()
        return Math.min(r.right, c.right) - Math.max(r.left, c.left) > 0.5 && Math.min(r.bottom, c.bottom) - Math.max(r.top, c.top) > 0.5
      }).map(e => e.textContent.trim().replace(/\s+/g, ' ') + ' over the picture')
    })
    for (const [u, v] of [[0, 0], [0.5, 0], [1, 0], [0, 0.5], [1, 0.5], [0, 1], [0.5, 1], [1, 1]]) {
      const [cx, cy] = await corner(page, u, v), x = cx + (1 - 2 * u), y = cy + (1 - 2 * v)
      if (!await page.evaluate(([x, y]) => !!document.elementFromPoint(x, y)?.closest('.stage'), [x, y])) { lost.push(`${u},${v} covered`); continue }
      if (mode === 'mouse') continue
      take(sent)
      await f.tap([[x, y]]); await page.waitForTimeout(80)
      const s = take(sent), m = s.filter(o => o.t === 'm').at(-1)
      if (buttons(s) !== 'b0d,b0u' || !m || Math.abs(m.x - u) > 0.004 || Math.abs(m.y - v) > 0.008) lost.push(`${u},${v} clicked at ${m?.x.toFixed(3)},${m?.y.toFixed(3)} ${buttons(s)}`)
    }
    ok(!lost.length, `${vp.name} ${mode}: every edge of the PC is in reach without zooming ${lost.join('; ')}`)
    lost.length = 0
    for (const [u, v] of [[0, 0], [1, 0], [0, 1], [1, 1]]) {
      // one pinch, then two fingers pull the corner in view, or the trackpad's pointer goes to it
      const half = Math.min(60, stage.height / 3)
      if (!u && !v) await f.drag([[mid[0] - 20, mid[1]], [mid[0] + 20, mid[1]]], [[mid[0] - 70, mid[1]], [mid[0] + 70, mid[1]]])
      const at = async () => { const [x, y] = await corner(page, u, v); return [x, y, x + (u ? -14 : 14), y + (v ? -14 : 14)] }
      const seen = async () => { const [, , x, y] = await at(); return page.evaluate(([x, y]) => [-12, 0, 12].every(d => document.elementFromPoint(x + d, y + d)?.closest('.stage') && document.elementFromPoint(x + d, y - d)?.closest('.stage')), [x, y]) }
      const dx = u ? -80 : 80, dy = v ? -half : half
      for (let i = 0; i < 40; i++) {
        if (await seen()) { // a view pulled past its limits goes back: it is judged where it rests
          await page.locator('canvas.settling').waitFor({ state: 'detached' })
          if (await seen()) break
        }
        if (mode === 'touch') await f.drag([[mid[0] - 40 - dx / 2, mid[1] - dy / 2], [mid[0] + 40 - dx / 2, mid[1] - dy / 2]], [[mid[0] - 40 + dx / 2, mid[1] + dy / 2], [mid[0] + 40 + dx / 2, mid[1] + dy / 2]], { steps: 10, ms: 4 })
        else await f.drag([[mid[0] + dx, mid[1] + dy / 2]], [[mid[0] - dx, mid[1] - dy / 2]], { steps: 10, ms: 4 }) // the view follows the pointer
      }
      await page.waitForTimeout(60)
      const [x, y, px, py] = await at(), free = await seen()
      let clicked = true, why = ''
      if (free && mode === 'touch') {
        await page.waitForTimeout(500); take(sent)
        await f.tap([[px, py]]); await page.waitForTimeout(80)
        const s = take(sent), at = s.filter(o => o.t === 'm').at(-1)
        why = `${buttons(s)} ${at?.x.toFixed(2)},${at?.y.toFixed(2)}`
        clicked = buttons(s) === 'b0d,b0u' && Math.abs(at.x - u) < 0.1 && Math.abs(at.y - v) < 0.12
      }
      if (!free || !clicked) lost.push(`${u},${v} at ${Math.round(x)},${Math.round(y)} ${free ? 'not clicked ' + why : 'covered or outside'}`)
    }
    ok(!lost.length, `${vp.name} ${mode}: zoomed, every corner of the PC can be brought in view${mode === 'touch' ? ' and clicked' : ''} ${lost.join('; ')}`)
    await ctx.close()
  }
}

await start()
try {
  await Promise.all([phones.slice(0, 2), phones.slice(2, 4), phones.slice(4, 6), phones.slice(6)].map(async l => { for (const vp of l) await phone(vp) }))

  // a finger down during the turn: nothing stays pressed, the next tap is a plain click
  const { ctx, page, sent, errors: thrown } = await open({ width: 390, height: 844 })
  const f = await fingers(ctx, page)
  await page.getByRole('button', { name: 'Trascina', exact: true }).tap()
  await f.touch('touchStart', [[200, 400]]); await page.waitForTimeout(600); await f.touch('touchMove', [[260, 420]]); await page.waitForTimeout(60)
  await page.setViewportSize({ width: 844, height: 390 }); await f.touch('touchCancel', []); await page.waitForTimeout(500)
  let s = buttons(take(sent))
  ok(s === 'b0d,b0u', `rotation: a drag cut by the turn does not leave the button held (${s})`)
  const c = await page.locator('.stage canvas').boundingBox()
  ok(c.x >= -1 && c.y >= -1 && c.x + c.width <= 845 && c.y + c.height <= 391, 'rotation: the whole picture is in view')
  await f.tap([[c.x + c.width / 2, c.y + c.height / 2]]); await page.waitForTimeout(80)
  s = take(sent)
  const m = s.filter(o => o.t === 'm').at(-1)
  ok(buttons(s) === 'b0d,b0u' && Math.abs(m.x - 0.5) < 0.02 && Math.abs(m.y - 0.5) < 0.02, 'rotation: a tap in the middle clicks the middle of the PC')
  errors.push(...thrown)
} finally { await stop() }
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
