// Remote desktop client: binary WebSocket → WebCodecs H.264 → canvas, cursor overlay, Opus (or PCM) audio, clipboard, input messages.
// Over Tailscale the same messages also travel on WebRTC data channels (rtc.ts); the WebSocket stays open as session and fallback.
import { opusSupported, PcSound } from './audio'
import { RtcLink, type RtcStats } from './rtc'
import { isSeqNewer } from './remote-control/protocol'
import { t } from './i18n'

export type Quality = 'low' | 'medium' | 'high'
export type State = 'connecting' | 'live' | 'closed' | 'kicked' | 'unsupported'
export const qualities: Record<Quality, { label: string; maxW: number; maxH: number; fps: number; kbps: number }> = {
  low: { label: t('Saving'), maxW: 1280, maxH: 720, fps: 30, kbps: 2000 },
  medium: { label: t('Balanced'), maxW: 1920, maxH: 1080, fps: 30, kbps: 5000 },
  high: { label: t('High'), maxW: 3840, maxH: 2160, fps: 60, kbps: 14000 },
}

export type Info = { w: number; h: number; srcW: number; srcH: number; desktop: string; encoder: string; hardware: boolean; fps: number; kbps: number; monitor: number; monitors: number; extra: boolean }
/** Once a second from the PC: frame round trip, target bitrate, capture delay and encode time (ms), % of time the capture waited for this viewer. */
export type Net = { rtt: number; kbps: number; cap: number; enc: number; held: number; page: number }
/** Where the second screen really stands, seen from the PC's monitors. */
export type Side = 'right' | 'left' | 'above' | 'below'
export type Extra = { w: number; h: number; side: Side }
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
  /** Optional v1.5 host capabilities reported on session start. */
  caps?: (c: { binaryInput: boolean; nativeTouch: boolean; sas: boolean }) => void
  /** Optional v1.5 binary HOST_CURSOR_STATE (0x40) callback. */
  cursorState?: (u: number, v: number, visible: boolean, shape: number) => void
  /** Where one is writing on the PC (0..1 of its screen, y in the middle of the line, h its height), after a `typing` message. Without x: not known. */
  caret?: (c: { x?: number; y: number; h: number }) => void
  /** The other transport took over: the PC has released every key and button. */
  switched?: () => void
}

const slower = t('slower than the WebSocket') // why automatic left WebRTC, in the report

const hex = (b: number) => b.toString(16).padStart(2, '0')

/** Value at quantile q of a sample, ms (0 when empty). */
export function pct(a: number[], q: number) {
  if (!a.length) return 0
  const s = [...a].sort((x, y) => x - y)
  return Math.round(s[Math.min(s.length - 1, Math.floor(q * s.length))])
}
/** Mean change between consecutive samples: how much the delay wobbles. */
export const jitter = (a: number[]) => a.length < 2 ? 0 : Math.round(a.slice(1).reduce((t, x, i) => t + Math.abs(x - a[i]), 0) / (a.length - 1))
/** p50/p95 with one decimal: capture and encoding take a few ms. */
const stage = (a: number[]) => { const t = a.map(x => x * 10); return { p50: pct(t, 0.5) / 10, p95: pct(t, 0.95) / 10, n: a.length } }
const keep = (a: number[], x: number) => { a.push(x); if (a.length > 120) a.shift() } // the last ~2 minutes

/** What the link measured: heartbeat and full-frame round trips, missed heartbeats, open/first-frame/reconnect times (ms).
 *  rtt is the WebSocket's; rtc (null until WebRTC was first open) has its ctl heartbeat, move-channel loss %, ICE pair RTT and offer → open time. */
