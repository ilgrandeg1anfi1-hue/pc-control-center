// What the pause really saves: CPU, memory, connections and bytes on the wire, active vs paused (dashboard, then remote desktop open).
// Usage: node idle.mjs <port of a dev server> <its pid> [seconds per phase]   (password "password-di-prova")
// The browser goes through a counting TCP proxy, so the numbers are what would cross the network.
import net from 'node:net'
import { execFileSync } from 'node:child_process'
import { launch, viewports } from '../ui/pw.mjs'
const [port, pid, secs = '60'] = process.argv.slice(2)
const SECS = +secs
const c = { down: 0, up: 0, pings: 0, opened: 0 }
const open = new Set()
const proxy = net.createServer(a => {
  const b = net.connect(+port, '127.0.0.1')
  const conn = { ws: '' }
  c.opened++; open.add(conn)
  let head = '', req = '', skip = 0, carry = Buffer.alloc(0)
  a.on('data', d => { c.up += d.length; if (req.length < 4000) req += d.toString('latin1'); b.write(d) })
  b.on('data', d => {
    c.down += d.length; a.write(d)
    if (!conn.ws) {
      head += d.toString('latin1')
      const at = head.lastIndexOf('HTTP/1.1 101'), end = at < 0 ? -1 : head.indexOf('\r\n\r\n', at)
      if (end < 0) { head = head.slice(-4096); return }
      conn.ws = /GET (\S+)/.exec(req.slice(req.lastIndexOf('GET /ws')))?.[1] ?? 'ws'
      d = Buffer.from(head.slice(end + 4), 'latin1')
    }
    // frame headers only: the opcode tells pings apart
    carry = Buffer.concat([carry, d])
    while (carry.length) {
      if (skip) { const n = Math.min(skip, carry.length); skip -= n; carry = carry.subarray(n); continue }
      const l = carry[1] & 127, h = l === 126 ? 4 : l === 127 ? 10 : 2
      if (carry.length < h) break
      if ((carry[0] & 15) === 9) c.pings++
      skip = l === 126 ? carry.readUInt16BE(2) : l === 127 ? Number(carry.readBigUInt64BE(2)) : l
      carry = carry.subarray(h)
    }
  })
  const end = () => { open.delete(conn); a.destroy(); b.destroy() }
  for (const s of [a, b]) s.on('close', end).on('error', end)
})
await new Promise(r => proxy.listen(0, '127.0.0.1', r))
const base = `http://127.0.0.1:${proxy.address().port}`
const proc = () => { const [cpu, ws, priv] = execFileSync('pwsh', ['-NoProfile', '-c', `$p=Get-Process -Id ${pid}; "$([long]$p.TotalProcessorTime.TotalMilliseconds) $($p.WorkingSet64) $($p.PrivateMemorySize64)"`]).toString().trim().split(' ').map(Number); return { cpu, ws, priv } }
const wait = s => new Promise(r => setTimeout(r, s * 1000))

const browser = await launch()
const page = await (await browser.newContext({ viewport: viewports.phone })).newPage()
let http = 0
page.on('request', () => http++)
await page.goto(base)
await page.request.post(base + '/api/auth/login', { headers: { 'X-PCC': '1' }, data: { password: 'password-di-prova' } })
const mode = m => page.evaluate(m => fetch('/api/mode', { method: 'POST', headers: { 'X-PCC': '1', 'Content-Type': 'application/json' }, body: JSON.stringify({ mode: m }) }).then(r => r.status), m)
const rows = []
async function phase(name) {
  await wait(8) // settle
  Object.assign(c, { down: 0, up: 0, pings: 0, opened: 0 }); http = 0
  const a = proc()
  await wait(SECS)
  const b = proc()
  rows.push({ fase: name, 'CPU %': +((b.cpu - a.cpu) / SECS / 10).toFixed(2), 'RAM MB': Math.round(b.ws / 1048576), 'privata MB': Math.round(b.priv / 1048576), 'giù B/s': Math.round(c.down / SECS), 'su B/s': Math.round(c.up / SECS), 'HTTP/min': Math.round(http * 60 / SECS), 'ping/min': Math.round(c.pings * 60 / SECS), 'conn. aperte': open.size, ws: [...open].filter(x => x.ws).map(x => x.ws).join(' ') })
  console.log(JSON.stringify(rows.at(-1)))
}
await mode('active'); await page.goto(base); await phase('dashboard, attivo')
await mode('paused'); await phase('dashboard, in pausa')
let t = Date.now(); await mode('active'); await page.locator('.tile').first().waitFor(); console.log('ripresa (metriche di nuovo a schermo):', Date.now() - t, 'ms')
await page.goto(base + '/monitor/processes'); await phase('monitor processi, attivo')
await mode('paused'); await phase('monitor processi, in pausa'); await mode('active')
await page.goto(base + '/desktop'); await phase('desktop remoto, attivo')
await mode('paused'); await phase('desktop remoto, in pausa'); await mode('active')
await page.goto('about:blank'); await mode2(); await phase('nessuna pagina, in pausa')
async function mode2() { await page.request.post(base + '/api/mode', { headers: { 'X-PCC': '1' }, data: { mode: 'paused' } }) }
await page.request.post(base + '/api/mode', { headers: { 'X-PCC': '1' }, data: { mode: 'active' } })
console.table(rows)
await browser.close(); proxy.close(); process.exit(0)
