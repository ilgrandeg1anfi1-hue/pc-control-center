// Remote desktop stream check: connects like the web client, acks frames, reports what arrived.
// Usage: node stream.mjs <baseUrl> <cookieValue> [seconds] [quality json]
import '../ts-loader.mjs'
const { encodeMouseMoveAbs } = await import('../../web/src/lib/remote-control/protocol.ts')
const [base, cookie, secs = '6', cfgJson] = process.argv.slice(2)
const cfg = { t: 'cfg', maxW: 1920, maxH: 1080, fps: 30, kbps: 5000, audio: false, ...(cfgJson ? JSON.parse(cfgJson) : {}) }
await fetch(base + '/api/auth/confirm', { method: 'POST', headers: { Cookie: 'pcc_session=' + cookie, 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ password: process.env.PCC_PASSWORD ?? 'password-di-prova' }) }) // the remote desktop asks for the password
const ws = new WebSocket(base.replace(/^http/, 'ws') + '/ws/d/stream', { headers: { Cookie: 'pcc_session=' + cookie } })
ws.binaryType = 'arraybuffer'
const s = { info: [], video: 0, keys: 0, bytes: 0, shapes: 0, pos: 0, audio: 0, text: [], firstFrameMs: 0 }
const t0 = Date.now()
ws.onopen = () => {
  ws.send(JSON.stringify(cfg))
  // optional input probe: nudge the mouse around its current spot and ask for a keyframe
  if (process.env.PROBE) setTimeout(() => {
    for (let i = 0; i < 10; i++) setTimeout(() => ws.send(encodeMouseMoveAbs(i, 0, 0.5 + i / 400, 0.5)), i * 50)
    setTimeout(() => ws.send(JSON.stringify({ t: 'key' })), 1500)
  }, 1000)
}
ws.onmessage = e => {
  if (typeof e.data === 'string') { const m = JSON.parse(e.data); m.t === 'info' ? s.info.push(m) : s.text.push(m); return }
  const u8 = new Uint8Array(e.data), dv = new DataView(e.data)
  if (u8[0] === 1) {
    s.video++; s.bytes += u8.length; if (u8[1] === 1) s.keys++
    if (!s.firstFrameMs) s.firstFrameMs = Date.now() - t0
    ws.send(JSON.stringify({ t: 'ack', ts: dv.getFloat64(2, true) + 0.001 }))
  } else if (u8[0] === 2) s.shapes++
  else if (u8[0] === 3) { s.pos++; s.lastPos = [u8[1], +dv.getFloat32(2, true).toFixed(3), +dv.getFloat32(6, true).toFixed(3)] }
  else if (u8[0] === 4) s.audio++
}
ws.onerror = e => { console.log('error', e.message ?? e); process.exit(1) }
setTimeout(() => {
  ws.close()
  const sec = +secs
  console.log(JSON.stringify({ ...s, fps: +(s.video / sec).toFixed(1), kbps: Math.round(s.bytes * 8 / 1000 / sec) }))
  process.exit(0)
}, +secs * 1000)
