// Every page of the app on phones and tablets of several sizes, looking for what leaves its place: the bar of the sections, the background, the width of the
// page, blocks that jump by themselves, the end of a page under the bar. Then what opens over the pages (panels, questions, menus, the phone's keyboard) and
// the phone turned with a page open. One of the phones is an iPhone with PCC on its home screen, where the app gets shorter than the screen by the status bar
// while the page is no taller than that (frappe/frappe-ui#1284). Fake PC. Usage: node sweep.mjs [device,...] [/page,...]
// (after a build; PCC_ENGINE=webkit for Safari's engine, which does not tell of blocks that jump; PCC_SHOTS=folder for a picture of what is wrong)
import fs from 'node:fs'
import path from 'node:path'
import { api, start, stop, visit } from './sample-pc.mjs'

const [onlyDevices = '', onlyPages = ''] = process.argv.slice(2).map(a => a.replaceAll('\\', '/'))
const shots = process.env.PCC_SHOTS
if (shots) fs.mkdirSync(shots, { recursive: true })
// t r b l: what the notch, the clock and the line at the bottom take; installed: opened from the home screen
const devices = {
  iphone: { width: 393, height: 852, t: 59, b: 34, installed: true, short: true },
  android: { width: 360, height: 780 },
  small: { width: 320, height: 568 },
  large: { width: 430, height: 932 },
  turned: { width: 852, height: 393, r: 59, b: 21, l: 59, installed: true },
  low: { width: 667, height: 375 },
  tablet: { width: 820, height: 1180, t: 24, b: 20, installed: true },
  wide: { width: 1180, height: 820, t: 24, b: 20, installed: true },
}
const wanted = p => !onlyPages || onlyPages.split(',').includes(p)
const folder = '/files/' + encodeURIComponent('C:\\Users\\x\\Download')
const settings = [...fs.readFileSync(new URL('../../web/src/pages/Settings.svelte', import.meta.url), 'utf8').matchAll(/^    (\w+): \{ title:/gm)].map(m => '/settings/' + m[1])
const pages = ['/', '/apps', '/files', folder, '/more', '/monitor', ...['cpu', 'gpu', 'ram', 'disk', 'net', 'sensors', 'processes'].map(p => '/monitor/' + p),
  '/devices', '/power', '/tools', '/ai', '/share', '/call', '/notifications', '/settings', ...settings, '/no-such-page', '/now', '/desktop'].filter(wanted)
/** These have the whole screen, without the bar of the sections. */
const whole = p => p === '/now' || p === '/desktop'

api['/api/routines'] = [{ id: 1, name: 'Notte', icon: 'moon', trigger: 'daily 23:30', enabled: true, steps: [{ kind: 'volume', level: 40 }, { kind: 'open_url', url: 'https://example.com' }] }, { id: 2, name: 'Studio', icon: 'play', trigger: 'manual', enabled: true, steps: [{ kind: 'volume', level: 20 }] }]
api['/api/jobs/1'] = { ...api['/api/jobs'][0], output: 'C:\\Windows\\Temp\\una-cartella-dal-nome-lungo\\e-un-file-dentro.tmp\n'.repeat(60) }
api['/api/u/actions'] = [{ id: 'x1', name: 'Il mio sito', kind: 'open_url', url: 'https://example.com', icon: 'globe' }]
const button = name => p => p.locator('.view').getByRole('button', { name }).first().click()
const menu = which => p => p.locator('.view [aria-haspopup=menu]')[which]().click()
const opens = [
  ['/more', 'quick command', button(/Comando rapido/)],
  ['/tools', 'a routine', p => p.locator('.r-row .text').first().click()],
  ['/tools', 'new routine', button('Nuova routine')],
  ['/tools', 'new action', button('Nuova azione personalizzata')],
  ['/tools', 'an action', p => p.locator('.act-row .text').first().click()],
  ['/tools', 'a job', p => p.locator('main button').filter({ hasText: /^Pulizia:/ }).first().click()],
  ['/tools', 'first menu', menu('first')],
  ['/tools', 'last menu', menu('last')],
  ['/share', 'a folder', button(/Cartella sul PC/)],
  ['/ai', 'custom agent', button('Aggiungi')],
  ['/ai', 'new project', button('Aggiungi un progetto')],
  ['/ai', 'new session', button('Nuova sessione')],
  ['/power', 'a question', button(/^Blocca/)],
  ['/power', 'a question to slide', button(/^Spegni/)],
  ['/power', 'the password', async p => { await button(/^Blocca/)(p); await p.locator('.dlg .actions button').last().click(); await p.locator('.dlg input').waitFor() }],
  ['/apps', 'first menu', menu('first')],
  ['/apps', 'last menu', menu('last')],
  [folder, 'first menu', menu('first')],
  [folder, 'last menu', menu('last')],
  [folder, 'a name', async p => { await menu('first')(p); await p.getByRole('menuitem', { name: 'Nuova cartella' }).click(); await p.locator('.dlg input').waitFor() }],
  [folder, 'a picture', button(/^foto-mare/)],
  ['/desktop', 'options', p => p.getByRole('button', { name: 'Opzioni', exact: true }).first().click()],
  ['/desktop', 'actions', p => p.getByRole('button', { name: 'Azioni', exact: true }).first().click()],
].filter(([at]) => wanted(at))

/** The page a page is opened from, as a person would: scrolled down to its link. */
const from = p => (p.startsWith('/settings/') ? '/settings' : p.startsWith('/monitor') ? '/' : p.startsWith('/files/') ? '/files' : ['/', '/apps', '/files', '/more'].includes(p) ? null : '/more')
const go = p => { history.pushState(null, '', p); dispatchEvent(new PopStateEvent('popstate')) }

/** What must hold in every frame, from the moment a page is asked for. */
const watch = () => {
  if (navigator.serviceWorker) navigator.serviceWorker.register = () => new Promise(() => {}) // it would serve the styles it has kept, not the iPhone's
  addEventListener('DOMContentLoaded', () => document.head.append(Object.assign(document.createElement('style'), { textContent: '::-webkit-scrollbar { display: none }' }))) // a phone's take no room
  const box = n => { const b = n.getBoundingClientRect(); return [b.left, b.top, b.right, b.bottom].map(Math.round).join() }
  const w = window.__sweep = {
    bars: new Set(), rooms: new Set(), sizes: new Set(), shifts: [], quiet: false,
    /** The bar of the sections: at the bottom of a phone, at the side of the others. */
    nav: () => [...document.querySelectorAll('nav.tabs, nav.side')].find(n => getComputedStyle(n).display !== 'none'),
    /** The buttons and fields in sight that a finger cannot use: outside the area, or with something over them. */
    unreachable(scope, [left, top, right, bottom], from = 0, to = innerHeight) {
      const bad = []
      for (const e of scope.querySelectorAll('button, a[href], input, select, textarea')) {
        const b = e.getBoundingClientRect(), x = b.left + b.width / 2, y = b.top + b.height / 2, s = getComputedStyle(e)
        if (b.width < 4 || b.height < 4 || s.visibility !== 'visible' || s.pointerEvents === 'none' || e.closest('[inert]')) continue
        let q = e.parentElement, away = false // its list can still bring it into sight
        for (; q && q !== document.body && !away; q = q.parentElement) {
          const c = q.getBoundingClientRect(), o = getComputedStyle(q), end = q.scrollTop + q.clientHeight >= q.scrollHeight - 2
          away = (/auto|scroll/.test(o.overflowY) && (y < c.top || y > c.bottom || (y < top && q.scrollTop > 0) || (y > bottom && !end))) || (/auto|scroll/.test(o.overflowX) && (x < c.left || x > c.right))
        }
        if (away || (scope.matches('.view') && (y < 0 || y > innerHeight)) || b.bottom < from || b.top > to) continue
        const name = (e.getAttribute('aria-label') || e.textContent.trim() || e.type || e.tagName).slice(0, 30)
        if (x < left || x > right || y < top || y > bottom) { bad.push(`"${name}" is out of reach (${Math.round(x)},${Math.round(y)})`); continue }
        const hit = document.elementFromPoint(x, y)
        for (q = hit; q && q !== scope && getComputedStyle(q).position !== 'sticky';) q = q.parentElement
        if (q && q !== scope && !q.contains(e)) continue // under what stays at the top of the list
        if (!hit || !(e.contains(hit) || hit.contains(e) || hit.closest('label')?.contains(e))) bad.push(`"${name}" is covered by ${hit?.tagName}.${hit?.className?.baseVal ?? hit?.className}`)
      }
      return bad.slice(0, 3)
    },
  }
  const look = () => {
    const bar = w.nav(), room = document.querySelector('.ambient:not(.inside)')
    if (bar) { const s = getComputedStyle(bar); w.bars.add(s.visibility === 'visible' && s.opacity === '1' ? box(bar) : 'hidden') }
    if (room) w.rooms.add(box(room))
    if (bar) w.sizes.add(`${innerWidth}x${innerHeight}`) // not while it loads: the page has no size of its own yet
    requestAnimationFrame(look)
  }
  look()
  new PerformanceObserver(l => { for (const e of l.getEntries()) if (w.quiet && !e.hadRecentInput) w.shifts.push(...e.sources.map(s => `${s.node?.className ?? s.node?.nodeName} ${Math.round(s.previousRect.top)}>${Math.round(s.currentRect.top)}`)) }).observe({ type: 'layout-shift' })
}

/** What is wrong with the page as it is now. */
const inspect = ({ width: W, height: H, t, r, b, l, whole }) => {
  const bad = [], root = document.documentElement, w = window.__sweep
  if ([...w.rooms].some(r => r !== `0,0,${W},${H}`)) bad.push(`the background does not cover the screen: ${[...w.rooms].join(' | ')}`)
  if (root.scrollWidth > W || visualViewport.scale !== 1) bad.push(`wider than the screen: ${root.scrollWidth}, scale ${visualViewport.scale}`)
  const own = document.querySelector('.view').offsetHeight
  if (root.scrollHeight > Math.max(H, own) + 1) bad.push(`it scrolls over nothing: ${root.scrollHeight}, the page is ${own}`)
  if (w.shifts.length) bad.push(`it jumps by itself: ${[...new Set(w.shifts)].slice(0, 3).join(' | ')}`)
  if (whole) return [...bad, ...w.unreachable(document.querySelector('.view'), [0, scrollY ? 0 : t, W, H]), ...w.unreachable(document.querySelector('.view'), [l, 0, W - r, H], H / 2 - 63, H / 2 + 63)]
  if (w.bars.size > 1) bad.push(`the bar moves: ${[...w.bars].join(' | ')}`)
  if (w.bars.has('hidden')) bad.push('the bar is hidden')
  if (w.sizes.size > 1 || !w.sizes.has(`${W}x${H}`)) bad.push(`the app does not fill the screen ${W}x${H}: ${[...w.sizes].join(' | ')}`)
  const bar = w.nav().getBoundingClientRect(), hit = document.elementFromPoint(bar.left + bar.width / 2, bar.top + bar.height / 2)
  if (!hit?.closest('nav')) bad.push(`the bar is covered by ${hit?.className}`)
  if (bar.left < l || bar.right > W - r || bar.top < 0 || bar.bottom > H) bad.push(`the bar goes off the screen: ${[bar.left, bar.top, bar.right, bar.bottom].map(Math.round)}`)
  bad.push(...w.unreachable(w.nav(), [l, t, W - r, H - b])) // its glass may go under the clock, not what is in it
  for (const e of document.querySelectorAll('.view > .page *')) {
    const c = e.getBoundingClientRect()
    if (!c.width || !c.height || (c.right <= W - r + 1 && c.left >= l - 1)) continue
    let q = e.parentElement
    while (q && !/auto|scroll|hidden|clip/.test(getComputedStyle(q).overflowX)) q = q.parentElement
    if (!q || q.matches('main, body, html')) { bad.push(`off the side: ${e.tagName}.${e.className?.baseVal ?? e.className} ${Math.round(c.left)}..${Math.round(c.right)}`); break }
  }
  return bad
}
/** At its end, the last thing written on the page is above the bar, or above the edge of the screen. */
const ending = ({ height, b }) => {
  const bar = document.querySelector('nav.tabs').getBoundingClientRect(), floor = bar.height ? bar.top : height - b
  const last = Math.max(...[...document.querySelectorAll('.view button, .view a, .view p, .view .row')].map(n => n.getBoundingClientRect()).filter(b => b.width && b.height).map(b => b.bottom))
  return last > floor + 1 ? [`its end is out of sight (${Math.round(last)} > ${Math.round(floor)})`] : []
}
/** What is wrong with what is open over the page. keys: how much of the screen the phone's keyboard takes; y: how far the page was scrolled. */
const over = ({ width: W, height: H, t, r, b, l, keys = 0, y }) => {
  const n = [...document.querySelectorAll('.panel[role=dialog], .dlg, .menu, .viewer')].filter(n => !n.inert).at(-1), bad = []
  if (!n) return ['it did not open']
  const c = n.getBoundingClientRect(), floor = H - keys
  if (!n.matches('.viewer') && (c.left < l - 1 || c.right > W - r + 1 || c.top < t - 1 || c.bottom > floor + 1)) bad.push(`it goes out of the part of the screen in sight: ${[c.left, c.top, c.right, c.bottom].map(Math.round)}`)
  for (const q of [n, ...n.querySelectorAll('.body')]) if (q.scrollWidth > q.clientWidth + 1) bad.push(`it is wider than its box: ${q.className} ${q.scrollWidth} > ${q.clientWidth}`)
  bad.push(...__sweep.unreachable(n, [l, t, W - r, keys ? floor : H - b]))
  if (scrollY !== y) bad.push(`the page behind has moved: ${y} > ${scrollY}`)
  return bad
}

/** A device with the app open. d: how it is now, it can be turned. */
async function take(name) {
  const { ctx, page, errors } = await visit({ width: devices[name].width, height: devices[name].height, isMobile: true, hasTouch: true }, '/more', watch)
  const s = { page, found: [], d: { t: 0, r: 0, b: 0, l: 0, ...devices[name] } }
  let stopped = false, model = Promise.resolve()
  const seen = ({ t, r, b, l, height }) => ({ '--sim-top': t, '--sim-right': r, '--sim-bottom': b, '--sim-left': l, '--sim-h': height })
  if (s.d.installed) {
    // env() and the units of the screen cannot be emulated: the styles are served with the device's values in their place
    await ctx.route('**/assets/*.css', async r => {
      const a = await r.fetch(), values = Object.entries(seen(s.d)).map(([k, v]) => `${k}:${v}px`).join(';')
      await r.fulfill({ response: a, body: (await a.text()).replace(/env\(safe-area-inset-(\w+)(, ?0px)?\)/g, 'var(--sim-$1)').replaceAll('100lvh', 'var(--sim-h)').replace(/\(display-mode: ?(standalone|fullscreen)\)/g, 'all') + `:root{${values}}` })
    })
    await page.reload(); await page.locator('.view').waitFor()
  }
  if (s.d.short) model = (async () => {
    for (let now = s.d.height; !stopped; await new Promise(r => setTimeout(r, 40))) {
      // how tall the page would be with the app at its shorter size: what iOS goes by
      const { width, height, t } = s.d, tall = await page.evaluate(short => {
        const root = document.documentElement, was = root.style.height
        root.style.height = short + 'px'
        const own = root.getBoundingClientRect().height
        root.style.height = was
        return Math.max(own, document.querySelector('.view:not(.pinned)')?.offsetHeight ?? 0)
      }, height - t).catch(() => height)
      if (s.d.height !== height) { now = s.d.height; continue } // turned meanwhile
      const next = tall > height - t ? height : height - t
      if (next !== now && !stopped) await page.setViewportSize({ width, height: now = next }).catch(() => {})
    }
  })()
  s.wait = ms => page.waitForTimeout(ms)
  s.say = async (where, bad) => {
    bad = bad.filter(b => !s.found.some(f => f.startsWith(`${name} ${where.split(' › ')[0]}`) && f.endsWith(': ' + b)))
    if (bad.length && shots) await page.screenshot({ path: path.join(shots, `${name} ${where}`.replace(/[^\w-]+/g, '_') + '.png') }).catch(() => {})
    for (const b of bad) s.found.push(`${name} ${where}: ${b}`)
  }
  s.check = async (where, p) => s.say(where, await page.evaluate(inspect, { ...s.d, whole: whole(p) }))
  s.clear = () => page.evaluate(() => { for (const k of ['bars', 'rooms', 'sizes']) __sweep[k].clear(); __sweep.shifts = [] })
  s.turn = async to => {
    s.d = { t: 0, r: 0, b: 0, l: 0, ...devices[to] }
    await page.evaluate(v => { for (const k in v) document.documentElement.style.setProperty(k, v[k] + 'px') }, seen(s.d))
    await page.setViewportSize({ width: s.d.width, height: s.d.height })
    await s.wait(500)
    await s.clear()
    await s.wait(200)
  }
  s.leave = async () => {
    for (const e of errors) s.found.push(`${name}: error on the page: ${e.split('\n')[0]}`)
    stopped = true
    await model
    await ctx.close()
    return s.found
  }
  await s.wait(900)
  if (s.d.t && await page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue('--safe-t').trim()) !== s.d.t + 'px') throw new Error('the device is not there: its styles did not arrive')
  return s
}

