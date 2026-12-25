// WebRTC data channels to the PC, alongside the WebSocket that stays the session (docs/internal/LINK-SPEC.md).
// 0 ctl: JSON both ways, cursor shape · 1 move: unreliable pointer moves and probes · 2 video: unordered partial-reliability chunked frames · 3 audio
export type RtcStats = { pairRtt: number; local: string; sent: number; recv: number }

const VIDEO_HEADER_LEN = 7
const VIDEO_MAX_PENDING_FRAMES = 64 // those behind a lost one, then the keyframe asked for and those behind it: the PC stops at 16 unanswered

interface PendingFrame {
  total: number
  received: number
  parts: (Uint8Array | null)[]
}
const isKey = (f: PendingFrame) => f.parts[0]?.[0] === 1 && f.parts[0][1] === 1

export class RtcLink {
  /** ctl is open: input and JSON may go this way. */
  open = false
  /** Offer → ctl open, ms (0 until open). */
  openMs = 0
  openedAt = 0
  onopen = () => {}
  onmessage: (chan: number, data: string | ArrayBuffer) => void = () => {}
  onpong: (ms: number) => void = () => {}
  onvideoDrop: () => void = () => {}
  onclose: (why: string) => void = () => {}
  private pc = new RTCPeerConnection({ iceServers: [] })
  private ch: RTCDataChannel[]
  private parts: Uint8Array[] = [] // legacy v1 video message being reassembled
  private frames = new Map<number, PendingFrame>() // v2 frame-indexed unordered reassembly
  private nextFrame = 1 // the PC numbers the frames of each link from 1
  private gapAt = 0 // since when the next frame is missing
  private broken = false // it was given up, and a keyframe asked for
  private askedAt = 0 // last keyframe request
  private gapTimer: ReturnType<typeof setTimeout> | undefined // the PC stops after a few frames without an answer: no later one would tell
  private t0 = performance.now()
  private timer = 0
  private probeTimer = 0
  private waitSince = 0 // first ctl ping still without a pong
  private rttAvg = 0
  private probeN = 0
  private probes = new Uint8Array(64) // echo seen, by probe number % 64
  private done = false

  constructor(signal: (sdp: string) => void) {
    const opts: RTCDataChannelInit[] = [
      { id: 0 },
      { id: 1, ordered: false, maxRetransmits: 0 },
      { id: 2, ordered: false, maxPacketLifeTime: 250 },
      { id: 3, ordered: false, maxRetransmits: 0 },
    ]
    this.ch = opts.map((o, i) => {
      const c = this.pc.createDataChannel(['ctl', 'move', 'video', 'audio'][i], { negotiated: true, ...o })
      c.binaryType = 'arraybuffer'
      c.onmessage = e => { try { this.receive(i, e.data) } catch (err) { console.warn('rtc', err) } }
      c.onclose = () => this.close('closed')
      return c
    })
    this.ch[0].onopen = () => {
      if (this.done) return
      this.open = true
      this.openedAt = performance.now()
      this.openMs = Math.round(this.openedAt - this.t0)
      this.probeTimer = window.setInterval(() => this.probe(), 250)
      try { this.onopen() } catch (err) { console.warn('rtc', err) }
    }
    this.pc.onconnectionstatechange = () => { if (/failed|closed|disconnected/.test(this.pc.connectionState)) this.close(this.pc.connectionState) }
    this.timer = window.setInterval(() => this.tick(), 500)
    this.pc.createOffer()
      .then(o => this.pc.setLocalDescription(o))
      .then(() => { if (!this.done) signal(this.pc.localDescription!.sdp) })
      .catch(() => this.close('offer'))
  }

  answer(sdp: string) { this.pc.setRemoteDescription({ type: 'answer', sdp }).catch(() => this.close('answer')) }

  /** false when it did not leave: channel closing, send buffer full, or over the PC's 64 KiB limit per message (a long text). */
  send(chan: number, data: string | ArrayBuffer | Uint8Array) {
    const c = this.ch[chan]
    if (c.readyState !== 'open') return false
    try { c.send(data as any); return true } catch { return false }
  }

  /** Queued outbound bytes on the given DataChannel (for SCTP bufferbloat protection). */
  bufferedAmount(chan: number): number {
    const c = this.ch[chan]
    return c ? c.bufferedAmount : 0
  }

  /** Loss % of the move channel over the last 40 probes, leaving out the last second (echoes still on the way). */
  loss() {
    const last = this.probeN - 4, first = Math.max(1, last - 39)
    if (last < first) return 0
    let lost = 0
    for (let n = first; n <= last; n++) if (!this.probes[n % 64]) lost++
    return Math.round((lost * 100) / (last - first + 1))
  }

  async stats(): Promise<RtcStats> {
    const r = await this.pc.getStats()
    let pair: any
    r.forEach(s => { if (s.type === 'transport' && s.selectedCandidatePairId) pair = r.get(s.selectedCandidatePairId) })
    if (!pair) r.forEach(s => { if (s.type === 'candidate-pair' && (s.selected || (s.nominated && s.state === 'succeeded'))) pair = s })
    const local = pair && r.get(pair.localCandidateId)
    return {
      pairRtt: pair?.currentRoundTripTime != null ? Math.round(pair.currentRoundTripTime * 1000) : 0,
      local: local ? [local.candidateType, local.networkType].filter(Boolean).join('/') : '',
      sent: pair?.bytesSent ?? 0, recv: pair?.bytesReceived ?? 0,
    }
  }

