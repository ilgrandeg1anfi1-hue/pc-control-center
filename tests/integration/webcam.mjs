// Webcam stream check: lists cameras, opens the first for 3 s, counts JPEG frames (images are not saved), then checks kick.
// Usage: node webcam.mjs <base> <cookie>. Turns the camera light on for a few seconds.
const [base, cookie] = process.argv.slice(2)
const H = { Cookie: `pcc_session=${cookie}`, 'X-PCC': '1', Origin: base }
let fail = 0
const ok = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) fail = 1 }

const cams = await (await fetch(base + '/api/u/webcam', { headers: H })).json()
ok(Array.isArray(cams), `camera list (${cams.length})`)
if (!cams.length) { console.log('no camera: stream not tested'); process.exit(fail) }

const ws = new WebSocket(base.replace('http', 'ws') + '/ws/u/webcam?id=' + encodeURIComponent(cams[0].id), { headers: H })
ws.binaryType = 'arraybuffer'
let frames = 0, jpeg = true, info = null, kicked = null, error = null
ws.onmessage = e => {
  if (typeof e.data === 'string') { const m = JSON.parse(e.data); if (m.t === 'info') info = m; if (m.t === 'kicked') kicked = m; if (m.t === 'error') error = m.message; return }
  const b = new Uint8Array(e.data); frames++; jpeg &&= b[0] === 0xff && b[1] === 0xd8
}
await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej })
await new Promise(r => setTimeout(r, 3500))
ok(!error, 'no error ' + (error ?? ''))
ok(info?.name, 'info message: ' + info?.name)
ok(frames >= 15, `frames received: ${frames}`)
ok(jpeg, 'frames are JPEG')
await fetch(base + '/api/u/webcam/kick', { method: 'POST', headers: H })
await new Promise(r => setTimeout(r, 1500))
ok(kicked?.by === 'pc' && ws.readyState >= 2, 'kick closes the viewer')
const ev = await (await fetch(base + '/api/events', { headers: H })).json()
ok(JSON.stringify(ev).includes('Webcam'), 'opening logged in events')
console.log(fail ? 'FAILED' : 'ALL OK')
process.exit(fail)
