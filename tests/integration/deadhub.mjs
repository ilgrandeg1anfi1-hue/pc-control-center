// Any WebSocket client that vanishes without closing (phone out of coverage behind `tailscale serve`) must be dropped by the
// server's keep-alive ping timeout (15 s interval + 15 s timeout), not held forever. A local TCP relay freezes both directions.
// Usage: node deadhub.mjs <baseUrl> <cookieValue> [path=/ws] [maxSeconds=60]
import net from 'node:net'
const [base, cookie, path = '/ws', max = '60'] = process.argv.slice(2)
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
const ws = new WebSocket(`ws://127.0.0.1:${relay.address().port}${path}`, { headers: { Cookie: 'pcc_session=' + cookie } })
ws.onerror = () => {}
await new Promise((res, rej) => { ws.onopen = res; setTimeout(() => rej(new Error('not opened')), 10000) })
frozen = true; frozenAt = performance.now()
const end = Date.now() + +max * 1000
while (!closedAt && Date.now() < end) await new Promise(r => setTimeout(r, 200))
const secs = closedAt ? ((closedAt - frozenAt) / 1000).toFixed(1) : null
console.log(secs ? `server dropped the silent ${path} client after ${secs} s` : `server still holding the silent ${path} client after ${max} s`)
const ok = secs !== null && +secs <= 45
console.log(ok ? 'ALL OK' : 'FAIL')
process.exit(ok ? 0 : 1)