  close(why = 'closed') {
    if (this.done) return
    this.done = true
    this.open = false
    clearInterval(this.timer)
    clearInterval(this.probeTimer)
    clearTimeout(this.gapTimer)
    for (const c of this.ch) { c.onmessage = c.onclose = c.onopen = null; try { c.close() } catch { /* already closed */ } }
    this.pc.onconnectionstatechange = null
    try { this.pc.close() } catch { /* already closed */ }
    this.parts = []
    this.frames.clear()
    try { this.onclose(why) } catch (err) { console.warn('rtc', err) }
  }

  private tick() {
    const now = performance.now()
    this.checkGap(now)
    if (this.broken && now - this.askedAt >= 1000) { this.askedAt = now; this.onvideoDrop() } // nothing of the keyframe for a second
    if (!this.open) { if (now - this.t0 > 10000) this.close('timeout'); return }
    // Adaptive timeout: avoids falsely dropping healthy high-latency Tailscale Peer Relay / 4G sessions.
    const timeoutMs = this.rttAvg > 0 ? Math.max(2500, Math.min(8000, this.rttAvg * 4 + 1000)) : 3000
    if (this.waitSince && now - this.waitSince > timeoutMs) { this.close('timeout'); return }
    if (!this.waitSince) this.waitSince = now
    this.send(0, JSON.stringify({ t: 'ping', ts: now }))
  }

  private probe() {
    const n = ++this.probeN
    this.probes[n % 64] = 0
    this.send(1, JSON.stringify({ t: 'probe', n }))
  }

  private receiveVideoV2(u8: Uint8Array, dv: DataView) {
    if (u8.byteLength < VIDEO_HEADER_LEN) return
    const frameID = dv.getUint16(1, true)
    const idx = dv.getUint16(3, true)
    const total = dv.getUint16(5, true)
    if (total === 0 || idx >= total) return
    if (this.isOld(frameID)) return
    let entry = this.frames.get(frameID)
    if (!entry) {
      entry = { total, received: 0, parts: new Array(total).fill(null) }
      this.frames.set(frameID, entry)
      if (this.frames.size > VIDEO_MAX_PENDING_FRAMES) this.frames.delete(this.frames.keys().next().value!)
    }
    if (idx >= entry.total || entry.parts[idx] !== null) return
    entry.parts[idx] = u8.subarray(VIDEO_HEADER_LEN)
    if (frameID === this.nextFrame) this.gapAt = 0 // a big frame on a slow link is late, not lost
    if (this.broken && isKey(entry)) this.askedAt = performance.now() // 500 KB take seconds on a slow link: another one would only add to the queue
    if (++entry.received === entry.total) this.deliver(frameID, entry)
    this.checkGap(performance.now())
  }

  private isOld(id: number) { return ((id - this.nextFrame) & 0xffff) >= 32768 }

  /** A delta builds on the frame before it, so frames go to the decoder in order: one overtaken by the next (a lost packet sent
   *  again) is waited for. Only a keyframe may skip what is missing. A keyframe is large and gets overtaken more than any other: thrown away
   *  while waiting for it, the frames behind it were missed as soon as it came, and on a lossy network each keyframe asked for the next. */
  private deliver(id: number, entry: PendingFrame) {
    if (isKey(entry)) {
      this.nextFrame = id
      for (const old of [...this.frames.keys()]) if (this.isOld(old)) this.frames.delete(old)
    }
    for (let f = this.frames.get(this.nextFrame); f && f.received === f.total; f = this.frames.get(this.nextFrame)) {
      this.frames.delete(this.nextFrame)
      this.nextFrame = (this.nextFrame + 1) & 0xffff
      this.gapAt = 0
      this.broken = false
      this.emitFrame(f)
    }
  }

  /** The missing frame is taking too long: found missing and sent again it needs a round trip and a half, more when that is lost too. A keyframe
   *  is asked for, and whichever comes first carries on. */
  private checkGap(now: number) {
    if (this.broken || !this.frames.size) return
    this.gapAt ||= now
    const left = this.gapAt + Math.max(100, Math.min(800, this.rttAvg * 2 + 50)) - now
    if (left > 0) {
      this.gapTimer ??= setTimeout(() => { this.gapTimer = undefined; this.checkGap(performance.now()) }, left + 1)
      return
    }
    this.gapAt = 0
    this.broken = true
    this.askedAt = now
    this.onvideoDrop()
  }

  private emitFrame(f: PendingFrame) {
    const out = new Uint8Array(f.parts.reduce((n, p) => n + p!.length, 0))
    let off = 0
    for (const p of f.parts) { out.set(p!, off); off += p!.length }
    this.onmessage(2, out.buffer)
  }

  private receive(chan: number, data: string | ArrayBuffer) {
    if (chan === 2) {
      if (typeof data === 'string') return
      const u8 = new Uint8Array(data)
      if (u8.length === 0) return
      if (u8[0] & 0x80) {
        this.receiveVideoV2(u8, new DataView(data))
        return
      }
      // Legacy v1 [last][payload] fallback
      this.parts.push(u8.subarray(1))
      if (u8[0] !== 1) return
      const parts = this.parts
      this.parts = []
      if (parts.length === 1) { this.onmessage(2, data.slice(1)); return }
      const out = new Uint8Array(parts.reduce((t, p) => t + p.length, 0))
      let o = 0
      for (const p of parts) { out.set(p, o); o += p.length }
      this.onmessage(2, out.buffer)
      return
    }
    if (typeof data === 'string' && (chan === 0 || chan === 1)) {
      const m = JSON.parse(data)
      if (m.t === 'pong') {
        const rtt = Math.round(performance.now() - m.ts)
        this.rttAvg = this.rttAvg === 0 ? rtt : this.rttAvg * 0.8 + rtt * 0.2
        this.waitSince = 0
        this.onpong(rtt)
        return
      }
      if (m.t === 'probe') { if (m.n > this.probeN - 64) this.probes[m.n % 64] = 1; return }
    }
    this.onmessage(chan, data)
  }
}
