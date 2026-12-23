// "Now" as a remote for the PC, on a fake PC (fake-pc.mjs): nothing here touches the real one. Usage: node tests/ui/now-control.mjs [outDir]
import assert from 'node:assert/strict'
import { start, stop, connect, until } from './fake-pc.mjs'
const out = process.argv[2]
await start()
try {
  for (const [name, view] of [['phone', { width: 390, height: 844, isMobile: true, hasTouch: true }], ['land', { width: 844, height: 390, isMobile: true, hasTouch: true }], ['laptop', { width: 1440, height: 900 }]]) {
    const { ctx, page, errors } = await connect(view)
    const base = new URL(page.url()).origin, posts = []
    const json = (r, o) => r.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(o) })
    const answers = {
      '/api/u/context': { process: 'chrome', exe: 'C:\\chrome.exe', title: 'Posta - Chrome', fullscreen: false, since: Date.now() },
      '/api/u/context/agents': { sessions: [], cli: [] }, '/api/u/context/volume': { level: 40, muted: false }, '/api/u/context/toasts': { available: true, reason: null, items: [] },
      '/api/events': [], '/api/u/agents': { sessions: [{ id: 'a1', title: 'Sistema i test', pending: 1 }] }, '/api/power': { scheduled: { action: 'restart', at: Math.floor(Date.now() / 1000) + 600 } },
      '/api/routines': [{ id: 7, name: 'Buonanotte', icon: 'moon', runningJobId: null }], '/api/u/actions': [{ id: 3, name: 'Apri il sito', file: '', args: '', kind: 'open_url' }],
      '/api/jobs': [{ id: 5, scope: 'system', kind: 'x', title: 'Pulizia disco', started: Date.now(), status: 'running', exitCode: null }],
    }
    await page.route('**/api/**', r => {
      const p = new URL(r.request().url()).pathname
      if (r.request().method() === 'POST') { posts.push([p, r.request().postDataJSON()]); return json(r, {}) }
      return p in answers ? json(r, answers[p]) : r.fallback()
    })
    await page.goto(base + '/now')
    await page.locator('.now h1').waitFor()
    for (const text of ['Sistema i test', 'Pulizia disco', 'Buonanotte', 'Apri il sito']) await page.getByText(text).first().waitFor()
    assert.match(await page.locator('.alerts').textContent(), /(10:00|9:\d\d)/, `${name}: the scheduled restart counts down`)
    const over = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
    assert.ok(over <= 0, `${name}: ${over}px of horizontal overflow`)
    if (out) await page.screenshot({ path: `${out}/now-${name}.png`, fullPage: true })

    await page.locator('.pad button').first().click() // a shortcut of the app in front
    await until('the shortcut', () => posts.some(([p, b]) => p === '/api/d/keys' && b.codes.length))
    await page.getByRole('button', { name: /^(Chiudi|Close) Relazione annuale/ }).click()
    await until('the window closing', () => posts.some(([p, b]) => p === '/api/u/windows/close' && b.handle === 1))
    await page.getByRole('button', { name: 'Buonanotte' }).click()
    await until('the routine', () => posts.some(([p]) => p === '/api/routines/7/run'))
    await page.getByRole('button', { name: 'Apri il sito' }).click()
    await until('the action', () => posts.some(([p]) => p === '/api/u/actions/3/run'))
    assert.deepEqual(errors, [], name)
    console.log('ok   now-control:', name)
    await ctx.close()
  }
} finally { await stop() }
