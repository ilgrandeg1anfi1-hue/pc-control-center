// Terminal (ConPTY over WebSocket) and Claude Code structured session with a permission approved through the API.
// Usage: node agents.mjs <base> <cookie> [--no-claude]. The Claude part uses --model haiku (about $0.01) in a temp folder.
import { mkdtempSync, existsSync, readFileSync, rmSync } from 'node:fs'
import { join } from 'node:path'
import { tmpdir } from 'node:os'
const [base, cookie, flag] = process.argv.slice(2)
const H = { Cookie: `pcc_session=${cookie}`, 'X-PCC': '1', 'Content-Type': 'application/json', Origin: base }
const errors = []
const ok = (c, m) => { if (!c) { errors.push(m); console.log('FAIL', m) } else console.log('ok  ', m) }
const api = async (method, url, body) => { const r = await fetch(base + url, { method, headers: H, body: body && JSON.stringify(body) }); return { status: r.status, json: await r.json().catch(() => null) } }
const sleep = ms => new Promise(r => setTimeout(r, ms))

// ---- terminal
const t = await api('GET', '/api/u/term')
ok(t.json?.shells?.some(s => s.id === 'cmd'), 'shells listed: ' + t.json?.shells?.map(s => s.id).join(','))
// opening a shell asks for the password again, like the UI does (RequireConfirm)
ok((await api('POST', '/api/auth/confirm', { password: process.env.PCC_PASSWORD ?? 'password-di-prova' })).status === 200, 'password confirmed')
const open = await api('POST', '/api/u/term', { shell: 'cmd', cols: 100, rows: 30 })
ok(open.status === 200, 'terminal opened')
const id = open.json.id
const ws = new WebSocket(base.replace('http', 'ws') + `/ws/u/term/${id}`, { headers: H })
let out = ''
ws.binaryType = 'arraybuffer'
ws.onmessage = e => { out += new TextDecoder().decode(e.data) }
await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej })
await sleep(800)
ws.send(JSON.stringify({ t: 'r', c: 120, r: 40 }))
ws.send(JSON.stringify({ t: 'i', d: 'echo pcc-%COMPUTERNAME%-ok\r' }))
for (let i = 0; i < 30 && !/pcc-.+-ok\r?\n/.test(out.replace(/\x1b\[[0-9;?]*[A-Za-z]/g, '')); i++) await sleep(200)
ok(/pcc-[A-Z0-9-]+-ok/.test(out.replace(/\x1b\[[0-9;?]*[A-Za-z]/g, '')), 'command output received')
ws.close()
await sleep(300)
// reconnect replays the scrollback
const ws2 = new WebSocket(base.replace('http', 'ws') + `/ws/u/term/${id}`, { headers: H })
let replay = ''
ws2.binaryType = 'arraybuffer'
ws2.onmessage = e => { replay += new TextDecoder().decode(e.data) }
await new Promise(res => { ws2.onopen = res })
await sleep(500)
ok(replay.includes('-ok'), 'reconnect replays output')
ws2.send(JSON.stringify({ t: 'i', d: 'exit\r' }))
await sleep(1500)
const after = await api('GET', '/api/u/term')
ok(after.json.sessions.find(s => s.id === id)?.exited != null, 'exit detected')
await api('DELETE', `/api/u/term/${id}`)
ws2.close()

// ---- Claude Code
if (flag !== '--no-claude') {
  const a = await api('GET', '/api/u/agents')
  ok(a.json?.claude === true, 'claude found')
  const dir = mkdtempSync(join(tmpdir(), 'pcc-agent-'))
  const start = await api('POST', '/api/u/agents', { cwd: dir, prompt: "Crea il file ok.txt con scritto esattamente 'ok'. Poi rispondi solo: fatto.", model: 'haiku' })
  ok(start.status === 200, 'session started ' + JSON.stringify(start.json))
  const sid = start.json?.id
  let asked = false, done = false
  for (let i = 0; i < 120 && !done; i++) {
    await sleep(1000)
    const s = await api('GET', `/api/u/agents/${sid}`)
    for (const ev of s.json?.events ?? []) {
      if (ev.k === 'permission' && !asked) { asked = true; console.log('     permission for', ev.tool); await api('POST', `/api/u/agents/${sid}/permission`, { requestId: ev.requestId, allow: true }) }
      if (ev.k === 'result') done = true
    }
  }
  ok(asked, 'permission requested (profile "ask")')
  ok(done, 'turn completed')
  ok(existsSync(join(dir, 'ok.txt')) && readFileSync(join(dir, 'ok.txt'), 'utf8').trim() === 'ok', 'file written after approval')
  const s = await api('GET', `/api/u/agents/${sid}`)
  ok(s.json.summary.sessionId && s.json.summary.cost > 0, `session id and cost (${s.json.summary.cost?.toFixed(4)} $)`)
  await api('DELETE', `/api/u/agents/${sid}`)
  await sleep(4000)
  const h = await api('GET', '/api/u/agents')
  ok(h.json.history.some(x => x.sessionId === s.json.summary.sessionId), 'session saved for resume')
  rmSync(dir, { recursive: true, force: true })
}

console.log(errors.length ? `FAILED (${errors.length})\n` + errors.join('\n') : 'ALL OK')
process.exit(errors.length ? 1 : 0)
