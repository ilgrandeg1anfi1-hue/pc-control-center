// Phone devices page: what each state shows, what the phone sends, reconnection. The microphone is Edge's fake one; the socket is
// faked except in the last part, where the real PC's sound is opened (nothing is changed on the PC).
// Usage: node phone.mjs <baseUrl> <outDir>   (password "password-di-prova")
import { chromium, viewports } from './pw.mjs'
const [base, out] = process.argv.slice(2)
let fails = 0
const check = (ok, what) => { console.log(ok ? 'ok  ' : 'FAIL', what); if (!ok) fails++ }

const browser = await chromium.launch({ channel: 'msedge', headless: true, args: ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream', '--autoplay-policy=no-user-gesture-required'] })
const ctx = await browser.newContext({ viewport: viewports.phone, hasTouch: true, isMobile: true, baseURL: base })
await ctx.addInitScript(l => { try { localStorage.setItem('lang', l) } catch {} }, process.env.PCC_LANG ?? 'it') // the checks use the Italian names
const page = await ctx.newPage()
const errors = []
page.on('pageerror', e => errors.push(e.message))
let cable = 'CABLE Output (finto)'
await page.route('**/api/u/phone', r => r.fulfill({ json: { mic: cable, cam: { name: 'Webcam del telefono', problem: cable ? null : 'La webcam virtuale non è installata' } } }))
let fake = true, conns = 0, open = 0, sock = null, texts = [], bytes = 0, chunk = 0, packets = 0, reply = true
await page.routeWebSocket(/\/ws\/u\/phone$/, ws => {
  conns++; open++
  if (!fake) { ws.connectToServer(); return }
  sock = ws
  const state = { mic: null, speaker: null }
  const t = setInterval(() => { if (reply) ws.send(JSON.stringify({ t: 'state', ...state, mic: state.mic && { input: cable, bytes: bytes - state.seen, ms: 61 } })); state.seen = bytes }, 1000)
  state.seen = 0
  ws.onMessage(m => {
    if (typeof m !== 'string') { bytes += m.length; chunk = m.length; packets++; return }
    const j = JSON.parse(m); texts.push(j)
    if (j.t === 'mic') state.mic = j.on ? {} : null
    if (j.t === 'speaker') state.speaker = j.on ? { packets: 0 } : null
  })
  ws.onClose(() => { clearInterval(t); open-- })
})
await page.goto('/')
await page.request.post('/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
await page.goto('/devices')
const card = n => page.getByRole('region', { name: n, exact: true })
const shows = async (n, s, ms = 5000) => { try { await card(n).getByText(s, { exact: true }).waitFor({ timeout: ms }); return true } catch { return false } }
const toggle = n => card(n).getByRole('switch').first()

check(await shows('Microfono', 'Disconnesso') && await shows('Ascolta il PC', 'Disconnesso'), 'both off at first')
check(conns === 0, 'no socket while both are off')
await toggle('Microfono').click()
check(await shows('Microfono', 'Attivo'), 'microphone active once the PC receives sound')
// how many packets and kbit a second
const flow = async () => { const [b, n] = [bytes, packets]; await page.waitForTimeout(2000); return [(packets - n) / 2, (bytes - b) * 8 / 2000] }
const mode = (rate, adpcm) => { const t = texts.filter(t => t.t === 'mic' && t.on).at(-1); return t?.rate === rate && t?.adpcm === adpcm }
let [n, k] = await flow()
check(mode(48000, true) && chunk === 484 && Math.abs(n - 50) < 5, `Normale: 48 kHz, 4 bits a sample, in real time (${n} packets/s, ${k.toFixed(0)} kbit/s)`)
await card('Microfono').getByRole('button', { name: 'Voce' }).click()
await page.waitForTimeout(1500);
[n, k] = await flow()
check(mode(24000, true) && chunk === 244 && Math.abs(n - 50) < 5, `Voce: 24 kHz, half the data (${n} packets/s, ${k.toFixed(0)} kbit/s)`)
await card('Microfono').getByRole('button', { name: 'Silenzia' }).click()
const b1 = bytes; await page.waitForTimeout(1500)
check(bytes - b1 < 2000, 'muted: no sound leaves the phone')
check(await shows('Microfono', 'Connesso'), 'muted: connected, not active')
await card('Microfono').getByRole('button', { name: 'Riattiva' }).click()
await card('Microfono').getByRole('button', { name: 'Alta' }).click()
await page.waitForTimeout(1500)
check(mode(48000, false) && chunk === 1920, 'Alta: 48 kHz, not compressed')
// how the voice is recorded does not depend on the mode, nor on the speaker: only on its own box
await page.evaluate(() => { window.asked = []; const f = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices); navigator.mediaDevices.getUserMedia = c => { asked.push(c.audio); return f(c) } })
for (const q of ['Voce', 'Normale', 'Alta']) { await card('Microfono').getByRole('button', { name: q }).click(); await page.waitForTimeout(700) }
await card('Microfono').getByRole('switch', { name: /Riduci eco e rumore/ }).check()
await page.waitForTimeout(700)
await card('Microfono').getByRole('switch', { name: /Riduci eco e rumore/ }).uncheck()
await page.waitForTimeout(700)
const asked = (await page.evaluate(() => asked)).map(a => `${a.echoCancellation}${a.noiseSuppression}${a.autoGainControl}`).join()
const no = 'falsefalsefalse'
check(asked === [no, no, no, 'truetruetrue', no].join(), `call processing only when asked for (${asked})`)
check(mode(48000, false), 'and the mode is kept')
await toggle('Ascolta il PC').click()
check(await shows('Ascolta il PC', 'Connesso'), 'speaker connected, not "active" while nothing plays')
check(open === 1, `one socket for both (${open})`)
await page.getByRole('link', { name: 'Altro' }).first().click()
const b2 = bytes; await page.waitForTimeout(1000)
check(bytes > b2, 'the microphone goes on on other pages')
await page.locator('.view:not(.moving) a[href="/devices"]').click() // not "back": a section's tab goes up a level, it adds no step

await sock.close()
check(await shows('Microfono', 'Connessione in corso', 2000), 'link lost: not shown as connected')
check(await shows('Microfono', 'Attivo'), 'reconnected by itself')
check(open === 1, 'reconnected: still one socket')
reply = false
check(await shows('Microfono', 'Connessione in corso', 10000), 'a PC that goes silent is not shown as connected')
reply = true
check(await shows('Microfono', 'Attivo', 10000), 'and it comes back')
sock.send(JSON.stringify({ t: 'kicked', by: 'pause' }))
check(await shows('Microfono', 'In errore') && await card('Microfono').getByText('in pausa').isVisible(), 'closed by the pause: said so')
await page.waitForTimeout(1500)
check(open === 0, 'and no socket is left')
if (out) await page.screenshot({ path: `${out}/devices-phone.png`, fullPage: true })

// the real PC
fake = false
await toggle('Ascolta il PC').click()
check(await shows('Ascolta il PC', 'Connesso') || await shows('Ascolta il PC', 'Attivo', 500), 'real PC: speaker connected')
await toggle('Ascolta il PC').click()
check(await shows('Ascolta il PC', 'Disconnesso'), 'real PC: speaker off')
const real = (await (await page.request.get('/api/u/phone')).json()).mic
if (!real) {
  await toggle('Microfono').click()
  check(await shows('Microfono', 'In errore') && await card('Microfono').getByText(/VB-CABLE/).isVisible(), 'real PC without the cable: an error, never "connected"')
}
check((await page.locator('select').count()) === 2, 'Windows outputs and inputs listed')
cable = null
await page.reload()
check(await card('Microfono').getByText(/manca il microfono virtuale/).waitFor({ timeout: 5000 }).then(() => true, () => false) && await toggle('Microfono').isDisabled(), 'no cable: explained, switch off')
for (const [n, v] of Object.entries(viewports)) {
  await page.setViewportSize({ width: v.width, height: v.height })
  await page.waitForTimeout(300)
  check(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), `${n}: nothing overflows sideways`)
  if (out) await page.screenshot({ path: `${out}/devices-${n}.png`, fullPage: true })
}
check(errors.length === 0, `no page errors ${errors.join(' | ')}`)
await browser.close()
console.log(fails ? `\n${fails} failed` : '\nALL OK')
process.exit(fails ? 1 : 0)