export type RtcSummary = { p50: number; p95: number; jitter: number; n: number; loss: number; openMs: number } & RtcStats
export type Stage = { p50: number; p95: number; n: number }
/** stages: capture, encoding, decoding (ms) and % of time held back by this viewer; samples are one-second averages. */
export type Summary = { stages: { cap: Stage; enc: Stage; dec: Stage; held: Stage }; sound: 'off' | 'starting' | PcSound['info']; transport: string; rtt: { p50: number; p95: number; jitter: number; n: number }; rtc: RtcSummary | null; rtcEnd: string; frame: { p50: number; p95: number }; lostPings: number; sentPings: number; open: number; first: number; reconnects: number[]; previous?: Summary }

function nal(u8: Uint8Array, type: number) {
  for (let i = 0; i + 6 < u8.length; i++)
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
  private sound: PcSound | null = null
  private opus = false
  private lastRx = 0
  private connectingSince = 0
  private beat = 0
  private retryTimer = 0
  private decoding = new Map<number, number>() // chunk timestamp → when it went to the decoder
  private decSum = 0
  private pendingFrame: VideoFrame | null = null // latest-frame mailbox: only newest frame waits for vsync
  private rafId = 0
  private codec = ''
  private rtts: number[] = []
  private frames: number[] = []
  private stages = { cap: [] as number[], enc: [] as number[], dec: [] as number[], held: [] as number[] }
  private pings = 0
  private pongs = 0
  private t0 = 0 // when this connection attempt started
  private lostAt = 0 // when the last live link was lost, until a frame is painted again
  private awaitFrame = false
  private timing = { open: 0, first: 0, reconnects: [] as number[] }
  private before: Summary | undefined // the link before this one: just after a drop the new one has nothing to tell yet
  private rtc: RtcLink | null = null
  private rtcTimer = 0
  private rtcRetry = 0
  private rtcRtts: number[] = []
  private rtcInfo: Omit<RtcSummary, 'p50' | 'p95' | 'jitter' | 'n'> | null = null
  private needKey = false // a transport switch: deltas are skipped until a keyframe
  private lastTs = -1 // last frame given to the decoder: an older one arriving late on the other transport is skipped
  private rtcEnd = '' // why the last WebRTC link ended, for the report
  private inputN = 0
  private cursorSeq = -1 // last pointer position shown: they come on the unordered channel
  private clipAt = -1e9
  private pasting = false
  private lastKeyReqAt = -1e9
  private moveTimer = 0
  private audioGen = 0
  /** Reconnect attempts since the link was last live (shown to the user). */
  attempt = 0
  quality: Quality
  audio = false
  monitor = +(localStorage.getItem('rd.monitor') ?? '0') || 0

  /** False: only a trackpad and a keyboard, the PC captures nothing for this device. */
  picture = true
  private fresh = false // the picture was asked for again: its stream starts the clock again

  /** This device as a second monitor of the PC, of this size and on this side; null = watch one of the PC's own. */
  extra: Extra | null = null

  constructor(private canvas: HTMLCanvasElement, private cb: Callbacks, quality: Quality) {
    this.g = canvas.getContext('2d', { alpha: false })!
    this.quality = quality
  }

  connect() {
    if (typeof VideoDecoder === 'undefined') { this.cb.state('unsupported', t('This browser does not support WebCodecs: use an up-to-date Safari 16.4+, Chrome or Edge.')); return }
    this.closed = false
    clearTimeout(this.retryTimer)
    this.cb.state('connecting')
    if (this.ws) {
      const old = this.ws
      old.onopen = old.onmessage = old.onclose = null
      try { old.close() } catch { /* already closing */ }
      this.ws = null
    }
    this.t0 = performance.now()
    this.awaitFrame = true
    this.stopRtc()
    this.cursorSeq = -1
    this.lastTs = -1 // a new session's stream starts its clock again
    this.needKey = false
    // the samples are of the link in use: with the ones from before a drop (Wi-Fi, then 4G) the report mixed two networks
    this.rtts = []; this.rtcRtts = []; this.frames = []; this.rtcInfo = null; this.rtcEnd = ''
    this.stages = { cap: [], enc: [], dec: [], held: [] }
    const ws = new WebSocket((location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws/d/stream')
    ws.binaryType = 'arraybuffer'
    this.ws = ws
    this.connectingSince = performance.now()
    ws.onopen = async () => {
      if (this.ws !== ws || this.closed) return
      this.connectingSince = 0
      if (!this.timing.open) this.timing.open = Math.round(performance.now() - this.t0)
      this.lastRx = performance.now()
      this.opus = await opusSupported
      if (this.ws !== ws || this.closed) return
      this.sendConfig()
    }
    ws.onmessage = e => {
      if (this.ws !== ws || this.closed) return
      this.lastRx = performance.now()
      typeof e.data === 'string' ? this.onText(e.data) : this.onBinary(e.data)
    }
    ws.onclose = () => { if (this.ws === ws) this.lost() }
    // heartbeat every second; 6 s of silence or 6 s stuck CONNECTING means the link is dead (Wi-Fi <-> 4G, tunnel, sleep).
    clearInterval(this.beat)
    this.beat = window.setInterval(() => {
      if (this.ws !== ws) return
      if (ws.readyState === WebSocket.CONNECTING) {
        if (this.connectingSince && performance.now() - this.connectingSince > 6000) this.drop()
        return
      }
      if (ws.readyState !== WebSocket.OPEN) return
      if (performance.now() - this.lastRx > 6000) { this.drop(); return }
      this.pings++
      this.wsSend({ t: 'ping', ts: performance.now() }) // always on the WebSocket: it is the session's watchdog
    }, 1000)
    clearInterval(this.statTimer)
    let last = performance.now()
    this.statTimer = window.setInterval(() => {
      const now = performance.now(), s = (now - last) / 1000
      last = now
      const rtc = this.rtc, ri = this.rtcInfo
      if (rtc?.open && ri) { ri.loss = rtc.loss(); rtc.stats().then(s => Object.assign(ri, s), () => {}) }
      const dec = this.painted ? Math.round((this.decSum / this.painted) * 10) / 10 : 0
      if (dec) keep(this.stages.dec, dec)
      this.cb.stats({ fps: Math.round(this.painted / s), kbps: Math.round((this.bytes * 8) / 1000 / s), dec, codec: this.codec })
      this.painted = this.bytes = this.decSum = 0
    }, 1000)
  }

  /** Link gone: retry with backoff (0.5 s … 5 s). */
  private lost() {
    if (!this.lostAt && !this.awaitFrame) this.lostAt = performance.now()
    this.resetDecoder()
    this.ws = null
    this.connectingSince = 0
    clearInterval(this.beat)
    clearInterval(this.statTimer)
    clearTimeout(this.moveTimer)
    if (this.rtts.length) this.before = { ...this.summary(), previous: undefined }
    this.stopRtc()
    if (this.closed) return
    this.attempt++
    this.cb.state('closed')
    clearTimeout(this.retryTimer)
    // a background tab's timers run once a minute after 5 min, too rarely for the PC's silence limit: coming back
    // to the page reconnects (Desktop.svelte), instead of a stream restarted over and over for a page nobody sees
    if (document.hidden) return
    const base = Math.min(5000, 500 * 2 ** this.retry++)
    const wait = Math.round(base * (0.8 + Math.random() * 0.4))
    this.retryTimer = window.setTimeout(() => !this.closed && this.connect(), wait)
  }

  /** Abandons a socket that went silent: waiting for its close handshake could take minutes on a dead network. */
  private drop() {
    const ws = this.ws
    if (!ws) return
    ws.onopen = ws.onclose = ws.onmessage = null
    try { ws.close() } catch { /* already closing */ }
    this.lost()
  }

  /** Nobody sees the page: leaves the PC until reconnectNow(). */
  suspend() {
    clearTimeout(this.retryTimer)
    this.drop()
  }

  /** Back in the foreground or back online: try now instead of waiting for the backoff. */
  reconnectNow(force = false) {
    if (this.closed) return
    if (this.audio) this.sound?.resume().catch(() => {}) // iOS stops it for a call or a locked screen
    if (this.ws?.readyState === WebSocket.OPEN) { if (performance.now() - this.lastRx > 3000) this.drop(); else return }
    else if (this.ws?.readyState === WebSocket.CONNECTING) {
      if (force || (this.connectingSince > 0 && performance.now() - this.connectingSince > 4000)) this.drop()
      else return
    }
    this.retry = 0
    this.connect()
  }

  close() {
    this.closed = true
    this.audioGen++
    clearInterval(this.statTimer)
    clearInterval(this.beat)
    clearTimeout(this.retryTimer)
    clearTimeout(this.moveTimer)
    this.wsSend({ t: 'bye' }) // left on purpose: the second screen goes at once, instead of waiting for a reconnection
    if (this.ws) {
      const ws = this.ws
      this.ws = null
      ws.onopen = ws.onmessage = ws.onclose = null
      try { ws.close() } catch { /* already closing */ }
    }
    this.stopRtc()
    this.resetDecoder()
    this.sound?.close()
    this.sound = null
  }

  summary(): Summary {
    return {
      transport: this.rtc?.open ? 'WebRTC (UDP)' : 'WebSocket (TCP)',
      rtt: { p50: pct(this.rtts, 0.5), p95: pct(this.rtts, 0.95), jitter: jitter(this.rtts), n: this.rtts.length },
      rtc: this.rtcInfo && { p50: pct(this.rtcRtts, 0.5), p95: pct(this.rtcRtts, 0.95), jitter: jitter(this.rtcRtts), n: this.rtcRtts.length, ...this.rtcInfo },
      rtcEnd: this.rtcEnd,
      frame: { p50: pct(this.frames, 0.5), p95: pct(this.frames, 0.95) },
      stages: { cap: stage(this.stages.cap), enc: stage(this.stages.enc), dec: stage(this.stages.dec), held: stage(this.stages.held) },
      sound: this.audio ? this.sound?.info ?? 'starting' : 'off', // still starting: the browser has not let it play
      // the last two may still be on their way back
      lostPings: Math.max(0, this.pings - this.pongs - 2), sentPings: this.pings, ...this.timing, previous: this.before,
    }
  }

  /** Sends a v1.5 binary input packet over WebRTC (chan 0 = reliable, chan 1 = fast) with WebSocket binary fallback. */
  sendBinary(reliable: boolean, data: Uint8Array): boolean {
    if (this.rtc?.open && !this.pasting) {
      if (this.rtc.send(reliable ? 0 : 1, data)) return true
    }
    if (this.ws && this.ws.readyState === WebSocket.OPEN) {
      try { this.ws.send(data as BufferSource); return true } catch { return false }
    }
    return false
  }

  /** Outbound buffered bytes on the unreliable fast input channel (WebRTC ch 1). */
  fastBufferedAmount(): number {
    return this.rtc?.open ? this.rtc.bufferedAmount(1) : 0
  }

  /** While WebRTC is open: pointer moves on the unreliable channel, the rest on ctl, the clipboard on the WebSocket (LINK-SPEC). */
  send(o: object) {
    const t = (o as { t?: string }).t
    if (t === 'm' || t === 'md' || t === 'b' || t === 'w' || t === 'k') o = { ...o, n: ++this.inputN } // the PC drops a move or a press older than one it already applied
    if (t === 'clip') this.clipAt = performance.now()
    // a paste: its Ctrl+V takes the same road as the text, or it could get there first and paste what was on the PC's clipboard before
    const ws = t === 'clip' || (t === 'k' && performance.now() - this.clipAt < 1000)
    const s = JSON.stringify(o)
    const isMove = t === 'm' || t === 'md'
    if (!ws && this.rtc?.open && (this.rtc.send(isMove ? 1 : 0, s) || isMove)) {
      // a last absolute move lost on UDP would leave the PC's pointer short: again on the reliable channel (same n: ignored if it did arrive)
      if (t === 'm') { clearTimeout(this.moveTimer); this.moveTimer = window.setTimeout(() => { if (this.rtc?.open) this.rtc.send(0, s) }, 120) }
    }
    else this.wsSend(o)
  }

  private wsSend(o: object) { if (this.ws?.readyState === WebSocket.OPEN) this.ws.send(JSON.stringify(o)) }

  /** After the session's first info: offer WebRTC over the WebSocket, and use it while it works and is not clearly slower. */
  private startRtc() {
    if (this.rtc || this.rtcTimer || typeof RTCPeerConnection === 'undefined') return
    let link: RtcLink
    try { link = new RtcLink(sdp => this.wsSend({ t: 'rtc-offer', sdp })) } catch { return }
    this.rtc = link
    link.onmessage = (_, d) => typeof d === 'string' ? this.onText(d) : this.onBinary(d)
    let slow = 0 // heartbeats in a row
    link.onpong = ms => {
      keep(this.rtcRtts, ms)
      this.cb.ping(ms)
      // both links' heartbeats are measured side by side. The margin leaves out noise: WebRTC's share the road with the video.
      // It has to last 10 s: 20 heartbeats are 10 s here and 20 s on the WebSocket, so a path that slows down (Wi-Fi → 4G) shows here first
      slow = this.rtts.length >= 5 && pct(this.rtcRtts.slice(-20), 0.5) > 1.5 * pct(this.rtts.slice(-20), 0.5) + 50 ? slow + 1 : 0
      if (slow >= 20) link.close(slower)
    }
    link.onopen = () => { this.rtcInfo = { loss: 0, openMs: link.openMs, pairRtt: 0, local: '', sent: 0, recv: 0 }; this.switched() }
    link.onvideoDrop = () => {
      const now = performance.now()
      if (now - this.lastKeyReqAt >= 400) {
        this.lastKeyReqAt = now
        this.send({ t: 'key' })
      }
    }
    link.onclose = why => {
      if (this.rtc !== link) return
      this.rtc = null
      this.rtcEnd = why
      this.wsSend({ t: 'rtc-close' }) // or the PC keeps sending the video to a dead link until it notices
      if (link.openedAt) { this.switched(); this.sendConfig() } // back on the WebSocket at once: it stayed open throughout. A setting or the screen's info may have died with the link
      if (link.openedAt && performance.now() - link.openedAt > 60000) this.rtcRetry = 0
      this.rtcTimer = window.setTimeout(() => { this.rtcTimer = 0; if (this.ws?.readyState === WebSocket.OPEN) this.startRtc() }, why === slower ? 300000 : [5000, 10000, 30000][Math.min(2, this.rtcRetry++)])
    }
  }

  private stopRtc() {
    clearTimeout(this.rtcTimer)
    this.rtcTimer = this.rtcRetry = 0
    const link = this.rtc
    this.rtc = null
    link?.close()
  }

  /** The other transport now carries the video: its first frames may be deltas of a picture never decoded here. */
  private switched() { this.needKey = true; this.send({ t: 'key' }); this.cb.switched?.() }

  sendConfig() {
    const q = qualities[this.quality]
    this.send({ t: 'cfg', maxW: q.maxW, maxH: q.maxH, fps: q.fps, kbps: q.kbps, audio: this.audio, opus: this.opus, monitor: this.monitor, extra: this.extra, video: this.picture })
  }

  setQuality(q: Quality) { this.quality = q; this.sendConfig() }
  setMonitor(i: number) { this.monitor = i; localStorage.setItem('rd.monitor', String(i)); this.sendConfig() }

  setPicture(on: boolean) { this.picture = this.fresh = on; this.sendConfig() }

  setExtra(x: Extra | null) {
    if (x?.w === this.extra?.w && x?.h === this.extra?.h && x?.side === this.extra?.side) return
    this.extra = x
    this.sendConfig()
  }

  /** Puts text on the PC's clipboard. */
  sendClip(s: string) { this.send({ t: 'clip', s }) }

  /** Text to the PC's clipboard, then its Ctrl+V on the same road (the WebSocket): on WebRTC it could get there first and paste the old text. */
  paste(s: string, ctrlV: () => void) {
    this.sendClip(s)
    setTimeout(() => { this.pasting = true; try { ctrlV() } finally { this.pasting = false } }, 150) // the PC sets its clipboard on another thread
  }

  /** Must be called from a user gesture (iOS). */
  async setAudio(on: boolean) {
    const gen = ++this.audioGen
    this.audio = on
    // kept only once it works: a failed start must not block the next attempt
    if (on && !this.sound) {
      try {
        const s = await PcSound.start()
        if (this.closed || this.audioGen !== gen) { s.close(); return }
        this.sound = s
      } catch (e) {
        if (this.audioGen === gen) this.audio = false
        throw e
      }
    }
    if (this.closed || this.audioGen !== gen) return
    if (this.sound) on ? await this.sound.resume() : await this.sound.suspend()
    if (this.closed || this.audioGen !== gen) return
    this.sendConfig()
  }

  private onText(s: string) {
    let m: any
    try { m = JSON.parse(s) } catch { return }
    if (m.t === 'info') {
      if (this.fresh && m.w) { this.fresh = false; this.lastTs = -1; this.needKey = true; this.send({ t: 'key' }) }
      this.retry = this.attempt = 0; this.cb.info(m); this.cb.state('live'); this.startRtc()
    }
    // WebSocket pongs only (rtc.ts takes the ones on ctl): shown while the WebSocket carries the input
    else if (m.t === 'pong') { const ms = Math.round(performance.now() - m.ts); this.pongs++; keep(this.rtts, ms); if (!this.rtc?.open) this.cb.ping(ms) }
    else if (m.t === 'rtc-answer') this.rtc?.answer(m.sdp)
    else if (m.t === 'rtc-error') this.rtc?.close(m.message)
    else if (m.t === 'net') {
      if (m.rtt) keep(this.frames, m.rtt)
      if (m.cap) keep(this.stages.cap, m.cap) // 0 = no frame in that second
      if (m.enc) keep(this.stages.enc, m.enc)
      keep(this.stages.held, m.held)
      this.cb.net(m)
    }
    else if (m.t === 'clip') this.cb.clip(m.s)
    else if (m.t === 'caret') this.cb.caret?.(m)
    else if (m.t === 'caps') this.cb.caps?.({ binaryInput: !!m.binaryInput, nativeTouch: !!m.nativeTouch, sas: !!m.sas })
    else if (m.t === 'kicked') { this.closed = true; this.cb.state('kicked', m.by ?? '') }
    else if (m.t === 'error' || m.t === 'extra-error') this.cb.error(m.message)
  }

  private onBinary(buf: ArrayBuffer) {
    const u8 = new Uint8Array(buf), dv = new DataView(buf)
    switch (u8[0]) {
      case 1: return this.onVideo(u8[1] === 1, dv.getFloat64(2, true), new Uint8Array(buf, 10))
      case 2: {
        if (u8.byteLength < 9) return
        const w = dv.getUint16(1, true), h = dv.getUint16(3, true)
        const need = 9 + w * h * 4
        if (w === 0 || h === 0 || u8.byteLength < need) return
        const img = new ImageData(new Uint8ClampedArray(u8.subarray(9, need)), w, h)
        createImageBitmap(img).then(b => {
          if (this.closed) { b.close(); return }
          this.cb.cursorShape(b, dv.getUint16(5, true), dv.getUint16(7, true))
        }).catch(() => {})
        return
      }
      case 3: return this.cb.cursorPos({ visible: u8[1] === 1, x: dv.getFloat32(2, true), y: dv.getFloat32(6, true) })
      case 0x40: {
        if (u8.byteLength < 10) return
        const seq = dv.getUint16(1, true)
        if (!isSeqNewer(seq, this.cursorSeq, this.cursorSeq >= 0)) return
        this.cursorSeq = seq
        const u = dv.getUint16(5, true) / 65535
        const v = dv.getUint16(7, true) / 65535
        this.cb.cursorState?.(u, v, u8[3] !== 0, u8[4])
        return
      }
      case 4: case 6: return this.sound?.message(buf)
    }
  }

  private onVideo(key: boolean, ts: number, data: Uint8Array) {
    this.bytes += data.length
    if (ts <= this.lastTs || (this.needKey && !key)) return
    this.needKey = false
    this.lastTs = ts
    if (!this.dec) {
      const sps = nal(data, 7)
      if (!key || sps < 0) return // wait for the next keyframe (requested on reset)
      const codec = this.codec = 'avc1.' + hex(data[sps + 1]) + hex(data[sps + 2]) + hex(data[sps + 3])
      try {
        this.dec = new VideoDecoder({
          output: f => {
            // Latest-frame mailbox: if a previous decoded frame hasn't been painted yet, drop it immediately
            // so the viewer always sees the freshest frame without piling up render latency.
            if (this.pendingFrame) { try { this.pendingFrame.close() } catch { /* already closed */ } }
            this.pendingFrame = f
            if (!this.rafId) this.rafId = requestAnimationFrame(() => this.flushFrame())
          },
          error: e => { console.warn('decoder', e); this.resetDecoder(); this.send({ t: 'key' }) },
        })
        // no hardwareAcceleration: Chromium reads 'prefer-hardware' as "hardware only" and, without a hardware decoder for this
        // stream, every keyframe failed again (black screen). The default still picks the hardware decoder when there is one
        this.dec.configure({ codec, optimizeForLatency: true })
      } catch { this.resetDecoder(); this.send({ t: 'key' }); return }
    }
    const stamp = Math.round(ts * 1000)
    if (this.decoding.size > 64) this.decoding.clear() // frames the decoder dropped never come back
    this.decoding.set(stamp, performance.now())
    try { this.dec.decode(new EncodedVideoChunk({ type: key ? 'key' : 'delta', timestamp: stamp, data })) }
    catch { this.resetDecoder(); this.send({ t: 'key' }) }
  }

  private flushFrame() {
    this.rafId = 0
    const f = this.pendingFrame
    if (!f) return
    this.pendingFrame = null
    if (this.canvas.width !== f.displayWidth || this.canvas.height !== f.displayHeight) {
      this.canvas.width = f.displayWidth
      this.canvas.height = f.displayHeight
    }
    this.g.drawImage(f, 0, 0)
    const t = f.timestamp / 1000, sent = this.decoding.get(f.timestamp)
    if (sent !== undefined) { this.decSum += performance.now() - sent; this.decoding.delete(f.timestamp) }
    f.close()
    if (this.awaitFrame) {
      this.awaitFrame = false
      const now = performance.now()
      if (this.lostAt) { keep(this.timing.reconnects, Math.round(now - this.lostAt)); this.lostAt = 0 }
      else if (!this.timing.first) this.timing.first = Math.round(now - this.t0)
    }
    this.painted++
    const loss = this.rtc?.open ? this.rtc.loss() : 0
    this.send(loss > 0 ? { t: 'ack', ts: t + 0.001, loss } : { t: 'ack', ts: t + 0.001 })
  }

  private resetDecoder() {
    if (this.rafId) { cancelAnimationFrame(this.rafId); this.rafId = 0 }
    if (this.pendingFrame) { try { this.pendingFrame.close() } catch { /* already closed */ } this.pendingFrame = null }
    try { this.dec?.close() } catch { /* already closed */ }
    this.dec = null
  }
}
