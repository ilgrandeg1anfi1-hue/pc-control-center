// Remote desktop from another computer: physical mouse and keyboard. Usage: node mouse.mjs <baseUrl>
// Mouse and keyboard messages are recorded and dropped in the page: nothing is clicked or typed on the PC.
import { launch, viewports } from './pw.mjs'
const base = process.argv[2]
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

const b = await launch()
const ctx = await b.newContext({ viewport: viewports.desktop })
await ctx.addInitScript(() => {
  window.__sent = []
  const orig = WebSocket.prototype.send
  WebSocket.prototype.send = function (d) {
    const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null
    if (o && ['m', 'b', 'w', 'k', 'txt', 'clip'].includes(o.t)) { window.__sent.push(o); return }
    return orig.call(this, d)
  }
})
const page = await ctx.newPage()
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/desktop')
await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
const cdp = await ctx.newCDPSession(page)
const sent = () => page.evaluate(() => window.__sent.splice(0))
const btns = s => s.filter(o => o.t === 'b').map(o => o.b + (o.d ? 'd' : 'u')).join()
const scr = await page.locator('.screen').boundingBox()
const x = scr.x + scr.width / 2, y = scr.y + scr.height / 2
// CDP mouse events carry the full set of held buttons, as a real mouse does (bits: 1 left, 2 right, 4 middle, 8 back, 16 forward)
const mouse = (type, button, buttons, dx = 0) => cdp.send('Input.dispatchMouseEvent', { type, x: x + dx, y, button, buttons, clickCount: 1 })

try {
  // 1. moves follow the mouse at once, in screen fractions
  await mouse('mouseMoved', 'none', 0); await page.waitForTimeout(50); await mouse('mouseMoved', 'none', 0, 30); await page.waitForTimeout(50)
  let s = await sent()
  ok(s.some(o => o.t === 'm') && Math.abs(s.filter(o => o.t === 'm').at(-1).x - (0.5 + 30 / scr.width)) < 0.01, 'mouse: moves reach the PC at the pointer position')

  // 2. chorded buttons: left held, right pressed and released, left released. Both releases must reach the PC
  await mouse('mousePressed', 'left', 1); await mouse('mousePressed', 'right', 3); await mouse('mouseReleased', 'left', 2); await mouse('mouseReleased', 'right', 0)
  await page.waitForTimeout(100)
  s = await sent()
  ok(btns(s) === '0d,2d,0u,2u', `mouse: chorded buttons pressed and released in order (${btns(s)})`)

  // 3. side buttons go to the PC (back/forward in its browser) and do not navigate this page
  await mouse('mousePressed', 'back', 8); await mouse('mouseReleased', 'back', 0)
  await mouse('mousePressed', 'forward', 16); await mouse('mouseReleased', 'forward', 0)
  await page.waitForTimeout(300)
  s = await sent()
  ok(btns(s) === '3d,3u,4d,4u', `mouse: back and forward buttons sent (${btns(s)})`)
  ok(new URL(page.url()).pathname === '/desktop', 'mouse: back button does not leave the remote desktop')

  // 4. wheel, both axes
  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: 0, deltaY: 120 })
  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: 60, deltaY: 0 })
  await page.waitForTimeout(100)
  s = (await sent()).filter(o => o.t === 'w')
  ok(s.some(o => o.dy === 120) && s.some(o => o.dx === 60), `mouse: wheel down and sideways (${JSON.stringify(s)})`)

  // 5. this computer's own cursor wears the PC's pointer shape (no overlay trailing behind the hand)
  const cur = await page.waitForFunction(() => {
    const v = document.querySelector('.viewport'), c = getComputedStyle(v).cursor
    return (c.startsWith('url(') || c === 'default') && document.querySelector('.screen .cursor').classList.contains('hidden') ? c.slice(0, 30) : null
  }, null, { timeout: 8000 }).then(h => h.jsonValue(), () => null)
  ok(cur, `mouse: local cursor shaped like the PC's, overlay hidden (${cur})`)

  // 6. keyboard: shortcut keys pass through as physical keys, and nothing stays held when the window loses focus
  await page.keyboard.down('Control'); await page.keyboard.press('KeyC'); await page.keyboard.up('Control')
  s = (await sent()).filter(o => o.t === 'k').map(o => o.c + (o.d ? '↓' : '↑')).join(' ')
  ok(s === 'ControlLeft↓ KeyC↓ KeyC↑ ControlLeft↑', `keyboard: Ctrl+C as physical keys (${s})`)
  await page.keyboard.down('Shift'); await page.keyboard.down('KeyA')
  await page.evaluate(() => dispatchEvent(new Event('blur')))
  s = (await sent()).filter(o => o.t === 'k' && !o.d).map(o => o.c).sort().join()
  ok(s === 'KeyA,ShiftLeft', `keyboard: keys held when focus leaves are released on the PC (${s})`)
  await page.keyboard.up('KeyA'); await page.keyboard.up('Shift'); await sent()
  // Playwright has no name for these: the page gets the same KeyboardEvent a real keyboard produces
  await page.evaluate(() => { for (const code of ['F13', 'AudioVolumeUp']) for (const type of ['keydown', 'keyup']) dispatchEvent(new KeyboardEvent(type, { code, key: code, bubbles: true })) })
  s = (await sent()).filter(o => o.t === 'k' && o.d).map(o => o.c).join()
  ok(s === 'F13,AudioVolumeUp', `keyboard: extra keys forwarded (${s})`)

  // 7. a mouse button held when the window loses focus is released too
  await mouse('mousePressed', 'left', 1); await sent()
  await page.evaluate(() => dispatchEvent(new Event('blur')))
  s = await sent()
  ok(btns(s) === '0u', `mouse: button held when focus leaves is released (${btns(s)})`)
  await mouse('mouseReleased', 'left', 0)
} finally { await b.close() }
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
