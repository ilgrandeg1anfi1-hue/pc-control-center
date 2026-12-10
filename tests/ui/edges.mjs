// Phone remote desktop: every control reachable, away from the edges and the system gesture zones, one tap = one action,
// on small and large landscape phones, portrait, with notch / home indicator insets, and across a rotation. Usage: node edges.mjs <baseUrl> [outDir]
// Mouse and keyboard messages are recorded and dropped in the page: nothing is clicked or typed on the PC.
import { launch } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
let posts = [] // actions the page asked of the PC (answered by the test, never run)
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const b = await launch()

// small Android in Chrome (toolbar shown), common Android, iPhone with insets, large iPhone, Android with a side cutout
const phones = [
  { name: 'small-land', width: 640, height: 280 },
  { name: 'android-land', width: 780, height: 330 },
  { name: 'iphone-land', width: 844, height: 340, safe: { l: 47, r: 47, b: 21 } },
  { name: 'big-land', width: 932, height: 430, safe: { l: 59, r: 59, b: 21 } },
  { name: 'cutout-land', width: 800, height: 360, safe: { l: 32 } },
  { name: 'portrait', width: 390, height: 844, safe: { t: 47, b: 34 } },
  { name: 'small-portrait', width: 360, height: 740 },
  { name: 'tiny-portrait', width: 320, height: 568 },
]
const EDGE = 10 // no target closer than this to a physical edge, nor in the safe area: Android's back gesture and the home bar live there
const GAP = 4 // between two targets

async function open(vp, safe = {}) {
  const ctx = await b.newContext({ viewport: { width: vp.width, height: vp.height }, isMobile: true, hasTouch: true })
  await ctx.addInitScript(safe => {
    localStorage.setItem('rd.mode', 'touch')
    localStorage.removeItem('rd.shortcuts'); localStorage.removeItem('rd.flip')
    window.__sent = []; window.__clicks = new Map()
    const orig = WebSocket.prototype.send
    WebSocket.prototype.send = function (d) {
      const o = typeof d === 'string' && d.startsWith('{') ? JSON.parse(d) : null
      if (o && ['m', 'b', 'w', 'k', 'txt', 'clip'].includes(o.t)) { window.__sent.push(o); return }
      return orig.call(this, d)
    }
    // env(safe-area-inset-*) cannot be emulated: the app reads it only through these variables
    addEventListener('DOMContentLoaded', () => { for (const [k, v] of Object.entries(safe)) document.documentElement.style.setProperty('--safe-' + k, v + 'px') })
    document.addEventListener('click', e => { const t = e.target.closest?.('button'); if (t) window.__clicks.set(t, (window.__clicks.get(t) ?? 0) + 1) }, true)
  }, safe)
  // the dev server acts on the real PC: a tap that lands on a window's «Chiudi» closed the terminal running these tests.
  // Window list is fake, every other action is answered here and recorded (taps must not trigger any).
  posts = []
  await ctx.route('**/api/**', r => {
    const q = r.request(), u = new URL(q.url()).pathname
    if (u === '/api/u/windows') return r.fulfill({ json: [{ handle: 1, title: 'Finestra finta', process: 'fake.exe' }] })
    if (q.method() === 'GET' || u.startsWith('/api/auth/')) return r.continue()
    posts.push(u); return r.fulfill({ json: {} })
  })
  const page = await ctx.newPage()
  page.on('pageerror', e => errors.push('pageerror: ' + e.message))
  await page.goto(base); await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
  await page.goto(base + '/desktop')
  await page.waitForFunction(() => document.querySelector('.state')?.textContent?.includes('fps'), null, { timeout: 15000 })
  await page.waitForTimeout(300)
  return { ctx, page, cdp: await ctx.newCDPSession(page) }
}
const touch = (cdp, type, pts) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts.map(([x, y], id) => ({ x, y, id, radiusX: 8, radiusY: 8 })) })

