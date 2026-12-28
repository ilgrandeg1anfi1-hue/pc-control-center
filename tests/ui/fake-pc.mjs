// A fake PC for the suites of the remote desktop: /api and /ws are answered here, so they NEVER touch the real one.
import assert from 'node:assert/strict'
import http from 'node:http'
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { launch } from './pw.mjs'

const wwwroot = fileURLToPath(new URL('../../src/Pcc/wwwroot', import.meta.url))
let browser
export async function start(engine) { browser = await launch(engine) }
export async function stop() { await browser.close(); srv.close(); srv.closeAllConnections() }

const mime = { '.html': 'text/html; charset=utf-8', '.js': 'application/javascript', '.css': 'text/css', '.svg': 'image/svg+xml', '.png': 'image/png', '.json': 'application/json', '.webmanifest': 'application/manifest+json' }
/** The answers, by address. A function gets the method and the body: a suite can put its own here, where WebKit too finds them (it does not let the pages' requests be intercepted). */
export const api = {
  '/api/auth/me': { setup: true, signedIn: true, local: true, mode: 'normal', pc: 'PC-TEST' },
  '/api/auth/state': { configured: true, authenticated: true, authed: true, mode: 'normal', local: true },
  '/api/u/windows': [{ handle: 1, title: 'Relazione annuale - Word', process: 'WINWORD', app: 'Word' }, { handle: 2, title: 'Posta in arrivo con un titolo davvero molto lungo - Outlook', process: 'OUTLOOK', app: 'Outlook' },
    { handle: 3, title: 'Bilancio.xlsx - Excel', process: 'EXCEL', app: 'Excel' }, { handle: 4, title: 'Spese 2026.xlsx - Excel', process: 'EXCEL', app: 'Excel' }],
  '/api/u/files/roots': { drives: [], places: [{ name: 'Desktop', path: 'C:\\Users\\x\\Desktop' }, { name: 'Download', path: 'C:\\Users\\x\\Downloads' }], uploadMaxMb: 100 },
  '/api/u/files/list': { path: 'C:\\Users\\x\\Downloads', parent: null, entries: [{ name: 'foto.jpg', dir: false, size: 1 }] },
  '/api/u/media': [], '/api/jobs': [], '/api/u/jobs': [],
  '/api/u/audio': { outputs: [{ id: 'a', name: 'Altoparlanti', default: true }], inputs: [] }, '/api/u/phone': { mic: null, cam: { name: 'Webcam del telefono', problem: null } }, '/api/d/display/extra': { installed: false },
  '/api/d/volume': { level: 40, muted: false, device: 'Altoparlanti' },
  '/api/d/display': { current: { width: 1920, height: 1080, hz: 60 }, modes: [{ width: 1920, height: 1080, hz: 60 }, { width: 1280, height: 720, hz: 60 }], revertIn: null },
}
const ICON = '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 32 32"><rect x="2" y="2" width="28" height="28" rx="6" fill="#2b7cd3"/><path d="M8 10l3 12 5-9 5 9 3-12" fill="none" stroke="#fff" stroke-width="2.5"/></svg>'
/** The names of the files sent. One that ends in .mov takes a few seconds. */
export const uploads = []
/** And the folder each one went to. */
export const dirs = []
const srv = http.createServer((req, res) => {
  const url = req.url.split('?')[0]
  if (url === '/api/u/files/upload') {
    const { dir, name } = Object.fromEntries(new URL(req.url, 'http://x').searchParams)
    uploads.push(name)
    dirs.push(dir)
    return req.resume().on('end', () => setTimeout(() => { res.writeHead(200, { 'Content-Type': 'application/json' }); res.end(JSON.stringify({ path: dir + '\\' + name })) }, name.endsWith('.mov') ? 4000 : 0))
  }
  if (url === '/api/u/windows/icon' && !api[url] && !/handle=4&/.test(req.url)) { res.writeHead(200, { 'Content-Type': 'image/svg+xml' }); return res.end(ICON) }
  if (url.startsWith('/api/')) {
    let body = ''
    return req.on('data', d => { body += d }).on('end', () => {
      const a = api[url], b = typeof a === 'function' ? a(req.method, body && JSON.parse(body)) : a, picture = typeof b === 'string' && b.startsWith('<svg')
      if (typeof b === 'string' && b.endsWith('\n')) { res.writeHead(200, { 'Content-Type': 'application/x-ndjson' }); return res.end(b) } // lines, one object each
      res.writeHead(200, { 'Content-Type': picture ? 'image/svg+xml' : 'application/json' })
      res.end(picture ? b : JSON.stringify(b ?? {}))
    })
  }
  let file = path.join(wwwroot, url === '/' ? 'index.html' : url)
  if (!fs.existsSync(file) || fs.statSync(file).isDirectory()) file = path.join(wwwroot, 'index.html')
  res.writeHead(200, { 'Content-Type': mime[path.extname(file)] ?? 'application/octet-stream' })
  fs.createReadStream(file).pipe(res)
})
await new Promise(r => srv.listen(0, '127.0.0.1', r))
export const base = `http://127.0.0.1:${srv.address().port}`

