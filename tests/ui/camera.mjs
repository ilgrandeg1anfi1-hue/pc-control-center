// The phone as a webcam, for real: Edge's fake camera → WebRTC → pcc-link → decoder → the pipe the Windows camera reads.
// Only the Windows camera itself is left out: the dev server must run with PCC_CAM_TEST=pcc-camera-test and PCC_LINK_LOOPBACK=1.
// Usage: node camera.mjs <baseUrl> <outDir>   (password "password-di-prova")
import { chromium, viewports } from './pw.mjs'
import { connect } from 'node:net'
import { execFileSync } from 'node:child_process'
const [base, out] = process.argv.slice(2)
let fails = 0
const check = (ok, what) => { console.log(ok ? 'ok  ' : 'FAIL', what); if (!ok) fails++ }

const W = 1280, H = 720, SIZE = W * H * 3 / 2
/** Reads the camera's pictures for `ms`: how many, how many different, and the last one. The PC sends only new ones. */
function pictures(ms) {
  return new Promise((done, fail) => {
    const s = connect('\\\\.\\pipe\\pcc-camera-test'), buf = Buffer.alloc(SIZE), seen = new Set()
    let got = 0, n = 0, last = null
    s.on('error', fail)
    s.on('data', d => {
      while (d.length) {
        const k = d.copy(buf, got); got += k; d = d.subarray(k)
        if (got < SIZE) return
        got = 0; n++; last = Buffer.from(buf)
        let h = 0
        for (let i = 0; i < SIZE; i += 1009) h = (h * 31 + buf[i]) | 0
        seen.add(h)
      }
    })
    setTimeout(() => { s.destroy(); last ? done({ n, different: seen.size, last, at: (x, y) => last[y * W + x] }) : fail(new Error('no picture')) }, ms)
  })
}
const waiting = p => p.at(5, 5) === 36 && p.at(W - 5, H - 5) === 36 // the grey of "Avviala dal telefono"

const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-fake-device-for-media-stream=device-count=2', '--use-fake-ui-for-media-stream', '--autoplay-policy=no-user-gesture-required'] })
const ctx = await browser.newContext({ viewport: viewports.phone, hasTouch: true, isMobile: true, baseURL: base })
await ctx.addInitScript(l => { try { localStorage.setItem('lang', l) } catch {} }, process.env.PCC_LANG ?? 'it') // the checks use the Italian names
const page = await ctx.newPage()
const errors = []
page.on('pageerror', e => errors.push(e.message))
let sock = null, sent = [], conns = 0, audio = 0
await page.routeWebSocket(/\/ws\/u\/phone$/, ws => {
  conns++
  const pc = ws.connectToServer()
  sock = { ws, pc }
  ws.onMessage(m => { if (typeof m === 'string') sent.push(JSON.parse(m)); else audio += m.length; pc.send(m) })
})
await page.goto('/')
await page.request.post('/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto('/devices')
const card = n => page.getByRole('region', { name: n, exact: true })
const shows = async (n, s, ms = 8000) => { try { await card(n).getByText(s, { exact: true }).waitFor({ timeout: ms }); return true } catch { return false } }
const toggle = n => card(n).getByRole('switch').first() // the microphone has one more, for echo and noise
const offers = () => sent.filter(m => m.t === 'cam' && m.on).length
// links with this pcc-link: one exists only while the camera is on
const links = () => Number(execFileSync('powershell', ['-NoProfile', '-Command', '@(Get-Process pcc-link -ErrorAction SilentlyContinue | Where-Object Path -like "*\\bin\\Debug\\*").Count']).toString())

check(await shows('Webcam', 'Disconnesso'), 'off at first')
let p = await pictures(300)
check(p.n >= 1 && waiting(p), 'while off, programs see the waiting picture')
check(conns === 0 && links() === 0, 'while off: no socket, no pcc-link')

const t0 = Date.now()
await toggle('Webcam').click()
check(await shows('Webcam', 'Attivo'), `on: the PC receives pictures (${Date.now() - t0} ms)`)
check(await card('Webcam').locator('video').evaluate(v => v.videoWidth > 0), 'preview on the phone')
await page.waitForTimeout(6000) // the browser raises the quality as it learns the network
p = await pictures(3000)
check(p.different / 3 > 17, `the PC's camera moves: ${(p.different / 3).toFixed(1)} pictures a second`)
check(!waiting(p), 'and shows the phone')
const line = await card('Webcam').innerText()
check(/in uso da un programma|Mbit\/s/.test(line), line.match(/\d+×\d+[^.]*\.?[^.]*/)?.[0] ?? 'no numbers shown')
check(links() === 1, 'one pcc-link')
if (out) await page.screenshot({ path: `${out}/camera-phone.png`, fullPage: true })

// front ⇄ back
let o = offers()
await card('Webcam').getByRole('button', { name: 'Posteriore' }).click()
await page.waitForTimeout(2500)
p = await pictures(1500)
check(offers() === o && p.different > 15 && !waiting(p), `other camera: pictures go on (${p.different}) on the same link`)
check(await shows('Webcam', 'Attivo'), 'still active')
for (let i = 0; i < 4; i++) await card('Webcam').getByRole('button', { name: i % 2 ? 'Posteriore' : 'Frontale' }).click() // impatient
await page.waitForTimeout(2500)
check(await shows('Webcam', 'Attivo') && await page.evaluate(() => document.querySelectorAll('video').length === 1), 'many taps in a row: still one camera, active')

// with the microphone and the speaker
await toggle('Ascolta il PC').click()
await toggle('Microfono').click()
await page.waitForTimeout(4000)
p = await pictures(3000)
const a0 = audio; await page.waitForTimeout(2000)
const kbps = (audio - a0) * 8 / 2000
check(p.different / 3 > 17 && await shows('Webcam', 'Attivo', 1000), `with microphone and speaker: ${(p.different / 3).toFixed(1)} pictures a second`)
check(kbps > 20 && conns === 1, `and sound flows (${kbps.toFixed(0)} kbit/s), one socket`)
await toggle('Microfono').click()
await toggle('Ascolta il PC').click()
check(await shows('Webcam', 'Attivo', 3000), 'sound off: the camera goes on')

// the network goes and comes back
o = offers()
await sock.ws.close(); await sock.pc.close()
check(await shows('Webcam', 'Connessione in corso', 3000), 'link lost: not shown as active')
check(await shows('Webcam', 'Attivo'), 'and back by itself')
check(offers() === o + 1, 'with one new offer')
p = await pictures(1500)
check(p.different > 15 && !waiting(p), `pictures again (${p.different})`)

// the phone's side of the WebRTC link dies alone: only the link is made again
await page.waitForTimeout(500)
await toggle('Webcam').click()
check(await shows('Webcam', 'Disconnesso'), 'off')
await page.waitForTimeout(1200)
p = await pictures(300)
check(waiting(p), 'off: programs see the waiting picture again')
check(links() === 0, 'off: pcc-link is gone')
check(await page.evaluate(() => document.querySelectorAll('video').length) === 0, 'off: no preview')
for (let i = 0; i < 3; i++) { await toggle('Webcam').click(); await shows('Webcam', 'Attivo'); await toggle('Webcam').click(); await shows('Webcam', 'Disconnesso') }
await page.waitForTimeout(1000)
check(links() === 0, 'on and off three times: nothing left behind')

// turned: 720×1280 arrives as a band in the middle
await page.evaluate(() => {
  const real = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices)
  navigator.mediaDevices.getUserMedia = async c => {
    if (!c.video) return real(c)
    const k = document.createElement('canvas'); [k.width, k.height] = [720, 1280]
    const g = k.getContext('2d')
    let i = 0
    const t = setInterval(() => { g.fillStyle = `hsl(${i++ * 7} 90% 60%)`; g.fillRect(0, 0, 720, 1280) }, 33)
    setTimeout(() => clearInterval(t), 60000)
    return k.captureStream(30)
  }
})
await toggle('Webcam').click()
await shows('Webcam', 'Attivo')
await page.waitForTimeout(4000)
p = await pictures(1000)
check(p.at(100, 360) <= 18 && p.at(1180, 360) <= 18 && p.at(640, 360) > 40 && p.at(640, 8) > 40, `upright: whole, in the middle (${[100, 640, 1180].map(x => p.at(x, 360))})`)
await toggle('Webcam').click()

