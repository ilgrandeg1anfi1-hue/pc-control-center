import './ts-loader.mjs'
import assert from 'node:assert/strict'
import test from 'node:test'

const store = new Map()
const attrs = {}
const winListeners = new Map()
const docListeners = new Map()
globalThis.localStorage ??= {
  getItem: k => (store.has(k) ? store.get(k) : null),
  setItem: (k, v) => store.set(k, String(v)),
  removeItem: k => store.delete(k),
}
globalThis.location ??= { protocol: 'http:', host: '127.0.0.1:47100', pathname: '/', origin: 'http://127.0.0.1:47100' }
globalThis.history ??= { pushState: (_s, _t, url) => { globalThis.location.pathname = url }, replaceState: (_s, _t, url) => { globalThis.location.pathname = url } }
globalThis.window ??= globalThis
globalThis.window.scrollTo ??= () => {}
globalThis.addEventListener = (type, fn) => {
  if (!winListeners.has(type)) winListeners.set(type, new Set())
  winListeners.get(type).add(fn)
}
globalThis.matchMedia ??= () => ({ matches: false })
globalThis.document = {
  hidden: false,
  documentElement: { dataset: {} },
  querySelector: () => ({ setAttribute: (k, v) => { attrs[k] = v } }),
  addEventListener: (type, fn) => {
    if (!docListeners.has(type)) docListeners.set(type, new Set())
    docListeners.get(type).add(fn)
  },
}
globalThis.$state ??= (v => v)

const sockets = []
class MockWebSocket {
  static CONNECTING = 0
  static OPEN = 1
  static CLOSING = 2
  static CLOSED = 3
  readyState = MockWebSocket.CONNECTING
  closed = false
  constructor(url) {
    this.url = url
    sockets.push(this)
  }
  close() {
    this.closed = true
    this.readyState = MockWebSocket.CLOSED
  }
  send() {}
}
globalThis.WebSocket = MockWebSocket

const { auth, setMode, applyTheme, navigate, route, live, recent, applyMetricsFrame, on } = await import('../web/src/lib/state.svelte.ts')

test('setMode switches between active and paused and clears stale metrics', () => {
  live.metrics = { cpu: 50 }
  recent.push({ cpu: 50 })
  setMode({ mode: 'paused', until: 123456 })
  assert.equal(auth.mode, 'paused')
  assert.equal(live.modeUntil, 123456)
  assert.equal(live.metrics, null)
  assert.equal(recent.length, 0)
  setMode({ mode: 'active', until: null })
  assert.equal(auth.mode, 'active')
  assert.equal(live.modeUntil, null)
})

test('applyTheme updates dataset and theme-color meta', () => {
  applyTheme('light')
  assert.equal(globalThis.document.documentElement.dataset.theme, 'light')
  assert.equal(attrs.content, '#f2f2f7')
  applyTheme('dark')
  assert.equal(globalThis.document.documentElement.dataset.theme, 'dark')
  assert.equal(attrs.content, '#000000')
})

test('whoever listens to the metrics gets them whole, also when the PC sends only what changed', () => {
  const got = []
  const off = on('metrics', s => got.push(s))
  auth.authenticated = true
  live.metrics = null
  try {
    live.connect()
    const frame = data => sockets.at(-1).onmessage({ data: JSON.stringify({ type: 'metrics', data }) })
    frame({ ts: 1, cpu: { load: 1 }, ram: { used: 4, total: 16 } })
    frame({ ts: 2, delta: true, cpu: { load: 2 } })
    assert.deepEqual(got.map(s => [s.ts, s.cpu.load, s.ram?.used]), [[1, 1, 4], [2, 2, 4]])
  } finally { off(); live.disconnect(); auth.authenticated = false }
})

test('navigate updates route.path and location.pathname', () => {
  navigate('/files')
  assert.equal(route.path, '/files')
  assert.equal(globalThis.location.pathname, '/files')
  navigate('/', true)
  assert.equal(route.path, '/')
})

test('applyMetricsFrame merges delta updates onto previous snapshot', () => {
  recent.length = 0
  applyMetricsFrame({ ts: 1000, uptime: 10, cpu: { load: 12 }, ram: { used: 4, total: 16 }, volumes: [{ letter: 'C:' }] })
  applyMetricsFrame({ ts: 2000, uptime: 11, delta: true, cpu: { load: 24 } })
  assert.equal(live.metrics.ts, 2000)
  assert.equal(live.metrics.cpu.load, 24)
  assert.equal(live.metrics.ram.used, 4)
  assert.equal(live.metrics.volumes.length, 1)
  assert.equal(live.metrics.delta, undefined)
  assert.equal(recent.length, 2)
})

