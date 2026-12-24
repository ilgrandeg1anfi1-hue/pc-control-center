// The remote desktop's page on phones, tablets and a PC, against a fake PC (fake-pc.mjs): it NEVER touches the real one.
// Usage: npm --prefix web run build && node tests/ui/remote-control.mjs [edge|webkit] [extra|dictation|phone|held|sizes|pc]   (no part: all; the parts can run side by side; screenshots: PCC_SHOTS=<folder>)
import assert from 'node:assert/strict'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { viewports } from './pw.mjs'
import { connect, fingers, op, start, stop, take, until } from './fake-pc.mjs'

const engine = process.argv[2] ?? 'edge', part = process.argv[3]
const shots = process.env.PCC_SHOTS ?? path.join(os.tmpdir(), 'pcc-remote-control')
fs.mkdirSync(shots, { recursive: true })

await start(engine)

/** Nothing sticks out, no two controls overlap, and with a finger no target is under 36 px. */
async function audit(page, name, touch = true) {
  await page.waitForTimeout(450)
  await page.screenshot({ path: path.join(shots, `${engine}-${name}.png`) })
  const bad = await page.evaluate(touch => {
    const out = [], vw = innerWidth, vh = innerHeight
    if (document.documentElement.scrollWidth > vw + 1) out.push('page scrolls sideways')
    const scope = document.querySelector('.panel') ?? document.querySelector('.rc')
    const list = [...scope.querySelectorAll('button, select, input')].filter(b => b.getBoundingClientRect().width && !b.closest('[inert]'))
    const scrolls = b => b.closest('.strip, .kb-scroll, .panel .body')
    const label = b => b.getAttribute('aria-label') || b.textContent.trim() || b.tagName
    for (const b of list) {
      const r = b.getBoundingClientRect()
      if (!scrolls(b) && (r.left < -1 || r.right > vw + 1 || r.top < -1 || r.bottom > vh + 1)) out.push(`outside: ${label(b)}`)
      if (touch && b.type !== 'checkbox' && !b.closest('.seg') && Math.min(r.width, r.height) < 35.5) out.push(`small: ${label(b)} ${Math.round(r.width)}x${Math.round(r.height)}`)
    }
    const fixed = list.filter(b => !scrolls(b)), rects = fixed.map(b => b.getBoundingClientRect())
    for (let i = 0; i < fixed.length; i++) for (let j = i + 1; j < fixed.length; j++) {
      const a = rects[i], b = rects[j]
      if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 2 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 2) out.push(`overlap: ${label(fixed[i])} / ${label(fixed[j])}`)
    }
    return out
  }, touch)
  assert.deepEqual(bad, [], name)
  console.log('ok  ', engine, name)
}

