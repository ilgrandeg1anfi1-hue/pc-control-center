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
  if (process.env.PCC_RTC === '1') return b
  // the suites drop input on the WebSocket so nothing reaches the PC; WebRTC would carry it around that filter.
  // Unless PCC_RTC=1, every page stays on the WebSocket transport
  const newContext = b.newContext.bind(b)
  b.newContext = async o => { const c = await newContext(o); await c.addInitScript(() => localStorage.setItem('rd.transport', 'ws')); return c }
  b.newPage = async o => (await b.newContext(o)).newPage()
  return b
}
