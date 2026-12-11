// Phone remote desktop: layouts, touchpad, gestures, soft keyboard, modifiers, panels, connection loss. Usage: node mobile.mjs <baseUrl> [outDir]
// Mouse and keyboard messages are recorded and dropped in the page: nothing is clicked or typed on the PC.
import { launch, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const b = await launch()

async function open(vp, init = () => {}) {
  const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
  await ctx.addInitScript(() => {
    localStorage.setItem('rd.mode', 'touch')
    localStorage.removeItem('rd.shortcuts')
    window.__sent = []
    const orig = WebSocket.prototype.send
    WebSocket.prototype.send = function (d) {
      const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null
      if (o && ['m', 'b', 'w', 'k', 'txt', 'clip'].includes(o.t)) { window.__sent.push(o); return }
      return orig.call(this, d)
    }
  })
  await ctx.addInitScript(init)
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  page.on('console', m => m.type() === 'error' && !/status of 40[13]|ERR_INTERNET_DISCONNECTED/.test(m.text()) && errors.push('console: ' + m.text()))
  await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.goto(base + '/desktop')
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
  const cdp = await ctx.newCDPSession(page)
  return { ctx, page, cdp }
}
const sent = page => page.evaluate(() => window.__sent.splice(0))
const touch = (cdp, type, points) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: points.map(([x, y], id) => ({ x, y, id })) })
async function drag(cdp, page, from, to, steps = 10, ms = 16) {
  await touch(cdp, 'touchStart', from)
  for (let i = 1; i <= steps; i++) {
    await page.waitForTimeout(ms)
    await touch(cdp, 'touchMove', from.map(([x, y], k) => [x + ((to[k][0] - x) * i) / steps, y + ((to[k][1] - y) * i) / steps]))
  }
  await touch(cdp, 'touchEnd', [])
}
const box = async (page, sel) => page.locator(sel).first().boundingBox()