// every visible control of the remote view, with what is really under its centre and its inner points
const audit = page => page.evaluate(({ EDGE }) => {
  const css = getComputedStyle(document.documentElement), px = k => parseFloat(css.getPropertyValue('--safe-' + k)) || 0
  const W = innerWidth, H = innerHeight, s = { t: px('t'), r: px('r'), b: px('b'), l: px('l') }
  const sel = '.remote .bar button, .remote .rail button, .remote .tools button, .remote .keyrow .mod, .remote .pad-keys button'
  return [...document.querySelectorAll(sel)].filter(e => e.offsetParent).map(e => {
    const r = e.getBoundingClientRect(), name = e.getAttribute('aria-label') || e.textContent.trim()
    // reachable: the button itself answers at its centre and 6 px in from each side (a finger lands off-centre)
    const probes = [[r.x + r.width / 2, r.y + r.height / 2], [r.x + 6, r.y + r.height / 2], [r.right - 6, r.y + r.height / 2], [r.x + r.width / 2, r.y + 6], [r.x + r.width / 2, r.bottom - 6]]
    const reach = probes.every(([x, y]) => x >= 0 && y >= 0 && x < W && y < H && e.contains(document.elementFromPoint(x, y)))
    const m = k => Math.max(EDGE, s[k])
    const edge = Math.min(r.x - m('l'), r.y - m('t'), W - m('r') - r.right, H - m('b') - r.bottom) + EDGE
    return { name, x: r.x, y: r.y, w: r.width, h: r.height, reach, edge, key: e.closest('.pad-keys') ? 1 : 0, i: [...document.querySelectorAll(sel)].indexOf(e) }
  })
}, { EDGE })

