// Remote desktop viewer that vanishes without closing (phone out of coverage behind `tailscale serve`, which keeps the
// local TCP connection open): the PC must end the session by itself, or keys and buttons held by the viewer stay pressed.
// A local TCP relay stops forwarding in both directions after the first frame; the test waits for the server to close.
// Usage: node deadpeer.mjs <baseUrl> <cookieValue> [maxSeconds=30]
import net from 'node:net'
const [base, cookie, max = '30'] = process.argv.slice(2)
const target = new URL(base)
let frozen = false, closedAt = 0, frozenAt = 0
const relay = net.createServer(client => {
  const up = net.connect(+target.port, target.hostname)
  client.on('data', d => { if (!frozen) up.write(d) })
  up.on('data', d => { if (!frozen) client.write(d) })
  up.on('close', () => { closedAt = performance.now(); client.destroy() })
  client.on('error', () => {}); up.on('error', () => {})
})
await new Promise(r => relay.listen(0, '127.0.0.1', r))
await fetch(base + '/api/auth/confirm', { method: 'POST', headers: { Cookie: 'pcc_session=' + cookie, 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ password: process.env.PCC_PASSWORD ?? 'password-di-prova' }) }) // the remote desktop asks for the password
const ws = new WebSocket(`ws://127.0.0.1:${relay.address().port}/ws/d/stream`, { headers: { Cookie: 'pcc_session=' + cookie } })
ws.binaryType = 'arraybuffer'
ws.onerror = () => {}
ws.onopen = () => ws.send(JSON.stringify({ t: 'cfg', maxW: 640, maxH: 360, fps: 5, kbps: 500, audio: false }))
await new Promise((res, rej) => {
  ws.onmessage = e => { if (typeof e.data !== 'string' && new Uint8Array(e.data)[0] === 1) res() }
  setTimeout(() => rej(new Error('no frame')), 10000)
})
frozen = true; frozenAt = performance.now()
const end = Date.now() + +max * 1000
while (!closedAt && Date.now() < end) await new Promise(r => setTimeout(r, 200))
const secs = closedAt ? ((closedAt - frozenAt) / 1000).toFixed(1) : null
console.log(secs ? `server ended the silent session after ${secs} s` : `server still holding the silent session after ${max} s`)
const ok = secs !== null && +secs <= 20
console.log(ok ? 'ALL OK' : 'FAIL')
process.exit(ok ? 0 : 1)
