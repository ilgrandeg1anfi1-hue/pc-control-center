// Shared Playwright helpers (uses the playwright-core bundled with the globally installed @playwright/cli, Edge channel).
import { createRequire } from 'node:module'
const require = createRequire(import.meta.url)
const root = process.env.APPDATA + '/npm/node_modules/@playwright/cli/node_modules/playwright-core'
export const { chromium, webkit } = require(root)

export const viewports = {
  desktop: { width: 1440, height: 900 },
  ipad: { width: 820, height: 1180, isMobile: true, hasTouch: true },
  phone: { width: 393, height: 852, isMobile: true, hasTouch: true },
  ipadLand: { width: 1180, height: 820, isMobile: true, hasTouch: true },
  phoneLand: { width: 852, height: 393, isMobile: true, hasTouch: true },
}

// engine 'webkit' is Safari's layout engine (npx playwright-core install webkit), not an iPhone: no real touch keyboard, no H.264
export async function launch(engine = process.env.PCC_ENGINE ?? 'edge', args = []) {
  const b = engine === 'webkit' ? await webkit.launch() : await chromium.launch({ channel: 'msedge', headless: true, args })
  // the suites drop input on the WebSocket so nothing reaches the PC; WebRTC would carry it around that filter.
  // Unless PCC_RTC=1, every page stays on the WebSocket transport.
  // The suites find elements by their Italian names: they run in Italian (which also checks the dictionary), PCC_LANG=en for English
  const rtc = process.env.PCC_RTC === '1', lang = process.env.PCC_LANG ?? 'it'
  const newContext = b.newContext.bind(b)
  b.newContext = async o => { const c = await newContext(o); await c.addInitScript(([ws, l]) => { try { if (ws) delete window.RTCPeerConnection; localStorage.setItem('lang', l) } catch {} }, [!rtc, lang]); return c }
  b.newPage = async o => (await b.newContext(o)).newPage()
  return b
}

/** For the suites that watch the real PC's stream: mouse, keys, text and clipboard are dropped in the page, on every transport, binary packets
    included (the page's only binary messages are input). It also turns the statistics on: '.stats' tells that the picture is live, with fps and transport. */
export const guardInput = ctx => ctx.addInitScript(() => {
  localStorage.setItem('rd.stats', '1')
  const input = d => typeof d !== 'string' || (d.startsWith('{') && ['m', 'b', 'w', 'k', 'txt', 'clip'].includes(JSON.parse(d).t))
  const ws = WebSocket.prototype.send, dc = RTCDataChannel.prototype.send
  WebSocket.prototype.send = function (d) { if (!/\/ws\/d\//.test(this.url) || !input(d)) return ws.call(this, d) }
  RTCDataChannel.prototype.send = function (d) { if (!input(d)) return dc.call(this, d) }
})
/** For the suites that press what acts on the real PC, trusting the question that comes first: nothing is switched off, locked, closed or deleted even without it. */
export const guardPc = ctx => ctx.route(/\/api\/(u\/)?(power|tools|away|lock)\b/, r => (r.request().method() === 'GET' ? r.continue() : r.abort()))
/** The remote desktop is live and painting. */
export const streaming = (page, timeout = 15000) => page.waitForFunction(() => /[1-9]\d* fps/.test(document.querySelector('.stats')?.textContent ?? ''), null, { timeout })
/** Signs in and confirms the password, which files, power and the terminal ask for again. */
export async function signIn(page, base) {
  for (const step of ['login', 'confirm']) await page.request.post(`${base}/api/auth/${step}`, { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
}
