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

const { pct, jitter, qualities, RemoteSession } = await import('../web/src/lib/remote.ts')
const { microphone, PcSound } = await import('../web/src/lib/audio.ts')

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

test('qualities presets', () => {
  assert.equal(qualities.low.maxW, 1280)
  assert.equal(qualities.medium.fps, 30)
  assert.equal(qualities.high.maxH, 2160)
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

    sess.onText(JSON.stringify({ t: 'pong', ts: performance.now() - 6 }))
    sess.onText(JSON.stringify({ t: 'net', rtt: 30, kbps: 5000, cap: 5, enc: 8, held: 0 }))
    assert.equal(sess.summary().rtt.n, 1)

    // Forced reconnectNow (online / pageshow after Wi-Fi <-> 5G switch) drops hung CONNECTING socket and reconnects
    sess.reconnectNow(true)
    await new Promise(r => setTimeout(r, 20))
    assert.equal(created[0].closed, true)
    assert.equal(created.length, 2)
    const { rtt, frame, stages } = sess.summary()
    assert.deepEqual([rtt.n, frame.p50, stages.enc.n], [0, 0, 0], 'the report starts again with the new link')
    const kept = () => { const p = sess.summary().previous; return [p?.rtt.n, p?.frame.p50, p?.stages.enc.n, p?.previous] }
    assert.deepEqual(kept(), [1, 30, 1, undefined], 'and still tells about the one before, copied a moment after the drop')
    sess.reconnectNow(true) // an attempt that never got through has nothing to tell
    assert.deepEqual(kept(), [1, 30, 1, undefined])

    sess.close()
  } finally {
    globalThis.WebSocket = prevWS
    if (prevVD === undefined) delete globalThis.VideoDecoder; else globalThis.VideoDecoder = prevVD
    globalThis.fetch = prevFetch
    if (prevWin === undefined) delete globalThis.window; else globalThis.window = prevWin
  }
})

test('the PC sound starts again when the page comes back: iOS stops it for a call or a locked screen', () => {
  const sess = new RemoteSession({ getContext: () => ({}) }, {}, 'medium')
  let resumed = 0
  sess.sound = { resume: async () => { resumed++ } }
  sess.ws = { readyState: 1 } // the connection held
  sess.lastRx = performance.now()
  globalThis.WebSocket ??= { OPEN: 1, CONNECTING: 0 }
  sess.reconnectNow()
  assert.equal(resumed, 0) // turned off by the user
  sess.audio = true
  sess.reconnectNow()
  assert.equal(resumed, 1)
})

test('the PC sound starts inside the tap, is heard with the iPhone in silent mode and leaves the microphone free', async () => {
  const ios = { type: 'auto' }, asked = [], prev = [globalThis.AudioContext, globalThis.AudioWorkletNode, globalThis.Audio, globalThis.document]
  Object.defineProperty(navigator, 'audioSession', { value: ios, configurable: true })
  let silence, seen
  globalThis.document = { hidden: false, addEventListener: (_, f) => { seen = f } }
  globalThis.Audio = class { paused = true; constructor() { silence = this }; play() { asked.push('silence'); this.paused = false; return Promise.resolve() }; pause() { this.paused = true } }
  globalThis.AudioContext = class {
    state = 'suspended'
    audioWorklet = { addModule: async () => { asked.push('module') } }
    resume() { asked.push('resume'); this.state = 'running'; return Promise.resolve() }
    suspend() { this.state = 'suspended'; return Promise.resolve() }
    close() { return Promise.resolve() }
    createGain() { return { connect: x => x, gain: {} } }
  }
  globalThis.AudioWorkletNode = class { port = { postMessage() {} }; connect(x) { return x } }
  try {
    const starting = PcSound.start()
    assert.ok(asked.includes('resume'), 'after a wait iOS no longer counts it as a tap, and never starts')
    assert.ok(asked.includes('silence') && silence.loop, 'only a media element takes the page out of silent mode on every iOS')
    const s = await starting
    assert.equal(ios.type, 'playback')
    microphone('phone', true) // iOS does not give the microphone to a page that only plays
    microphone('call', true)
    microphone('call', false)
    assert.equal(ios.type, 'auto')
    assert.equal(silence.paused, true)
    microphone('phone', false)
    assert.equal(ios.type, 'playback')
    assert.equal(silence.paused, false)
    document.hidden = true; seen()
    assert.equal(silence.paused, true) // it must not keep the page awake in a locked phone
    document.hidden = false; seen()
    assert.equal(silence.paused, false)
    s.message(Uint8Array.of(4, 0x80, 0xbb, 0, 0, 2, 0, 0, 0, 0).buffer) // one PCM sample at 48 kHz
    s.message(Uint8Array.of(3, 0).buffer) // not sound
    assert.deepEqual(s.info, { state: 'running', got: 1, played: 1 })
    await s.suspend()
    assert.equal(ios.type, 'auto') // the phone's own music may go on
    await s.resume()
    assert.equal(ios.type, 'playback')
    s.close()
    assert.equal(ios.type, 'auto')
    assert.equal(silence.paused, true)
  } finally {
    ;[globalThis.AudioContext, globalThis.AudioWorkletNode, globalThis.Audio, globalThis.document] = prev
    delete navigator.audioSession
  }
})

