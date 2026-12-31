// The fake PC with something on every page: for the suites that look at the whole interface, not only at the remote desktop.
import { api, open } from './fake-pc.mjs'
export * from './fake-pc.mjs'

const now = Date.now(), G = 1024 ** 3
Object.assign(api, {
  '/api/auth/state': { setup: true, authenticated: true, paused: false, mode: 'active', machine: 'PC-STUDIO', passkey: false, remember: true },
  '/api/events': [
    { id: 5, ts: now - 6e5, level: 'info', kind: 'agent', message: 'Claude ha finito: revisione del modulo Files', read: false },
    { id: 4, ts: now - 36e5, level: 'warn', kind: 'monitor', message: 'CPU a 91° da 30 secondi', read: false },
    { id: 3, ts: now - 72e5, level: 'info', kind: 'job', message: 'Pulizia completata: 3,2 GB', read: true },
    { id: 2, ts: now - 1e8, level: 'info', kind: 'security', message: 'Accesso da iPhone', read: true },
    { id: 1, ts: now - 1.02e8, level: 'error', kind: 'routine', message: 'Routine “Backup serale” non riuscita', read: true }],
  '/api/mode': { mode: 'active' },
  '/api/processes': [['chrome', 12.4, 2.1], ['Code', 8.1, 1.4], ['explorer', 2.2, .3], ['Spotify', 1.4, .4], ['dwm', 1.1, .2]].map(([name, cpu, m], i) => ({ pid: 100 + i, name, cpu, memory: m * G })),
  '/api/processes/watched': [], '/api/push': { can: false }, '/api/call': { state: 'off' }, '/api/jobs': [{ id: 1, scope: 'system', kind: 'cleanup', title: 'Pulizia: file temporanei', started: now - 7e6, status: 'done', exitCode: 0 }], '/api/u/jobs': [],
  '/api/u/context': { process: 'chrome', exe: 'C:\\chrome.exe', title: 'YouTube - Google Chrome', fullscreen: false, since: now - 9e5 },
  '/api/u/context/volume': { level: 42, muted: false }, '/api/u/context/settings': { toasts: true }, '/api/u/context/toasts': { available: true, items: [] },
  '/api/u/media': [{ id: 'sp', app: 'Spotify', title: 'Midnight City', artist: 'M83', album: 'Hurry Up, We’re Dreaming', status: 'playing', position: 74, duration: 243, canPlay: true, canPause: true, canNext: true, canPrev: true, canSeek: true, hasArt: false, current: true }],
  '/api/u/windows': [{ handle: 1, title: 'Relazione annuale - Word', pid: 1, process: 'WINWORD', app: 'Word' }, { handle: 2, title: 'Posta in arrivo - Outlook', pid: 2, process: 'OUTLOOK', app: 'Outlook' }, { handle: 3, title: 'YouTube - Google Chrome', pid: 3, process: 'chrome', app: 'Chrome' }],
  '/api/u/apps/start': ['Chrome', 'Spotify', 'Visual Studio Code', 'Discord', 'Steam', 'Word', 'Excel', 'Blender', 'OBS Studio', 'Terminale'].map((name, i) => ({ id: 'a' + i, name, process: ['chrome', 'Spotify', 'Code', 'Discord', 'steam', 'WINWORD', 'EXCEL', 'blender', 'obs64', null][i] })),
  '/api/u/apps': [{ id: '1', name: 'Blender', publisher: 'Blender Foundation', version: '5.1', sizeKb: 1.2e6, installDate: '20260901', kind: 'win', canUninstall: true }], '/api/u/discord': { running: false },
  '/api/u/files/roots': { share: 'C:\\Users\\x\\Download', drives: [{ path: 'C:\\', label: 'Sistema', type: 'fixed', total: 1000 * G, free: 212 * G }, { path: 'D:\\', label: 'Archivio', type: 'fixed', total: 4000 * G, free: 1800 * G }], places: ['Desktop', 'Documenti', 'Download', 'Immagini'].map(n => ({ name: n, path: 'C:\\Users\\x\\' + n })), uploadMaxMb: 2048, protectSystem: true },
  '/api/u/files/list': { path: 'C:\\Users\\x\\Download', parent: 'C:\\Users\\x', entries: [{ name: 'Progetti', dir: true, size: 0, modified: now - 1e8 }, { name: 'Vacanze', dir: true, size: 0, modified: now - 3e8 }, { name: 'bolletta-dicembre.pdf', dir: false, size: 284000, modified: now - 5e6 }, { name: 'foto-mare.jpg', dir: false, size: 4200000, modified: now - 7e7 }, { name: 'installer.exe', dir: false, size: 92000000, modified: now - 9e7 }] },
  '/api/power': { sleep: true, modernStandby: false, hibernate: true, scheduled: null }, '/api/power/away': { active: false, since: null }, 
  '/api/power/wake': { overall: 'partial', nic: { name: 'Ethernet', description: 'Realtek PCIe GbE', mac: '00-11-22-33-44-55', ip: '192.168.178.20', gateway: '192.168.178.1', broadcast: '192.168.178.255' }, tests: {},
    checks: [{ id: 'magic', label: 'Wake on LAN in Windows', state: 'ok', detail: 'Enabled', fix: null, undo: false }, { id: 'fast', label: 'Fast Startup', state: 'warn', detail: 'It can keep the network card off', fix: 'Turn off', undo: false }] },
  '/api/diagnostics': { version: '1.8.0', mode: 'active', port: 47100, machine: 'PC-STUDIO', uptimeSec: 18230, systemUptimeSec: 18900, process: { pid: 4, workingSetBytes: 9e7, privateBytes: 1.1e8, threads: 31, handles: 640 },
    database: { bytes: 4e6, walBytes: 1e5, sessions: 2, routines: 2, agentTokens: 0, events: 40 }, helpers: { serviceMode: true, user: { alive: true, pid: 5, session: 1 }, desktop: { alive: true, pid: 6, session: 1 } },
    streams: { hubClients: 1, remoteDesktop: false, webcam: false, phone: false }, sensors: { source: 'lhm', state: 'ok', note: null }, pause: { paused: false, until: null }, jobsRunning: 0 },
  '/api/metrics/history': Array.from({ length: 60 }, (_, i) => [Math.floor(now / 1000) - 3600 + i * 60, 40 + 25 * Math.sin(i / 6)]),
  '/api/u/agents': { claude: true, sessions: [{ id: 's1', cwd: 'C:\\Projects\\site', profile: 'edit', title: 'Sistema il menu', started: now, status: 'working', sessionId: null, model: null, cost: 0.12, pending: 0 }], history: [{ sessionId: 'h1', cwd: 'C:\\Projects\\app', profile: 'ask', title: 'Rivedi i test', started: now - 9e7 }], projects: [{ id: 1, name: 'Sito', dir: 'C:\\Projects\\site', profile: 'edit' }] },
  '/api/u/agents/launchers': { clis: [{ id: 'claude', name: 'Claude Code', custom: false }, { id: 'c1', name: 'Ollama', custom: true }], apps: [{ id: 'a1', name: 'Cursor' }] }, '/api/u/term': { shells: [{ id: 'pwsh', name: 'PowerShell' }, { id: 'cmd', name: 'Prompt dei comandi' }], sessions: [] },
  '/api/u/webcam': [], '/api/u/apps/updates/schedule': { enabled: false, dayOfWeek: 0, hour: 4, allowlist: [], skipRunning: true, lastRunAt: null }, '/api/u/apps/updates': [], '/api/u/files/clipboard': { files: [], folders: false },
  '/api/u/apps/startup': [{ name: 'Discord', command: 'C:\\Discord\\Update.exe', source: 'user', enabled: true }, { name: 'Steam', command: 'C:\\Steam\\steam.exe', source: 'user', enabled: false }], '/api/u/context/agents': { sessions: [], cli: [] },
  '/api/tools': { antivirus: [{ name: 'Microsoft Defender', active: true, upToDate: true }], defender: true, gpus: [{ name: 'NVIDIA GeForce RTX 2060', driver: '596.12', date: '12/2026' }] },
  '/api/tools/updates': { checkedAt: now - 4e6, updates: [], checking: null, installing: null, rebootPending: false }, '/api/u/tools': { vendorApps: [] },
  '/api/tools/cleanup': [{ id: 'temp', title: 'Windows temporary files', description: 'Old temporary files', scope: 'system' }], '/api/u/tools/cleanup': [], '/api/tools/cleanup/temp': { files: 1240, bytes: 3.2 * G },
  '/api/routines': [{ id: 'r1', name: 'Buonanotte', icon: 'moon', trigger: 'daily 23:30', enabled: true, steps: [{}, {}, {}], lastRun: now - 8e7, lastStatus: 'done', next: now + 6e6 }, { id: 'r2', name: 'Studio', icon: 'play', trigger: 'manual', enabled: true, steps: [{}, {}] }], '/api/u/actions': [],
  '/api/settings': { idleMinutes: 30, autostart: true }, '/api/monitor/settings': { source: 'auto', thresholds: { cpuTemp: 90, gpuTemp: 85, ram: 92, diskFree: 8 } },
  '/api/update': { current: '1.6.0', latest: '1.6.0', notes: null, page: null, available: false, checkedAt: now - 3e6, error: null, installing: false, canInstall: true, autoUpdate: { enabled: true, idleOnly: true, idleMinutes: 10, quietHoursEnabled: false, quietStartHour: 2, quietEndHour: 6, cooldownMinutes: 60, lastDeferReason: null } },
  '/api/remote-access': { installed: true, running: true, url: 'https://pc-studio.example.ts.net', certs: true, serving: true, funnel: false, client: null }, '/api/auth/totp': { enabled: false }, '/api/agent-tokens': [],
  '/api/auth/sessions': [{ id: 'a', current: true, device: 'iPhone, Safari', ip: '100.64.0.2', created: now - 1e8, lastSeen: now, remembered: true }, { id: 'b', current: false, device: 'iPad, Safari', ip: '100.64.0.3', created: now - 1e8, lastSeen: now - 4e6, remembered: true }],
  '/api/sensors': [],
})
const met = () => ({ ts: Date.now(), uptime: 18230, cpu: { name: 'AMD Ryzen 7 5800X', load: 23 + Math.random() * 20, temp: 58, clock: 4200, power: 64 }, gpus: [{ name: 'NVIDIA GeForce RTX 2060', load: 31 + Math.random() * 10, temp: 61, memUsed: 3.1 * G, memTotal: 6 * G, power: 88 }],
  ram: { used: 17.4 * G, total: 32 * G }, net: [{ name: 'Ethernet', kind: 'ethernet', rx: 2.1e6, tx: 3.4e5, speed: 1e9 }], fans: [{ name: 'CPU', rpm: 1240 }], sensors: { source: 'lhm', state: 'ok', note: null },
  disks: [{ name: 'Samsung 980', letters: 'C:', read: 1.2e6, write: 8e5, temp: 44, life: 96 }, { name: 'WD Red', letters: 'D:', read: 0, write: 0, temp: 36, life: null }], volumes: [{ letter: 'C:', label: 'Sistema', total: 1000 * G, free: 212 * G }, { letter: 'D:', label: 'Archivio', total: 4000 * G, free: 1800 * G }] })
const pic = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1920 1080"><defs><linearGradient id="g" x2="1" y2="1"><stop stop-color="#2b6cb0"/><stop offset="1" stop-color="#7b4fb3"/></linearGradient></defs><rect width="1920" height="1080" fill="url(#g)"/><rect x="260" y="140" width="1100" height="720" rx="14" fill="#f4f6fa"/><rect x="260" y="140" width="1100" height="54" rx="14" fill="#d5dae5"/><rect y="1020" width="1920" height="60" fill="#1b2030"/></svg>`
for (const u of ['/api/d/preview', '/api/u/apps/icon', '/api/u/windows/icon', '/api/u/files/thumb', '/api/u/files/raw']) api[u] = pic

/** Any page of the app, signed in, with the PC answering once a second. */
export const visit = (viewport, url = '/', init, arg) => open(viewport, url, ws => {
  const say = () => ws.send(JSON.stringify({ type: 'metrics', data: met() })), timer = setInterval(say, 1000)
  say()
  ws.onClose(() => clearInterval(timer))
}, init, arg)