test('auth.refresh deduplicates concurrent probes and recovers from single Safari Load failed blip', async () => {
  const prevFetch = globalThis.fetch
  let stateCalls = 0
  globalThis.fetch = async url => {
    if (String(url).includes('/api/auth/state')) {
      stateCalls++
      if (stateCalls === 1) throw new TypeError('Load failed')
      return new Response(JSON.stringify({ setup: false, authenticated: false, paused: false, mode: 'active', machine: 'DESKTOP-01' }), {
        status: 200,
        headers: { 'content-type': 'application/json' },
      })
    }
    if (String(url).includes('/api/mode')) {
      return new Response(JSON.stringify({ mode: 'active', until: null }), {
        status: 200,
        headers: { 'content-type': 'application/json' },
      })
    }
    return new Response('[]', { status: 200, headers: { 'content-type': 'application/json' } })
  }
  try {
    await Promise.all([auth.refresh(), auth.refresh()])
    assert.equal(stateCalls, 2) // 1 failed + 1 retry, deduplicated across both callers
    assert.equal(live.online, true)
    assert.equal(auth.machine, 'DESKTOP-01')
  } finally {
    globalThis.fetch = prevFetch
    live.disconnect()
  }
})

// a phone keeps the page of its home screen open for days: after an update it would go on being the old one, against the new PC
test('an open page reloads once the PC has another version', async () => {
  const prevFetch = globalThis.fetch
  let version, reloads = 0
  globalThis.location.reload = () => { reloads++ }
  globalThis.fetch = async url => Response.json(String(url).includes('/api/auth/state') ? { setup: false, authenticated: true, paused: false, mode: 'active', machine: 'DESKTOP-01' }
    : String(url).includes('/api/mode') ? { mode: 'active', until: null, version } : [])
  try {
    for (const [v, expected] of [['1.6.0', 0], ['1.6.0', 0], ['1.7.0', 1]]) {
      version = v
      await auth.refresh(true) // as after a sign-in, or when the page is back
      await new Promise(r => setTimeout(r, 20))
      assert.equal(reloads, expected, v)
    }
  } finally {
    globalThis.fetch = prevFetch
    live.disconnect()
    auth.authenticated = false
  }
})

test('online and pageshow recover hung CONNECTING socket and unauthenticated offline state', async () => {
  const prevFetch = globalThis.fetch
  sockets.length = 0
  let stateCalls = 0
  globalThis.fetch = async url => {
    if (String(url).includes('/api/auth/state')) {
      stateCalls++
      return new Response(JSON.stringify({ setup: false, authenticated: true, paused: false, mode: 'active', machine: 'DESKTOP-01' }), {
        status: 200,
        headers: { 'content-type': 'application/json' },
      })
    }
    if (String(url).includes('/api/mode')) {
      return new Response(JSON.stringify({ mode: 'active', until: null }), {
        status: 200,
        headers: { 'content-type': 'application/json' },
      })
    }
    return new Response('[]', { status: 200, headers: { 'content-type': 'application/json' } })
  }
  try {
    // Unauthenticated + offline: coming back online refreshes auth and opens WS
    auth.authenticated = false
    live.online = false
    for (const fn of winListeners.get('online') ?? []) fn()
    await new Promise(r => setTimeout(r, 20))
    assert.equal(stateCalls, 1)
    assert.equal(auth.authenticated, true)
    assert.equal(sockets.length, 1)
    assert.equal(sockets[0].readyState, MockWebSocket.CONNECTING)

    // Socket stuck in CONNECTING across Wi-Fi <-> 5G switch: online replaces it immediately
    for (const fn of winListeners.get('online') ?? []) fn()
    assert.equal(sockets[0].closed, true)
    assert.equal(sockets.length, 2)

    // iOS bfcache pageshow also replaces a stuck CONNECTING socket
    for (const fn of winListeners.get('pageshow') ?? []) fn({ persisted: true })
    assert.equal(sockets[1].closed, true)
    assert.equal(sockets.length, 3)
  } finally {
    globalThis.fetch = prevFetch
    live.disconnect()
    auth.authenticated = false
  }
})

// a job that ended while the list was on its way stayed "in progress" until the page was opened again
test('a list is read again when the PC changes it before the answer', async () => {
  const { fresh } = await import('../web/src/lib/api.ts')
  auth.authenticated = true
  live.connect()
  const push = (type, data = {}) => sockets.at(-1).onmessage({ data: JSON.stringify({ type, data }) })
  try {
    let reads = 0
    const read = (...during) => async () => { during[reads++]?.(); return reads }
    const count = async (...a) => { reads = 0; const got = await fresh(...a); return [got, reads] }
    assert.deepEqual(await count('job', read()), [1, 1])
    assert.deepEqual(await count('job', read(() => push('event'))), [1, 1]) // about something else
    assert.deepEqual(await count('job', read(() => push('job'))), [2, 2])
    assert.deepEqual(await count('job', read(() => push('job'), () => push('job'))), [3, 3])
    assert.deepEqual(await count('job', read(...Array(9).fill(() => push('job')))), [4, 4]) // one that writes all the time: enough
    assert.deepEqual(await count('agent', read(() => push('agent', { ev: 1 })), d => d.summary), [1, 1])
    assert.deepEqual(await count('job', read(() => push('job'), () => { throw new Error('gone') })), [1, 2]) // better the first than none
  } finally {
    live.disconnect()
    auth.authenticated = false
  }
})
