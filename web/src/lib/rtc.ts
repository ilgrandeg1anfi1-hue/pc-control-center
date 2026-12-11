// WebRTC data channels to the PC, alongside the WebSocket that stays the session (docs/internal/LINK-SPEC.md).
// 0 ctl: JSON both ways, cursor shape · 1 move: unreliable pointer moves and probes · 2 video: chunked frames · 3 audio
export type RtcStats = { pairRtt: number; local: string; sent: number; recv: number }

export class RtcLink {
  /** ctl is open: input and JSON may go this way. */
  open = false
  /** Offer → ctl open, ms (0 until open). */
  openMs = 0
  openedAt = 0
  onopen = () => {}
  onmessage: (chan: number, data: string | ArrayBuffer) => void = () => {}
  onpong: (ms: number) => void = () => {}
  onclose: (why: string) => void = () => {}
  private pc = new RTCPeerConnection({ iceServers: [] })
  private ch: RTCDataChannel[]
  private parts: Uint8Array[] = [] // video message being reassembled
  private t0 = performance.now()
  private timer = 0
  private probeTimer = 0
  private waitSince = 0 // first ctl ping still without a pong
  private probeN = 0
  private probes = new Uint8Array(64) // echo seen, by probe number % 64
  private done = false

  constructor(signal: (sdp: string) => void) {
    const opts: RTCDataChannelInit[] = [{ id: 0 }, { id: 1, ordered: false, maxRetransmits: 0 }, { id: 2 }, { id: 3, ordered: false, maxRetransmits: 0 }]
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
  send(chan: number, data: string | ArrayBuffer) {
    const c = this.ch[chan]
    if (c.readyState !== 'open') return false
    try { c.send(data as string); return true } catch { return false }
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
    for (const c of this.ch) { c.onmessage = c.onclose = c.onopen = null; try { c.close() } catch { /* already closed */ } }
    this.pc.onconnectionstatechange = null
    try { this.pc.close() } catch { /* already closed */ }
    this.parts = []
    try { this.onclose(why) } catch (err) { console.warn('rtc', err) }
  }

  private tick() {
    const now = performance.now()
    if (!this.open) { if (now - this.t0 > 10000) this.close('timeout'); return }
    // timed from the first unanswered ping, not from the last pong: a throttled background tab sends them seconds apart
    if (this.waitSince && now - this.waitSince > 1500) { this.close('timeout'); return }
    if (!this.waitSince) this.waitSince = now
    this.send(0, JSON.stringify({ t: 'ping', ts: now }))
  }

  private probe() {
    const n = ++this.probeN
    this.probes[n % 64] = 0
    this.send(1, JSON.stringify({ t: 'probe', n }))
  }

  private receive(chan: number, data: string | ArrayBuffer) {
    if (chan === 2) {
      if (typeof data === 'string') return
      const u8 = new Uint8Array(data)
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
      if (m.t === 'pong') { this.waitSince = 0; this.onpong(Math.round(performance.now() - m.ts)); return }
      if (m.t === 'probe') { if (m.n > this.probeN - 64) this.probes[m.n % 64] = 1; return }
    }
    this.onmessage(chan, data)
  }
}
