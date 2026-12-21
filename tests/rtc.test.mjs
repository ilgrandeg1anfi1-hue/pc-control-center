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
