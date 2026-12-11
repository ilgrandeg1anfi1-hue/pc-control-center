// Shared Playwright helpers (uses the playwright-core bundled with the globally installed @playwright/cli, Edge channel).
import { createRequire } from 'node:module'
const require = createRequire(import.meta.url)
const root = process.env.APPDATA + '/npm/node_modules/@playwright/cli/node_modules/playwright-core'
export const { chromium } = require(root)

export const viewports = {
  desktop: { width: 1440, height: 900 },
  ipad: { width: 820, height: 1180, isMobile: true, hasTouch: true },
  phone: { width: 393, height: 852, isMobile: true, hasTouch: true },
  phoneLand: { width: 852, height: 393, isMobile: true, hasTouch: true },
}

export async function launch() {
  const b = await chromium.launch({ channel: 'msedge', headless: true })
  // the suites drop input on the WebSocket so nothing reaches the PC; WebRTC would carry it around that filter.
  // Unless PCC_RTC=1, every page stays on the WebSocket transport.
  // The suites find elements by their Italian names: they run in Italian (which also checks the dictionary), PCC_LANG=en for English
  const rtc = process.env.PCC_RTC === '1', lang = process.env.PCC_LANG ?? 'it'
  const newContext = b.newContext.bind(b)
  b.newContext = async o => { const c = await newContext(o); await c.addInitScript(([ws, l]) => { try { if (ws) localStorage.setItem('rd.transport', 'ws'); localStorage.setItem('lang', l) } catch {} }, [!rtc, lang]); return c }
  b.newPage = async o => (await b.newContext(o)).newPage()
  return b
}
