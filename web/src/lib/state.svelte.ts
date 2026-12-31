// App-wide reactive state: auth, theme, routing and the live WebSocket.
import { t, locale, dec } from './i18n'
import { invalidateCache } from './cache'

const AUTH_TIMEOUT_MS = 5000
const CONNECT_TIMEOUT_MS = 6000
const AUTH_RETRY_DELAY_MS = 350

function jitter(ms: number) {
  return Math.round(ms * (0.8 + Math.random() * 0.4))
}

function timeoutSignal(ms: number): AbortSignal | undefined {
  return typeof AbortSignal !== 'undefined' && typeof AbortSignal.timeout === 'function' ? AbortSignal.timeout(ms) : undefined
}

async function probeAuthState(retries = 1): Promise<any> {
  for (let attempt = 0; ; attempt++) {
    try {
      // a PC that is off often never refuses the connection: give up after a few seconds
      const r = await fetch('/api/auth/state', {
        credentials: 'same-origin',
        cache: 'no-store',
        signal: timeoutSignal(AUTH_TIMEOUT_MS),
      })
      if ((r.status === 502 || r.status === 504) && attempt < retries) {
        await new Promise(res => setTimeout(res, jitter(AUTH_RETRY_DELAY_MS)))
        continue
      }
      if (!r.ok) throw new Error(`HTTP ${r.status}`) // e.g. 502 from tailscale serve: the PC is up but the service does not answer
      return await r.json()
    } catch (err) {
      if (attempt < retries) {
        await new Promise(res => setTimeout(res, jitter(AUTH_RETRY_DELAY_MS)))
        continue
      }
      throw err
    }
  }
}

let refreshInflight: Promise<void> | null = null