// ---------------- portrait: a laptop (screen above, touchpad below, dock under the thumb)
{
  const vp = viewports.phone
  const { ctx, page, cdp } = await open(vp)
  ok(await page.locator('.remote.portrait').count() === 1, 'portrait: phone portrait layout')
  const view = await box(page, '.viewport'), pad = await box(page, '.pad'), bar = await box(page, '.bar')
  ok(view && Math.abs(view.width - vp.width) < 2 && view.y < 60, `portrait: screen at the top, full width (${view?.width}x${Math.round(view?.height)})`)
  ok(pad && pad.height > 250 && pad.y > view.y + view.height - 1, `portrait: touchpad under the screen (${Math.round(pad?.height)} px tall)`)
  ok(bar && bar.y + bar.height > vp.height - 2 && bar.y > pad.y, 'portrait: dock at the bottom')
  ok(!(await page.locator('.shortcuts').count()), 'portrait: key bar closed by default (room for the touchpad)')
  ok(await page.locator('.pad .hint').isVisible(), 'portrait: first-use hint on the touchpad')
  ok(!(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), 'portrait: no horizontal overflow')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait.png` })

  const cx = pad.x + pad.width / 2, cy = pad.y + pad.height / 3
  // a slow, short move must move the pointer, including the first pixels
  await sent(page)
  await drag(cdp, page, [[cx, cy]], [[cx + 30, cy]], 15, 30)
  let m = (await sent(page)).filter(o => o.t === 'm')
  ok(m.length >= 5, `touchpad: a slow 30 px move sends pointer updates (${m.length})`)
  ok(!m.some(o => o.t === 'b'), 'touchpad: moving does not click')
  ok(m.length && m.at(-1).x > m[0].x && Math.abs(m.at(-1).y - m[0].y) < 0.002, 'touchpad: pointer moved right only')
  ok(hasNoGap(m), 'touchpad: no jump between updates')
  function hasNoGap(list) { for (let i = 1; i < list.length; i++) if (Math.abs(list[i].x - list[i - 1].x) > 0.02) return false; return true }
  ok(!(await page.locator('.pad .hint').count()), 'touchpad: hint gone after first use')

  // tap = left click where the pointer is (no move)
  await sent(page)
  await touch(cdp, 'touchStart', [[cx, cy]]); await page.waitForTimeout(60); await touch(cdp, 'touchEnd', [])
  let s = await sent(page)
  // b carries the last sent pointer position (x,y), so a click cannot overtake the last move on another transport
  const bs = s.filter(o => o.t === 'b')
  ok(JSON.stringify(bs.map(({ t, b, d }) => ({ t, b, d }))) === JSON.stringify([{ t: 'b', b: 0, d: true }, { t: 'b', b: 0, d: false }]) && !s.some(o => o.t === 'm')
    && bs.every(o => o.x === m.at(-1).x && o.y === m.at(-1).y), 'touchpad: tap = left click where the pointer is, no move')

  // a thumb rolls while tapping: 8 px of movement is still a tap
  await page.waitForTimeout(400); await sent(page)
  await touch(cdp, 'touchStart', [[cx, cy]]); await touch(cdp, 'touchMove', [[cx + 5, cy + 3]]); await touch(cdp, 'touchMove', [[cx + 7, cy + 4]]); await touch(cdp, 'touchEnd', [])
  s = await sent(page)
  ok(s.filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u')).join() === '0d,0u', 'touchpad: a tap that moves 8 px still clicks')
  const rolled = s.filter(o => o.t === 'm').at(-1)

  // a slow 6 px nudge moves the pointer a little and does not click (a 10 px dead zone swallowed small moves, then lifting clicked)
  await page.waitForTimeout(400); await sent(page)
  await touch(cdp, 'touchStart', [[cx, cy]])
  for (let i = 1; i <= 6; i++) { await page.waitForTimeout(60); await touch(cdp, 'touchMove', [[cx + i, cy]]) }
  await touch(cdp, 'touchEnd', [])
  s = await sent(page)
  m = s.filter(o => o.t === 'm')
  ok(m.length >= 3 && m.at(-1).x > m[0].x && !s.some(o => o.t === 'b'), `touchpad: a slow 6 px nudge moves the pointer without clicking (${m.length} updates; ${s.filter(o => o.t !== "m").map(o => JSON.stringify(o)).join(" ")})`)
  ok(!rolled || Math.abs(rolled.x - m[0].x) < 0.002, 'touchpad: a rolled tap clicks where the pointer was, not where the roll took it')

  // a finger whose lift never arrived (rotation, system gesture) must not turn the next tap into a two-finger gesture
  await page.waitForTimeout(400); await sent(page)
  await page.evaluate(() => {
    const el = document.querySelector('.pad'); el.setPointerCapture = () => {}
    el.dispatchEvent(new PointerEvent('pointerdown', { pointerId: 99, pointerType: 'touch', isPrimary: true, clientX: 200, clientY: 700, bubbles: true }))
  })
  await page.waitForTimeout(600) // past the long press
  await sent(page)
  await touch(cdp, 'touchStart', [[cx, cy]]); await page.waitForTimeout(60); await touch(cdp, 'touchEnd', [])
  const lost = (await sent(page)).filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u')).join()
  // the lost finger's long press presses nothing (it waits to see lift or move): only the tap clicks
  ok(lost === '0d,0u', `touchpad: a lost finger does not block the next tap (${lost})`)

  // the pointer is always drawn on a phone touchpad, and big enough to see
  const cur = await page.locator('.screen .cursor').evaluate(e => ({ hidden: e.classList.contains('hidden'), h: e.getBoundingClientRect().height }))
  ok(!cur.hidden && cur.h >= 27, `touchpad: pointer visible and at least 28 px (${Math.round(cur.h)} px)`)

  // two-finger tap = right click
  await page.waitForTimeout(400); await sent(page)
  await touch(cdp, 'touchStart', [[cx - 30, cy], [cx + 30, cy]]); await page.waitForTimeout(80); await touch(cdp, 'touchEnd', [])
  s = await sent(page)
  ok(s.filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u')).join() === '2d,2u', 'touchpad: two-finger tap = right click')
  ok(await page.locator('.hud', { hasText: 'Clic destro' }).isVisible(), 'feedback: "Clic destro" shown')

  // two-finger scroll, with momentum after the fingers lift
  await page.waitForTimeout(400); await sent(page)
  await drag(cdp, page, [[cx - 30, cy + 100], [cx + 30, cy + 100]], [[cx - 30, cy - 60], [cx + 30, cy - 60]], 8, 12)
  const during = (await sent(page)).filter(o => o.t === 'w')
  await page.waitForTimeout(400)
  const after = (await sent(page)).filter(o => o.t === 'w')
  ok(during.length > 3 && during.every(o => o.dy > 0), `touchpad: fingers up = content up (natural scrolling: wheel down, ${during.length} steps)`)
  ok(after.length > 3, `touchpad: momentum keeps scrolling after a flick (${after.length} more steps)`)
  await page.waitForTimeout(1500); await sent(page)

  // hold the left key and move a finger: drag
  const lk = await box(page, '.pad-keys button:first-child')
  await touch(cdp, 'touchStart', [[lk.x + 40, lk.y + 20]])
  await page.waitForTimeout(50)
  await touch(cdp, 'touchStart', [[lk.x + 40, lk.y + 20], [cx, cy]])
  for (let i = 1; i <= 6; i++) { await page.waitForTimeout(20); await touch(cdp, 'touchMove', [[lk.x + 40, lk.y + 20], [cx + i * 8, cy + i * 4]]) }
  await touch(cdp, 'touchEnd', [[lk.x + 40, lk.y + 20]])
  await touch(cdp, 'touchEnd', [])
  s = (await sent(page)).filter(o => o.t !== 'w').map(o => o.t === 'b' ? `b${o.b}${o.d ? 'd' : 'u'}` : o.t)
  ok(s[0] === 'b0d' && s.includes('m') && s.at(-1) === 'b0u', 'touchpad: hold left key + move = drag (' + [...new Set(s)].join(' ') + ')')

  // long press on the pad, then move: drag
  await page.waitForTimeout(400); await sent(page)
  await touch(cdp, 'touchStart', [[cx, cy]]); await page.waitForTimeout(650)
  for (let i = 1; i <= 5; i++) { await page.waitForTimeout(20); await touch(cdp, 'touchMove', [[cx + i * 8, cy]]) }
  await touch(cdp, 'touchEnd', [])
  s = (await sent(page)).map(o => o.t === 'b' ? `b${o.b}${o.d ? 'd' : 'u'}` : o.t)
  ok(s[0] === 'b0d' && s.includes('m') && s.at(-1) === 'b0u', 'touchpad: long press + move = drag')

  // long press on the pad, lifted without moving: right click
  await page.waitForTimeout(400); await sent(page)
  await touch(cdp, 'touchStart', [[cx, cy]]); await page.waitForTimeout(650); await touch(cdp, 'touchEnd', [])
  s = (await sent(page)).filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u'))
  ok(s.join() === '2d,2u', `touchpad: long press, then lift = right click (${s.join()})`)

  // three fingers: tap = middle click; swipe up = Task View (Win+Tab); swipe down = desktop (Win+D)
  const three = [[cx - 50, cy], [cx, cy], [cx + 50, cy]]
  await page.waitForTimeout(400); await sent(page)
  await touch(cdp, 'touchStart', three); await page.waitForTimeout(80); await touch(cdp, 'touchEnd', [])
  s = (await sent(page)).filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u'))
  ok(s.join() === '1d,1u', `touchpad: three-finger tap = middle click (${s.join()})`)
  await page.waitForTimeout(400); await sent(page)
  await drag(cdp, page, three.map(([x, y]) => [x, y + 60]), three.map(([x, y]) => [x, y - 60]), 8, 12)
  s = await sent(page)
  ok(s.filter(o => o.t === 'k' && o.d).map(o => o.c).join('+') === 'MetaLeft+Tab' && !s.some(o => o.t === 'b' || o.t === 'w'), 'touchpad: three fingers up = Win+Tab, no click or scroll')
  await page.waitForTimeout(400); await sent(page)
  await drag(cdp, page, three.map(([x, y]) => [x, y - 60]), three.map(([x, y]) => [x, y + 60]), 8, 12)
  s = await sent(page)
  ok(s.filter(o => o.t === 'k' && o.d).map(o => o.c).join('+') === 'MetaLeft+KeyD', 'touchpad: three fingers down = Win+D')

  // click lock: the button stays down across strokes, a tap drops it
  await page.waitForTimeout(400); await sent(page)
  await page.getByRole('button', { name: 'Blocca il clic per trascinare' }).click()
  await drag(cdp, page, [[cx, cy]], [[cx + 40, cy]], 6, 16)
  await drag(cdp, page, [[cx, cy]], [[cx + 40, cy + 20]], 6, 16)
  s = (await sent(page)).map(o => o.t === 'b' ? `b${o.b}${o.d ? 'd' : 'u'}` : o.t)
  ok(s[0] === 'b0d' && s.filter(x => x === 'm').length > 6 && !s.slice(1).some(x => x.startsWith('b')), `click lock: left held through two strokes (${[...new Set(s)].join(' ')})`)
  await touch(cdp, 'touchStart', [[cx, cy]]); await page.waitForTimeout(60); await touch(cdp, 'touchEnd', [])
  s = (await sent(page)).filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u'))
  ok(s.join() === '0u' && await page.getByRole('button', { name: 'Blocca il clic per trascinare' }).getAttribute('aria-pressed') === 'false', `click lock: a tap releases it (${s.join()})`)

  // precision pointer: the same swipe moves the pointer much less
  const span = async () => {
    await page.waitForTimeout(300); await sent(page)
    await drag(cdp, page, [[cx - 60, cy]], [[cx + 60, cy]], 12, 16)
    const m = (await sent(page)).filter(o => o.t === 'm')
    return m.length ? m.at(-1).x - m[0].x : 0
  }
  const normal = await span()
  await page.getByRole('button', { name: 'Puntatore di precisione' }).click()
  const fine = await span()
  await page.getByRole('button', { name: 'Puntatore di precisione' }).click()
  ok(fine > 0 && fine < normal / 2.5, `precision: same swipe moves ${(fine * 100).toFixed(1)}% of the screen instead of ${(normal * 100).toFixed(1)}%`)

  // direct touch on the picture still clicks there, with a visible ripple
  await page.waitForTimeout(400); await sent(page)
  await page.touchscreen.tap(view.x + view.width * 0.25, view.y + view.height * 0.5)
  s = await sent(page)
  ok(s[0]?.t === 'm' && Math.abs(s[0].x - 0.25) < 0.02 && s.filter(o => o.t === 'b').length === 2, 'screen: tap on the picture clicks at that point')
  ok(await page.locator('.ripple').count() > 0, 'feedback: tap ripple')

  // magnifier follows the pointer
  await page.getByRole('button', { name: 'Ingrandisci attorno al puntatore' }).click()
  const scaled = await page.evaluate(() => /scale\(2\.5\)/.test(document.querySelector('.screen').getAttribute('style')))
  ok(scaled, 'magnifier: 2.5× around the pointer')
  await page.getByRole('button', { name: 'Riduci lo schermo' }).click()

  // ---- keyboard
  await page.getByRole('button', { name: 'Tastiera' }).click()
  ok(await page.locator('.keyrow').isVisible(), 'keyboard: modifier/key row shown with the keyboard')
  ok(await page.evaluate(() => document.activeElement?.classList.contains('kbd')), 'keyboard: field focused (soft keyboard opens)')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait-keyboard.png` })
  await sent(page)
  const setVal = (v, type = 'insertText') => page.evaluate(([v, type]) => { const k = document.querySelector('.kbd'); k.value = v; k.dispatchEvent(new InputEvent('input', { inputType: type, bubbles: true })) }, [v, type])
  const S = '··'
  await setVal(S + 't'); await setVal(S + 'te'); await setVal(S + 'teh'); await setVal(S + 'teh ')
  await setVal(S + 'the ', 'insertReplacementText') // iOS autocorrect
  s = await sent(page)
  const typed = s.map(o => o.t === 'txt' ? o.s : o.t === 'k' && o.d ? `[${o.c}]` : '').join('')
  ok(typed === 'teh [Backspace][Backspace][Backspace]he ', 'keyboard: autocorrect replaced on the PC too: ' + JSON.stringify(typed))
  // Gboard composition: the word grows inside one composition
  await page.evaluate(() => document.querySelector('.kbd').dispatchEvent(new CompositionEvent('compositionstart')))
  const base0 = await page.evaluate(() => document.querySelector('.kbd').value)
  for (const w of ['c', 'ci', 'cia', 'ciao']) await setVal(base0 + w, 'insertCompositionText')
  await page.evaluate(() => document.querySelector('.kbd').dispatchEvent(new CompositionEvent('compositionend')))
  s = await sent(page)
  ok(s.filter(o => o.t === 'txt').map(o => o.s).join('') === 'ciao' && !s.some(o => o.t === 'k'), 'keyboard: IME composition types the word once')
  // backspace on an "empty" field still reaches the PC (sentinel)
  const v0 = await page.evaluate(() => document.querySelector('.kbd').value)
  await setVal(v0.slice(0, -1), 'deleteContentBackward')
  s = await sent(page)
  ok(s.some(o => o.t === 'k' && o.c === 'Backspace' && o.d), 'keyboard: ⌫ reaches the PC')
  // Ctrl latched + "c" typed = Ctrl+C
  await page.getByRole('button', { name: 'Ctrl', exact: true }).click()
  ok(await page.getByRole('button', { name: 'Ctrl', exact: true }).getAttribute('aria-pressed') === 'true', 'modifiers: Ctrl latched')
  const v1 = await page.evaluate(() => document.querySelector('.kbd').value)
  await setVal(v1 + 'c')
  s = (await sent(page)).map(o => o.t === 'k' ? `${o.c}${o.d ? '↓' : '↑'}` : o.t)
  ok(s.join(' ') === 'ControlLeft↓ KeyC↓ KeyC↑ ControlLeft↑', 'modifiers: Ctrl + typed c = Ctrl+C (' + s.join(' ') + ')')
  ok(await page.getByRole('button', { name: 'Ctrl', exact: true }).getAttribute('aria-pressed') === 'false', 'modifiers: released after one use')
  ok(await page.locator('.hud', { hasText: 'Ctrl + C' }).isVisible(), 'feedback: "Ctrl + C" shown')
  // Maiusc latched + tap on the pad = Maiusc+click (range selection)
  await page.getByRole('button', { name: 'Maiusc' }).click(); await sent(page)
  await page.waitForTimeout(350)
  await touch(cdp, 'touchStart', [[cx, cy]]); await page.waitForTimeout(60); await touch(cdp, 'touchEnd', [])
  s = (await sent(page)).map(o => o.t === 'k' ? `${o.c}${o.d ? '↓' : '↑'}` : o.t === 'b' ? `b${o.b}${o.d ? '↓' : '↑'}` : o.t)
  ok(s.join(' ') === 'ShiftLeft↓ b0↓ b0↑ ShiftLeft↑', 'modifiers: Maiusc + tap = Maiusc+click (' + s.join(' ') + ')')
  ok(await page.evaluate(() => document.activeElement?.classList.contains('kbd')), 'keyboard: stays open while using the touchpad and the key row')
  // a key from the row
  await page.locator('.rowkeys button', { hasText: 'Esc' }).click()
  s = await sent(page)
  ok(s.some(o => o.t === 'k' && o.c === 'Escape' && o.d), 'key row: Esc')
  // soft keyboard open: the view follows the visible area (iOS keyboard simulated)
  await page.evaluate(() => {
    const vv = window.visualViewport
    Object.defineProperty(vv, 'height', { configurable: true, get: () => 420 })
    vv.dispatchEvent(new Event('resize'))
  })
  await page.waitForTimeout(100)
  const rb = await box(page, '.remote'), db = await box(page, '.bar')
  ok(Math.round(rb.height) === 420 && db.y + db.height <= 421, `keyboard: dock and key row stay above the soft keyboard (view ${Math.round(rb.height)} px)`)
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait-kbd-open.png` })
  await page.evaluate(() => { delete window.visualViewport.height; window.visualViewport.dispatchEvent(new Event('resize')) })
  await page.getByRole('button', { name: 'Tastiera' }).click()

  // ---- windows panel (reads the real list; nothing is clicked)
  await page.getByRole('button', { name: 'Finestre aperte sul PC' }).click()
  await page.locator('.wins li').first().waitFor({ timeout: 5000 }).catch(() => {})
  const n = await page.locator('.wins li').count()
  ok(n > 0, `windows: ${n} open windows listed`)
  ok(await page.locator('.wins li').first().getByRole('button', { name: /^Riduci a icona/ }).isVisible(), 'windows: minimize / maximize / close per window')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait-windows.png` })
  await page.getByRole('button', { name: 'Finestre aperte sul PC' }).click()

  // ---- settings: pointer speed, natural scrolling, media
  await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()
  ok(await page.getByLabel(/Velocità del puntatore/).isVisible(), 'settings: pointer speed')
  ok(await page.getByLabel(/Scorrimento naturale/).isVisible(), 'settings: natural scrolling switch')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait-settings.png` })
  await page.getByRole('button', { name: 'Impostazioni del desktop remoto' }).click()

  // ---- key bar
  await page.getByRole('button', { name: 'Tasti', exact: true }).click()
  ok(await page.locator('.shortcuts button', { hasText: 'Alt+Tab' }).isVisible() && await page.locator('.keyrow').isVisible(), 'key bar: groups and key row')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait-keys.png` })
  ok(!(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), 'key bar: no horizontal overflow')

  // ---- connection: heartbeat, silent network loss, return
  ok(await page.waitForFunction(() => / \d+ ms/.test(document.querySelector('.state')?.textContent ?? ''), null, { timeout: 5000 }).then(() => true, () => false), 'connection: heartbeat round trip shown')
  await cdp.send('Network.enable')
  await cdp.send('Network.emulateNetworkConditions', { offline: true, latency: 0, downloadThroughput: 0, uploadThroughput: 0 })
  const off = Date.now()
  const noticed = await page.locator('.overlay', { hasText: 'Connessione persa' }).waitFor({ timeout: 15000 }).then(() => Date.now() - off, () => null)
  ok(noticed !== null && noticed < 9000, `connection: silent network loss noticed in ${noticed} ms`)
  ok((await page.locator('p.sr[aria-live]').textContent())?.includes('Connessione persa'), 'connection: the loss is announced to screen readers')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-portrait-lost.png` })
  await page.waitForTimeout(4000) // backoff grows while offline
  await cdp.send('Network.emulateNetworkConditions', { offline: false, latency: 0, downloadThroughput: -1, uploadThroughput: -1 })
  const on = Date.now()
  await page.evaluate(() => window.dispatchEvent(new Event('online')))
  const back = await page.waitForFunction(() => !document.querySelector('.overlay') && document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 }).then(() => Date.now() - on, () => null)
  ok(back !== null && back < 3000, `connection: live again ${back} ms after the network returns`)
  await ctx.close()
}

// ---------------- landscape: the picture takes the whole height, controls in a rail
{
  const vp = viewports.phoneLand
  const { ctx, page } = await open(vp)
  ok(await page.locator('.remote.landscape').count() === 1, 'landscape: phone landscape layout')
  const scr = await box(page, '.screen'), bar = await box(page, '.bar')
  ok(scr && Math.round(scr.height) >= vp.height - 2, `landscape: picture uses the full height (${Math.round(scr?.height)} of ${vp.height} px)`)
  ok(bar && bar.x + bar.width > vp.width - 2 && bar.height > vp.height - 2, 'landscape: controls in a rail on the right')
  ok(scr.x + scr.width <= bar.x + 1, 'landscape: the rail does not cover the picture')
  const rail = await page.locator('.bar button').evaluateAll(l => l.map(e => e.getBoundingClientRect()).every(r => r.width >= 40 && r.height >= 40))
  ok(rail, 'landscape: rail controls at least 40 px')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-landscape.png` })
  await page.getByRole('button', { name: 'Finestre aperte sul PC' }).click()
  await page.locator('.wins li').first().waitFor({ timeout: 5000 }).catch(() => {})
  const mb = await box(page, '.menu')
  ok(mb.x + mb.width <= bar.x + 1, 'landscape: panel opens beside the rail')
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-landscape-windows.png` })
  await page.getByRole('button', { name: 'Finestre aperte sul PC' }).click()
  await page.getByRole('button', { name: 'Tasti', exact: true }).click()
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/mobile-landscape-keys.png` })
  ok(!(await page.evaluate(() => document.documentElement.scrollWidth > innerWidth + 1)), 'landscape: no horizontal overflow')
  await ctx.close()
}

// ---------------- desktop browser keeps its layout
{
  const ctx = await b.newContext({ viewport: viewports.desktop })
  const page = await ctx.newPage()
  await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.goto(base + '/desktop')
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
  ok(await page.locator('.remote.wide').count() === 1 && !(await page.locator('.pad').count()), 'desktop: wide layout, no touchpad')
  const bar = await box(page, '.bar')
  ok(bar.y < 5, 'desktop: toolbar on top')
  ok(await page.locator('.shortcuts button', { hasText: 'Alt+Tab' }).isVisible(), 'desktop: key bar on by default')
  ok(!(await page.locator('.keyrow').count()), 'desktop: no phone key row')
  await ctx.close()
}

await b.close()
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
