// Remote desktop clipboard round trip: viewer → PC and PC → viewer. Usage: node clipboard.mjs <base> <cookie>
// Changes the PC clipboard during the test and puts back the text that was there.
import { execFileSync } from 'node:child_process'
const [base, cookie] = process.argv.slice(2)
const H = { Cookie: `pcc_session=${cookie}`, 'X-PCC': '1', Origin: base }
const ps = cmd => execFileSync('powershell', ['-NoProfile', '-Command', cmd], { encoding: 'utf8' }).trim()
let fail = 0
const ok = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) fail = 1 }

const before = ps('Get-Clipboard -Raw')
await fetch(base + '/api/auth/confirm', { method: 'POST', headers: { Cookie: 'pcc_session=' + cookie, 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ password: process.env.PCC_PASSWORD ?? 'password-di-prova' }) }) // the remote desktop asks for the password
const ws = new WebSocket(base.replace('http', 'ws') + '/ws/d/stream', { headers: H })
const clips = []
ws.onmessage = e => { if (typeof e.data === 'string') { const m = JSON.parse(e.data); if (m.t === 'clip') clips.push(m.s) } }
await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej })
ws.send(JSON.stringify({ t: 'cfg', maxW: 640, maxH: 360, fps: 5, kbps: 500, audio: false }))
await new Promise(r => setTimeout(r, 1500))

const toPc = 'pcc-to-pc ' + Date.now()
ws.send(JSON.stringify({ t: 'clip', s: toPc }))
await new Promise(r => setTimeout(r, 1200))
ok(ps('Get-Clipboard -Raw') === toPc, 'viewer text lands on the PC clipboard')
ok(!clips.includes(toPc), 'no echo of the text the viewer sent')

const fromPc = 'pcc-from-pc ' + Date.now()
ps(`Set-Clipboard -Value '${fromPc}'`)
await new Promise(r => setTimeout(r, 1500))
ok(clips.includes(fromPc), 'PC copy reaches the viewer')

ws.close()
if (before) ps(`Set-Clipboard -Value '${before.replaceAll("'", "''")}'`)
console.log(fail ? 'FAILED' : 'ALL OK')
process.exit(fail)