// the permission
await page.evaluate(() => { navigator.mediaDevices.getUserMedia = () => Promise.reject(new DOMException('no', 'NotAllowedError')) })
await toggle('Webcam').click()
check(await shows('Webcam', 'In errore') && await card('Webcam').getByText(/Permesso per la fotocamera negato/).isVisible(), 'permission denied: said so')
await page.waitForTimeout(500)
check(links() === 0, 'and nothing was started')

// the PC asks, the phone decides
await page.reload()
const asked = () => page.request.post('/api/u/phone/ask-camera', { headers: { 'X-PCC': '1' } })
await page.waitForTimeout(1500)
await asked()
const dlg = page.getByText('Usare la fotocamera?')
check(await dlg.waitFor({ timeout: 4000 }).then(() => true, () => false), 'the PC asks: the phone shows a question')
check(await shows('Webcam', 'Disconnesso', 500), 'and nothing starts before the answer')
await page.getByRole('button', { name: 'Annulla' }).click()
await page.waitForTimeout(800)
check(await shows('Webcam', 'Disconnesso', 500), 'no: stays off')
await asked()
await page.getByRole('button', { name: 'Avvia', exact: true }).click()
check(await shows('Webcam', 'Attivo'), 'yes: the camera starts')
await page.goto('about:blank') // the app is closed while sending
await page.waitForTimeout(2500)
p = await pictures(300)
check(waiting(p) && links() === 0, 'app closed: waiting picture, nothing left running')

// the PC's own page
const pc = await browser.newContext({ viewport: viewports.desktop, baseURL: base, storageState: await ctx.storageState() })
await pc.addInitScript(l => { try { localStorage.setItem('lang', l) } catch {} }, process.env.PCC_LANG ?? 'it')
const pp = await pc.newPage()
pp.on('pageerror', e => errors.push(e.message))
await pp.goto('/devices')
const pcCard = pp.getByRole('region', { name: 'Webcam', exact: true })
await pp.waitForTimeout(1500)
check(await pcCard.getByRole('button', { name: 'Usa il telefono' }).isEnabled(), 'on the PC: a button that asks the phone')
check(await pcCard.getByRole('switch').count() === 0, "and not a switch for the PC's own camera")
if (out) await pp.screenshot({ path: `${out}/camera-pc.png`, fullPage: true })

await page.goto('/devices')
await toggle('Webcam').click()
await shows('Webcam', 'Attivo')
for (const [n, v] of Object.entries(viewports)) {
  await page.setViewportSize({ width: v.width, height: v.height })
  await page.waitForTimeout(300)
  check(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `${n}: nothing overflows sideways`)
  if (out) await card('Webcam').screenshot({ path: `${out}/camera-${n}.png` })
}
check(errors.length === 0, `no page errors ${errors.join(' | ')}`)
await browser.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
