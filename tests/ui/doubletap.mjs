// A double tap in touch mode must reach the PC as a double click: both clicks on the same point. Fake PC. Usage: node doubletap.mjs
import assert from 'node:assert/strict'
import { viewports } from './pw.mjs'
import { buttons, connect, fingers, start, stop, take } from './fake-pc.mjs'

await start()
try {
  const { ctx, page, sent } = await connect(viewports.phoneLand, () => localStorage.setItem('rd.control', '{"mode":"touch"}'))
  const f = await fingers(ctx, page), x = 426, y = 196
  const points = async (gap, dx) => {
    await page.waitForTimeout(700)
    take(sent)
    await f.tap([[x, y]]); await page.waitForTimeout(gap); await f.tap([[x + dx, y]])
    await page.waitForTimeout(80)
    const s = take(sent)
    assert.equal(buttons(s), 'b0d,b0u,b0d,b0u')
    let at = null; const clicks = []
    for (const o of s) { if (o.t === 'm') at = o.x; if (o.t === 'b0d') clicks.push(at) }
    return clicks
  }
  let [a, b] = await points(120, 6)
  assert.equal(a, b, 'two taps 6 px apart: one point')
  ;[a, b] = await points(120, 80)
  assert.notEqual(a, b, 'two taps 80 px apart: two points')
  ;[a, b] = await points(700, 6)
  assert.notEqual(a, b, 'a slow second tap: its own point')
  console.log('ok   double tap → double click on one point; far or slow taps move')
} finally { await stop() }
