// Remote desktop from another computer: physical mouse and keyboard, against a fake PC. Usage: node mouse.mjs
import { viewports } from './pw.mjs'
import { buttons, connect, start, stop, take } from './fake-pc.mjs'
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

await start()
try {
  const pc = await connect(viewports.desktop), { ctx, page } = pc
  const cdp = await ctx.newCDPSession(page)
  const sent = async () => { await page.waitForTimeout(250); return take(pc.sent) }
  const keys = s => s.filter(o => o.t[0] === 'k').map(o => o.t).join(' ')
  const x = 720, y = 450
  // CDP mouse events carry the full set of held buttons, as a real mouse does (bits: 1 left, 2 right, 4 middle, 8 back, 16 forward)
  const mouse = (type, button, buttons, dx = 0) => cdp.send('Input.dispatchMouseEvent', { type, x: x + dx, y, button, buttons, clickCount: 1 })
  const width = await page.locator('.stage canvas').evaluate(c => c.getBoundingClientRect().width)

  await mouse('mouseMoved', 'none', 0); await mouse('mouseMoved', 'none', 0, 30)
  let s = await sent()
  ok(Math.abs(s.filter(o => o.t === 'm').at(-1)?.x - (0.5 + 30 / width)) < 0.01, 'mouse: moves reach the PC at the pointer position')

  await mouse('mousePressed', 'left', 1); await mouse('mousePressed', 'right', 3); await mouse('mouseReleased', 'left', 2); await mouse('mouseReleased', 'right', 0)
  s = buttons(await sent())
  ok(s === 'b0d,b1d,b0u,b1u', `mouse: chorded buttons pressed and released in order (${s})`)

  await mouse('mousePressed', 'back', 8); await mouse('mouseReleased', 'back', 0); await mouse('mousePressed', 'forward', 16); await mouse('mouseReleased', 'forward', 0)
  s = buttons(await sent())
  ok(s === 'b3d,b3u,b4d,b4u', `mouse: back and forward buttons sent (${s})`)
  ok(new URL(page.url()).pathname === '/desktop', 'mouse: back button does not leave the remote desktop')

  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: 0, deltaY: 120 })
  await cdp.send('Input.dispatchMouseEvent', { type: 'mouseWheel', x, y, deltaX: 60, deltaY: 0 })
  s = (await sent()).filter(o => o.t === 'w')
  ok(s.some(o => o.dy) && s.some(o => o.dx), `mouse: wheel down and sideways (${JSON.stringify(s)})`)

  await page.keyboard.down('Control'); await page.keyboard.press('KeyC'); await page.keyboard.up('Control')
  s = keys(await sent())
  ok(s === 'k1dd k2ed k2eu k1du', `keyboard: Ctrl+C as physical keys (${s})`)
  await page.keyboard.down('Shift'); await page.keyboard.down('KeyA'); await sent()
  await page.evaluate(() => dispatchEvent(new Event('blur')))
  await page.waitForTimeout(100)
  ok(pc.sent.some(m => Array.isArray(m) && m[0] === 0x30), 'keyboard: everything held is released when focus leaves')
  await page.keyboard.up('KeyA'); await page.keyboard.up('Shift')

  await mouse('mousePressed', 'left', 1); await sent()
  await page.evaluate(() => dispatchEvent(new Event('blur')))
  await page.waitForTimeout(100)
  ok(pc.sent.some(m => Array.isArray(m) && m[0] === 0x30), 'mouse: a held button is released when focus leaves')
  await mouse('mouseReleased', 'left', 0)
  errors.push(...pc.errors)
} finally { await stop() }
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