/** A page other than the remote desktop. live: what the PC says on the socket of the live state. */
export async function open(viewport, url, live = () => {}, init = () => {}, arg = null) {
  const { width, height, ...touch } = viewport
  const ctx = await browser.newContext({ viewport: { width, height }, ...touch })
  const page = await ctx.newPage(), errors = []
  page.on('pageerror', e => errors.push(e.stack))
  page.setDefaultTimeout(8000)
  await page.addInitScript(init, arg)
  await page.routeWebSocket(/\/ws/, ws => { if (!/\/ws\/(u|d)/.test(ws.url())) live(ws) })
  await page.goto(base + url)
  await page.locator('.view').waitFor({ state: 'attached' })
  return { ctx, page, errors }
}
/** A page connected to a fake PC. sent: what the page sent on the remote desktop's socket, bytes or JSON. page.phone: what it sent as microphone, speaker or webcam. */
export async function connect(viewport, init = () => {}, arg = null, url = '/desktop') {
  const { width, height, ...touch } = viewport
  const ctx = await browser.newContext({ viewport: { width, height }, ...touch })
  const page = await ctx.newPage()
  const sent = [], errors = []
  let sessions = 0
  page.on('pageerror', e => errors.push(e.stack))
  page.setDefaultTimeout(8000) // nothing here comes from the network: a failure is seen at once
  await page.addInitScript(() => {
    globalThis.VideoDecoder ??= class { static isConfigSupported() { return Promise.resolve({ supported: true }) } configure() {} close() {} }
    Object.defineProperty(navigator, 'clipboard', { value: { readText: async () => 'testo dal telefono', writeText: async () => { throw new Error('refused') } } })
  })
  await page.addInitScript(init, arg)
  page.phone = []
  await page.routeWebSocket(/\/ws/, ws => {
    if (/\/ws\/u\/phone/.test(ws.url())) return ws.onMessage(m => { const o = JSON.parse(m); o.t === 'ping' ? ws.send('{"t":"state"}') : page.phone.push(o) })
    if (!/\/ws\/d/.test(ws.url())) return // the live state's socket: silent
    sessions++
    ws.onMessage(m => {
      if (typeof m !== 'string') return void sent.push([...m])
      const o = JSON.parse(m)
      sent.push(o)
      if (o.t === 'ping') ws.send(JSON.stringify({ t: 'pong', ts: o.ts }))
    })
    page.pc = ws
    ws.send(JSON.stringify({ t: 'caps', binaryInput: true, nativeTouch: true, sas: true }))
    ws.send(JSON.stringify({ t: 'info', w: 1920, h: 1080, srcW: 1920, srcH: 1080, desktop: 'Default', encoder: 'test', hardware: true, fps: 30, kbps: 5000, monitor: 0, monitors: 2, extra: false }))
  })
  await page.goto(base + url)
  await page.locator('.dot.ok').waitFor({ state: 'attached', timeout: 10000 })
  await page.evaluate(() => { // a stand-in for the PC's picture
    const c = document.querySelector('.stage canvas'), g = c.getContext('2d')
    c.width = 1920; c.height = 1080
    const bg = g.createLinearGradient(0, 0, 1920, 1080); bg.addColorStop(0, '#2b6cb0'); bg.addColorStop(1, '#7b4fb3')
    g.fillStyle = bg; g.fillRect(0, 0, 1920, 1080)
    g.fillStyle = '#f4f6fa'; g.fillRect(260, 140, 1100, 720); g.fillStyle = '#d5dae5'; g.fillRect(260, 140, 1100, 54); g.fillStyle = '#1b2030'; g.fillRect(0, 1020, 1920, 60)
  })
  await page.waitForTimeout(400)
  // a browser just started stands still for up to a second while it prepares the effects of its first page: a finger comes after that
  await page.evaluate(() => new Promise(done => { let last = performance.now(), calm = 0; requestAnimationFrame(function f(now) { calm = now - last < 50 ? calm + 1 : 0; last = now; if (calm > 10) done(); else requestAnimationFrame(f) }) }))
  return { ctx, page, sent, errors, sessions: () => sessions }
}
export const op = (sent, code) => sent.filter(m => Array.isArray(m) && m[0] === code)
export const until = async (what, fn) => { for (let i = 0; i < 40; i++) { if (fn()) return; await new Promise(r => setTimeout(r, 50)) } assert.fail('never happened: ' + what) }

