// App-wide reactive state: auth, theme, routing and the live WebSocket.
import { t, locale, dec } from './i18n'
import { invalidateCache } from './cache'

export const auth = $state({
  loaded: false,
  setup: false,
  authenticated: false,
  paused: false, // remote access blocked from the PC (tray)
  mode: 'active' as 'active' | 'paused', // resource-saving pause of the service
  machine: '',
  async refresh() {
    try {
      // a PC that is off often never refuses the connection: give up after a few seconds
      const r = await fetch('/api/auth/state', { credentials: 'same-origin', signal: AbortSignal.timeout(6000) })
      if (!r.ok) throw new Error() // e.g. 502 from tailscale serve: the PC is up but the service does not answer
      const { mode, ...s } = await r.json()
      Object.assign(auth, s, { loaded: true })
      if (mode) setMode({ mode, until: live.modeUntil })
      live.online = true
      seen()
    } catch {
      auth.loaded = true
      live.online = false
    }
    if (auth.authenticated) {
      live.connect()
      resync()
    } else live.disconnect()
  },
})

// what the live socket only pushes as it happens: read it again whenever pushes may have been missed
function resync() {
  fetch('/api/events', { headers: { 'X-PCC': '1' } }).then(r => r.json()).then((l: { read: boolean }[]) => { live.unread = l.filter(e => !e.read).length }).catch(() => {})
  fetch('/api/mode', { headers: { 'X-PCC': '1' } }).then(r => (r.ok ? r.json() : null)).then(x => { if (x) setMode(x) }).catch(() => {})
}

/** The PC is paused or active again. Paused, the live socket is a silent one that only waits for the resume. */
export function setMode(m: { mode: 'active' | 'paused'; until?: number | null }) {
  const was = auth.mode
  auth.mode = m.mode
  live.modeUntil = m.until ?? null
  if (m.mode === 'paused') { live.metrics = null; recent.length = 0 } // old by the time of the resume
  if (was !== m.mode && ws) { hangUp(); live.connect() }
}

