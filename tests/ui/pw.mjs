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
  return chromium.launch({ channel: 'msedge', headless: true })
}
