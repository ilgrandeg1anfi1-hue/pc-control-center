// Responsive check: no horizontal scrolling in any bar, every nav icon inside the screen, clear of the notch and not covered,
// in many viewports, with simulated iPhone safe areas (Playwright cannot emulate env(safe-area-inset-*)), and across a live rotation.
// Usage: node responsive.mjs <baseUrl> <outDir>   (dev server already set up, password "password-di-prova")
import { guardInput, launch, signIn } from './pw.mjs'
const [base, out] = process.argv.slice(2)
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }

// width, height, safe insets (t, r, b, l) as an iPhone 15 reports them in each orientation
const cases = [
  ['phone', 390, 844, [47, 0, 34, 0]],
  ['phone-land-notch-left', 844, 390, [0, 0, 21, 59]],
  ['phone-land-notch-right', 844, 390, [0, 59, 21, 0]],
  ['iphone15-land', 852, 393, [0, 59, 21, 59]],
  ['se-land', 667, 375, [0, 0, 0, 0]],
  ['mini-land', 812, 325, [0, 50, 21, 50]], // an iPhone mini, with the bar of Safari
  ['small-land', 640, 320, [0, 0, 0, 0]],
  ['ipad', 820, 1180, [24, 0, 20, 0]],
  ['ipad-land', 1180, 820, [24, 0, 20, 0]],
  ['desktop', 1440, 900, [0, 0, 0, 0]],
  ['window-500', 500, 800, [0, 0, 0, 0]],
  ['window-700', 700, 600, [0, 0, 0, 0]],
]
const pages = ['/', '/settings', '/more', '/desktop', '/now']

const browser = await launch()
const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true })
await guardInput(ctx)
const page = await ctx.newPage()
page.on('pageerror', e => errors.push('pageerror: ' + e.message))
await page.goto(base)
const login = await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
ok(login.ok(), 'login')
await signIn(page, base) // the remote desktop asks for the password again
await page.reload()
await page.locator('nav.tabs, nav.side').first().waitFor({ state: 'attached' })

async function insets([t, r, b, l]) {
  await page.evaluate(([t, r, b, l]) => {
    let s = document.getElementById('test-safe')
    if (!s) { s = document.createElement('style'); s.id = 'test-safe'; document.head.append(s) }
    s.textContent = `:root { --safe-t: ${t}px !important; --safe-r: ${r}px !important; --safe-b: ${b}px !important; --safe-l: ${l}px !important; }`
  }, [t, r, b, l])
}

// returns a list of problems for the current layout
const inspect = (safe) => page.evaluate(([t, r, b, l]) => {
  const bad = []
  const W = innerWidth, H = innerHeight
  if (!document.querySelector('.shell')) return ['not logged in: app shell missing']
  const visible = el => { const s = getComputedStyle(el); const rc = el.getBoundingClientRect(); return s.display !== 'none' && s.visibility !== 'hidden' && rc.width > 0 && rc.height > 0 }
  if (document.documentElement.scrollWidth > W + 1) bad.push(`page scrolls sideways: ${document.documentElement.scrollWidth} > ${W}`)
  for (const sel of ['nav.side', 'nav.tabs', 'main', '.dock', '.corner']) {
    for (const el of document.querySelectorAll(sel)) {
      if (!visible(el)) continue
      if (el.scrollWidth > el.clientWidth + 1) bad.push(`${sel} scrolls sideways: ${el.scrollWidth} > ${el.clientWidth}`)
    }
  }
  // the remote desktop takes the whole window: there the bars of the app are behind it
  const items = [...document.querySelectorAll(document.querySelector('.rc') ? '.head button, .dock button, .corner button' : 'nav.side a.item, nav.tabs a.tab')].filter(visible)
  for (const it of items) {
    const name = it.getAttribute('aria-label') || it.textContent.trim() || it.className
    const icon = it.querySelector('svg') ?? it
    const rc = icon.getBoundingClientRect()
    // the keys in the corners of the remote desktop are over and under the notch (126 px, halfway up), not beside it
    const clear = it.closest('.corner') && (rc.bottom < H / 2 - 63 || rc.top > H / 2 + 63)
    if (!clear && (rc.left < l - 0.5 || rc.right > W - r + 0.5)) bad.push(`"${name}" under the notch or off screen (x ${rc.left.toFixed(0)}–${rc.right.toFixed(0)}, safe ${l}–${W - r})`)
    // vertical: items in a scrollable rail may sit below the fold, that is allowed (vertical scroll); they must not be under the bars
    const scroller = it.closest('nav.side')
    if (scroller && rc.bottom > scroller.getBoundingClientRect().bottom - 8) continue // cut by the end of the rail
    if (!scroller && (rc.top < 0 || rc.bottom > H + 0.5)) bad.push(`"${name}" off screen vertically`)
    if (rc.bottom > 0 && rc.top < H && rc.left >= 0 && rc.right <= W) {
      const hit = document.elementFromPoint(rc.left + rc.width / 2, rc.top + rc.height / 2)
      if (hit && !it.contains(hit)) bad.push(`"${name}" covered by ${hit.tagName.toLowerCase()}.${hit.className}`)
    }
  }
  return bad
}, safe)

for (const [name, w, h, safe] of cases) {
  await page.setViewportSize({ width: w, height: h })
  for (const p of pages) {
    await page.evaluate(p => { history.pushState(null, '', p); dispatchEvent(new PopStateEvent('popstate')) }, p)
    await insets(safe)
    await page.waitForFunction(() => !document.querySelector('.view.moving'))
    await page.waitForTimeout(350)
    const bad = await inspect(safe)
    ok(bad.length === 0, `${name} ${p}${bad.length ? ': ' + bad.join('; ') : ''}`)
    if (p === '/' || bad.length) await page.screenshot({ path: `${out}/resp-${name}${p.replaceAll('/', '_')}.png` })
  }
}

// live rotation with the page open: portrait → landscape → portrait, on the dashboard and in the remote desktop
for (const p of ['/', '/desktop']) {
  await page.evaluate(p => { history.pushState(null, '', p); dispatchEvent(new PopStateEvent('popstate')) }, p)
  for (const [w, h, safe] of [[393, 852, [47, 0, 34, 0]], [852, 393, [0, 59, 21, 59]], [393, 852, [47, 0, 34, 0]]]) {
    await page.setViewportSize({ width: w, height: h })
    await insets(safe)
    await page.waitForTimeout(350)
    const bad = await inspect(safe)
    ok(bad.length === 0, `rotation ${p} ${w}×${h}${bad.length ? ': ' + bad.join('; ') : ''}`)
  }
}

await browser.close()
console.log(errors.length ? `\n${errors.length} FAILED` : '\nALL OK')
process.exit(errors.length ? 1 : 0)