for (const vp of phones) {
  const { ctx, page, cdp } = await open(vp, vp.safe)
  const tag = vp.name
  const layout = await page.evaluate(() => document.querySelector('.remote').className.match(/portrait|landscape|wide/)?.[0])
  ok(layout === (vp.name.endsWith('portrait') ? 'portrait' : 'landscape'), `${tag}: phone layout (${layout})`)
  if (out) await page.screenshot({ animations: 'disabled', path: `${out}/edges-${tag}.png` })
  const ctl = await audit(page)
  const small = ctl.filter(c => c.w < 44 || c.h < 44), cut = ctl.filter(c => !c.reach), near = ctl.filter(c => c.edge < EDGE)
  ok(ctl.length >= 6, `${tag}: ${ctl.length} controls found`)
  ok(!small.length, `${tag}: every target at least 44×44 ${small.map(c => `${c.name} ${Math.round(c.w)}×${Math.round(c.h)}`).join(', ')}`)
  ok(!cut.length, `${tag}: every target reachable, not covered or cut ${cut.map(c => c.name).join(', ')}`)
  ok(!near.length, `${tag}: no target within ${EDGE} px of an edge or in the safe area ${near.map(c => `${c.name} ${Math.round(c.edge)}px`).join(', ')}`)
  let tight = []
  for (let i = 0; i < ctl.length; i++) for (let j = i + 1; j < ctl.length; j++) {
    if (ctl[i].key && ctl[j].key) continue // the touchpad's two keys touch, as on a laptop
    const a = ctl[i], c = ctl[j], dx = Math.max(c.x - (a.x + a.w), a.x - (c.x + c.w)), dy = Math.max(c.y - (a.y + a.h), a.y - (c.y + c.h))
    if (Math.max(dx, dy) < GAP) tight.push(`${a.name}/${c.name}`)
  }
  ok(!tight.length, `${tag}: targets at least ${GAP} px apart ${tight.join(', ')}`)
  const scroll = await page.evaluate(() => [...document.querySelectorAll('.remote .bar, .remote .rail')].some(e => e.scrollHeight > e.clientHeight + 1 || e.scrollWidth > e.clientWidth + 1))
  ok(!scroll, `${tag}: toolbars fit without scrolling (a scrolling bar turns taps into scrolls)`)

  if (layout === 'landscape') {
    const geo = await page.evaluate(() => {
      const css = getComputedStyle(document.documentElement), px = k => parseFloat(css.getPropertyValue('--safe-' + k)) || 0
      const sc = document.querySelector('.screen').getBoundingClientRect(), vpr = document.querySelector('.viewport').getBoundingClientRect()
      const ctl = [...document.querySelectorAll('.remote .bar button, .remote .rail button, .remote .tools button')].filter(e => e.offsetParent).map(e => e.getBoundingClientRect())
      const over = ctl.some(r => r.right > sc.x && r.x < sc.right && r.bottom > sc.y && r.y < sc.bottom)
      return { over, inSafe: sc.x >= px('l') - 0.5 && sc.right <= innerWidth - px('r') + 0.5 && sc.y >= px('t') - 0.5 && sc.bottom <= innerHeight - px('b') + 0.5, h: sc.height, H: innerHeight, vp: vpr }
    })
    ok(!geo.over, `${tag}: no control over the PC's picture`)
    ok(geo.inSafe, `${tag}: the picture stays inside the safe area`)
    ok(geo.h >= geo.H * 0.85, `${tag}: the picture keeps most of the height (${Math.round(geo.h)} of ${geo.H})`)

    // one tap = one click on every rail control, also when the thumb rolls 12 px; then close what it opened
    const names = ctl.filter(c => !/^Esci/.test(c.name) && c.name !== 'Schermo intero').map(c => c.i) // by position: some labels change when pressed
    for (const roll of [0, 12]) {
      let bad = []
      for (const n of names) {
        const r = (await audit(page)).find(c => c.i === n)
        if (!r) { bad.push(n + ' gone'); continue }
        const x = r.x + r.w / 2, y = r.y + r.h / 2
        await page.evaluate(() => window.__clicks.clear())
        await touch(cdp, 'touchStart', [[x, y]]); if (roll) { await touch(cdp, 'touchMove', [[x + roll / 2, y + roll / 2]]); await touch(cdp, 'touchMove', [[x + roll * 0.7, y + roll * 0.7]]) }
        await page.waitForTimeout(40); await touch(cdp, 'touchEnd', []); await page.waitForTimeout(120)
        const k = await page.evaluate(() => [...window.__clicks.values()].reduce((a, v) => a + v, 0))
        if (k !== 1) bad.push(`${r.name}: ${k}`)
        // undo: a second tap toggles it back (menus close, switches return)
        await touch(cdp, 'touchStart', [[x, y]]); await page.waitForTimeout(40); await touch(cdp, 'touchEnd', []); await page.waitForTimeout(250)
        if (await page.evaluate(() => document.activeElement?.classList.contains('kbd'))) await page.evaluate(() => document.activeElement.blur())
        if (posts.length) bad.push(`${r.name}: the second tap sent ${posts.splice(0).join(' ')}`) // it landed on what the first tap opened
      }
      ok(!bad.length, `${tag}: one tap = exactly one click on each control${roll ? ` (thumb rolls ${roll} px)` : ''} ${bad.join(', ')}`)
    }

    // the PC's four corners and both side edges: a touch at the very edge of the surface (or in the margin beside the picture) lands on the PC's edge
    const pts = await page.evaluate(() => {
      const v = document.querySelector('.viewport').getBoundingClientRect(), s = document.querySelector('.screen').getBoundingClientRect()
      const L = v.x + 2, R = v.right - 2, T = v.y + 2, B = v.bottom - 2, cy = s.y + s.height / 2, cx = s.x + s.width / 2
      return [['top-left', L, T, 0, 0], ['top-right', R, T, 1, 0], ['bottom-left', L, B, 0, 1], ['bottom-right', R, B, 1, 1], ['left', L, cy, 0, 0.5], ['right', R, cy, 1, 0.5], ['top', cx, T, 0.5, 0], ['bottom', cx, B, 0.5, 1]]
    })
    let miss = []
    for (const [n, x, y, ex, ey] of pts) {
      await page.evaluate(() => window.__sent.splice(0)); await page.waitForTimeout(550) // no double-click pairing between probes
      await touch(cdp, 'touchStart', [[x, y]]); await page.waitForTimeout(50); await touch(cdp, 'touchEnd', [])
      await page.waitForTimeout(60)
      const s = await page.evaluate(() => window.__sent.splice(0))
      const m = s.filter(o => o.t === 'm').at(-1), clicks = s.filter(o => o.t === 'b' && o.b === 0 && o.d).length
      if (clicks !== 1 || !m || Math.abs(m.x - ex) > 0.02 || Math.abs(m.y - ey) > 0.02) miss.push(`${n}: ${clicks} clicks at ${m ? m.x.toFixed(2) + ',' + m.y.toFixed(2) : '-'}`)
    }
    ok(!miss.length, `${tag}: corners and edges of the PC reached with one click each ${miss.join('; ')}`)
  }
  await ctx.close()
}

