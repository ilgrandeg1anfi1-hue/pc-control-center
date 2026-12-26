// Live data stays right across a dropped events socket and avoids needless work. Read-only on the PC: every action is
// answered by a mock route. Usage: node resync.mjs <baseUrl>   (dev server already set up, password "password-di-prova")
import { launch, viewports } from './pw.mjs'
const [base] = process.argv.slice(2)
let failed = 0
const ok = (c, m) => { console.log((c ? 'ok   ' : 'FAIL ') + m); if (!c) failed++ }
const json = (route, body, status = 200) => route.fulfill({ status, contentType: 'application/json', body: JSON.stringify(body) })

const b = await launch()
const ctx = await b.newContext({ viewport: viewports.desktop })
const page = await ctx.newPage()
const errors = []
page.on('pageerror', e => errors.push(e.message))
page.on('console', m => m.type() === 'error' && !/status of (403|500)|net::ERR_FAILED/.test(m.text()) && !m.location().url.includes('/windows/icon') /* the made-up windows have none */ && errors.push(m.text()))

// the events socket goes through here: it can be cut, kept down, and fed fake pushes; real "context" pushes are held back
let block = false, sock = null, opens = 0, tries = 0
await page.routeWebSocket(/\/ws$/, ws => {
  tries++
  if (block) return ws.close()
  opens++
  sock = ws
  const server = ws.connectToServer()
  server.onMessage(m => { if (!String(m).includes('"type":"context"')) ws.send(m) })
  ws.onMessage(m => server.send(m))
})
await page.goto(base)
await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto(base + '/')
await page.locator('.shell').waitFor()
await page.waitForFunction(() => document.querySelector('.led')?.className.includes('online'))

// 1. an event raised while the socket is down reaches the badge once it is back
await page.goto(base + '/notifications') // reads everything: the badge starts at zero
await page.getByRole('heading', { name: 'Notifiche' }).waitFor()
await page.goto(base + '/settings')
await page.waitForTimeout(1500)
const unreadBadge = () => page.locator('nav.side a.item[href="/notifications"] .count').textContent({ timeout: 500 }).catch(() => '0')
ok((await unreadBadge()) === '0', 'badge starts at zero')
block = true
sock.close()
await page.waitForTimeout(500)
// a login from another device raises a security event
await fetch(base + '/api/auth/login', { method: 'POST', headers: { 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ password: 'password-di-prova' }) })
const opensBefore = opens
block = false
for (let i = 0; i < 40 && opens === opensBefore; i++) await page.waitForTimeout(250)
ok(opens > opensBefore, 'the events socket reconnects')
await page.waitForTimeout(1000)
ok((await unreadBadge()) === '1', `the event raised while disconnected is counted after the reconnect (badge ${await unreadBadge()})`)

// 1b. back in the foreground after a longer outage: reconnect at once instead of waiting out a backoff of seconds
block = true
const t0 = tries
sock.close()
await page.waitForTimeout(9000)
const down = tries - t0
block = false
const opens1 = opens, at = Date.now()
await page.evaluate(() => document.dispatchEvent(new Event('visibilitychange')))
while (opens === opens1 && Date.now() - at < 8000) await page.waitForTimeout(50)
ok(Date.now() - at < 1000, `back in the foreground: reconnects at once (${Date.now() - at} ms; ${down} attempts in 9 s while down)`)

// 2. "Adesso": a new song title of the same app must not fetch volume and notifications again
const hits = { volume: 0, toasts: 0 }
await page.route('**/api/u/context/volume', r => { hits.volume++; return json(r, { level: 40, muted: false }) })
await page.route('**/api/u/context/toasts*', r => { hits.toasts++; return json(r, { available: true, reason: null, items: [] }) })
await page.route('**/api/u/context', r => json(r, { process: 'Spotify', exe: null, title: 'Artist - Song 0', fullscreen: false, since: Date.now() }))
await page.goto(base + '/now')
await page.locator('.now h1').waitFor()
await page.waitForTimeout(1000)
const start = { ...hits }
for (let i = 1; i <= 5; i++) {
  sock.send(JSON.stringify({ type: 'context', data: { process: 'Spotify', exe: null, title: `Artist - Song ${i}`, fullscreen: false, since: Date.now() } }))
  await page.waitForTimeout(150)
}
await page.waitForTimeout(500)
ok(start.volume > 0 && hits.volume === start.volume, `volume not re-read per song (${start.volume} then ${hits.volume})`)
ok(hits.toasts - start.toasts === 0, `notifications not re-read per song (${hits.toasts - start.toasts} extra)`)
sock.send(JSON.stringify({ type: 'context', data: { process: 'vlc', exe: null, title: 'film.mkv', fullscreen: false, since: Date.now() } }))
await page.waitForTimeout(600)
ok(hits.volume === start.volume + 1, 'a different kind of app (video) reads the volume again')
await page.unroute('**/api/u/context/volume'); await page.unroute('**/api/u/context/toasts*'); await page.unroute('**/api/u/context')