export const auth = $state({
  loaded: false,
  setup: false,
  authenticated: false,
  paused: false, // remote access blocked from the PC (tray)
  mode: 'active' as 'active' | 'paused', // resource-saving pause of the service
  machine: '',
  passkey: false, // this device has a key in place of the password (passkey.svelte.ts)
  remember: false, // this device can be remembered, and have a key of its own: any but the PC itself
  /** fresh: after a sign-in or sign-out, when the answer to a request already on its way would be out of date. */
  async refresh(fresh = false) {
    if (refreshInflight && !fresh) return refreshInflight
    if (refreshInflight) await refreshInflight
    const run = (async () => {
      try {
        const { mode, ...s } = await probeAuthState(1)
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
    })()
    refreshInflight = run
    try { await run } finally { if (refreshInflight === run) refreshInflight = null }
  },
})

let pcVersion: string | undefined
// what the live socket only pushes as it happens: read it again whenever pushes may have been missed
function resync() {
  const init: RequestInit = { credentials: 'same-origin', cache: 'no-store', headers: { 'X-PCC': '1' }, signal: timeoutSignal(6000) }
  fetch('/api/events', init).then(r => (r.ok ? r.json() : null)).then((l: { read: boolean }[] | null) => { if (l) live.unread = l.filter(e => !e.read).length }).catch(() => {})
  fetch('/api/mode', init).then(r => (r.ok ? r.json() : null)).then(x => {
    if (!x) return
    if (pcVersion && x.version !== pcVersion) return location.reload() // the PC was updated: a phone keeps this page open for days, and it is still the old one
    pcVersion = x.version
    setMode(x)
  }).catch(() => {})
}

/** The PC is paused or active again. Paused, the live socket is a silent one that only waits for the resume. */
export function setMode(m: { mode: 'active' | 'paused'; until?: number | null }) {
  if (m?.mode !== 'active' && m?.mode !== 'paused') return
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
/** from: the page this one was opened from. shown: the browser has already animated the change (the swipe from the edge of iOS), nothing else may move. */
export const route = $state({ path: location.pathname, from: history.state?.from as string | null | undefined, shown: false })
history.scrollRestoration = 'manual' // the pages put themselves back where they were (Shell.svelte)
/** replace: the address changes inside the same page, or takes the place of the one before. */
export function navigate(path: string, replace = false, from = replace ? route.from : route.path) {
  if (path === route.path) return
  history[replace ? 'replaceState' : 'pushState']({ from }, '', path)
  go(path, from)
}
/** A page that opened something of its own in place of itself: what Back closes first, while the page is at this address. */
export const inner = $state<{ path: string; close: (() => void) | null }>({ path: '', close: null })
/** Back to a page above: through the history when it is the one before, so that "forward" and the phone's own gesture stay right. */
export function back(to: string) {
  if (route.from !== to) return navigate(to, true, null)
  history.back()
  go(to) // at once: the browser says it a moment later
}
addEventListener('popstate', e => go(location.pathname, history.state?.from, e.hasUAVisualTransition))

// No View Transitions for the pages: while one runs (~300 ms) the browser hit-tests nothing but <html>, so a quick second tap after
// a page change was lost (10 of 10 in tests/ui). Shell.svelte moves the pages itself.
function go(path: string, from?: string | null, shown = false) { route.shown = shown; route.from = from; route.path = path }

// ---- live connection
/** Last 2 minutes of snapshots (not reactive by itself: read it when live.metrics changes). */
export const recent: any[] = []
type Handler = (data: any) => void
const handlers = new Map<string, Set<Handler>>()
let ws: WebSocket | null = null
let retry = 0
let lastMsg = 0
let connectingSince = 0
let watchdog: ReturnType<typeof setInterval> | undefined
let reconnect: ReturnType<typeof setTimeout> | undefined
let wasOpen = false // a socket was open before: the next open is a reconnect, and whatever was pushed in between is lost

// when this device last heard from the PC and its name, kept for the offline screen (the PC cannot tell us once it is off)
export const lastSeen = $state({ at: Number(localStorage.getItem('lastSeen')) || 0, machine: localStorage.getItem('machine') ?? '' })
/** "Last response at 09:57", with the day when it is not today; empty when it never answered. */
export function lastAnswer() {
  if (!lastSeen.at) return ''
  const d = new Date(lastSeen.at).toDateString(), time = fmt.hour(lastSeen.at)
  if (d === new Date().toDateString()) return t('Last response at {time}', { time })
  return t('Last response {day} at {time}', { day: d === new Date(Date.now() - 86_400_000).toDateString() ? t('yesterday') : new Date(lastSeen.at).toLocaleDateString(locale, { day: 'numeric', month: 'long' }), time })
}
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
    connectingSince = Date.now()
    // events of a socket already replaced (disconnect, then connect) must not touch the current one
    sock.onopen = () => {
      if (ws !== sock) return
      live.connected = true; live.online = true; retry = 0; lastMsg = Date.now(); connectingSince = 0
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
      if (m.type === 'metrics') { applyMetricsFrame(m.data); m.data = live.metrics } // the PC sends only what changed: whoever listens gets it whole
      if (m.type === 'event') { live.unread++; if (m.data.notify) live.send({ seen: m.data.id }) } // without an answer the PC sends it as a notification (Hub.Answered)
      if (m.type === 'mode') setMode(m.data)
      handlers.get(m.type)?.forEach(h => h(m.data))
    }
    sock.onclose = () => {
      if (ws !== sock) return
      ws = null
      connectingSince = 0
      live.connected = false
      if (!auth.authenticated) return
      const myGen = ++closeGen
      // the PC may be off: the client is the one that notices (a dead PC cannot notify)
      probeAuthState(1).then(s => {
        if (closeGen !== myGen || !auth.authenticated) return
        const { mode: nextMode, until: nextUntil, ...rest } = s
        Object.assign(auth, rest)
        if (nextMode) setMode({ mode: nextMode, until: nextUntil })
        live.online = true // it answered: signed out maybe, but not off
        clearTimeout(reconnect)
        if (s.authenticated) reconnect = setTimeout(() => live.connect(), jitter(Math.min(10000, 500 * 2 ** retry++)))
        else { invalidateCache(); live.disconnect() }
      }).catch(() => {
        if (closeGen !== myGen || !auth.authenticated) return
        live.online = false
        clearTimeout(reconnect)
        reconnect = setTimeout(() => live.connect(), jitter(Math.min(10000, 1000 * 2 ** retry++)))
      })
    }
    clearInterval(watchdog)
    // paused, silence is normal: a look every 5 minutes instead (plus connect-hang check below)
    watchdog = paused ? setInterval(() => {
      if (!live.connected && ws && ws.readyState === WebSocket.CONNECTING && connectingSince && Date.now() - connectingSince > CONNECT_TIMEOUT_MS) {
        hangUp()
        reconnect = setTimeout(() => live.connect(), jitter(Math.min(10000, 1000 * 2 ** retry++)))
        return
      }
      auth.refresh()
    }, 300_000) : setInterval(() => {
      if (!live.connected && ws && ws.readyState === WebSocket.CONNECTING && connectingSince && Date.now() - connectingSince > CONNECT_TIMEOUT_MS) {
        live.online = false
        hangUp()
        reconnect = setTimeout(() => live.connect(), jitter(Math.min(10000, 500 * 2 ** retry++)))
        return
      }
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
  connectingSince = 0
  clearInterval(watchdog)
  clearTimeout(reconnect)
  const s = ws
  ws = null
  if (s) { s.onopen = s.onmessage = s.onclose = null; try { s.close() } catch {} }
  live.connected = false
}

// back in the foreground (iOS Safari suspends the page, bfcache or its socket) or back on a network:
// reconnect immediately instead of waiting out the backoff, and replace a hung CONNECTING or silent socket.
function wake(force = false) {
  if (typeof document !== 'undefined' && document.hidden) {
    hangUp()
    stopClock()
    return
  }
  startClock()
  retry = 0
  if (!auth.authenticated) {
    if (!live.online || force) auth.refresh()
    return
  }
  if (!ws) { clearTimeout(reconnect); live.connect(); return }
  const connectingStale = ws.readyState === WebSocket.CONNECTING && (force || (connectingSince > 0 && Date.now() - connectingSince > 3000))
  const broken = ws.readyState === WebSocket.CLOSING || ws.readyState === WebSocket.CLOSED
  const silent = live.connected && auth.mode !== 'paused' && Date.now() - lastMsg > (force ? 3000 : 8000)
  if (connectingStale || broken || silent) { hangUp(); live.connect() }
  else if (auth.mode === 'paused' && force) auth.refresh()
}
document.addEventListener('visibilitychange', () => wake(false))
addEventListener('online', () => wake(true))
addEventListener('pageshow', (e: any) => { if (e?.persisted || !ws || !live.online) wake(true) })
addEventListener('pagehide', () => { hangUp(); stopClock() })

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

// made once: setting one up is slow, and a folder shows hundreds of dates
const day: Intl.DateTimeFormatOptions = { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }
const hours = new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit' }), thisYear = new Intl.DateTimeFormat(locale, day), otherYear = new Intl.DateTimeFormat(locale, { ...day, year: 'numeric' })

export const fmt = {
  pct: (v: number | null | undefined) => (v == null ? '–' : `${Math.round(v)}%`),
  temp: (v: number | null | undefined) => (v == null ? '–' : `${Math.round(v)}°`),
  bytes(v: number | null | undefined, digits = 1) {
    if (v == null) return '–'
    const u = ['B', 'KB', 'MB', 'GB', 'TB']
    let i = 0
    // compare the rounded value, or 1023,96 KB would read "1024,0 KB"
    while (Math.abs(+v.toFixed(i === 0 ? 0 : digits)) >= 1024 && i < u.length - 1) { v /= 1024; i++ }
    return `${dec(v, i === 0 || +v.toFixed(digits) % 1 === 0 ? 0 : digits)} ${u[i]}` // "6 GB", not "6,0 GB"
  },
  rate: (v: number | null | undefined) => (v == null ? '–' : fmt.bytes(v) + '/s'),
  bits(v: number | null | undefined) {
    if (v == null) return '–'
    const u = ['bit/s', 'kbit/s', 'Mbit/s', 'Gbit/s']
    let i = 0
    v *= 8
    while (v >= 1000 && i < u.length - 1) { v /= 1000; i++ }
    return `${dec(v, v < 10 && i > 0 && +v.toFixed(1) % 1 ? 1 : 0)} ${u[i]}`
  },
  duration(sec: number) {
    const d = Math.floor(sec / 86400), h = Math.floor((sec % 86400) / 3600), m = Math.floor((sec % 3600) / 60)
    return d > 0 ? t('{d} d {h} h', { d, h }) : h > 0 ? t('{h} h {m} min', { h, m }) : t('{m} min', { m })
  },
  hour: (ms: number) => hours.format(ms),
  /** Every date of the app: "Today, 08:23", "30 Dec, 06:33", with the year when it is another one. */
  time(ms: number) {
    const d = new Date(ms), now = new Date()
    if (d.toDateString() === now.toDateString()) return `${t('Today')}, ${fmt.hour(ms)}`
    return (d.getFullYear() === now.getFullYear() ? thisYear : otherYear).format(d)
  },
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