// ---- theme
type Theme = 'dark' | 'light' | 'system'
export const theme = $state({ value: (localStorage.getItem('theme') as Theme) ?? 'dark' })
export function applyTheme(t: Theme) {
  theme.value = t
  localStorage.setItem('theme', t)
  const light = t === 'light' || (t === 'system' && matchMedia('(prefers-color-scheme: light)').matches)
  document.documentElement.dataset.theme = light ? 'light' : 'dark'
  const meta = document.querySelector('meta[name="theme-color"]')
  if (meta) meta.setAttribute('content', light ? '#f2f2f7' : '#000000')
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

// No View Transitions here: while one runs (~300 ms) the browser hit-tests nothing but <html>, so a quick second tap after
// a page change was lost (10 of 10 in tests/ui). The new page fades in with plain CSS instead (.view in Shell.svelte).
function go(path: string) { route.path = path }

// ---- live connection
/** Last 2 minutes of snapshots (not reactive by itself: read it when live.metrics changes). */
export const recent: any[] = []
type Handler = (data: any) => void
const handlers = new Map<string, Set<Handler>>()
let ws: WebSocket | null = null
let retry = 0
let lastMsg = 0
let watchdog: ReturnType<typeof setInterval> | undefined
let reconnect: ReturnType<typeof setTimeout> | undefined
let wasOpen = false // a socket was open before: the next open is a reconnect, and whatever was pushed in between is lost

// when this device last heard from the PC and its name, kept for the offline screen (the PC cannot tell us once it is off)
export const lastSeen = $state({ at: Number(localStorage.getItem('lastSeen')) || 0, machine: localStorage.getItem('machine') ?? '' })
function seen() {
  const now = Date.now()
  if (auth.machine && auth.machine !== lastSeen.machine) localStorage.setItem('machine', (lastSeen.machine = auth.machine))
  if (now - lastSeen.at > 30000) localStorage.setItem('lastSeen', String((lastSeen.at = now)))
}

export function applyMetricsFrame(data: any) {
  const next = data?.delta && live.metrics ? { ...live.metrics, ...data } : { ...data }
  delete next.delta
  live.metrics = next
  recent.push(next)
  if (recent.length > 120) recent.shift()
}

export const live = $state({
  online: true,      // the PC answers
  connected: false,  // socket open
  unread: 0,
  modeUntil: null as number | null, // unix ms; null with mode 'paused' = until resumed
  metrics: null as any,
  connect() {
    if (ws || !auth.authenticated) return // a reconnect timer that outlived a logout
    if (typeof document !== 'undefined' && document.hidden) return // nobody is looking: wake() connects
    const proto = location.protocol === 'https:' ? 'wss' : 'ws'
    const paused = auth.mode === 'paused'
    const sock = new WebSocket(`${proto}://${location.host}/ws${paused ? '?idle=1' : ''}`)
    ws = sock
    // events of a socket already replaced (disconnect, then connect) must not touch the current one
    sock.onopen = () => {
      if (ws !== sock) return
      live.connected = true; live.online = true; retry = 0; lastMsg = Date.now()
      // pages listen to "reconnect" to reload what they keep live from pushes (foreground app, media, agents, jobs…)
      if (wasOpen) { resync(); if (!paused) handlers.get('reconnect')?.forEach(h => h(null)) }
      wasOpen = true
    }
    sock.onmessage = e => {
      if (ws !== sock) return
      lastMsg = Date.now()
      live.online = true
      seen()
      let m: any
      try { m = JSON.parse(e.data) } catch { return }
      if (m.type === 'metrics') applyMetricsFrame(m.data)
      if (m.type === 'event') live.unread++
      if (m.type === 'mode') setMode(m.data)
      handlers.get(m.type)?.forEach(h => h(m.data))
    }
    sock.onclose = () => {
      if (ws !== sock) return
      ws = null
      live.connected = false
      if (!auth.authenticated) return
      const myGen = ++closeGen
      // the PC may be off: the client is the one that notices (a dead PC cannot notify)
      fetch('/api/auth/state', { signal: AbortSignal.timeout(6000) }).then(r => { if (!r.ok) throw new Error(); return r.json() }).then(s => {
        if (closeGen !== myGen || !auth.authenticated) return
        const { mode: nextMode, until: nextUntil, ...rest } = s
        Object.assign(auth, rest)
        if (nextMode) setMode({ mode: nextMode, until: nextUntil })
        live.online = true // it answered: signed out maybe, but not off
        clearTimeout(reconnect)
        if (s.authenticated) reconnect = setTimeout(() => live.connect(), Math.min(10000, 500 * 2 ** retry++))
        else { invalidateCache(); live.disconnect() }
      }).catch(() => {
        if (closeGen !== myGen || !auth.authenticated) return
        live.online = false
        clearTimeout(reconnect)
        reconnect = setTimeout(() => live.connect(), Math.min(10000, 1000 * 2 ** retry++))
      })
    }
    clearInterval(watchdog)
    // paused, silence is normal: a look every 5 minutes instead
    watchdog = paused ? setInterval(() => auth.refresh(), 300_000) : setInterval(() => {
      if (live.connected && Date.now() - lastMsg > 8000) { live.online = false; hangUp(); live.connect() }
    }, 2000)
  },
  disconnect() {
    hangUp()
    wasOpen = false
  },
  send(msg: unknown) { ws?.readyState === 1 && ws.send(JSON.stringify(msg)) },
})

let closeGen = 0

function hangUp() {
  closeGen++
  clearInterval(watchdog)
  clearTimeout(reconnect)
  const s = ws
  ws = null
  if (s) { s.onopen = s.onmessage = s.onclose = null; try { s.close() } catch {} }
  live.connected = false
}

// back in the foreground (a phone suspends the page, and often its socket) or back on a network: reconnect now instead of
// waiting out the backoff, and drop a socket that stayed silent meanwhile instead of waiting for the watchdog
function wake() {
  if (typeof document !== 'undefined' && document.hidden) {
    hangUp()
    stopClock()
    return
  }
  startClock()
  if (!auth.authenticated) return
  if (!ws) { clearTimeout(reconnect); live.connect() }
  else if (live.connected && auth.mode !== 'paused' && Date.now() - lastMsg > 8000) { hangUp(); live.connect() }
}
document.addEventListener('visibilitychange', wake)
addEventListener('online', wake)

export function on(type: string, h: Handler): () => void {
  if (!handlers.has(type)) handlers.set(type, new Set())
  handlers.get(type)!.add(h)
  return () => handlers.get(type)!.delete(h)
}

/** A JSON value kept in localStorage; the fallback when missing or damaged (a corrupt value must not break the page). */
export function stored<T>(key: string, fallback: T): T {
  try { return JSON.parse(localStorage.getItem(key) ?? 'null') ?? fallback } catch { return fallback }
}

// ---- formatting
// a shared clock: labels like "5 min ago" read it, so they move on by themselves instead of freezing at their first render
const clock = $state({ now: Date.now() })
let clockTimer: ReturnType<typeof setInterval> | undefined
function startClock() {
  if (clockTimer) return
  clock.now = Date.now()
  clockTimer = setInterval(() => { clock.now = Date.now() }, 30000)
}
function stopClock() {
  if (!clockTimer) return
  clearInterval(clockTimer)
  clockTimer = undefined
}
if (typeof document === 'undefined' || !document.hidden) startClock()

export const fmt = {
  pct: (v: number | null | undefined) => (v == null ? '–' : `${Math.round(v)}%`),
  temp: (v: number | null | undefined) => (v == null ? '–' : `${Math.round(v)}°`),
  bytes(v: number | null | undefined, digits = 1) {
    if (v == null) return '–'
    const u = ['B', 'KB', 'MB', 'GB', 'TB']
    let i = 0
    // compare the rounded value, or 1023,96 KB would read "1024,0 KB"
    while (Math.abs(+v.toFixed(i === 0 ? 0 : digits)) >= 1024 && i < u.length - 1) { v /= 1024; i++ }
    return `${dec(v, i === 0 ? 0 : digits)} ${u[i]}`
  },
  rate: (v: number | null | undefined) => (v == null ? '–' : fmt.bytes(v) + '/s'),
  bits(v: number | null | undefined) {
    if (v == null) return '–'
    const u = ['bit/s', 'kbit/s', 'Mbit/s', 'Gbit/s']
    let i = 0
    v *= 8
    while (v >= 1000 && i < u.length - 1) { v /= 1000; i++ }
    return `${dec(v, v < 10 && i > 0 ? 1 : 0)} ${u[i]}`
  },
  duration(sec: number) {
    const d = Math.floor(sec / 86400), h = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60)
    return d > 0 ? t('{d} d {h} h', { d, h }) : h > 0 ? t('{h} h {m} min', { h, m }) : t('{m} min', { m })
  },
  time: (ms: number) => new Date(ms).toLocaleString(locale, { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' }),
  /** "now", "5 min ago", "3 h ago", "yesterday", then the date. */
  ago(ms: number) {
    const s = (Math.max(clock.now, Date.now()) - ms) / 1000
    if (s < 60) return t('now')
    if (s < 3600) return t('{n} min ago', { n: Math.floor(s / 60) })
    if (s < 86400 && new Date(ms).toDateString() === new Date().toDateString()) return t('{n} h ago', { n: Math.floor(s / 3600) })
    const yesterday = new Date(); yesterday.setDate(yesterday.getDate() - 1)
    if (new Date(ms).toDateString() === yesterday.toDateString()) return t('yesterday')
    return fmt.time(ms)
  },
}