test('the report says where the PC sound stops', () => {
  const sess = new RemoteSession({ getContext: () => ({}) }, {}, 'medium')
  assert.equal(sess.summary().sound, 'off')
  sess.audio = true
  assert.equal(sess.summary().sound, 'starting') // iOS has not let it start
  sess.sound = { info: { state: 'running', got: 50, played: 50 } }
  assert.deepEqual(sess.summary().sound, { state: 'running', got: 50, played: 50 })
})

test('RemoteSession summary keeps p50/p95 of every stage, without the seconds that had no frame', () => {
  const sess = new RemoteSession({ getContext: () => ({}) }, { net: () => {} }, 'medium')
  for (const [cap, enc, held] of [[0.4, 3.2, 0], [0.6, 3.6, 0], [0, 0, 0], [2.5, 9.1, 40]])
    sess.onText(JSON.stringify({ t: 'net', rtt: 50, kbps: 8000, cap, enc, held }))
  const { stages } = sess.summary()
  assert.deepEqual(stages.cap, { p50: 0.6, p95: 2.5, n: 3 })
  assert.deepEqual(stages.enc, { p50: 3.6, p95: 9.1, n: 3 })
  assert.deepEqual(stages.held, { p50: 0, p95: 40, n: 4 })
  assert.deepEqual(stages.dec, { p50: 0, p95: 0, n: 0 })
})

test('automatic keeps WebRTC when the whole path gets slower (Wi-Fi → 4G) and leaves it when only WebRTC is slow', () => {
  const prev = { window: globalThis.window, pc: globalThis.RTCPeerConnection }
  globalThis.window = { setInterval: () => 0, setTimeout: () => 0 }
  globalThis.RTCPeerConnection = class {
    createDataChannel() { return { readyState: 'open', send() {}, close() {} } }
    createOffer() { return new Promise(() => {}) }
    close() {}
  }
  store.set('rd.transport', 'ws') // a choice of the versions before 1.6: no longer there
  try {
    const sess = new RemoteSession({ getContext: () => ({}) }, { ping: () => {} }, 'medium')
    sess.startRtc()
    // one heartbeat a second on the WebSocket, two on WebRTC
    const run = (seconds, ws, rtc) => {
      for (let i = 0; i < seconds && sess.rtc; i++) {
        sess.onText(JSON.stringify({ t: 'pong', ts: performance.now() - ws }))
        for (let k = 0; k < 2; k++) sess.rtc?.onpong(rtc)
      }
      return !!sess.rtc
    }
    assert.ok(run(30, 6, 6), 'Wi-Fi')
    assert.ok(run(30, 90, 90), 'the path went from 6 to 90 ms on both links')
    assert.ok(run(30, 6, 6), 'and back')
    assert.ok(!run(30, 6, 300), 'only WebRTC is slow')
    assert.match(sess.rtcEnd, /slower than the WebSocket/)
  } finally {
    globalThis.window = prev.window
    globalThis.RTCPeerConnection = prev.pc
    store.delete('rd.transport')
  }
})
