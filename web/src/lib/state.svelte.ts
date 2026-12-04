import { flushSync } from 'svelte'
// App-wide reactive state: auth, theme, routing and the live WebSocket.

export const auth = $state({
  loaded: false,
  setup: false,
  authenticated: false,
  paused: false,
  machine: '',
  async refresh() {
    try {
      const r = await fetch('/api/auth/state', { credentials: 'same-origin' })
      const s = await r.json()
      Object.assign(auth, s, { loaded: true })
      live.online = true
    } catch {
      auth.loaded = true
      live.online = false
    }
    if (auth.authenticated) {
      live.connect()
      fetch('/api/events', { headers: { 'X-PCC': '1' } }).then(r => r.json()).then((l: { read: boolean }[]) => { live.unread = l.filter(e => !e.read).length }).catch(() => {})
    } else live.disconnect()
  },
})

// ---- theme
type Theme = 'dark' | 'light' | 'system'
export const theme = $state({ value: (localStorage.getItem('theme') as Theme) ?? 'dark' })
export function applyTheme(t: Theme) {
  theme.value = t
  localStorage.setItem('theme', t)
  const light = t === 'light' || (t === 'system' && matchMedia('(prefers-color-scheme: light)').matches)
  document.documentElement.dataset.theme = light ? 'light' : 'dark'
}

// ---- router (history API)
export const route = $state({ path: location.pathname })
export function navigate(path: string, replace = false) {
  if (path === route.path) return
  history[replace ? 'replaceState' : 'pushState'](null, '', path)
  go(path)
  window.scrollTo(0, 0)
}
addEventListener('popstate', () => go(location.pathname))

// page change inside a View Transition where the browser has it (the DOM must update synchronously in the callback)
function go(path: string) {
  const d = document as Document & { startViewTransition?: (cb: () => void) => unknown }
  if (!d.startViewTransition || matchMedia('(prefers-reduced-motion: reduce)').matches) { route.path = path; return }
  d.startViewTransition(() => { route.path = path; flushSync() })
}

// ---- live connection
/** Last 2 minutes of snapshots (not reactive by itself: read it when live.metrics changes). */
export const recent: any[] = []
type Handler = (data: any) => void
const handlers = new Map<string, Set<Handler>>()
let ws: WebSocket | null = null
let retry = 0
let lastMsg = 0
let watchdog: ReturnType<typeof setInterval> | undefined

export const live = $state({
  online: true,      // the PC answers
  connected: false,  // socket open
  unread: 0,
  metrics: null as any,
  connect() {
    if (ws) return
    const proto = location.protocol === 'https:' ? 'wss' : 'ws'
    const sock = new WebSocket(`${proto}://${location.host}/ws`)
    ws = sock
    // events of a socket already replaced (disconnect, then connect) must not touch the current one
    sock.onopen = () => { if (ws !== sock) return; live.connected = true; live.online = true; retry = 0; lastMsg = Date.now() }
    sock.onmessage = e => {
      if (ws !== sock) return
      lastMsg = Date.now()
      live.online = true
      let m: any
      try { m = JSON.parse(e.data) } catch { return }
      if (m.type === 'metrics') { live.metrics = m.data; recent.push(m.data); if (recent.length > 120) recent.shift() }
      if (m.type === 'event') live.unread++
      handlers.get(m.type)?.forEach(h => h(m.data))
    }
    sock.onclose = () => {
      if (ws !== sock) return
      ws = null
      live.connected = false
      if (!auth.authenticated) return
      // the PC may be off: the client is the one that notices (a dead PC cannot notify)
      fetch('/api/auth/state').then(r => r.json()).then(s => {
        Object.assign(auth, s)
        if (s.authenticated) setTimeout(() => live.connect(), Math.min(10000, 500 * 2 ** retry++))
      }).catch(() => { live.online = false; setTimeout(() => live.connect(), Math.min(10000, 1000 * 2 ** retry++)) })
    }
    clearInterval(watchdog)
    watchdog = setInterval(() => { if (live.connected && Date.now() - lastMsg > 8000) { live.online = false; ws?.close() } }, 2000)
  },
  disconnect() {
    clearInterval(watchdog)
    const s = ws
    ws = null
    s?.close()
    live.connected = false
  },
  send(msg: unknown) { ws?.readyState === 1 && ws.send(JSON.stringify(msg)) },
})

export function on(type: string, h: Handler): () => void {
  if (!handlers.has(type)) handlers.set(type, new Set())
  handlers.get(type)!.add(h)
  return () => handlers.get(type)!.delete(h)
}

// ---- formatting
export const fmt = {
  pct: (v: number | null | undefined) => (v == null ? '–' : `${Math.round(v)}%`),
  temp: (v: number | null | undefined) => (v == null ? '–' : `${Math.round(v)}°`),
  bytes(v: number | null | undefined, digits = 1) {
    if (v == null) return '–'
    const u = ['B', 'KB', 'MB', 'GB', 'TB']
    let i = 0
    while (Math.abs(v) >= 1024 && i < u.length - 1) { v /= 1024; i++ }
    return `${v.toFixed(i === 0 ? 0 : digits).replace('.', ',')} ${u[i]}`
  },
  rate: (v: number | null | undefined) => (v == null ? '–' : fmt.bytes(v) + '/s'),
  bits(v: number | null | undefined) {
    if (v == null) return '–'
    const u = ['bit/s', 'kbit/s', 'Mbit/s', 'Gbit/s']
    let i = 0
    v *= 8
    while (v >= 1000 && i < u.length - 1) { v /= 1000; i++ }
    return `${v.toFixed(v < 10 && i > 0 ? 1 : 0).replace('.', ',')} ${u[i]}`
  },
  duration(sec: number) {
    const d = Math.floor(sec / 86400), h = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60)
    return d > 0 ? `${d} g ${h} h` : h > 0 ? `${h} h ${m} min` : `${m} min`
  },
  time: (ms: number) => new Date(ms).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }),
  /** "adesso", "5 min fa", "3 h fa", "ieri", then the date. */
  ago(ms: number) {
    const s = (Date.now() - ms) / 1000
    if (s < 60) return 'adesso'
    if (s < 3600) return `${Math.floor(s / 60)} min fa`
    if (s < 86400) return `${Math.floor(s / 3600)} h fa`
    if (s < 172800) return 'ieri'
    return fmt.time(ms)
  },
}