const MODS = ['Ctrl', 'Shift', 'Alt', 'Win']
/** What the page sent, readable: m(x,y) b0d b0u w(dx,dy) k1d↓ t"text" touch mod. Empties the list. */
export function take(sent) {
  return sent.splice(0).filter(Array.isArray).map(m => {
    const d = new DataView(Uint8Array.from(m).buffer)
    switch (m[0]) {
      case 2: return { t: 'm', x: d.getUint16(4, true) / 65535, y: d.getUint16(6, true) / 65535 }
      case 3: return { t: `b${m[1]}${m[2] ? 'd' : 'u'}` }
      case 4: return { t: 'w', dx: d.getInt16(3, true), dy: d.getInt16(5, true) }
      case 0x10: return { t: `k${d.getUint16(1, true).toString(16)}${m[3] & 1 ? 'd' : 'u'}` }
      case 0x11: return { t: 'txt', s: Array.from({ length: m[1] }, (_, i) => String.fromCharCode(d.getUint16(2 + i * 2, true))).join('') }
      case 0x12: return { t: 'mod', s: MODS.filter((_, i) => m[1] >> i & 1).join('+') }
      default: return { t: 'op' + m[0] }
    }
  })
}
export const buttons = list => list.filter(o => o.t[0] === 'b').map(o => o.t).join()

/** Real touches, several fingers at once (Edge only). */
/** Fingers with a number of their own: one goes down, moves or lifts while the others stay. */
export async function hands(ctx, page) {
  const cdp = await ctx.newCDPSession(page), at = new Map()
  const send = (type, pts = [...at].map(([id, [x, y]]) => ({ x, y, id }))) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts })
  const h = {
    async down(id, p) { at.set(id, [...p]); await send('touchStart') },
    async up(...ids) { for (const id of ids.length ? ids : [...at.keys()]) { const [x, y] = at.get(id); at.delete(id); await send('touchEnd', [{ x, y, id }]) } }, // touchEnd lifts the points it lists
    async tap(id, p, ms = 60) { await h.down(id, p); await page.waitForTimeout(ms); await h.up(id) },
    /** by: how far each finger goes */
    async slide(by, steps = 6, ms = 14) {
      const from = new Map(at)
      for (let i = 1; i <= steps; i++) {
        for (const id in by) { const [x, y] = from.get(+id); at.set(+id, [x + by[id][0] * i / steps, y + by[id][1] * i / steps]) }
        await send('touchMove'); await page.waitForTimeout(ms)
      }
    },
  }
  return h
}
export async function fingers(ctx, page) {
  const cdp = await ctx.newCDPSession(page)
  const touch = (type, pts) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts.map(([x, y], id) => ({ x, y, id })) })
  return {
    touch,
    async tap(pts, ms = 60) { await touch('touchStart', pts); await page.waitForTimeout(ms); await touch('touchEnd', []) },
    async drag(from, to, { steps = 8, ms = 16, hold = 0 } = {}) {
      await touch('touchStart', from)
      if (hold) await page.waitForTimeout(hold)
      for (let i = 1; i <= steps; i++) { await page.waitForTimeout(ms); await touch('touchMove', from.map(([x, y], k) => [x + ((to[k][0] - x) * i) / steps, y + ((to[k][1] - y) * i) / steps])) }
      await touch('touchEnd', [])
    },
  }
}
