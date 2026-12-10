// Remote desktop client: binary WebSocket → WebCodecs H.264 → canvas, cursor overlay, Opus (or PCM) audio, clipboard, input messages.
export type Quality = 'low' | 'medium' | 'high'
export type State = 'connecting' | 'live' | 'closed' | 'kicked' | 'unsupported'
export const qualities: Record<Quality, { label: string; maxW: number; maxH: number; fps: number; kbps: number }> = {
  low: { label: 'Risparmio', maxW: 1280, maxH: 720, fps: 30, kbps: 2000 },
  medium: { label: 'Bilanciata', maxW: 1920, maxH: 1080, fps: 30, kbps: 5000 },
  high: { label: 'Alta', maxW: 3840, maxH: 2160, fps: 60, kbps: 14000 },
}

export type Info = { w: number; h: number; srcW: number; srcH: number; desktop: string; encoder: string; hardware: boolean; fps: number; kbps: number; monitor: number; monitors: number }
/** Once a second from the PC: frame round trip, target bitrate, capture delay and encode time (ms), % of time the capture waited for this viewer. */
export type Net = { rtt: number; kbps: number; cap: number; enc: number; held: number }
export type Cursor = { x: number; y: number; visible: boolean }
export type Callbacks = {
  state: (s: State, detail?: string) => void
  net: (n: Net) => void
  /** Round trip of a tiny heartbeat, ms: the input delay, measured even when the screen is still. */
  ping: (ms: number) => void
  clip: (text: string) => void
  info: (i: Info) => void
  cursorShape: (img: ImageBitmap, hotX: number, hotY: number) => void
  cursorPos: (c: Cursor) => void
  /** Painted frames, received kbit/s, average decode time (ms) and the codec, every second. */
  stats: (s: { fps: number; kbps: number; dec: number; codec: string }) => void
  error: (message: string) => void
}

const hex = (b: number) => b.toString(16).padStart(2, '0')

// Opus needs WebCodecs AudioDecoder (Chrome, Edge, recent Safari); otherwise the PC sends plain PCM
const opusConfig = { codec: 'opus', sampleRate: 48000, numberOfChannels: 2 }
const opusSupported: Promise<boolean> = typeof AudioDecoder === 'undefined'
  ? Promise.resolve(false)
  : AudioDecoder.isConfigSupported(opusConfig).then(r => !!r.supported, () => false)

function nal(u8: Uint8Array, type: number) {
  for (let i = 0; i + 4 < u8.length; i++)
    if (u8[i] === 0 && u8[i + 1] === 0 && u8[i + 2] === 1 && (u8[i + 3] & 0x1f) === type) return i + 3
  return -1
}

export class RemoteSession {
  private ws: WebSocket | null = null
  private dec: VideoDecoder | null = null
  private g: CanvasRenderingContext2D
  private painted = 0
  private bytes = 0
  private statTimer = 0
  private retry = 0
  private closed = false
  private audioCtx: AudioContext | null = null
  private audioNode: AudioWorkletNode | null = null
  private audioDec: AudioDecoder | null = null
  private audioTs = 0
  private opus = false
  private lastRx = 0
  private beat = 0
  private retryTimer = 0
  private decoding = new Map<number, number>() // chunk timestamp → when it went to the decoder
  private decSum = 0
  private codec = ''
  /** Reconnect attempts since the link was last live (shown to the user). */
  attempt = 0
  quality: Quality
  audio = false
  monitor = +(localStorage.getItem('rd.monitor') ?? '0') || 0

  constructor(private canvas: HTMLCanvasElement, private cb: Callbacks, quality: Quality) {
    this.g = canvas.getContext('2d', { alpha: false })!
    this.quality = quality
  }