async function sweep(name, list) {
  const s = await take(name), { page, wait, say, check } = s
  for (const p of list) {
    const where = decodeURIComponent(p)
    try {
      await page.evaluate(() => { __sweep.quiet = false })
      if (from(p)) { await page.evaluate(go, from(p)); await wait(500); await page.evaluate(() => scrollTo(0, document.documentElement.scrollHeight)); await wait(100) }
      await s.clear()
      await page.evaluate(go, p)
      await wait(700)
      if (whole(p)) await s.clear() // it comes over a page that has the bar
      await page.evaluate(() => { __sweep.quiet = true })
      await wait(450)
      await check(where, p)
      await page.evaluate(() => { __sweep.quiet = false; scrollTo(0, document.documentElement.scrollHeight) })
      await wait(250)
      await check(where + ' › the end', p)
      if (whole(p)) continue
      await say(where + ' › the end', await page.evaluate(ending, s.d))
      // what opens in its place: the tabs of the page, and what unfolds
      const parts = page.locator('.view .seg > button:not([aria-pressed="true"]):not([aria-selected="true"]), .view summary')
      for (let i = 0, n = Math.min(await parts.count(), 6); i < n; i++) {
        const label = (await parts.nth(i).textContent({ timeout: 500 }).catch(() => ''))?.trim().slice(0, 24)
        if (!label || !await parts.nth(i).evaluate(b => { b.click(); return true }).catch(() => false)) continue
        await wait(300)
        await check(`${where} › ${label}`, p)
      }
    } catch (e) { await say(where, ['the check stopped: ' + e.message.split('\n')[0]]) }
  }
  return s.leave()
}

