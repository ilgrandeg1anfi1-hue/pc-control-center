// The touchpad, the soft keyboard and a lost connection on a phone, against a fake PC. Layouts: remote-control.mjs. Usage: node mobile.mjs
import { viewports } from './pw.mjs'
import { buttons, connect, fingers, start, stop, take } from './fake-pc.mjs'
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

await start()
try {
  const pc = await connect(viewports.phone), { ctx, page } = pc
  const f = await fingers(ctx, page)
  const p = await page.locator('.surface').boundingBox(), x = p.x + p.width / 2, y = p.y + p.height / 2
  const btn = name => page.getByRole('button', { name, exact: true })
  /** Runs a gesture on its own, then says what reached the PC. */
  const during = async (run, wait = 250) => { await page.waitForTimeout(400); take(pc.sent); await run(); await page.waitForTimeout(wait); return take(pc.sent) }
  const flat = s => s.map(o => o.t).filter((t, i, l) => t !== l[i - 1]).join(' ')

  let s = await during(() => f.drag([[x, y]], [[x + 30, y]], { steps: 15, ms: 30 }))
  let m = s.filter(o => o.t === 'm')
  ok(m.length >= 5 && m.at(-1).x > m[0].x && Math.abs(m.at(-1).y - m[0].y) < 0.002 && !buttons(s), `touchpad: a slow move moves the pointer, and does not click (${m.length} updates)`)
  s = await during(() => f.tap([[x, y]]))
  ok(buttons(s) === 'b0d,b0u', 'touchpad: tap = left click')
  s = await during(async () => { await f.touch('touchStart', [[x, y]]); await f.touch('touchMove', [[x + 4, y + 3]]); await f.touch('touchEnd', []) })
  ok(buttons(s) === 'b0d,b0u', 'touchpad: a tap that rolls a little still clicks')
  s = await during(() => f.tap([[x - 30, y], [x + 30, y]], 80))
  ok(buttons(s) === 'b1d,b1u', 'touchpad: two-finger tap = right click')
  s = await during(() => f.tap([[x, y]], 650))
  ok(buttons(s) === 'b1d,b1u', `touchpad: long press = right click (${buttons(s)})`)
  s = await during(() => f.tap([[x - 50, y], [x, y], [x + 50, y]], 80))
  ok(buttons(s) === 'b2d,b2u', 'touchpad: three-finger tap = middle click')
  s = await during(() => f.drag([[x - 30, y + 60], [x + 30, y + 60]], [[x - 30, y - 60], [x + 30, y - 60]]), 500)
  const w = s.filter(o => o.t === 'w')
  ok(w.length > 6 && w.every(o => o.dy < 0) && !buttons(s), `touchpad: two fingers scroll, and a flick goes on (${w.length} steps)`)
  await page.waitForTimeout(1500)
  s = await during(async () => { await f.tap([[x, y]], 40); await page.waitForTimeout(80); await f.drag([[x, y]], [[x + 60, y + 20]]) })
  ok(buttons(s) === 'b0d,b0u,b0d,b0u', `touchpad: tap, then tap and move = drag (${flat(s)})`)
  const keysDown = s => s.filter(o => /^k.*d$/.test(o.t)).map(o => o.t).join('+')
  const three = dy => [[x - 50, y + dy], [x, y + dy], [x + 50, y + dy]]
  s = await during(() => f.drag(three(60), three(-60)))
  ok(keysDown(s) === 'k5bd+kfd' && !buttons(s), `touchpad: three fingers up = Win+Tab (${keysDown(s)})`)
  s = await during(() => f.drag(three(-60), three(60)))
  ok(keysDown(s) === 'k5bd+k20d', `touchpad: three fingers down = Win+D (${keysDown(s)})`)

  // drag lock: held across strokes, dropped by a tap
  await page.locator('.strip').getByRole('button', { name: 'Trascina' }).evaluate(b => b.click())
  s = await during(async () => { await f.drag([[x, y]], [[x + 40, y]]); await f.drag([[x, y]], [[x + 40, y + 20]]) })
  ok(!/u/.test(buttons(s)), `drag lock: held through two strokes (${flat(s)})`)
  s = await during(() => f.tap([[x, y]]))
  ok(buttons(s) === 'b0u', `drag lock: a tap releases it (${buttons(s)})`)

  // ---- keyboard
  await btn('Tastiera').tap()
  await page.locator('.kb-bridge:focus').waitFor({ state: 'attached' })
  s = await during(() => page.keyboard.insertText('perché '))
  ok(s.find(o => o.t === 'txt')?.s === 'perché ', 'keyboard: text, accents included')
  s = await during(async () => { await btn('Ctrl').tap(); await page.keyboard.insertText('c') })
  ok(keysDown(s) === 'k2ed' && s.some(o => o.t === 'mod' && o.s === 'Ctrl') && await btn('Ctrl').getAttribute('aria-pressed') === 'false', `modifiers: Ctrl + typed c = Ctrl+C, then released (${flat(s)})`)
  s = await during(async () => { await btn('Shift').tap(); await f.tap([[x, y]]) })
  ok(flat(s).replace(/ ?m /g, ' ').trim() === 'mod b0d b0u mod' , `modifiers: Shift + tap = Shift+click (${flat(s)})`)
  ok(await page.evaluate(() => document.activeElement.classList.contains('kb-bridge')), 'keyboard: stays open while the touchpad and the key row are used')
  await page.evaluate(() => { const v = visualViewport; Object.defineProperty(v, 'height', { configurable: true, get: () => 420 }); v.dispatchEvent(new Event('resize')) })
  await page.waitForTimeout(150)
  const r = await btn('Ctrl').boundingBox()
  ok(r.y + r.height <= 421, `keyboard: the key row stays above the phone's keyboard (${Math.round(r.y + r.height)} of 420)`)
  const c = await page.locator('.stage canvas').boundingBox()
  ok(c.x >= -1 && c.x + c.width <= 394 && c.y >= 0 && c.height > 60, 'keyboard: the whole picture is still in view')
  await page.evaluate(() => { delete visualViewport.height; visualViewport.dispatchEvent(new Event('resize')) })
  await btn('Chiudi tastiera').tap()

  // ---- the connection drops and comes back by itself
  await pc.page.pc.close()
  await page.locator('.overlay').waitFor()
  ok(/Connessione persa|Riconnessione/.test(await page.locator('p.sr[aria-live]').textContent()), 'connection: the loss is announced to screen readers')
  await page.locator('.dot.ok').waitFor({ state: 'attached', timeout: 15000 })
  ok(pc.sessions() === 2, 'connection: back by itself')
  errors.push(...pc.errors)
} finally { await stop() }
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