// rotation during a live session: portrait → landscape → portrait, the layout follows and a tap still clicks once
{
  const { ctx, page, cdp } = await open({ width: 390, height: 844 })
  await page.setViewportSize({ width: 844, height: 390 }); await page.waitForTimeout(400)
  ok(await page.locator('.remote.landscape').count() === 1, 'rotation: landscape after turning the phone')
  let ctl = await audit(page)
  ok(ctl.length && ctl.every(c => c.reach && c.edge >= EDGE), 'rotation: every control reachable after the turn')
  const v = await page.locator('.viewport').boundingBox()
  await page.evaluate(() => window.__sent.splice(0))
  await touch(cdp, 'touchStart', [[v.x + v.width / 2, v.y + v.height / 2]]); await page.waitForTimeout(50); await touch(cdp, 'touchEnd', [])
  await page.waitForTimeout(60)
  let s = await page.evaluate(() => window.__sent.splice(0))
  const m = s.filter(o => o.t === 'm').at(-1)
  ok(s.filter(o => o.t === 'b' && o.d).length === 1 && m && Math.abs(m.x - 0.5) < 0.03 && Math.abs(m.y - 0.5) < 0.03, 'rotation: a tap in the middle clicks the middle of the PC once')
  // a finger down during the turn: the browser cancels it; nothing stays pressed and the next tap is a plain click
  await touch(cdp, 'touchStart', [[v.x + 100, v.y + 100]]); await touch(cdp, 'touchMove', [[v.x + 160, v.y + 120]])
  await page.setViewportSize({ width: 390, height: 844 }); await cdp.send('Input.dispatchTouchEvent', { type: 'touchCancel', touchPoints: [] }); await page.waitForTimeout(400)
  ok(await page.locator('.remote.portrait').count() === 1, 'rotation: portrait again')
  s = await page.evaluate(() => window.__sent.splice(0))
  ok(s.filter(o => o.t === 'b' && o.d).length === s.filter(o => o.t === 'b' && !o.d).length, 'rotation: a drag cut by the turn does not leave the button held')
  ctl = await audit(page)
  ok(ctl.every(c => c.reach && c.edge >= EDGE), 'rotation: every control reachable in portrait again')
  await ctx.close()
}

// two fingers that start on the picture never press a rail control, and a pinch next to the rail still zooms
{
  const { ctx, page, cdp } = await open({ width: 844, height: 390 })
  const v = await page.locator('.screen').boundingBox()
  await page.evaluate(() => window.__clicks.clear())
  const cx = v.x + v.width / 2, cy = v.y + v.height / 2
  await touch(cdp, 'touchStart', [[cx - 40, cy], [cx + 40, cy]])
  for (let i = 1; i <= 8; i++) { await touch(cdp, 'touchMove', [[cx - 40 - i * 10, cy], [cx + 40 + i * 10, cy]]); await page.waitForTimeout(16) }
  await touch(cdp, 'touchEnd', []); await page.waitForTimeout(150)
  const z = await page.locator('.screen').evaluate(e => e.style.transform)
  ok(/scale\((?!1\))/.test(z), `multitouch: pinch zooms the picture (${z})`)
  ok(await page.evaluate(() => window.__clicks.size === 0), 'multitouch: no control pressed by a pinch')
  await ctx.close()
}

await b.close()
console.log(errors.length ? 'ERRORS:\n' + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
