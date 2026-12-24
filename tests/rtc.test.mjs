import './ts-loader.mjs'
import assert from 'node:assert/strict'
import test from 'node:test'

const timers = []
globalThis.window ??= {
  setInterval: (fn, ms) => { const id = timers.length + 1; timers.push({ id, fn, ms }); return id },
  clearInterval: () => {},
}

class MockDataChannel {
  constructor(label, opts) {
    this.label = label
    this.id = opts.id
    this.readyState = 'connecting'
    this.binaryType = 'blob'
    this.sent = []
    this.onmessage = null
    this.onopen = null
    this.onclose = null
  }
  send(data) {
    if (this.readyState !== 'open') throw new Error('not open')
    this.sent.push(data)
  }
  close() {
    this.readyState = 'closed'
  }
}

class MockPeerConnection {
  constructor() {
    this.connectionState = 'new'
    this.channels = []
    this.localDescription = null
    this.remoteDescription = null
  }
  createDataChannel(label, opts) {
    const c = new MockDataChannel(label, opts)
    this.channels.push(c)
    return c
  }
  async createOffer() { return { type: 'offer', sdp: 'v=0\r\nmock-offer' } }
  async setLocalDescription(desc) { this.localDescription = desc }
  async setRemoteDescription(desc) { this.remoteDescription = desc }
  async getStats() {
    return new Map([
      ['pair-1', { type: 'candidate-pair', selected: true, currentRoundTripTime: 0.012, localCandidateId: 'loc-1', bytesSent: 1234, bytesReceived: 5678 }],
      ['loc-1', { candidateType: 'host', networkType: 'ethernet' }],
    ])
  }
  close() { this.connectionState = 'closed' }
}

globalThis.RTCPeerConnection = MockPeerConnection

const { RtcLink } = await import('../web/src/lib/rtc.ts')

test('RtcLink creates 4 negotiated channels and emits SDP offer', async () => {
  let offered = ''
  const link = new RtcLink(sdp => { offered = sdp })
  await new Promise(r => setTimeout(r, 10))
  assert.ok(offered.includes('mock-offer'))
  assert.equal(link.send(0, 'ping'), false)
  const stats = await link.stats()
  assert.equal(stats.pairRtt, 12)
  assert.equal(stats.local, 'host/ethernet')
  assert.equal(stats.sent, 1234)
  link.close('done')
})

test('RtcLink tracks move-channel probe loss and close reason', async () => {
  let closeReason = ''
  const link = new RtcLink(() => {})
  link.onclose = why => { closeReason = why }
  await new Promise(r => setTimeout(r, 10))
  assert.equal(link.loss(), 0)
  link.close('slow')
  assert.equal(closeReason, 'slow')
})

function makeV2Chunk(frameID, idx, total, payload) {
  const buf = new ArrayBuffer(7 + payload.length)
  const dv = new DataView(buf)
  const u8 = new Uint8Array(buf)
  dv.setUint8(0, 0x80 | (idx === total - 1 ? 1 : 0))
  dv.setUint16(1, frameID, true)
  dv.setUint16(3, idx, true)
  dv.setUint16(5, total, true)
  u8.set(payload, 7)
  return buf
}

const KEY = [1, 1], DELTA = [1, 0] // how a video message starts
const wait = ms => new Promise(r => setTimeout(r, ms))
function videoLink() {
  const link = new RtcLink(() => {})
  const got = { frames: [], drops: 0 }
  link.onmessage = (ch, data) => { if (ch === 2) got.frames.push([...new Uint8Array(data)]) }
  link.onvideoDrop = () => { got.drops++ }
  return [link, got, (id, idx, total, payload) => link['receive'](2, makeV2Chunk(id, idx, total, new Uint8Array(payload)))]
}

test('RtcLink puts the pieces of a frame back in order', async () => {
  const [link, got, chunk] = videoLink()
  chunk(1, 1, 2, [30, 40])
  chunk(1, 0, 2, [...KEY, 20])
  assert.deepEqual(got.frames, [[...KEY, 20, 30, 40]])
  link.close('done')
})