  connect() {
    if (typeof VideoDecoder === 'undefined') { this.cb.state('unsupported', 'Questo browser non supporta WebCodecs: usa Safari 16.4+, Chrome o Edge aggiornati.'); return }
    this.closed = false
    clearTimeout(this.retryTimer)
    this.cb.state('connecting')
    const ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws/d/stream')
    ws.binaryType = 'arraybuffer'
    this.ws = ws
    ws.onopen = async () => { this.lastRx = performance.now(); this.opus = await opusSupported; this.sendConfig() }
    ws.onmessage = e => { this.lastRx = performance.now(); typeof e.data === 'string' ? this.onText(e.data) : this.onBinary(e.data) }
    ws.onclose = () => { if (this.ws === ws) this.lost() }
    // heartbeat every second; 6 s of silence means the link is dead even if the socket still looks open (Wi-Fi ↔ 4G, tunnel, sleep).
    // Checked every second, not every 2: the loss was noticed 6-8 s after it happened, now 6-7 s. The PC ends a session silent for 15 s
    clearInterval(this.beat)
    this.beat = window.setInterval(() => {
      if (this.ws !== ws || ws.readyState !== WebSocket.OPEN) return
      if (performance.now() - this.lastRx > 6000) { this.drop(); return }
      this.send({ t: 'ping', ts: performance.now() })
    }, 1000)
    clearInterval(this.statTimer)
    let last = performance.now()
    this.statTimer = window.setInterval(() => {
      const now = performance.now(), s = (now - last) / 1000
      last = now
      this.cb.stats({ fps: Math.round(this.painted / s), kbps: Math.round((this.bytes * 8) / 1000 / s), dec: this.painted ? Math.round((this.decSum / this.painted) * 10) / 10 : 0, codec: this.codec })
      this.painted = this.bytes = this.decSum = 0
    }, 1000)
  }

  /** Link gone: retry with backoff (0.5 s … 5 s). */
  private lost() {
    this.resetDecoder()
    this.ws = null
    clearInterval(this.beat)
    if (this.closed) return
    this.attempt++
    this.cb.state('closed')
    clearTimeout(this.retryTimer)
    // a background tab's timers run once a minute after 5 min, too rarely for the PC's silence limit: coming back
    // to the page reconnects (Desktop.svelte), instead of a stream restarted over and over for a page nobody sees
    if (document.hidden) return
    this.retryTimer = window.setTimeout(() => !this.closed && this.connect(), Math.min(5000, 500 * 2 ** this.retry++))
  }

  /** Abandons a socket that went silent: waiting for its close handshake could take minutes on a dead network. */
  private drop() {
    const ws = this.ws
    if (!ws) return
    ws.onclose = ws.onmessage = null
    try { ws.close() } catch { /* already closing */ }
    this.lost()
  }

  /** Back in the foreground or back online: try now instead of waiting for the backoff. */
  reconnectNow() {
    if (this.closed) return
    if (this.ws?.readyState === WebSocket.OPEN) { if (performance.now() - this.lastRx > 3000) this.drop(); else return }
    if (this.ws?.readyState === WebSocket.CONNECTING) return
    this.retry = 0
    this.connect()
  }

  close() {
    this.closed = true
    clearInterval(this.statTimer)
    clearInterval(this.beat)
    clearTimeout(this.retryTimer)
    this.ws?.close()
    this.resetDecoder()
    this.audioCtx?.close()
    this.audioCtx = null
    try { this.audioDec?.close() } catch { /* already closed */ }
    this.audioDec = null
  }

  send(o: object) { if (this.ws?.readyState === WebSocket.OPEN) this.ws.send(JSON.stringify(o)) }

  sendConfig() {
    const q = qualities[this.quality]
    this.send({ t: 'cfg', maxW: q.maxW, maxH: q.maxH, fps: q.fps, kbps: q.kbps, audio: this.audio, opus: this.opus, monitor: this.monitor })
  }

  setQuality(q: Quality) { this.quality = q; this.sendConfig() }
  setMonitor(i: number) { this.monitor = i; localStorage.setItem('rd.monitor', String(i)); this.sendConfig() }

  /** Puts text on the PC's clipboard. */
  sendClip(s: string) { this.send({ t: 'clip', s }) }

  /** Must be called from a user gesture (iOS). */
  async setAudio(on: boolean) {
    this.audio = on
    if (on && !this.audioCtx) {
      // kept only once it works: a failed start must not block the next attempt
      const ctx = new AudioContext({ latencyHint: 'interactive' })
      try {
        await ctx.audioWorklet.addModule('/pcm-player.js')
        this.audioNode = new AudioWorkletNode(ctx, 'pcm-player', { outputChannelCount: [2] })
        this.audioNode.connect(ctx.destination)
        this.audioCtx = ctx
      } catch (e) { this.audio = false; ctx.close().catch(() => {}); throw e }
    }
    if (this.audioCtx) on ? await this.audioCtx.resume() : await this.audioCtx.suspend()
    this.sendConfig()
  }