try {
  // ---- second screen: a tap clicks under the finger, also for who uses the trackpad on the PC's own screen; each keeps its mode
  if (!part || part === 'extra') {
  const trackpad = () => { localStorage.setItem('rd.place', 'right'); localStorage.setItem('rd.control', '{"mode":"mouse"}') }
  const { ctx, page, sent, errors } = await connect(viewports.phone, trackpad, null, '/desktop/extra')
  const box = await page.locator('.stage canvas').boundingBox()
  take(sent)
  await page.touchscreen.tap(box.x + box.width / 4, box.y + box.height / 4)
  await until('a click', () => op(sent, 3).length === 2)
  const s = take(sent), move = s.findIndex(o => o.t === 'm'), press = s.findIndex(o => o.t === 'b0d')
  assert.ok(move >= 0 && move < press, 'the pointer goes under the finger before the click')
  assert.ok(Math.abs(s[move].x - 0.25) < 0.01 && Math.abs(s[move].y - 0.25) < 0.01, `clicked at ${s[move].x}, ${s[move].y}`)
  await page.getByRole('button', { name: 'Trackpad', exact: true }).tap()
  assert.deepEqual(await page.evaluate(() => ['rd.control', 'rd.control.extra'].map(k => JSON.parse(localStorage.getItem(k)).mode)), ['mouse', 'mouse'])
  await page.locator('.modes button').last().tap()
  assert.deepEqual(await page.evaluate(() => ['rd.control', 'rd.control.extra'].map(k => JSON.parse(localStorage.getItem(k)).mode)), ['mouse', 'touch'])
  assert.deepEqual(errors, [])
  await ctx.close()
  console.log('ok  ', engine, 'second screen: touched where the finger is')
  }

  // ---- dictation: what is said is written on the PC; where the browser cannot listen, the phone keyboard opens for its own microphone
  if (!part || part === 'dictation') {
  const fake = standalone => {
    window.SpeechRecognition = window.webkitSpeechRecognition = class {
      start() { window.rec = this; this.onstart() }
      stop() { this.onend() }
      abort() {}
    }
    window.say = text => window.rec.onresult({ results: [[{ transcript: text }]] })
    if (standalone) Object.defineProperty(navigator, 'standalone', { value: true })
  }
  const typed = sent => take(sent).filter(o => o.t === 'txt').map(o => o.s).join('')
  for (const [name, v] of [['phone', viewports.phone], ['turned', viewports.phoneLand], ['small', { ...viewports.phone, width: 320, height: 568 }]]) {
    const { ctx, page, sent, errors } = await connect(v, fake, false)
    const btn = n => page.getByRole('button', { name: n, exact: true })
    await btn('Tastiera').tap()
    await audit(page, `dictation-${name}-keyboard`)
    await page.locator('.kb-glass').getByRole('button', { name: 'Dettatura' }).tap()
    await page.getByText('Parla…').waitFor()
    await page.evaluate(() => say('ciao dal telefono, questa è una frase piuttosto lunga'))
    await audit(page, `dictation-${name}`)
    assert.equal(typed(sent), '', 'nothing before the sentence is over')
    await btn('Ferma').tap()
    await page.getByText('piuttosto lunga').waitFor({ state: 'detached' })
    await page.waitForTimeout(100)
    assert.equal(typed(sent), 'ciao dal telefono, questa è una frase piuttosto lunga ')
    if (name === 'phone') { // connection lost while speaking: nothing half said is written, and the microphone closes
      await page.locator('.kb-glass').getByRole('button', { name: 'Dettatura' }).tap()
      await page.evaluate(() => say('a metà'))
      await page.pc.close()
      await page.locator('.notice').waitFor({ state: 'detached' })
      assert.equal(typed(sent), '')
    }
    assert.deepEqual(errors, [])
    await ctx.close()
  }
  const { ctx, page, errors } = await connect(viewports.phone, fake, true)
  await page.locator('.strip').getByRole('button', { name: 'Dettatura' }).evaluate(b => b.click())
  await page.getByText('Premi il microfono della tastiera').waitFor()
  await page.locator('.kb-bridge:focus').waitFor({ state: 'attached' })
  assert.equal(await page.evaluate(() => window.rec), undefined)
  assert.deepEqual(errors, [])
  await ctx.close()
  console.log('ok  ', engine, 'dictation')
  }

  // ---- phone, portrait: trackpad by default
  if (!part || part === 'phone') {
  const { ctx, page, sent, errors, sessions } = await connect(viewports.phone)
  const btn = name => page.getByRole('button', { name, exact: true })
  await audit(page, 'phone-trackpad')
  await page.locator('.surface').tap()
  await until('a click', () => op(sent, 3).length === 2)
  assert.deepEqual(op(sent, 3), [[3, 0, 1], [3, 0, 0]])
  await btn('Esc').first().tap()
  await until('Esc', () => op(sent, 0x10).length === 2)

  // paste: the text first, then Ctrl+V
  sent.length = 0
  await btn('Incolla dal telefono').tap()
  await until('Ctrl+V', () => op(sent, 0x10).length === 4)
  assert.ok(sent.findIndex(m => m.t === 'clip' && m.s === 'testo dal telefono') < sent.findIndex(m => Array.isArray(m) && m[0] === 0x10))
  assert.ok(sent.some(m => m.t === 'clip'))

  // text copied on the PC is offered here
  page.pc.send(JSON.stringify({ t: 'clip', s: 'testo dal PC' }))
  await btn('Copia qui').waitFor()
  await audit(page, 'phone-clipboard')
  await btn('Ignora').or(btn('Chiudi')).first().tap()

  // keyboard: typed text, a latched Ctrl
  await btn('Tastiera').tap()
  await page.locator('.kb-bridge:focus').waitFor({ state: 'attached' })
  sent.length = 0
  await page.keyboard.insertText('ciao')
  await until('typed text', () => op(sent, 0x11).length === 1)
  await btn('Ctrl').tap()
  assert.equal(await btn('Ctrl').getAttribute('aria-pressed'), 'true')
  await audit(page, 'phone-keyboard')
  await btn('Ctrl').tap(); await btn('Ctrl').tap()
  await btn('Chiudi tastiera').tap()

  // the keys: hold to edit, add, drag, remove; kept after a reload
  await page.locator('.dock').getByRole('button', { name: 'Tasti', exact: true }).tap()
  await audit(page, 'phone-keys')
  const first = page.locator('.panel .grid .tile').first(), box = await first.boundingBox()
  await page.mouse.move(box.x + 30, box.y + 30); await page.mouse.down(); await page.waitForTimeout(600); await page.mouse.up()
  await page.locator('.grid.editing').waitFor()
  await audit(page, 'phone-keys-edit')
  const order = () => page.evaluate(() => JSON.parse(localStorage.getItem('rd.keys.mouse')))
  await btn('Aggiungi Tastiera').tap()
  await btn('Fatto').tap()
  await page.locator('.panel').waitFor({ state: 'detached' })
  // its key opens the phone's keyboard, and the panel leaving must not take the focus from it
  await page.locator('.dock').getByRole('button', { name: 'Tasti', exact: true }).tap()
  await page.locator('.panel').getByRole('button', { name: 'Tastiera', exact: true }).tap()
  await page.waitForTimeout(500)
  assert.equal(await page.evaluate(() => document.activeElement.className.includes('kb-bridge')), true)
  await btn('Chiudi tastiera').tap()
  // holding a key of the strip edits them too, without pressing it
  sent.length = 0
  const s0 = await page.locator('.strip button').first().boundingBox()
  await page.mouse.move(s0.x + 30, s0.y + 25); await page.mouse.down(); await page.waitForTimeout(650); await page.mouse.up()
  await page.locator('.grid.editing').waitFor()
  assert.equal(op(sent, 0x10).length, 0)
  await btn('Aggiungi Taglia').tap()
  assert.equal((await order()).at(-1), 'cut')
  await page.locator('.panel .body').evaluate(b => b.scrollTo(0, 0))
  await page.waitForTimeout(400) // the tiles have settled
  const from = await page.locator('.grid.editing .tile').first().boundingBox(), target = await page.locator('.grid.editing .tile').nth(2).boundingBox()
  await page.mouse.move(from.x + 37, from.y + 35); await page.mouse.down(); await page.mouse.move(target.x + 37, target.y + 35, { steps: 6 }); await page.mouse.up()
  assert.equal((await order())[2], 'esc')
  await btn('Rimuovi Win').tap()
  assert.equal((await order()).includes('win'), false)
  await btn('Fatto').tap()

  await page.locator('.dock').getByRole('button', { name: 'Finestre' }).tap()
  await page.getByText('Relazione annuale').waitFor()
  await audit(page, 'phone-windows')
  await btn('Fatto').tap()
  await btn('Opzioni').tap()
  await page.getByText('Risoluzione').first().waitFor()
  await audit(page, 'phone-options')
  if (engine === 'edge') {
    // pulled down: a little and it stays, from the content when it is at the top it closes; scrolled content scrolls instead
    const f = await fingers(ctx, page), panel = page.locator('.panel'), body = page.locator('.panel .body')
    const b = await panel.boundingBox(), x = b.x + 60
    await f.drag([[x, b.y + 30]], [[x, b.y + 60]], { ms: 40 })
    await page.waitForTimeout(400)
    assert.equal(Math.round((await panel.boundingBox()).y), Math.round(b.y))
    await body.evaluate(e => e.scrollTo(0, 200))
    await f.drag([[x, b.y + 200]], [[x, b.y + 350]])
    await page.waitForTimeout(500)
    assert.equal(await panel.count(), 1)
    await body.evaluate(e => e.scrollTo(0, 0))
    await f.drag([[x, b.y + 80]], [[x, b.y + 300]])
    await panel.waitFor({ state: 'detached', timeout: 2000 })
  } else await btn('Fatto').tap()

  // direct touch: its own keys, a tap clicks there, then a turn of the phone keeps session and zoom
  await btn('Tocco').tap()
  await audit(page, 'phone-touch')
  sent.length = 0
  await page.locator('.stage').tap()
  await until('a click', () => op(sent, 3).length === 2)
  assert.deepEqual(take(sent).filter(o => o.t !== 'm').map(o => o.t), ['b0d', 'b0u'])
  await page.locator('.strip').getByRole('button', { name: 'Zoom' }).evaluate(b => b.click())
  const zoom = () => page.locator('.stage canvas').evaluate(c => c.style.transform.match(/scale\(([\d.]+)/)[1])
  assert.equal(await zoom(), '2.5')
  await page.setViewportSize({ width: 852, height: 393 })
  await audit(page, 'phone-turned-touch')
  assert.equal(await zoom(), '2.5')
  assert.equal(sessions(), 1)
  await btn('Trackpad').tap()
  await audit(page, 'phone-turned-trackpad')
  await btn('Tasti').tap(); await audit(page, 'phone-turned-keys'); await btn('Fatto').tap()
  await btn('Opzioni').tap(); await audit(page, 'phone-turned-options'); await btn('Fatto').tap()
  await btn('Tastiera').tap(); await audit(page, 'phone-turned-keyboard')
  await page.reload()
  await page.locator('.dot.ok').waitFor({ state: 'attached' })
  assert.equal((await order())[1], 'esc') // one place less: Win was removed
  assert.deepEqual(errors, [])
  await ctx.close()
  }

  // ---- a small phone, a common Android size, and tablets
  if (!part || part === 'sizes') for (const [name, v] of [['small', { ...viewports.phone, width: 320, height: 568 }], ['android', { ...viewports.phone, width: 412, height: 780 }], ['tablet', viewports.ipad], ['tablet-turned', viewports.ipadLand]]) {
    const s = await connect(v)
    await audit(s.page, name)
    await s.page.getByRole('button', { name: 'Tasti', exact: true }).tap()
    await audit(s.page, name + '-keys')
    assert.deepEqual(s.errors, [])
    await s.ctx.close()
  }

  // ---- a control that goes away while it is held: nothing may stay pressed, or go on repeating, on the PC (real touches: Edge only)
  if ((!part || part === 'held') && engine === 'edge') {
    const { ctx, page, sent, errors } = await connect(viewports.phone)
    const f = await fingers(ctx, page), btn = name => page.getByRole('button', { name, exact: true })
    const press = async name => { const b = await btn(name).boundingBox(); await f.touch('touchStart', [[b.x + b.width / 2, b.y + b.height / 2]]) }
    const turn = async (width, height) => { await page.setViewportSize({ width, height }); await page.waitForTimeout(400) }
    await press('Clic sinistro')
    await until('the press', () => op(sent, 3).length === 1)
    await turn(852, 393)
    assert.ok(op(sent, 0x30).length || op(sent, 3).at(-1)[2] === 0, 'the left button is let go when the phone is turned')
    await f.touch('touchEnd', [])
    await turn(393, 852)
    await btn('Tastiera').tap()
    await press('Freccia sinistra')
    await until('the key repeats', () => op(sent, 0x10).length > 4)
    await turn(852, 393)
    sent.length = 0
    await page.waitForTimeout(300)
    assert.equal(op(sent, 0x10).length, 0, 'the held key stops repeating when the phone is turned')
    await f.touch('touchEnd', [])
    assert.deepEqual(errors, [])
    await ctx.close()

    const pc = await connect(viewports.desktop)
    await pc.page.mouse.move(720, 4)
    await pc.page.locator('.top.open').waitFor()
    await pc.page.keyboard.down('KeyA')
    await pc.page.locator('.bar').getByRole('button', { name: 'Tasti', exact: true }).click()
    await pc.page.locator('.panel').waitFor()
    await pc.page.keyboard.up('KeyA')
    await pc.page.waitForTimeout(100)
    assert.equal(op(pc.sent, 0x10).at(-1)[3] & 1, 0, 'a key let go with a panel open is let go on the PC')
    await pc.ctx.close()
    console.log('ok   held')
  }

  // ---- someone else's PC: mouse, wheel and keyboard go straight through, the bar hides
  if (!part || part === 'pc') {
    const { ctx, page, sent, errors } = await connect(viewports.desktop)
    await page.mouse.move(720, 450)
    await page.waitForTimeout(900)
    await audit(page, 'pc', false)
    sent.length = 0
    await page.mouse.click(720, 450, { button: 'right' })
    await page.mouse.wheel(0, 100)
    await page.keyboard.press('Control+KeyF')
    await until('the keys', () => op(sent, 0x10).length === 4)
    await until('the wheel', () => op(sent, 4).length > 0)
    assert.deepEqual(op(sent, 3), [[3, 1, 1], [3, 1, 0]])
    await page.mouse.move(720, 4) // the handle, which the bar then covers
    await page.locator('.top.open').waitFor()
    await audit(page, 'pc-bar', false)
    await page.locator('.bar').getByRole('button', { name: 'Tasti', exact: true }).click()
    sent.length = 0
    await page.keyboard.press('KeyA') // a panel is open: not for the PC
    await audit(page, 'pc-keys', false)
    assert.equal(op(sent, 0x10).length, 0)
    await page.keyboard.press('Escape')
    await page.locator('.panel').waitFor({ state: 'detached' })
    await page.mouse.move(720, 500)
    await page.locator('.top:not(.open)').waitFor()
    assert.deepEqual(errors, [])
    await ctx.close()
  }
  console.log('all ok, screenshots in', shots)
} finally {
  await stop()
}