/** The phone's keyboard covers the page without resizing it. */
const keyboard = keys => {
  if (keys) Object.defineProperties(visualViewport, { height: { value: innerHeight - keys, configurable: true }, offsetTop: { value: 0, configurable: true } })
  else { delete visualViewport.height; delete visualViewport.offsetTop; document.activeElement?.blur() }
  visualViewport.dispatchEvent(new Event('resize'))
}
async function layers(name, list) {
  const s = await take(name), { page, wait, say } = s, { height, width } = s.d
  const keys = Math.round(height * (width > height ? 0.52 : 0.4)), bar = () => page.evaluate(() => { const n = __sweep.nav(), b = n?.getBoundingClientRect(); return n && getComputedStyle(n).visibility === 'visible' ? [b.left, b.top, b.right, b.bottom].map(Math.round).join() : 'hidden' })
  await page.route('**/api/u/lock', r => r.fulfill({ status: 403, json: { error: 'confirm' } }))
  for (const [at, what, open] of list) {
    const where = `${decodeURIComponent(at)} › ${what}`
    try {
      await page.evaluate(go, at)
      await wait(700)
      const rest = await bar()
      await open(page)
      const y = await page.evaluate(() => scrollY) // reaching the button may have scrolled the page
      await wait(650)
      await say(where, await page.evaluate(over, { ...s.d, y }))
      const layer = page.locator('.panel[role=dialog], .dlg, .menu, .viewer').last(), tabs = layer.getByRole('tab')
      for (let i = 1, n = await tabs.count(); i < n; i++) { await tabs.nth(i).click(); await wait(300); await say(`${where} (${i + 1})`, await page.evaluate(over, { ...s.d, y })) }
      if (await tabs.count()) await tabs.first().click()
      const end = () => layer.evaluate(n => { for (const q of [n, ...n.querySelectorAll('.body')]) q.scrollTo(0, 1e6) })
      await end(); await wait(150)
      await say(`${where} (end)`, await page.evaluate(over, { ...s.d, y }))
      const field = layer.locator('input:not([type=checkbox], [type=range], [type=radio], [type=file], [type=time], [type=color]), textarea').first()
      if (await field.count()) {
        await field.evaluate(n => n.focus())
        await page.evaluate(keyboard, keys); await wait(300)
        await say(`${where} (typing)`, await page.evaluate(over, { ...s.d, keys, y }))
        const [top, bottom] = await field.evaluate(n => { n.scrollIntoView({ block: 'nearest' }); const b = n.getBoundingClientRect(); return [b.top, b.bottom] })
        if (top < s.d.t || bottom > height - keys + 1) await say(`${where} (typing)`, [`the field in use is out of sight: ${Math.round(top)}..${Math.round(bottom)}`])
        await end(); await wait(100)
        await say(`${where} (typing, end)`, await page.evaluate(over, { ...s.d, keys, y }))
        if (await page.evaluate(() => { const n = document.querySelector('nav.tabs'); return getComputedStyle(n).display !== 'none' && getComputedStyle(n).visibility === 'visible' })) await say(`${where} (typing)`, ['the bar is over the keyboard'])
        await page.evaluate(keyboard, 0); await wait(150)
      }
      await page.keyboard.press('Escape')
      await page.locator('.panel[role=dialog], .dlg, .menu, .viewer').first().waitFor({ state: 'detached', timeout: 2500 })
      await wait(100)
      if (await bar() !== rest) await say(where, [`the bar is not back in its place: ${rest} > ${await bar()}`])
    } catch (e) {
      await say(where, ['the check stopped: ' + e.message.split('\n')[0]])
      await page.goto(new URL('/more', page.url()).href); await wait(900)
    }
  }
  return s.leave()
}