  private onText(s: string) {
    const m = JSON.parse(s)
    if (m.t === 'info') { this.retry = this.attempt = 0; this.cb.info(m); this.cb.state('live') }
    else if (m.t === 'pong') this.cb.ping(Math.round(performance.now() - m.ts))
    else if (m.t === 'net') this.cb.net(m)
    else if (m.t === 'clip') this.cb.clip(m.s)
    else if (m.t === 'kicked') { this.closed = true; this.cb.state('kicked', m.by === 'pc' ? 'pc' : '') }
    else if (m.t === 'error') this.cb.error(m.message)
  }

  private onBinary(buf: ArrayBuffer) {
    const u8 = new Uint8Array(buf), dv = new DataView(buf)
    switch (u8[0]) {
      case 1: return this.onVideo(u8[1] === 1, dv.getFloat64(2, true), new Uint8Array(buf, 10))
      case 2: {
        const w = dv.getUint16(1, true), h = dv.getUint16(3, true)
        const img = new ImageData(new Uint8ClampedArray(buf, 9, w * h * 4), w, h)
        createImageBitmap(img).then(b => this.cb.cursorShape(b, dv.getUint16(5, true), dv.getUint16(7, true))).catch(() => {})
        return
      }
      case 3: return this.cb.cursorPos({ visible: u8[1] === 1, x: dv.getFloat32(2, true), y: dv.getFloat32(6, true) })
      case 4: {
        if (!this.audioNode) return
        const rate = dv.getUint32(1, true)
        const pcm = new Int16Array(buf.slice(6))
        this.audioNode.port.postMessage({ pcm, rate }, [pcm.buffer])
        return
      }
      case 6: return this.onOpus(new Uint8Array(buf, 1))
    }
  }

  private onOpus(data: Uint8Array) {
    const node = this.audioNode
    if (!node) return
    if (!this.audioDec) {
      this.audioDec = new AudioDecoder({
        output: a => {
          // planar float → interleaved stereo for the player worklet
          const n = a.numberOfFrames, l = new Float32Array(n), r = new Float32Array(n)
          a.copyTo(l, { planeIndex: 0, format: 'f32-planar' })
          a.copyTo(r, { planeIndex: Math.min(1, a.numberOfChannels - 1), format: 'f32-planar' })
          a.close()
          const pcm = new Float32Array(n * 2)
          for (let i = 0; i < n; i++) { pcm[i * 2] = l[i]; pcm[i * 2 + 1] = r[i] }
          node.port.postMessage({ pcm, rate: 48000 }, [pcm.buffer])
        },
        error: () => { this.audioDec = null },
      })
      this.audioDec.configure(opusConfig)
    }
    this.audioDec.decode(new EncodedAudioChunk({ type: 'key', timestamp: this.audioTs, data }))
    this.audioTs += 20000
  }

  private onVideo(key: boolean, ts: number, data: Uint8Array) {
    this.bytes += data.length
    if (!this.dec) {
      const sps = nal(data, 7)
      if (!key || sps < 0) return // wait for the next keyframe (requested on reset)
      const codec = this.codec = 'avc1.' + hex(data[sps + 1]) + hex(data[sps + 2]) + hex(data[sps + 3])
      this.dec = new VideoDecoder({
        output: f => {
          if (this.canvas.width !== f.displayWidth || this.canvas.height !== f.displayHeight) {
            this.canvas.width = f.displayWidth
            this.canvas.height = f.displayHeight
          }
          this.g.drawImage(f, 0, 0)
          const t = f.timestamp / 1000, sent = this.decoding.get(f.timestamp)
          if (sent !== undefined) { this.decSum += performance.now() - sent; this.decoding.delete(f.timestamp) }
          f.close()
          this.painted++
          this.send({ t: 'ack', ts: t + 0.001 })
        },
        error: e => { console.warn('decoder', e); this.resetDecoder(); this.send({ t: 'key' }) },
      })
      // no hardwareAcceleration: Chromium reads 'prefer-hardware' as "hardware only" and, without a hardware decoder for this
      // stream, every keyframe failed again (black screen). The default still picks the hardware decoder when there is one
      this.dec.configure({ codec, optimizeForLatency: true })
    }
    const stamp = Math.round(ts * 1000)
    if (this.decoding.size > 64) this.decoding.clear() // frames the decoder dropped never come back
    this.decoding.set(stamp, performance.now())
    try { this.dec.decode(new EncodedVideoChunk({ type: key ? 'key' : 'delta', timestamp: stamp, data })) }
    catch { this.resetDecoder(); this.send({ t: 'key' }) }
  }

  private resetDecoder() {
    try { this.dec?.close() } catch { /* already closed */ }
    this.dec = null
  }
}
