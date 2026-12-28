// Fast, safe Playwright smoke suite for PC Control Center (8 core checks).
// Serves web/dist locally if no <baseUrl> is passed, and stubs /api/* + /ws* via ctx.route / routeWebSocket
// so zero real PC input or destructive endpoints are ever touched.
import http from 'node:http'
import fs from 'node:fs'
import path from 'node:path'
import { createRequire } from 'node:module'
import { fileURLToPath } from 'node:url'

const require = createRequire(import.meta.url)
const __dirname = path.dirname(fileURLToPath(import.meta.url))
const rootDir = path.resolve(__dirname, '../..')

function loadChromium() {
  const candidates = [
    process.env.PLAYWRIGHT_CORE_PATH,
    'playwright-core',
    'playwright',
    path.join(process.env.APPDATA || '', 'npm/node_modules/@playwright/cli/node_modules/playwright-core'),
  ].filter(Boolean)
  for (const id of candidates) {
    try { return require(id).chromium } catch {}
  }
  throw new Error('Could not locate playwright or playwright-core')
}

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.webmanifest': 'application/manifest+json',
}

function startStaticServer(distDir) {
  return new Promise((resolve, reject) => {
    const srv = http.createServer((req, res) => {
      const reqPath = (req.url || '/').split('?')[0]
      let filePath = path.join(distDir, reqPath === '/' ? 'index.html' : reqPath)
      if (!filePath.startsWith(distDir) || !fs.existsSync(filePath) || fs.statSync(filePath).isDirectory()) {
        filePath = path.join(distDir, 'index.html')
      }
      const ext = path.extname(filePath).toLowerCase()
      res.writeHead(200, { 'Content-Type': MIME[ext] || 'application/octet-stream' })
      fs.createReadStream(filePath).pipe(res)
    })
    srv.on('error', reject)
    srv.listen(0, '127.0.0.1', () => {
      const addr = srv.address()
      resolve({ server: srv, baseUrl: `http://127.0.0.1:${addr.port}` })
    })
  })
}

const argUrl = process.argv[2]
const distDir = path.join(rootDir, 'src/Pcc/wwwroot')
let serverHandle = null
const baseUrl = argUrl || (await startStaticServer(distDir).then(h => { serverHandle = h; return h.baseUrl }))

const chromium = loadChromium()
const browser = await chromium.launch({
  channel: process.platform === 'win32' && !process.env.CI ? 'msedge' : undefined,
  headless: true,
})

let fails = 0
const check = (ok, name) => {
  console.log(ok ? 'ok  ' : 'FAIL', name)
  if (!ok) fails++
}

