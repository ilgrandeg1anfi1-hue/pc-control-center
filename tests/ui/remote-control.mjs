// The remote desktop's page on phones, tablets and a PC, against a fake PC (fake-pc.mjs): it NEVER touches the real one.
// Usage: npm --prefix web run build && node tests/ui/remote-control.mjs [edge|webkit] [extra|pad|dictation|phone|typing|options|sound|files|held|hands|glass|sizes|pc]   (no part: all; the parts can run side by side; screenshots: PCC_SHOTS=<folder>)
import assert from 'node:assert/strict'
import fs from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { viewports } from './pw.mjs'
import { api, connect, fingers, hands, op, start, stop, take, until, uploads } from './fake-pc.mjs'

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
    const scrolls = b => b.closest('.panel .body')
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
    if (name !== 'turned') await btn('Altri tasti').tap() // turned, there is room for it in the first row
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
  await page.locator('.dock').getByRole('button', { name: 'Azioni' }).tap()
  await page.locator('.panel').getByRole('button', { name: 'Detta', exact: true }).tap()
  await page.getByText('Premi il microfono della tastiera').waitFor()
  await page.locator('.kb-bridge:focus').waitFor({ state: 'attached' })
  assert.equal(await page.evaluate(() => window.rec), undefined)
  assert.deepEqual(errors, [])
  await ctx.close()
  console.log('ok  ', engine, 'dictation')
  }

  // ---- phone, portrait: trackpad by default
  if (!part || part === 'phone') {
  // last seen with a grey screen: the room is blue all the same
  const { ctx, page, sent, errors, sessions } = await connect(viewports.phone, () => localStorage.setItem('ambient', '["hsl(0 0% 18%)","hsl(0 0% 18%)","hsl(0 0% 18%)"]'))
  const btn = name => page.getByRole('button', { name, exact: true })
  const panel = page.locator('.panel'), inPanel = name => panel.getByRole('button', { name, exact: true })
  const open = async name => { await btn(name).tap(); await panel.waitFor() }
  const closed = () => panel.waitFor({ state: 'detached', timeout: 2000 })
  await audit(page, 'phone-trackpad')
  // the same room as the rest of the app, whatever the PC shows: nothing of another colour over it
  assert.deepEqual(await page.evaluate(() => {
    const [app, here] = ['body .ambient:not(.inside)', '.rc > .ambient'].map(s => getComputedStyle(document.querySelector(s)).backgroundImage)
    return [here === app, document.querySelectorAll('.rc > canvas').length, document.querySelector('.rc').style.getPropertyValue('--room')]
  }), [true, 0, 'hsl(216 55% 30%)'])
  // Safari enlarges a canvas from its size on the page: laid out smaller than its pixels, a zoomed picture is a blur
  assert.equal(await page.locator('.stage canvas').evaluate(c => Math.round(c.offsetWidth * devicePixelRatio)), 1920)
  await page.locator('.surface').tap()
  await until('a click', () => op(sent, 3).length === 2)
  assert.deepEqual(op(sent, 3), [[3, 0, 1], [3, 0, 0]])
  // the four keys of the mouse are always there, by name
  sent.length = 0
  for (const name of ['Clic sinistro', 'Clic con la rotella', 'Clic destro']) await btn(name).tap()
  await until('the three buttons', () => op(sent, 3).length === 6)
  assert.deepEqual(op(sent, 3).filter(m => m[2]).map(m => m[1]), [0, 2, 1])
  sent.length = 0
  await btn('Trascina').tap()
  await until('the button held', () => op(sent, 3).length === 1)
  assert.equal(await btn('Trascina').getAttribute('aria-pressed'), 'true')
  await btn('Trascina').tap()
  await until('the button let go', () => op(sent, 3).length === 2)

  // a shortcut does its thing and gets out of the way
  sent.length = 0
  await open('Azioni')
  await inPanel('Esc').tap()
  await until('Esc', () => op(sent, 0x10).length === 2)
  await closed()

  // paste: the text first, then Ctrl+V
  sent.length = 0
  await open('Azioni')
  await inPanel('Incolla testo').tap()
  await until('Ctrl+V', () => op(sent, 0x10).length === 4)
  assert.ok(sent.findIndex(m => m.t === 'clip' && m.s === 'testo dal telefono') < sent.findIndex(m => Array.isArray(m) && m[0] === 0x10))
  assert.ok(sent.some(m => m.t === 'clip'))
  await closed()

  // text copied on the PC is offered here
  page.pc.send(JSON.stringify({ t: 'clip', s: 'testo dal PC' }))
  await btn('Copia qui').waitFor()
  await audit(page, 'phone-clipboard')
  await btn('Ignora').or(btn('Chiudi')).first().tap()

  // the PC keeps 100,000 characters: a longer text is cut, and it is said
  await page.evaluate(() => { navigator.clipboard.readText = async () => 'x'.repeat(1_200_000) })
  sent.length = 0
  await open('Azioni')
  await inPanel('Incolla testo').tap()
  await page.getByText('copiati solo i primi 100.000').first().waitFor()
  await until('the long text', () => sent.some(m => m.t === 'clip'))
  assert.equal(sent.find(m => m.t === 'clip').s.length, 100_000)
  await closed()

  // keyboard: typed text, a latched Ctrl
  await btn('Tastiera').tap()
  await page.locator('.kb-bridge:focus').waitFor({ state: 'attached' })
  sent.length = 0
  await page.keyboard.insertText('ciao')
  await until('typed text', () => op(sent, 0x11).length === 1)
  // a dead key of a real keyboard is left to the field, which writes the accented letter
  assert.equal(await page.evaluate(() => document.activeElement.dispatchEvent(new KeyboardEvent('keydown', { key: 'Dead', code: 'BracketLeft', bubbles: true, cancelable: true }))), true)
  assert.equal(op(sent, 0x10).length, 0)
  await btn('Ctrl').tap()
  assert.equal(await btn('Ctrl').getAttribute('aria-pressed'), 'true')
  await audit(page, 'phone-keyboard')
  await btn('Ctrl').tap(); await btn('Ctrl').tap()
  await btn('Altri tasti').tap()
  await audit(page, 'phone-keyboard-more')
  // the phone puts its keyboard away: the row of keys leaves with it
  await page.evaluate(() => document.activeElement.blur())
  await page.locator('.kb-glass').waitFor({ state: 'detached', timeout: 2000 })

  // the shortcuts: hold to edit, add, drag, remove; kept after a reload
  await open('Azioni')
  await audit(page, 'phone-keys')
  sent.length = 0
  const own = page.locator('.panel .grid.own .tile'), box = await own.first().boundingBox()
  await page.mouse.move(box.x + 30, box.y + 30); await page.mouse.down(); await page.waitForTimeout(600); await page.mouse.up()
  await page.locator('.grid.editing').waitFor()
  assert.equal(op(sent, 0x10).length, 0, 'the hold that edits does not press the key')
  await audit(page, 'phone-keys-edit')
  const order = () => page.evaluate(() => JSON.parse(localStorage.getItem('rd.keys')))
  await btn('Aggiungi Taglia').tap()
  assert.equal((await order()).at(-1), 'cut')
  await page.locator('.panel .body').evaluate(b => b.scrollTo(0, 0))
  await page.waitForTimeout(400) // the tiles have settled
  const second = (await order())[1], from = await own.nth(1).boundingBox(), target = await own.nth(2).boundingBox()
  await page.mouse.move(from.x + 37, from.y + 35); await page.mouse.down(); await page.mouse.move(target.x + 37, target.y + 35, { steps: 6 }); await page.mouse.up()
  assert.equal((await order())[2], second)
  await btn('Rimuovi Menu Start').tap()
  assert.equal((await order()).includes('win'), false)
  await btn('Fatto').tap()
  await closed()

  // the windows: icon and name of the app; two of the same app are told apart by their titles; the rest by holding one
  const asked = []
  page.on('request', r => { if (r.method() === 'POST' && r.url().includes('/windows/')) asked.push(r.url().split('/').at(-1) + r.postData()) })
  await open('Finestre')
  await inPanel('Word').waitFor()
  assert.deepEqual((await panel.locator('li .name').allTextContents()), ['Desktop', 'Word', 'Outlook', 'Bilancio.xlsx - Excel', 'Spese 2026.xlsx - Excel'])
  await audit(page, 'phone-windows')
  const word = await inPanel('Word').boundingBox()
  await page.mouse.move(word.x + 30, word.y + 30); await page.mouse.down(); await page.waitForTimeout(600); await page.mouse.up()
  await inPanel('Riduci').waitFor()
  await audit(page, 'phone-windows-hold')
  await inPanel('Riduci').tap()
  await inPanel('Outlook').tap()
  await closed()
  await until('the window comes to the front', () => asked.length === 2)
  assert.deepEqual(asked, ['show{"handle":1,"show":"min"}', 'focus{"handle":2}'], 'the hold does not also bring the window to the front')

  await open('Opzioni')
  for (const [tab, what] of [['Controllo', 'Velocità del puntatore'], ['Immagine', 'Risoluzione'], ['Audio', '40%'], ['Altro', 'Copia report della connessione']]) {
    await inPanel(tab).tap()
    await panel.getByText(what).first().waitFor()
    await audit(page, 'phone-options-' + tab.toLowerCase())
  }
  assert.equal(await panel.getByRole('button', { name: /^Web(RTC|Socket)$/ }).count(), 0, 'the connection is chosen by itself')
  if (engine === 'edge') {
    // pulled down: a little and it stays, from the content when it is at the top it closes; scrolled content scrolls instead
    await inPanel('Controllo').tap()
    const f = await fingers(ctx, page), body = page.locator('.panel .body')
    await page.waitForTimeout(500)
    const b = await panel.boundingBox(), x = b.x + 60
    await f.drag([[x, b.y + 30]], [[x, b.y + 60]], { ms: 40 })
    await page.waitForTimeout(400)
    assert.equal(Math.round((await panel.boundingBox()).y), Math.round(b.y))
    await body.evaluate(e => e.scrollTo(0, 200))
    await f.drag([[x, b.y + 200]], [[x, b.y + 350]])
    await page.waitForTimeout(500)
    assert.equal(await panel.count(), 1)
    await body.evaluate(e => e.scrollTo(0, 0))
    await f.drag([[x, b.y + 80]], [[x, b.y + 500]]) // past the point where it closes at any speed: a busy PC slows this finger down
    await closed()
  } else await btn('Fatto').tap()

  // direct touch: a tap clicks there
  await btn('Tocco').tap()
  // on its way to its new place the picture takes no touch: it would click elsewhere than where it is seen
  assert.equal(await page.evaluate(() => { const a = document.querySelector('.stage').getAnimations(); a.forEach(x => (x.playbackRate = 0.02)); return a.length }), 1)
  const way = await page.locator('.stage canvas').boundingBox()
  take(sent)
  await page.touchscreen.tap(way.x + way.width / 2, way.y + way.height / 2)
  await page.waitForTimeout(150)
  assert.deepEqual(take(sent), [])
  await page.evaluate(() => document.querySelector('.stage').getAnimations().forEach(x => x.finish()))
  await audit(page, 'phone-touch')
  sent.length = 0
  await page.locator('.stage').tap()
  await until('a click', () => op(sent, 3).length === 2)
  assert.deepEqual(take(sent).filter(o => o.t !== 'm').map(o => o.t), ['b0d', 'b0u'])
  // the keys of the mouse choose what the next touch does, once
  await btn('Clic destro').tap()
  assert.equal(await btn('Clic destro').getAttribute('aria-pressed'), 'true')
  await page.waitForTimeout(600)
  const mid = b => b.x + b.width / 2, drop = await page.locator('.buttons .lens').boundingBox()
  assert.ok(Math.abs(mid(drop) - mid(await btn('Clic destro').boundingBox())) < 1, 'the drop of glass is on the chosen key')
  await page.locator('.stage').tap()
  await until('a right click', () => op(sent, 3).length === 2)
  assert.deepEqual(op(sent, 3), [[3, 1, 1], [3, 1, 0]])
  assert.equal(await btn('Clic sinistro').getAttribute('aria-pressed'), 'true')
  if (engine === 'edge') { // held and moved: the lens shows the point, the finger goes slower than the pointer's target, and the click is where it lifts
    const f = await fingers(ctx, page), c = await page.locator('.stage canvas').boundingBox()
    const x = c.x + c.width / 2, y = c.y + c.height / 2
    await page.waitForTimeout(500); take(sent)
    await f.touch('touchStart', [[x, y]]); await page.waitForTimeout(600)
    await page.locator('.loupe').waitFor()
    for (let i = 1; i <= 10; i++) { await page.waitForTimeout(30); await f.touch('touchMove', [[x + 3 * i, y]]) }
    await page.waitForTimeout(100)
    await page.screenshot({ path: path.join(shots, `${engine}-phone-lens.png`) })
    await f.touch('touchEnd', [])
    await page.locator('.loupe').waitFor({ state: 'detached' })
    const s = take(sent), at = s.filter(o => o.t === 'm').at(-1).x
    assert.equal(s.filter(o => o.t[0] === 'b').map(o => o.t).join(), 'b0d,b0u')
    assert.ok(at > 0.51 && at < 0.5 + 30 / c.width, `30 px of finger moved the point by ${Math.round((at - 0.5) * c.width)}`)
    // the drop of glass, carried along the keys of the mouse, chooses the one it is left on
    const k = await btn('Clic sinistro').boundingBox(), to = await btn('Trascina').boundingBox()
    await f.drag([[mid(k), k.y + 20]], [[mid(to), k.y + 20]], { steps: 12 })
    await page.locator('.buttons [aria-pressed="true"]', { hasText: 'Trascina' }).waitFor()
    await btn('Clic sinistro').tap()
  }

  // the zoom is kept when the phone is turned, says how much it is, and one tap undoes it
  const zoom = () => page.locator('.stage canvas').evaluate(c => {
    const s = c.parentElement, { paddingLeft: l, paddingRight: r } = getComputedStyle(s), fits = Math.min(s.clientWidth - parseFloat(l) - parseFloat(r), (s.clientHeight * 16) / 9)
    return String(+((c.style.transform.match(/scale\(([\d.]+)/)[1] * c.offsetWidth) / fits).toFixed(2))
  })
  await btn('Ingrandisci la vista').tap()
  assert.equal(await zoom(), '2.5')
  await page.setViewportSize({ width: 852, height: 393 })
  await audit(page, 'phone-turned-touch')
  assert.equal(await zoom(), '2.5')
  assert.equal(sessions(), 1)
  await btn('Mostra tutto lo schermo').tap()
  await btn('Mostra tutto lo schermo').waitFor({ state: 'detached' })
  assert.equal(await zoom(), '1')
  await open('Opzioni')
  await audit(page, 'phone-turned-options')
  await inPanel('Controllo').tap(); await inPanel('Trackpad').tap()
  await btn('Fatto').tap(); await closed()
  await audit(page, 'phone-turned-trackpad')
  await open('Azioni'); await audit(page, 'phone-turned-keys'); await btn('Fatto').tap(); await closed()
  await open('Finestre'); await inPanel('Word').waitFor(); await audit(page, 'phone-turned-windows'); await btn('Fatto').tap(); await closed()
  await btn('Tastiera').tap(); await audit(page, 'phone-turned-keyboard')
  await page.reload()
  await page.locator('.dot.ok').waitFor({ state: 'attached' })
  assert.equal((await order())[1], second) // one place less: Start was removed
  assert.deepEqual(errors, [])
  await ctx.close()
  }

  // ---- on its side with the phone's keyboard up: what is written is read, wherever it is, and then the whole screen is back
  if (!part || part === 'typing') {
  const { ctx, page, sent, errors } = await connect({ ...viewports.phone, width: 852, height: 393 }, () => localStorage.setItem('rd.control', '{"mode":"mouse"}'))
  const btn = name => page.getByRole('button', { name, exact: true })
  const canvas = page.locator('.stage canvas'), caret = c => page.pc.send(JSON.stringify({ t: 'caret', ...c }))
  const LINE = 22 / 1080
  await canvas.evaluate(c => { const g = c.getContext('2d'); g.font = '16px Segoe UI'; g.fillStyle = '#1b2030'; for (let i = 0; i < 28; i++) g.fillText(`${i + 1}. Il testo che si scrive sul PC, una riga dopo l'altra, come in un documento qualunque aperto a metà dello schermo.`, 300, 226 + i * 22) })
  /** How high a line of the PC is on the page, and whether a point of the PC is in what is left of the picture. */
  const look = async (u, v) => { await page.waitForTimeout(800); return page.evaluate(([u, v, line]) => { const c = document.querySelector('.stage canvas').getBoundingClientRect(), s = document.querySelector('.stage').getBoundingClientRect(), x = c.x + u * c.width, y = c.y + v * c.height; return { line: line * c.height, seen: x > s.x && x < s.right && y > s.y + 5 && y < s.bottom - 5, strip: s.height, width: c.width } }, [u, v, LINE]) }
  const whole = await look(0.5, 0.5)
  await btn('Tastiera').tap()
  await until('the PC is asked where one writes', () => sent.some(m => m.t === 'typing' && m.on))
  await page.setViewportSize({ width: 852, height: 180 }) // what the phone's keyboard leaves
  let l = await look(0.5, 0.5)
  assert.ok(l.line > 14 && l.seen, `not known where: ${JSON.stringify(l)}`)
  await caret({ x: 0.35, y: 0.4, h: LINE })
  l = await look(0.35, 0.4)
  assert.ok(Math.abs(l.line - 17) < 0.5 && l.seen, JSON.stringify(l))
  await audit(page, 'typing-turned')
  await page.keyboard.type('a'); await caret({ x: 0.6, y: 0.7, h: LINE })
  l = await look(0.6, 0.7)
  assert.ok(Math.abs(l.line - 17) < 0.5 && l.seen, `followed: ${JSON.stringify(l)}`)
  await btn('Mostra tutto lo schermo').tap()
  await page.keyboard.type('b'); await caret({ x: 0.2, y: 0.2, h: LINE })
  l = await look(0.5, 0.5)
  assert.ok(l.width < 300, `the whole screen, when it is asked for: ${JSON.stringify(l)}`)
  await btn('Chiudi tastiera').tap()
  await page.setViewportSize({ width: 852, height: 393 })
  l = await look(0.5, 0.5)
  assert.ok(Math.abs(l.width - whole.width) < 1, 'and then as before')
  assert.equal(sent.filter(m => m.t === 'typing').at(-1).on, false)
  assert.deepEqual(errors, [])
  await ctx.close()
  }

  // ---- every option, and the actions that are not keys: what reaches the PC
  if (!part || part === 'options') {
  const { ctx, page, sent, errors } = await connect(viewports.phone)
  const btn = name => page.getByRole('button', { name, exact: true })
  const panel = page.locator('.panel'), inPanel = name => panel.getByRole('button', { name, exact: true })
  let posts = []
  page.on('request', r => { if (r.method() === 'POST') posts.push([new URL(r.url()).pathname, r.postDataJSON()]) })
  const posted = async (url, body = {}) => { await until(url, () => posts.some(p => p[0] === url)); assert.deepEqual(posts.find(p => p[0] === url)[1], body); posts = [] }
  const cfg = () => sent.filter(m => m.t === 'cfg').at(-1) ?? {}
  const saved = () => page.evaluate(() => JSON.parse(localStorage.getItem('rd.control')))
  const tab = async name => { if (!await panel.count()) await btn('Opzioni').tap(); await inPanel(name).tap() }
  // no connection: nothing is said to be done, and nothing is shown as held once the PC is back
  page.pc.send(JSON.stringify({ t: 'kicked', by: 'pc' }))
  await btn('Riprendi qui').waitFor()
  await btn('Trascina').tap()
  await btn('Azioni').tap(); await inPanel('Incolla testo').tap()
  await panel.waitFor({ state: 'detached' })
  await page.waitForTimeout(100)
  assert.equal(await page.getByText('Incollato').count(), 0)
  await btn('Riprendi qui').tap()
  await btn('Riprendi qui').waitFor({ state: 'detached' })
  assert.equal(await btn('Trascina').getAttribute('aria-pressed'), 'false')
  await tab('Controllo')
  await page.getByLabel('Velocità del puntatore').fill('2.5')
  await page.getByLabel('Scorrimento naturale').tap()
  assert.deepEqual([(await saved()).sensitivity, (await saved()).naturalScroll], [2.5, false])
  await btn('Fatto').tap(); await panel.waitFor({ state: 'detached' })
  await page.getByRole('group', { name: 'Modalità di controllo' }).getByRole('button', { name: 'Tocco', exact: true }).tap() // upright it is above the picture
  assert.equal((await saved()).mode, 'touch')
  await tab('Controllo')
  await page.getByLabel('Gesti touch di Windows').first().tap()
  assert.equal((await saved()).nativeTouch, true)
  await tab('Immagine')
  await inPanel('Alta').tap()
  await until('the quality', () => cfg().fps === 60)
  await inPanel('Schermo 2').tap()
  await until('the other screen', () => cfg().monitor === 1)
  await page.getByLabel('Risoluzione del monitor del PC').selectOption({ index: 1 })
  await posted('/api/d/display', { width: 1280, height: 720, hz: 60 })
  await panel.waitFor({ state: 'detached' }) // the question is on the picture, whose new size is being judged
  await btn('Mantieni').tap()
  await posted('/api/d/display/confirm')
  await tab('Audio')
  await page.getByLabel('Volume del PC').fill('70')
  await posted('/api/d/volume', { level: 70, muted: false })
  await btn('Silenzia il PC').tap()
  await posted('/api/d/volume', { level: 70, muted: true })
  if (engine === 'edge') { // no Opus in the WebKit of the tests
    await page.getByLabel('Ascolta il PC').tap()
    await until('the sound', () => cfg().audio === true)
  }
  await tab('Altro')
  await page.getByLabel('Statistiche sullo schermo').tap()
  await page.locator('.stats').waitFor()
  sent.length = 0
  await inPanel('Sblocca tasti').tap()
  await until('everything let go', () => op(sent, 0x30).length > 0)
  await panel.waitFor({ state: 'detached' })

  await btn('Azioni').tap(); await inPanel('Blocca PC').tap()
  await posted('/api/u/lock')
  await panel.waitFor({ state: 'detached' })
  await btn('Azioni').tap(); await inPanel('Apri link').tap()
  await page.getByRole('dialog').getByRole('textbox').fill('example.com/pagina')
  await page.getByRole('dialog').getByRole('button', { name: 'Apri', exact: true }).tap()
  await posted('/api/u/apps/open-url', { url: 'https://example.com/pagina' })
  // the lock screen: its own key comes up by itself
  page.pc.send(JSON.stringify({ t: 'info', w: 1920, h: 1080, srcW: 1920, srcH: 1080, desktop: 'Winlogon', encoder: 'test', hardware: true, fps: 30, kbps: 5000, monitor: 0, monitors: 2, extra: false }))
  await btn('Ctrl+Alt+Canc').tap()
  await posted('/api/remote/sas')
  assert.deepEqual(errors, [])
  await ctx.close()
  console.log('ok  ', engine, 'options and actions reach the PC')
  }

  // ---- the PC's sound: the desktop and the speaker in Devices are one switch, never two sounds at once (Edge only: no Opus in the WebKit of the tests)
  if ((!part || part === 'sound') && engine === 'edge') {
  const { ctx, page, sent, errors } = await connect(viewports.phone)
  const btn = name => page.getByRole('button', { name, exact: true })
  const hear = page.locator('.panel').getByRole('button', { name: 'Ascolta il PC', exact: true })
  const cfg = () => sent.filter(m => m.t === 'cfg').at(-1) ?? {}
  const go = async to => { await page.evaluate(to => { history.pushState(null, '', to); dispatchEvent(new PopStateEvent('popstate')) }, to) }
  await btn('Azioni').tap()
  await hear.tap()
  await until('the sound with the picture', () => cfg().audio === true)
  await go('/devices') // it ends with the page
  const speaker = page.getByRole('region', { name: 'Ascolta il PC', exact: true }).getByRole('switch')
  await speaker.waitFor()
  assert.equal(await speaker.isChecked(), false)
  await speaker.tap()
  await until('the speaker', () => page.phone.at(-1)?.on === true)
  await go('/desktop')
  await btn('Azioni').tap()
  await until('a new session', () => cfg().audio === false)
  assert.equal(await hear.getAttribute('aria-pressed'), 'true', 'already heard: it shows as on')
  await hear.tap()
  await until('the speaker off', () => page.phone.at(-1).on === false)
  assert.notEqual(await hear.getAttribute('aria-pressed'), 'true')
  assert.equal(cfg().audio, false)
  await hear.tap()
  await until('the sound with the picture again', () => cfg().audio === true)
  assert.equal(page.phone.at(-1).on, false)
  assert.deepEqual(errors, [])
  await ctx.close()
  console.log('ok  ', engine, 'one sound at a time')
  }

  // ---- files between the two devices, and the picture of the PC
  // ---- trackpad and keyboard only: the PC is told to send no picture, the moves go as steps, and the way back is always in view
  if (!part || part === 'pad') {
  for (const [name, viewport] of [['phone', viewports.phone], ['phone-land', viewports.phoneLand], ['tablet', viewports.ipadLand]]) {
    const { ctx, page, sent, errors } = await connect(viewport)
    const cfg = () => sent.filter(m => m.t === 'cfg').at(-1) ?? {}, canvas = page.locator('.stage canvas')
    await page.getByRole('button', { name: 'Opzioni', exact: true }).tap()
    await page.locator('.panel').getByRole('button', { name: 'Controllo', exact: true }).tap()
    await audit(page, `pad-options-${name}`)
    await page.getByLabel('Solo trackpad e tastiera').tap()
    await page.locator('.panel').waitFor({ state: 'detached' })
    await until('no picture', () => cfg().video === false)
    await audit(page, `pad-${name}`)
    const pad = await page.locator('.surface').boundingBox()
    assert.ok(pad.width * pad.height > viewport.width * viewport.height * 0.4 && (await canvas.boundingBox()).height < 1, `${name}: the touchpad takes the picture's place`)
    take(sent)
    if (engine !== 'webkit') {
      const f = await fingers(ctx, page), x = pad.x + pad.width / 2, y = pad.y + pad.height / 2
      await f.drag([[x, y]], [[x + 60, y + 20]])
      await until('steps', () => op(sent, 1).length)
      await f.drag([[x - 20, y], [x + 20, y]], [[x - 80, y], [x + 80, y]])
      await page.waitForTimeout(300)
      assert.ok(!op(sent, 2).length && await page.locator('.zoomed').count() === 0, `${name}: no positions, no zoom`)
    }
    await page.getByRole('button', { name: 'Tastiera', exact: true }).tap()
    await audit(page, `pad-keyboard-${name}`)
    await page.reload()
    await page.locator('.surface').waitFor()
    await until('still no picture after a reload', () => cfg().video === false)
    await page.getByRole('button', { name: 'Mostra lo schermo', exact: true }).tap()
    await until('the picture again', () => cfg().video === true)
    assert.ok((await canvas.boundingBox()).height > 100)
    assert.deepEqual(errors, [])
    await ctx.close()
  }
  }

  if (!part || part === 'files') {
  const { ctx, page, sent, errors } = await connect(viewports.phone)
  const btn = name => page.getByRole('button', { name, exact: true })
  const pasted = []
  let explorer = true, selected = [{ path: 'C:\\Users\\x\\Desktop\\preventivo.pdf', name: 'preventivo.pdf', size: 48213 }], version = 7
  api['/api/u/files/clipboard'] = (method, body) => {
    if (method === 'POST') return void pasted.push(...body.paths)
    if (op(sent, 0x10).length >= 4) version = 8 // Ctrl+C has reached the PC
    return { version, files: version === 8 || !explorer ? selected : [], folders: 0, explorer }
  }
  const pick = async files => {
    await btn('Azioni').tap()
    const chooser = page.waitForEvent('filechooser')
    await btn('Invia file').tap()
    await (await chooser).setFiles(files.map(name => ({ name, mimeType: 'image/jpeg', buffer: Buffer.from(name) })))
  }
  await pick(['foto.jpg', 'foto.jpg'])
  await page.getByText('2 file in Download').waitFor()
  assert.deepEqual(uploads, ['foto (2).jpg', 'foto (3).jpg'], 'never over a file that is already there')
  assert.equal(op(sent, 0x10).length + pasted.length, 0, 'pasted only when asked')
  await audit(page, 'files-sent')
  await btn('Incolla qui').tap()
  await until('Ctrl+V', () => op(sent, 0x10).length === 4)
  assert.deepEqual(pasted, ['C:\\Users\\x\\Downloads\\foto (2).jpg', 'C:\\Users\\x\\Downloads\\foto (3).jpg'])
  // a long one can be stopped
  await pick(['video.mov'])
  await page.getByText('video.mov').waitFor()
  await audit(page, 'files-sending')
  await pick(['altro.jpg']) // one at a time: a second one would take the first one's place, and its stop key
  await page.getByText('Attendi la fine dell’invio di video.mov').waitFor()
  assert.equal(uploads.includes('altro.jpg'), false)
  await btn('Ferma').tap()
  await page.locator('.notice', { hasText: 'video.mov' }).waitFor({ state: 'detached' })
  await page.waitForTimeout(300)
  assert.equal(await btn('Incolla qui').count(), 0)

  // from the PC: what is selected in the folder in front, copied there by itself
  sent.length = 0
  await btn('Azioni').tap()
  await btn('Scarica file').tap()
  const link = page.locator('.panel a.row')
  await link.waitFor()
  assert.equal(op(sent, 0x10).length, 4)
  assert.match(await link.getAttribute('href'), /\/api\/u\/files\/raw\?path=.*preventivo\.pdf&download=true$/)
  await audit(page, 'files-get')
  // another program in front: Ctrl+C there could stop what it is doing, so nothing is pressed
  explorer = false; selected = []; sent.length = 0
  await btn('Cerca di nuovo').tap()
  await page.getByText('Nessun file selezionato').waitFor()
  assert.equal(op(sent, 0x10).length, 0)
  await audit(page, 'files-none')
  await btn('Fatto').tap()
  await page.locator('.panel').waitFor({ state: 'detached' })

  await page.evaluate(() => { navigator.canShare = () => true; navigator.share = async d => { window.shared = d.files[0] } })
  await btn('Azioni').tap()
  await btn('Foto schermo').tap()
  assert.deepEqual(await page.evaluate(() => [window.shared.type, window.shared.size > 5000]), ['image/png', true])
  assert.deepEqual(errors, [])
  await ctx.close()
  }

  // ---- a small phone, a common Android size, and tablets
  if (!part || part === 'sizes') for (const [name, v] of [['small', { ...viewports.phone, width: 320, height: 568 }], ['android', { ...viewports.phone, width: 412, height: 780 }], ['tablet', viewports.ipad], ['tablet-turned', viewports.ipadLand]]) {
    const s = await connect(v)
    await audit(s.page, name)
    await s.page.getByRole('button', { name: 'Azioni', exact: true }).tap()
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
    await btn('Altri tasti').tap()
    await page.waitForTimeout(400)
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
    await pc.page.locator('.bar').getByRole('button', { name: 'Azioni', exact: true }).click()
    await pc.page.locator('.panel').waitFor()
    await pc.page.keyboard.up('KeyA')
    await pc.page.waitForTimeout(100)
    assert.equal(op(pc.sent, 0x10).at(-1)[3] & 1, 0, 'a key let go with a panel open is let go on the PC')
    await pc.ctx.close()
    console.log('ok   held')
  }

  // ---- two hands: one on the keys, the other on the touchpad or on the picture (real touches: Edge only)
  if ((!part || part === 'hands') && engine === 'edge') {
    const mid = async l => { const b = await l.boundingBox(); return [b.x + b.width / 2, b.y + b.height / 2] }
    const said = sent => take(sent).map(o => o.t).filter((x, i, l) => x !== l[i - 1] && !/^op/.test(x)).join(' ')
    const open = async mode => {
      const c = await connect(viewports.phone, m => localStorage.setItem('rd.control', JSON.stringify({ mode: m })), mode)
      return { ...c, h: await hands(c.ctx, c.page), btn: name => c.page.getByRole('button', { name, exact: true }).first(), wait: ms => c.page.waitForTimeout(ms) }
    }
    {
      const { ctx, page, sent, errors, h, btn, wait } = await open('mouse')
      const left = await mid(btn('Clic sinistro')), pad = await mid(page.locator('.surface'))
      take(sent)
      await h.down(1, left); await wait(100)
      await h.tap(2, pad); await wait(200)
      await h.down(2, pad); await wait(600); await h.slide({ 2: [50, 20] }); await h.up(2); await wait(100)
      assert.equal(said(sent), 'b0d m', 'a tap, a long press and a move of the other hand do not let go what is held')
      await h.up(1); await until('the release', () => op(sent, 3).length === 1)
      // Drag while Left is held: one press
      take(sent)
      await h.down(1, left); await wait(80); await h.tap(2, await mid(btn('Trascina'))); await wait(150); await h.up(1); await wait(150)
      assert.equal(said(sent), 'b0d', 'pressed once, and Drag goes on holding it')
      await btn('Trascina').tap(); await until('Drag off', () => op(sent, 3).length === 1)
      // a key is pressed also with a finger on the touchpad
      take(sent)
      await h.down(1, pad); await h.slide({ 1: [30, 0] }); await h.tap(2, await mid(btn('Trascina'))); await wait(150)
      assert.equal(await btn('Trascina').getAttribute('aria-pressed'), 'true')
      await h.tap(2, await mid(btn('Trascina'))); await wait(150); await h.up(1); await wait(200)
      assert.equal(said(sent), 'm b0d b0u')
      // two thumbs on the keys of one group: the second lands before the first has gone
      await btn('Tastiera').tap(); await page.locator('.kb-glass').waitFor(); await wait(400); take(sent); sent.length = 0
      await h.down(1, await mid(btn('Esc'))); await wait(40); await h.down(2, await mid(btn('Tab'))); await wait(40); await h.up(1); await wait(40); await h.up(2); await wait(200)
      assert.deepEqual(op(sent, 0x10).map(m => [m[1], m[3] & 1]), [[1, 1], [1, 0], [15, 1], [15, 0]])
      await btn('Chiudi tastiera').tap(); await page.locator('.kb-glass').waitFor({ state: 'detached' }); await wait(300); take(sent)
      // the keyboard takes the keys of the mouse away
      await h.down(1, left); await wait(100); await h.tap(2, await mid(btn('Tastiera')))
      await page.locator('.kb-glass').waitFor(); await wait(200)
      assert.equal(said(sent), 'b0d b0u', 'the left button does not stay down behind the keyboard')
      await h.up(1)
      assert.deepEqual(errors, [])
      await ctx.close()
    }
    for (const mode of ['mouse', 'touch']) { // the tap that stops a thrown scroll only stops it
      const { ctx, page, sent, h, wait } = await open(mode)
      const [x, y] = await mid(page.locator(mode === 'mouse' ? '.surface' : '.stage canvas'))
      const throwIt = async () => { const two = mode === 'mouse' ? [1, 2] : [1]; for (const id of two) await h.down(id, [x + id * 50 - 75, y + 60]); await h.slide(Object.fromEntries(two.map(id => [id, [0, -130]])), 6, 12); await h.up() }
      await throwIt(); await wait(120); take(sent)
      await h.tap(1, [x, y]); await wait(400)
      assert.ok(!/b/.test(said(sent)), `${mode}: the tap that stops the scroll does not click`)
      await h.tap(1, [x, y]); await wait(400)
      assert.match(said(sent), /b0d b0u$/, `${mode}: the next one does`)
      if (mode === 'touch') { // the empty room around the picture is not the edge of the PC's screen
        const b = await page.locator('.stage canvas').boundingBox()
        await h.tap(1, [x, b.y - 60]); await wait(400)
        assert.equal(said(sent), '')
        await h.tap(1, [x, b.y - 12]); await wait(400)
        assert.equal(said(sent), 'm b0d b0u', 'just beside it is')
      }
      await ctx.close()
    }
    console.log('ok   hands')
  }

  // ---- the drop of glass: it comes up under the finger, follows it, and the key it is let go on is the one pressed (real touches: Edge only)
  if ((!part || part === 'glass') && engine === 'edge') {
    const { ctx, page, sent, errors } = await connect(viewports.phone)
    const f = await fingers(ctx, page), btn = name => page.getByRole('button', { name, exact: true }), panel = page.locator('.panel')
    const mid = async l => { const b = await l.boundingBox(); return [b.x + b.width / 2, b.y + b.height / 2] }
    const slide = async (from, to, steps = 10) => { for (let i = 1; i <= steps; i++) { await f.touch('touchMove', [[from[0] + ((to[0] - from[0]) * i) / steps, from[1] + ((to[1] - from[1]) * i) / steps]]); await page.waitForTimeout(16) } }
    const lens = group => page.locator(group + ' > .lens').evaluate(e => { const r = e.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2, w: r.width, h: r.height, seen: +getComputedStyle(e).opacity } })
    const near = (l, [x, y], what) => assert.ok(Math.hypot(l.x - x, l.y - y) < 2, `${what}: the glass is at ${l.x.toFixed(1)}, ${l.y.toFixed(1)}, not at ${x.toFixed(1)}, ${y.toFixed(1)}`)
    const closed = async () => { await btn('Fatto').tap(); await panel.waitFor({ state: 'detached' }); await page.waitForTimeout(300) }

    // the bar below: nothing is there until a finger comes
    const [windows, actions, keyboard] = await Promise.all(['Finestre', 'Azioni', 'Tastiera'].map(n => mid(btn(n))))
    assert.equal((await lens('.dock')).seen, 0)
    await f.touch('touchStart', [windows])
    await page.waitForTimeout(400)
    let l = await lens('.dock')
    assert.equal(l.seen, 1); near(l, windows, 'pressed')
    assert.ok(l.h > (await page.locator('.dock').boundingBox()).height, 'raised, it is taller than the bar')
    const half = [(windows[0] + actions[0]) / 2 + 20, windows[1]]
    await slide(windows, half); await page.waitForTimeout(400)
    near(await lens('.dock'), half, 'carried')
    await page.screenshot({ path: path.join(shots, `${engine}-glass.png`) })
    await slide(half, actions)
    assert.equal(await panel.count(), 0, 'nothing happens until the finger lifts')
    await f.touch('touchEnd', [])
    await panel.getByText('Azioni', { exact: true }).first().waitFor()
    await page.waitForTimeout(400)
    assert.equal(await panel.count(), 1, 'pressed once')
    await closed()
    assert.equal((await lens('.dock')).seen, 0)
    // let go far from the bar it presses nothing; brought back it does
    const away = [actions[0], actions[1] - 150]
    await f.touch('touchStart', [actions]); await slide(actions, away); await page.waitForTimeout(400)
    assert.equal((await lens('.dock')).seen, 0)
    await f.touch('touchEnd', []); await page.waitForTimeout(300)
    assert.equal(await panel.count(), 0)
    await f.touch('touchStart', [actions]); await slide(actions, away); await slide(away, actions); await f.touch('touchEnd', [])
    await panel.waitFor(); await closed()
    // held in place for a while it is still that key, once
    await f.tap([actions], 900)
    await panel.waitFor(); await page.waitForTimeout(400)
    assert.equal(await panel.count(), 1)
    await closed()

    // the keys of the mouse, with the trackpad: down at once, and sliding away neither lets go nor presses another
    take(sent)
    const [left, right] = await Promise.all(['Clic sinistro', 'Clic destro'].map(n => mid(btn(n))))
    await f.touch('touchStart', [left])
    await until('the press', () => op(sent, 3).length === 1)
    await slide(left, right); await page.waitForTimeout(200)
    l = await lens('.buttons')
    assert.ok(l.x > left[0] + 3 && l.x < left[0] + 16, `the glass only leans (${(l.x - left[0]).toFixed(1)} px)`)
    assert.deepEqual(op(sent, 3), [[3, 0, 1]])
    await f.touch('touchEnd', [])
    await until('the release', () => op(sent, 3).length === 2)
    await page.waitForTimeout(400)
    assert.deepEqual(op(sent, 3), [[3, 0, 1], [3, 0, 0]])

    // the row of keys over the phone's keyboard: the first key does nothing, the last is pressed, and the field keeps the focus
    await f.touch('touchStart', [windows]); await slide(windows, keyboard); await f.touch('touchEnd', [])
    await page.locator('.kb-glass').waitFor()
    assert.ok(await page.evaluate(() => document.activeElement.classList.contains('kb-bridge')), 'the phone opens its keyboard')
    await page.waitForTimeout(500) // the bar comes up
    // the key pressed goes up with its row, and takes the glass that is fading on it along
    await page.evaluate(() => {
      const at = window.__off = [], glass = document.querySelector('.kb-glass > .lens'), key = document.querySelector('.kb-glass [aria-expanded]')
      const look = () => { setTimeout(() => { if (+getComputedStyle(glass).opacity > 0.05) at.push(Math.abs(glass.getBoundingClientRect().bottom - key.getBoundingClientRect().bottom)) }); requestAnimationFrame(look) }
      look()
    })
    await f.tap([await mid(btn('Altri tasti'))], 80); await page.waitForTimeout(500); sent.length = 0
    const far = Math.max(...await page.evaluate(() => __off))
    assert.ok(far > 0 && far < 20, `the glass stays on its key (${far.toFixed(0)} px away)`)
    const [tab, ctrl, arrow] = await Promise.all([page.locator('.keys button', { hasText: 'Tab' }), page.locator('.keys button', { hasText: 'Ctrl' }), btn('Freccia sinistra')].map(mid))
    await f.touch('touchStart', [tab]); await slide(tab, ctrl); await page.waitForTimeout(600); await f.touch('touchEnd', [])
    await page.locator('.keys [aria-pressed="true"]', { hasText: 'Ctrl' }).waitFor()
    assert.equal(op(sent, 0x10).filter(m => m[1] === 0x0f).length, 0, 'the key it started from is not pressed, nor repeats')
    await page.locator('.keys button', { hasText: 'Ctrl' }).tap(); await page.locator('.keys button', { hasText: 'Ctrl' }).tap()
    await page.waitForTimeout(100); sent.length = 0
    // a key that is repeating goes on under a finger that drifts, and stops when it lifts
    await f.touch('touchStart', [arrow])
    await until('the key repeats', () => op(sent, 0x10).length > 4)
    await slide(arrow, [arrow[0] + 50, arrow[1]])
    const n = op(sent, 0x10).length
    await until('it goes on', () => op(sent, 0x10).length > n + 4)
    await f.touch('touchEnd', []); await page.waitForTimeout(150)
    const end = op(sent, 0x10).length
    await page.waitForTimeout(300)
    assert.equal(op(sent, 0x10).length, end)
    assert.equal(new Set(op(sent, 0x10).map(m => m[1])).size, 1, 'always the same key')
    assert.ok(await page.evaluate(() => document.activeElement.classList.contains('kb-bridge')))
    await btn('Chiudi tastiera').tap()

    // on its side the keys are in columns: the same, downwards
    await page.setViewportSize({ width: 852, height: 393 }); await page.waitForTimeout(500)
    const [top, low] = await Promise.all(['Finestre', 'Tastiera'].map(n => mid(btn(n))))
    await f.touch('touchStart', [top]); await slide(top, low); await page.waitForTimeout(300)
    near(await lens('.corner.right.low'), low, 'down the column')
    await f.touch('touchEnd', [])
    await page.locator('.kb-glass').waitFor()
    assert.deepEqual(errors, [])
    await ctx.close()
    console.log('ok   glass')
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
    await page.locator('.bar').getByRole('button', { name: 'Azioni', exact: true }).click()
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
  { // only the touchpad, touched at once: with no picture there is nothing to catch on its way
    const { ctx, page, errors } = await connect(viewports.phone)
    await page.getByRole('button', { name: 'Opzioni' }).click()
    await page.locator('.panel input[role="switch"]').first().click()
    await page.waitForTimeout(150)
    const b = await page.locator('.surface').boundingBox()
    for (let i = 0; i < 3; i++) {
      await page.touchscreen.tap(b.x + b.width / 2, b.y + b.height / 2)
      await page.waitForTimeout(40)
      assert.doesNotMatch(await page.locator('body').innerText(), /∞|Infinity|NaN/)
      await page.waitForTimeout(120)
    }
    assert.deepEqual(errors, [])
    await ctx.close()
  }
  console.log('all ok, screenshots in', shots)
} finally {
  await stop()
}
