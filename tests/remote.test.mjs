import './ts-loader.mjs'
import assert from 'node:assert/strict'
import test from 'node:test'

const store = new Map()
globalThis.localStorage ??= {
  getItem: k => (store.has(k) ? store.get(k) : null),
  setItem: (k, v) => store.set(k, String(v)),
  removeItem: k => store.delete(k),
}
globalThis.location ??= { protocol: 'http:', host: '127.0.0.1:47100', pathname: '/', origin: 'http://127.0.0.1:47100' }
globalThis.addEventListener ??= () => {}
globalThis.matchMedia ??= () => ({ matches: false })
globalThis.document ??= { documentElement: { dataset: {} }, querySelector: () => null, addEventListener: () => {} }
globalThis.$state ??= (v => v)

const { pct, jitter, qualities, transport, RemoteSession } = await import('../web/src/lib/remote.ts')

test('pct computes quantiles and handles empty arrays', () => {
  assert.equal(pct([], 0.5), 0)
  assert.equal(pct([10, 50, 20, 40, 30], 0.5), 30)
  assert.equal(pct([10, 20, 30, 40, 100], 0.95), 100)
})

test('jitter computes mean consecutive delta', () => {
  assert.equal(jitter([]), 0)
  assert.equal(jitter([15]), 0)
  assert.equal(jitter([10, 20, 10, 30]), 13)
})

test('qualities presets and transport preference', () => {
  assert.equal(qualities.low.maxW, 1280)
  assert.equal(qualities.medium.fps, 30)
  assert.equal(qualities.high.maxH, 2160)
  store.clear()
  assert.equal(transport(), 'auto')
  store.set('rd.transport', 'ws')
  assert.equal(transport(), 'ws')
})

test('RemoteSession reports unsupported when VideoDecoder is missing', () => {
  const states = []
  const fakeCanvas = { getContext: () => ({}) }
  const sess = new RemoteSession(
    fakeCanvas,
    {
      state: (s, detail) => states.push([s, detail]),
      net: () => {},
      ping: () => {},
      clip: () => {},
      info: () => {},
      cursorShape: () => {},
      cursorPos: () => {},
      stats: () => {},
      error: () => {},
    },
    'medium',
  )
  const prev = globalThis.VideoDecoder
  delete globalThis.VideoDecoder
  try {
    sess.connect()
  } finally {
    if (prev !== undefined) globalThis.VideoDecoder = prev
  }
  assert.equal(states.length, 1)
  assert.equal(states[0][0], 'unsupported')
})

test('RemoteSession latest-frame mailbox drops stale frame before vsync', () => {
  const drawn = []
  let closed = []
  let rafCb = null
  const prevRaf = globalThis.requestAnimationFrame
  const prevCancel = globalThis.cancelAnimationFrame
  globalThis.requestAnimationFrame = cb => { rafCb = cb; return 42 }
  globalThis.cancelAnimationFrame = () => { rafCb = null }
  try {
    const fakeCanvas = { width: 0, height: 0, getContext: () => ({ drawImage: f => drawn.push(f.timestamp) }) }
    const sess = new RemoteSession(
      fakeCanvas,
      { state: () => {}, net: () => {}, ping: () => {}, clip: () => {}, info: () => {}, cursorShape: () => {}, cursorPos: () => {}, stats: () => {}, error: () => {} },
      'medium',
    )
    const f1 = { timestamp: 1000, displayWidth: 1280, displayHeight: 720, close: () => closed.push(1000) }
    const f2 = { timestamp: 2000, displayWidth: 1280, displayHeight: 720, close: () => closed.push(2000) }
    // Simulate two frames arriving before the next vsync paint
    sess['pendingFrame'] = f1
    sess['rafId'] = globalThis.requestAnimationFrame(() => sess['flushFrame']())
    // Replace stale frame via mailbox semantics
    if (sess['pendingFrame']) sess['pendingFrame'].close()
    sess['pendingFrame'] = f2
    assert.deepEqual(closed, [1000])
    assert.equal(drawn.length, 0)
    rafCb()
    assert.deepEqual(drawn, [2000])
    assert.deepEqual(closed, [1000, 2000])
  } finally {
    globalThis.requestAnimationFrame = prevRaf
    globalThis.cancelAnimationFrame = prevCancel
  }
})

test('RemoteSession reconnectNow(true) replaces a hung CONNECTING socket after network switch', async () => {
  const created = []
  class MockWS {
    static CONNECTING = 0
    static OPEN = 1
    static CLOSING = 2
    static CLOSED = 3
    readyState = MockWS.CONNECTING
    closed = false
    constructor(url) { this.url = url; created.push(this) }
    close() { this.closed = true; this.readyState = MockWS.CLOSED }
    send() {}
  }
  const prevWS = globalThis.WebSocket
  const prevVD = globalThis.VideoDecoder
  const prevFetch = globalThis.fetch
  const prevWin = globalThis.window
  globalThis.window ??= globalThis
  globalThis.WebSocket = MockWS
  globalThis.VideoDecoder = function () {}
  globalThis.fetch = async () => new Response('{}', { status: 200, headers: { 'content-type': 'application/json' } })
  try {
    const fakeCanvas = { getContext: () => ({}) }
    const sess = new RemoteSession(
      fakeCanvas,
      { state: () => {}, net: () => {}, ping: () => {}, clip: () => {}, info: () => {}, cursorShape: () => {}, cursorPos: () => {}, stats: () => {}, error: () => {} },
      'medium',
    )
    sess.connect()
    await new Promise(r => setTimeout(r, 20))
    assert.equal(created.length, 1)
    assert.equal(created[0].readyState, MockWS.CONNECTING)

    // Normal reconnectNow while freshly connecting does not churn
    sess.reconnectNow(false)
    await new Promise(r => setTimeout(r, 20))
    assert.equal(created.length, 1)

    // Forced reconnectNow (online / pageshow after Wi-Fi <-> 5G switch) drops hung CONNECTING socket and reconnects
    sess.reconnectNow(true)
    await new Promise(r => setTimeout(r, 20))
    assert.equal(created[0].closed, true)
    assert.equal(created.length, 2)

    sess.close()
  } finally {
    globalThis.WebSocket = prevWS
    if (prevVD === undefined) delete globalThis.VideoDecoder; else globalThis.VideoDecoder = prevVD
    globalThis.fetch = prevFetch
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin
  }
})