try {
  const ctx = await browser.newContext({ viewport: { width: 393, height: 852 } })
  await ctx.addInitScript(() => {
    try {
      delete window.RTCPeerConnection // input is dropped on the WebSocket only
      localStorage.setItem('lang', 'it')
    } catch {}
  })

  let authenticated = false
  let mode = 'active'
  let modeUntil = null

  await ctx.route('**/api/**', async route => {
    const url = new URL(route.request().url())
    const p = url.pathname
    const method = route.request().method()
    const json = (data, status = 200) => route.fulfill({
      status,
      contentType: 'application/json',
      body: JSON.stringify(data),
    })

    if (p === '/api/auth/state') return json({ setup: false, authenticated, paused: false, mode, machine: 'SMOKE-PC' })
    if (p === '/api/auth/login' && method === 'POST') { authenticated = true; return json({ ok: true }) }
    if (p === '/api/auth/logout' && method === 'POST') { authenticated = false; return json({ ok: true }) }
    if (!authenticated) return json({ error: 'Unauthorized' }, 401)
    if (p === '/api/events') return json([])
    if (p === '/api/mode' && method === 'GET') return json({ mode, until: modeUntil })
    if (p === '/api/mode' && method === 'POST') {
      const body = route.request().postDataJSON() || {}
      mode = body.mode || 'active'
      modeUntil = body.minutes ? Date.now() + body.minutes * 60_000 : null
      return json({ mode, until: modeUntil })
    }
    if (p === '/api/u/files/list') {
      return json({
        path: 'C:\\',
        parent: null,
        entries: [
          { name: 'Documents', dir: true, size: 0, modified: Date.now(), hidden: false },
          { name: 'notes.txt', dir: false, size: 128, modified: Date.now(), hidden: false },
        ],
      })
    }
    if (p === '/api/u/files/roots') {
      return json({
        drives: [{ path: 'C:\\', label: 'System', type: 'Fixed', total: 500_000_000_000, free: 120_000_000_000 }],
        places: [{ name: 'Documenti', path: 'C:\\Users\\Smoke\\Documents' }],
        uploadMaxMb: 100,
      })
    }
    if (p === '/api/diagnostics') {
      return json({
        version: '1.3.0',
        mode: 'service',
        port: 47100,
        machine: 'SMOKE-PC',
        uptimeSec: 120,
        systemUptimeSec: 600,
        process: { pid: 1000, workingSetBytes: 90_000_000, privateBytes: 40_000_000, threads: 10, handles: 250 },
        database: { bytes: 65536, walBytes: 4096, sessions: 1, routines: 0, agentTokens: 0, events: 0 },
        helpers: { serviceMode: true, user: { alive: true, pid: 1001 }, desktop: { alive: false, pid: null } },
        streams: { hubClients: 1, remoteDesktop: false, webcam: false, phone: false },
        sensors: { source: 'lhm', status: 'ok', message: null },
        pause: { paused: mode === 'paused', until: modeUntil },
        jobsRunning: 0,
      })
    }
    return json({ ok: true })
  })

  const page = await ctx.newPage()
  await page.routeWebSocket('**/ws*', ws => {
    const url = ws.url()
    if (url.includes('/ws/d/')) {
      ws.onMessage(() => {})
      return
    }
    if (!url.includes('idle=1')) {
      const sendMetrics = () => {
        try {
          ws.send(JSON.stringify({
            type: 'metrics',
            data: {
              at: Date.now(),
              cpu: { name: 'AMD Ryzen 7', load: 18.5, temp: 48, power: 35, clock: 4200 },
              ram: { used: 8_000_000_000, total: 32_000_000_000, speed: 6000 },
              gpus: [{ name: 'NVIDIA RTX', load: 4.2, temp: 41, vramUsed: 1_000_000_000, vramTotal: 8_000_000_000 }],
              disks: [{ name: 'C:', free: 120_000_000_000, total: 500_000_000_000, temp: 36, readBps: 0, writeBps: 0 }],
              net: [{ name: 'Ethernet', kind: 'ethernet', rxBps: 1024, txBps: 512, linkBps: 1_000_000_000 }],
              sensors: { source: 'lhm', status: 'ok', message: null },
            },
          }))
        } catch {}
      }
      setTimeout(sendMetrics, 50)
    }
    ws.onMessage(() => {})
  })

  // 1. Auth screen
  await page.goto(baseUrl)
  await page.locator('input[type="password"]').waitFor({ timeout: 10000 })
  check(true, 'auth: login screen renders')

  // 2. Login -> Dashboard
  await page.locator('input[type="password"]').fill('smoke-pass')
  await page.getByRole('button', { name: /Accedi|Entra/i }).click()
  await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor({ timeout: 10000 })
  check(true, 'auth: login transitions to dashboard')

  // 3. Dashboard metrics tiles
  await page.locator('.tile').first().waitFor({ timeout: 10000 })
  check((await page.locator('.tile').count()) >= 1, 'dashboard: metric tiles render from WS')

  // 4. Pause PC
  await page.getByRole('button', { name: 'Metti in pausa' }).click()
  await page.waitForTimeout(700) // for 600 ms the page takes a tap as the second of two quick ones on "Pause", and ignores it (Dashboard.svelte)
  await page.getByRole('button', { name: '15 min' }).click()
  await page.getByRole('heading', { name: 'In pausa', exact: true }).waitFor({ timeout: 10000 })
  check(true, 'pause: dashboard enters paused state')

  // 5. Resume PC
  await page.getByRole('button', { name: 'Riprendi' }).click()
  await page.getByRole('heading', { name: 'Acceso', exact: true }).waitFor({ timeout: 10000 })
  check(true, 'pause: resume returns to active state')

  // 6. Files navigation
  await page.getByRole('link', { name: 'File' }).click()
  await page.getByText('System').waitFor({ timeout: 10000 })
  await page.getByText('System').click()
  await page.getByText('notes.txt').waitFor({ timeout: 10000 })
  check(true, 'files: directory listing renders')

  // 7. Remote screen connect/disconnect UI
  await page.getByRole('link', { name: 'Desktop' }).click()
  await page.locator('canvas').first().waitFor({ timeout: 10000 })
  check(true, 'remote: canvas mounts with stubbed WS')

  // 8. Diagnostics / Settings
  await page.goto(baseUrl + '/settings')
  await page.getByRole('heading', { name: /Impostazioni/i }).waitFor({ timeout: 10000 })
  check(page.url().includes('/settings'), 'settings: navigates cleanly')

  await ctx.close()
} finally {
  await browser.close()
  if (serverHandle) serverHandle.server.close()
}

console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