// 3. closing a window: the API answers 200 with no body, and that is a success
let wins = [{ handle: 1, title: 'Finta finestra', pid: 1, process: 'finta' }], closes = 0
await page.route('**/api/u/windows', r => json(r, wins))
await page.route('**/api/u/windows/close', r => { closes++; wins = []; return r.fulfill({ status: 200, body: '' }) })
await page.evaluate(() => sessionStorage.setItem('apps.tab', 'open'))
await page.goto(base + '/apps')
await page.getByRole('button', { name: 'Altre opzioni per Finta finestra' }).click()
await page.getByRole('menuitem', { name: 'Chiudi' }).click()
await page.getByText('Chiusura richiesta: finta').waitFor({ timeout: 3000 }).then(() => ok(true, 'closing a window confirms it'), () => ok(false, 'closing a window confirms it'))
// within 2.5 s: the 5 s refresh must not be what finds it
await page.getByText('Nessuna finestra aperta.').waitFor({ timeout: 2500 }).then(() => ok(true, 'and the list is read again'), () => ok(false, 'and the list is read again'))
ok(closes === 1, 'one close request')
// no answer at all: the message is the app's, in Italian, not the browser's "Failed to fetch"
wins = [{ handle: 2, title: 'Altra finestra', pid: 2, process: 'altra' }]
await page.route('**/api/u/windows/focus', r => r.abort())
await page.reload()
await page.getByRole('button', { name: 'Porta in primo piano Altra finestra' }).click()
await page.getByText('Il PC non risponde: controlla la connessione').waitFor({ timeout: 3000 }).then(() => ok(true, 'a request with no answer says so in Italian'), () => ok(false, 'a request with no answer says so in Italian'))
await page.unroute('**/api/u/windows'); await page.unroute('**/api/u/windows/close'); await page.unroute('**/api/u/windows/focus')

// 4. a process that could not be terminated stays in the list
await page.route('**/api/processes', r => json(r, [{ pid: 4242, name: 'finto.exe', cpu: 1, memory: 1e6, critical: false }]))
await page.route('**/api/processes/4242/kill', r => json(r, { error: 'Accesso negato' }, 500))
await page.goto(base + '/monitor/processes')
await page.getByRole('button', { name: 'Termina finto.exe' }).click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Termina' }).click()
await page.getByText('Accesso negato').waitFor()
ok(await page.getByRole('button', { name: 'Termina finto.exe' }).isVisible(), 'a failed kill keeps the process listed')
await page.unroute('**/api/processes'); await page.unroute('**/api/processes/4242/kill')

// 5. "Cancella tutto" cancelled at the password prompt keeps the notifications on screen
await page.route('**/api/events/clear', r => json(r, { error: 'confirm' }, 403))
await page.goto(base + '/notifications')
await page.getByRole('button', { name: 'Cancella tutto' }).click()
await page.getByRole('alertdialog').getByRole('button', { name: 'Cancella' }).click()
await page.getByRole('heading', { name: 'Conferma con la password' }).waitFor()
await page.getByRole('dialog').getByRole('button', { name: 'Annulla' }).click()
await page.waitForTimeout(300)
ok(!(await page.getByRole('heading', { name: 'Nessuna notifica' }).isVisible()) && await page.locator('.row.ev').count() > 0, 'cancelled clear keeps the notifications listed')
await page.unroute('**/api/events/clear')

// 6. the 1-hour chart reads its hour once and then grows from the live samples; nothing is polled while the page is hidden
let history = 0
page.on('request', r => { if (r.url().includes('/api/metrics/history')) history++ })
await page.goto(base + '/monitor/cpu')
await page.locator('.chart canvas').first().waitFor()
await page.waitForTimeout(2000)
const visible = history
const shot = () => page.evaluate(() => document.querySelector('.chart canvas').toDataURL())
const before = await shot()
await page.waitForTimeout(6000)
ok(visible === 2 && history === visible, `1 h chart: the hour is read once per series (${visible}), not again every 3 s (${history - visible} more in 6 s)`)
ok(await shot() !== before, '1 h chart keeps moving with the live samples')
await page.evaluate(() => { Object.defineProperty(document, 'hidden', { configurable: true, get: () => true }); document.dispatchEvent(new Event('visibilitychange')) })
const h0 = history
await page.waitForTimeout(7000)
ok(visible > 0 && history === h0, `monitor charts stop polling while hidden (${visible} visible, ${history - h0} hidden)`)

// 7. a running Windows Update search is followed by one polling chain only, and none after leaving the page
let wu = 0
await page.route('**/api/tools/updates', r => { wu++; return json(r, { checkedAt: null, updates: null, checking: Date.now(), rebootPending: false }) })
await page.goto(base + '/tools')
await page.waitForTimeout(500)
await page.getByRole('link', { name: 'Dashboard' }).click() // leaving and coming back must not leave two chains running
await page.getByRole('link', { name: 'Strumenti' }).click()
const w0 = wu
await page.waitForTimeout(9500)
const rate = wu - w0
ok(rate <= 4, `one updates poll every 3 s (${rate} in 9.5 s)`)
await page.getByRole('link', { name: 'Dashboard' }).click()
const w1 = wu
await page.waitForTimeout(7000)
ok(wu === w1, `no updates polling after leaving the page (${wu - w1})`)

ok(errors.length === 0, `no page errors${errors.length ? ': ' + errors.join(' | ') : ''}`)
await b.close()
console.log(failed ? `${failed} FAILED` : 'ALL OK')
process.exit(failed ? 1 : 0)
