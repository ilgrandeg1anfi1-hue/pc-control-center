// The PC's webcam seen from the phone, on every screen: the picture is whole and "Esci" can always be reached, clear of the notch.
// The frames are made here (the PC's own webcam is not opened). Usage: node webcam.mjs <baseUrl> [outDir]   (password "password-di-prova")
import { launch } from './pw.mjs'
const [base, out] = process.argv.slice(2)
let fails = 0
const ok = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) fails++ }

const b = await launch()
const ctx = await b.newContext({ viewport: { width: 393, height: 852 }, isMobile: true, hasTouch: true, baseURL: base })
const page = await ctx.newPage()
page.on('pageerror', e => ok(false, 'pageerror: ' + e.message))
const cdp = await ctx.newCDPSession(page)
const insets = i => cdp.send('Emulation.setSafeAreaInsetsOverride', { insets: i })

await page.goto('/')
await page.request.post('/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
// a frame with a red border: if any of it is cut off, the picture is not whole
const frame = async (w, h) => Buffer.from(await page.evaluate(([w, h]) => {
  const c = document.createElement('canvas'); [c.width, c.height] = [w, h]
  const g = c.getContext('2d'); g.fillStyle = '#e00'; g.fillRect(0, 0, w, h); g.fillStyle = '#2a6'; g.fillRect(40, 40, w - 80, h - 80)
  return c.toDataURL('image/jpeg', 0.8).split(',')[1]
}, [w, h]), 'base64')
let jpeg = await frame(1280, 720)
let opened = 0, open = 0
await page.routeWebSocket(/\/ws\/u\/webcam/, ws => {
  opened++; open++
  const t = setInterval(() => ws.send(jpeg), 66)
  ws.onClose(() => { clearInterval(t); open-- })
})
await page.route('**/api/u/webcam', r => r.fulfill({ json: [{ id: 'a', name: 'Webcam del telefono (Windows Virtual Camera)' }, { id: 'b', name: 'HD Pro Webcam C920' }] }))

/** Exit and picture, where they really are on the screen. */
const state = () => page.evaluate(() => {
  const b = document.querySelector('.exit'), i = document.querySelector('.view canvas')
  const R = e => { const r = e.getBoundingClientRect(); return { l: r.left, t: r.top, r: r.right, b: r.bottom, w: r.width, h: r.height } }
  const e = R(b), hit = document.elementFromPoint((e.l + e.r) / 2, (e.t + e.b) / 2)
  // object-fit: contain: where the picture is inside its box
  const x = R(i), k = Math.min(x.w / i.width, x.h / i.height), w = i.width * k, h = i.height * k
  const img = { l: x.l + (x.w - w) / 2, t: x.t + (x.h - h) / 2, r: x.r - (x.w - w) / 2, b: x.b - (x.h - h) / 2, w, h }
  return { exit: e, hit: !!hit && b.contains(hit), img, box: x.w, nw: i.width, nh: i.height, sw: document.documentElement.scrollWidth, sh: document.documentElement.scrollHeight }
})
async function check(name, w, h, safe) {
  await page.setViewportSize({ width: w, height: h })
  await insets(safe)
  await page.waitForTimeout(500)
  const s = await state(), p = r => `${Math.round(r.l)},${Math.round(r.t)} ${Math.round(r.w)}x${Math.round(r.h)}`
  ok(s.hit && s.exit.l >= safe.left && s.exit.t >= safe.top && s.exit.r <= w - safe.right && s.exit.b <= h - safe.bottom && s.exit.h >= 44, `${name}: "Esci" can be touched, inside the safe area (${p(s.exit)})`)
  // fills one of the two directions, stays inside the other, and is not stretched
  const whole = s.img && s.img.w > 60 && s.img.l >= -1 && s.img.r <= w + 1 && s.img.b <= h + 1 && Math.abs(s.img.w / s.img.h - s.nw / s.nh) < 0.03
  ok(whole && s.img.t >= safe.top - 1, `${name}: the whole picture (${s.img ? p(s.img) : 'none'})`)
  ok(whole && (s.img.w > s.box - 4 || s.img.h > h * 0.6), `${name}: as large as the screen allows`)
  ok(s.sw <= w && s.sh <= h, `${name}: nothing scrolls (${s.sw}x${s.sh} in ${w}x${h})`)
  if (out) await page.screenshot({ path: `${out}/webcam-${name.replace(/\W+/g, '-')}.png` })
}
const notchP = { top: 59, left: 0, right: 0, bottom: 34 }, notchL = { top: 0, left: 59, right: 59, bottom: 21 }, none = { top: 0, left: 0, right: 0, bottom: 0 }

await insets(notchP)
await page.goto('/desktop/webcam')
await page.waitForSelector('.view canvas:not(.hidden)', { timeout: 5000 })
await check('iPhone portrait', 393, 852, notchP)
await check('turned during the stream', 852, 393, notchL)
await check('turned back', 393, 852, notchP)
jpeg = await frame(720, 1280)
await check('a portrait camera, portrait', 393, 852, notchP)
await check('a portrait camera, landscape', 852, 393, notchL)
jpeg = await frame(1280, 720)
await check('small phone portrait', 320, 568, none)
await check('small phone landscape', 568, 320, none)
await check('Android portrait', 412, 915, { top: 30, left: 0, right: 0, bottom: 24 })
await check('tablet portrait', 820, 1180, { top: 24, left: 0, right: 0, bottom: 20 })
await check('tablet landscape', 1180, 820, { top: 24, left: 0, right: 0, bottom: 20 })
ok(opened === 1, 'one stream all along: turning the phone does not open it again')

// the webcam chosen here was unplugged since then: the PC shows the first one, and the menu says which
await page.evaluate(() => localStorage.setItem('webcam.id', 'gone'))
await page.reload()
await page.waitForSelector('.view canvas:not(.hidden)')
ok(await page.locator('.bar select').inputValue() === 'a', 'the menu names the webcam that is seen')

// in and out, in portrait, by touch
await page.setViewportSize({ width: 393, height: 852 }); await insets(notchP)
for (let i = 0; i < 4; i++) {
  await page.getByRole('button', { name: 'Esci dalla webcam' }).tap({ timeout: 2000 })
  await page.waitForFunction(() => !location.pathname.includes('webcam'))
  await page.goBack()
  await page.waitForSelector('.view canvas:not(.hidden)', { timeout: 5000 })
}
// another app in front: the PC's camera goes off, and comes back with the page
const hide = h => page.evaluate(h => { for (const [k, v] of [['hidden', h], ['visibilityState', h ? 'hidden' : 'visible']]) Object.defineProperty(document, k, { configurable: true, get: () => v }); document.dispatchEvent(new Event('visibilitychange')) }, h)
await hide(true); await page.waitForTimeout(500)
ok(open === 0, 'hidden: the stream stops')
await hide(false); await page.waitForTimeout(800)
ok(open === 1, 'back in front: it starts again by itself')
await page.getByRole('button', { name: 'Esci dalla webcam' }).tap()
await page.waitForTimeout(1500) // the page goes when the one below has taken its place
ok(open === 0, `left: no stream stays open (${opened} opened)`)
await b.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
