// A call between two pages over real WebRTC, with the browser's fake microphone and camera. The service is played here (same rules as
// Calls.cs, tested in CallsTests.cs): nothing touches the real PC. Usage: node tests/ui/call.mjs [outDir]
import assert from 'node:assert/strict'
import { launch } from './pw.mjs'
import { base, start, stop, until } from './fake-pc.mjs'
const out = process.argv[2]
await start() // its web server
const b = await launch('edge', ['--use-fake-device-for-media-stream', '--use-fake-ui-for-media-stream', '--autoplay-policy=no-user-gesture-required'])
const socks = new Set()
let current = null, answered = null
const say = m => socks.forEach(s => s.send(JSON.stringify({ type: 'call', data: m })))

// the phone's page has another name for the same server: still a secure context, but not the PC's own window
async function side(origin, viewport, init = () => {}) {
  const pc = origin === base, ctx = await b.newContext({ viewport }), page = await ctx.newPage(), errors = [], mine = new Set()
  let away = false
  page.on('pageerror', e => errors.push(e.message))
  await page.addInitScript(init)
  await page.routeWebSocket(/\/ws/, ws => {
    if (away) return ws.close()
    for (const s of [socks, mine]) s.add(ws)
    ws.onClose(() => { for (const s of [socks, mine]) s.delete(ws) })
  })
  await page.route('**/api/call**', r => {
    const what = new URL(r.request().url()).pathname.split('/')[3], m = r.request().postDataJSON()
    const reply = (status, o = {}) => r.fulfill({ status, contentType: 'application/json', body: JSON.stringify(o) })
    if (!what) return reply(200, { call: current && !answered ? current : null, answer: current && answered ? { id: current.id, sdp: answered } : null })
    if (what === 'ring') { current = { id: m.id, pc, sdp: m.sdp }; answered = null; say({ t: 'ring', ...current }) }
    if (what === 'answer') { if (current?.id !== m.id || answered || current.pc === pc) return reply(404); answered = m.sdp; say({ t: 'answer', id: m.id, sdp: m.sdp }) }
    if (what === 'end' && current?.id === m.id) { current = null; say({ t: 'end', id: m.id }) }
    return reply(200)
  })
  await page.goto(origin + '/call')
  // out of the PC's reach, as a phone whose page is hidden
  const leave = () => { away = true; for (const s of mine) { socks.delete(s); s.close() } mine.clear() }
  return { page, errors, leave, back: () => { away = false } }
}
const live = p => p.waitForFunction(() => { const v = document.querySelector('video.remote'); return v?.srcObject?.getAudioTracks().length && v.videoWidth > 0 && /\d:\d\d/.test(document.querySelector('.stage .who')?.textContent) }, null, { timeout: 15000 })

try {
  const phone = await side(base.replace('127.0.0.1', 'phone.localhost'), { width: 390, height: 844 })
  await phone.page.getByRole('button', { name: 'Chiama il PC' }).click()
  await until('the ring', () => current)
  const pc = await side(base, { width: 1200, height: 800 }) // the window the tray opens only now: it finds the call by itself
  await pc.page.getByRole('button', { name: 'Rispondi' }).click()
  await Promise.all([live(phone.page), live(pc.page)])
  console.log('ok   phone → PC: sound and picture both ways')
  if (out) { await phone.page.screenshot({ path: `${out}/call-phone.png` }); await pc.page.screenshot({ path: `${out}/call-pc.png` }) }

  await phone.page.getByRole('button', { name: 'Disattiva il microfono' }).click()
  assert.equal(await phone.page.getByRole('button', { name: 'Disattiva il microfono' }).getAttribute('aria-pressed'), 'true')
  await pc.page.getByRole('button', { name: 'Riaggancia' }).click()
  await phone.page.getByText('La chiamata è terminata').waitFor()
  await phone.page.getByRole('button', { name: 'Chiama il PC' }).waitFor()
  console.log('ok   hanging up on one side ends both')

  await phone.page.goto(phone.page.url().replace('/call', '/more')) // elsewhere in the app
  await pc.page.getByRole('button', { name: 'Chiama il telefono' }).click()
  const bar = phone.page.getByRole('alertdialog', { name: 'Chiamata in arrivo' })
  await bar.waitFor()
  if (out) await phone.page.screenshot({ path: `${out}/call-ring.png` })
  await bar.getByRole('button', { name: 'Rifiuta' }).click()
  await pc.page.getByText('La chiamata è terminata').waitFor()
  console.log('ok   PC → phone rings on any page, and can be declined')

  // no camera on this side: the voice still goes, and the other side's picture still arrives
  const mute = await side(base.replace('127.0.0.1', 'phone.localhost'), { width: 390, height: 844 }, () => {
    const real = navigator.mediaDevices.getUserMedia.bind(navigator.mediaDevices)
    navigator.mediaDevices.getUserMedia = c => c.video ? Promise.reject(new DOMException('x', 'NotFoundError')) : real(c)
  })
  await phone.page.close()
  await mute.page.getByRole('button', { name: 'Chiama il PC' }).click()
  await pc.page.getByRole('button', { name: 'Rispondi' }).click()
  await live(mute.page)
  assert.equal(await pc.page.evaluate(() => document.querySelector('video.remote').srcObject.getAudioTracks().length), 1)
  console.log('ok   without a camera the call works with the voice')

  await pc.page.getByRole('button', { name: 'Riaggancia' }).click()
  await mute.page.getByText('La chiamata è terminata').waitFor()
  await mute.page.getByRole('button', { name: 'Chiama il PC' }).click()
  await until('the ring', () => current && !answered)
  mute.leave()
  await pc.page.getByRole('button', { name: 'Rispondi' }).click()
  await until('the answer', () => answered)
  mute.back()
  await live(mute.page)
  console.log('ok   an answer given while the caller was reconnecting still starts the call')
  assert.deepEqual([...phone.errors, ...pc.errors, ...mute.errors], [])
} finally { await b.close(); await stop() }
