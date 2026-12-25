// The PC's sound on this device: Opus (or PCM) messages → an AudioWorklet player.

// Opus needs WebCodecs AudioDecoder (Chrome, Edge, recent Safari); otherwise the PC sends plain PCM
const opusConfig = { codec: 'opus', sampleRate: 48000, numberOfChannels: 2 }
export const opusSupported: Promise<boolean> = typeof AudioDecoder === 'undefined'
  ? Promise.resolve(false)
  : AudioDecoder.isConfigSupported(opusConfig).then(r => !!r.supported, () => false)

// iOS mutes a page's sound in silent mode unless it says that it plays media (WebKit bug 237322), and while it says so it gets no microphone
const playing = new Set<PcSound>(), recording = new Set<string>()
function tell() {
  const s = (navigator as { audioSession?: { type: string } }).audioSession // Safari only
  if (!s) return
  const media = playing.size > 0 && !recording.size
  s.type = media ? 'playback' : 'auto'
  if (media && !document.hidden) (silence ??= makeSilence()).play().catch(() => {})
  else silence?.pause()
}
// Saying it was not enough on a real iPhone: a media element that plays, even nothing, takes the whole page out of silent mode
let silence: HTMLAudioElement | undefined
function makeSilence() {
  const rate = 48000, wav = new DataView(new ArrayBuffer(44 + rate * 2)) // a second of 16-bit mono zeros
  const text = (at: number, s: string) => { for (let i = 0; i < s.length; i++) wav.setUint8(at + i, s.charCodeAt(i)) }
  text(0, 'RIFF'); wav.setUint32(4, wav.byteLength - 8, true); text(8, 'WAVEfmt '); wav.setUint32(16, 16, true)
  wav.setUint16(20, 1, true); wav.setUint16(22, 1, true); wav.setUint32(24, rate, true); wav.setUint32(28, rate * 2, true)
  wav.setUint16(32, 2, true); wav.setUint16(34, 16, true); text(36, 'data'); wav.setUint32(40, rate * 2, true)
  const a = new Audio(URL.createObjectURL(new Blob([wav], { type: 'audio/wav' })))
  a.loop = true
  document.addEventListener('visibilitychange', tell) // or it would keep the page awake in a locked phone
  return a
}
/** Whoever wants the microphone says so before asking for it, and again once it is released. */
export function microphone(who: 'phone' | 'call' | 'dictation', on: boolean) { on ? recording.add(who) : recording.delete(who); tell() }

export class PcSound {
  private dec: AudioDecoder | null = null
  private ts = 0
  private got = 0
  private played = 0
  private node!: AudioWorkletNode
  private gain!: GainNode
  private constructor(private ctx: AudioContext) {}

  /** Must be called from a user gesture (iOS). */
  static async start(): Promise<PcSound> {
    const s = new PcSound(new AudioContext({ latencyHint: 'interactive' }))
    try {
      // both at once, inside the tap: after a wait iOS no longer counts it as one, and the sound never starts
      await Promise.all([s.resume(), s.ctx.audioWorklet.addModule('/pcm-player.js')])
      s.node = new AudioWorkletNode(s.ctx, 'pcm-player', { outputChannelCount: [2] })
      s.gain = s.ctx.createGain()
      s.node.connect(s.gain).connect(s.ctx.destination)
      return s
    } catch (e) { s.close(); throw e }
  }

  resume() { playing.add(this); tell(); return this.ctx.resume() }
  suspend() { playing.delete(this); tell(); return this.ctx.suspend() }
  /** For the connection report: packets received and played, on a phone nobody can look into. */
  get info() { return { state: this.ctx.state as string, got: this.got, played: this.played } }
  /** 0..1, on this device only. */
  volume(v: number) { this.gain.gain.value = v }
  /** Delay this device's audio output adds, ms. */
  get outputMs() { return Math.round(((this.ctx.baseLatency || 0) + (this.ctx.outputLatency || 0)) * 1000) }

  close() {
    playing.delete(this)
    tell()
    this.ctx.close().catch(() => {})
    try { this.dec?.close() } catch { /* already closed */ }
    this.dec = null
  }

  /** A binary message from the PC; ignores the ones that are not sound. */
  message(buf: ArrayBuffer) {
    if (buf.byteLength < 1) return
    const type = new Uint8Array(buf, 0, 1)[0]
    if (type === 6) { this.got++; return this.opus(new Uint8Array(buf, 1)) }
    if (type !== 4 || buf.byteLength < 8) return
    this.got++
    const pcmLen = (buf.byteLength - 6) & ~1
    const pcm = new Int16Array(buf.slice(6, 6 + pcmLen))
    this.play(pcm, new DataView(buf).getUint32(1, true))
  }

  private play(pcm: Int16Array | Float32Array, rate: number) { this.played++; this.node.port.postMessage({ pcm, rate }, [pcm.buffer]) }

  private opus(data: Uint8Array) {
    if (!this.dec || this.dec.state === 'closed') {
      this.dec = new AudioDecoder({
        output: a => {
          let pcm: Float32Array
          try {
            // planar float → interleaved stereo for the player worklet
            const n = a.numberOfFrames, l = new Float32Array(n), r = new Float32Array(n)
            a.copyTo(l, { planeIndex: 0, format: 'f32-planar' })
            a.copyTo(r, { planeIndex: Math.min(1, a.numberOfChannels - 1), format: 'f32-planar' })
            pcm = new Float32Array(n * 2)
            for (let i = 0; i < n; i++) { pcm[i * 2] = l[i]; pcm[i * 2 + 1] = r[i] }
          } finally {
            a.close()
          }
          this.play(pcm, 48000)
        },
        error: () => { this.dec = null },
      })
      this.dec.configure(opusConfig)
    }
    try { this.dec.decode(new EncodedAudioChunk({ type: 'key', timestamp: this.ts, data })) }
    catch { try { this.dec?.close() } catch {} this.dec = null }
    this.ts += 20000
  }
}