/** The device on its side and back, with the page open; then with a panel over it. */
async function turning(name, side) {
  const s = await take(name), { page, wait, say, check } = s
  for (const p of ['/', '/apps', folder, '/tools', '/monitor/cpu', '/ai', '/settings/diagnostics'].filter(wanted)) {
    const where = decodeURIComponent(p)
    try {
      await page.evaluate(go, p); await wait(700)
      await page.evaluate(() => scrollTo(0, 150))
      await s.turn(side); await check(where + ' › on its side', p)
      await s.turn(name); await check(where + ' › straight again', p)
      if (p !== '/tools') continue
      await button('Nuova azione personalizzata')(page); await wait(650)
      for (const to of [side, name]) { await s.turn(to); await say(`${where} › new action, turned to ${to}`, await page.evaluate(over, { ...s.d, y: await page.evaluate(() => scrollY) })) }
      await page.keyboard.press('Escape'); await wait(500)
    } catch (e) { await say(where, ['the check stopped: ' + e.message.split('\n')[0]]) }
  }
  return s.leave()
}

await start()
const chosen = Object.keys(devices).filter(n => !onlyDevices || onlyDevices.split(',').includes(n))
const parts = (list, n) => Array.from({ length: n }, (_, i) => list.filter((_, j) => j % n === i)).filter(l => l.length)
const jobs = chosen.flatMap(n => [...parts(pages, 3).map(l => () => sweep(n, l)), ...parts(opens, 3).map(l => () => layers(n, l)), ...({ iphone: [() => turning(n, 'turned')], tablet: [() => turning(n, 'wide')] }[n] ?? [])])
const found = [], count = jobs.length
await Promise.all(Array.from({ length: 18 }, async () => { for (let job; (job = jobs.shift());) found.push(...await job().catch(e => ['the check stopped: ' + e.message.split('\n')[0]])) })) // more at once and the browser falls behind
await stop()
for (const f of found.sort()) console.log('FAIL', f)
console.log(found.length ? `${found.length} things out of place` : `ALL OK: ${pages.length} pages and ${opens.length} things that open on ${chosen.length} devices (${count} rounds)`)
process.exit(found.length ? 1 : 0)