test('RtcLink waits for a frame overtaken by the next one instead of asking for a keyframe', async () => {
  const [link, got, chunk] = videoLink()
  chunk(1, 0, 2, [...KEY, 1]) // its second half was lost and is on its way again
  chunk(2, 0, 1, [...DELTA, 2])
  chunk(3, 0, 1, [...DELTA, 3])
  assert.equal(got.frames.length, 0)
  chunk(1, 1, 2, [9])
  assert.deepEqual(got.frames, [[...KEY, 1, 9], [...DELTA, 2], [...DELTA, 3]])
  await wait(150)
  assert.equal(got.drops, 0)
  link.close('done')
})

test('RtcLink gives up a lost frame, then shows nothing until a keyframe', async () => {
  const [link, got, chunk] = videoLink()
  chunk(1, 0, 1, [...KEY, 1])
  chunk(3, 0, 1, [...DELTA, 3]) // 2 is lost, and no later frame comes to tell
  await wait(150)
  assert.equal(got.drops, 1)
  chunk(4, 0, 1, [...DELTA, 4])
  assert.equal(got.frames.length, 1)
  chunk(6, 0, 1, [...KEY, 6])
  chunk(5, 0, 1, [...DELTA, 5]) // late: older than the keyframe
  chunk(7, 0, 1, [...DELTA, 7])
  assert.deepEqual(got.frames.map(f => f[2]), [1, 6, 7])
  link.close('done')
})

test('RtcLink keeps what overtakes the keyframe it asked for: one keyframe is enough', async () => {
  const [link, got, chunk] = videoLink()
  chunk(1, 0, 1, [...KEY, 1])
  chunk(3, 0, 1, [...DELTA, 3]) // 2 is lost
  await wait(150)
  assert.equal(got.drops, 1)
  chunk(4, 0, 2, [...KEY, 4]) // the keyframe is large: a piece of it is lost too, and the small frames after it are complete first
  chunk(5, 0, 1, [...DELTA, 5])
  chunk(6, 0, 1, [...DELTA, 6])
  chunk(4, 1, 2, [9])
  assert.deepEqual(got.frames.map(f => f[2]), [1, 4, 5, 6])
  await wait(150)
  assert.equal(got.drops, 1)
  link.close('done')
})

test('RtcLink does not ask for a second keyframe while the first is still coming in', async () => {
  const [link, got, chunk] = videoLink()
  chunk(1, 0, 1, [...KEY, 1])
  chunk(3, 0, 1, [...DELTA, 3])
  await wait(150)
  assert.equal(got.drops, 1)
  chunk(4, 0, 3, [...KEY, 4]) // 500 KB at 1 Mbit/s: seconds
  link['askedAt'] -= 1100
  chunk(4, 1, 3, [9])
  link['tick']()
  assert.equal(got.drops, 1)
  link['askedAt'] -= 1100 // nothing more of it for a second
  link['tick']()
  assert.equal(got.drops, 2)
  link.close('done')
})

test('RtcLink goes on from a frame it had given up, when that arrives before the keyframe', async () => {
  const [link, got, chunk] = videoLink()
  chunk(1, 0, 1, [...KEY, 1])
  chunk(3, 0, 1, [...DELTA, 3])
  await wait(150)
  assert.equal(got.drops, 1)
  chunk(2, 0, 1, [...DELTA, 2])
  assert.deepEqual(got.frames.map(f => f[2]), [1, 2, 3])
  link.close('done')
})

test('RtcLink waits for a lost frame as long as the path takes to send it again', async () => {
  const [link, got, chunk] = videoLink()
  link['rttAvg'] = 250 // far away, on a mobile network: found missing and sent again, it takes more than 300 ms
  chunk(1, 0, 1, [...KEY, 1])
  chunk(3, 0, 1, [...DELTA, 3])
  await wait(400)
  assert.equal(got.drops, 0)
  await wait(250)
  assert.equal(got.drops, 1)
  link.close('done')
})

test('RtcLink follows the frame numbers past 65535', async () => {
  const [link, got, chunk] = videoLink()
  link['nextFrame'] = 65535
  chunk(65535, 0, 1, [...KEY, 1])
  chunk(0, 0, 1, [...DELTA, 2])
  chunk(1, 0, 1, [...DELTA, 3])
  assert.equal(got.frames.length, 3)
  link.close('done')
})
