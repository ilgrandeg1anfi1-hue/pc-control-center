// The PC's sound on this device: Opus (or PCM) messages → an AudioWorklet player.

// Opus needs WebCodecs AudioDecoder (Chrome, Edge, recent Safari); otherwise the PC sends plain PCM
const opusConfig = { codec: 'opus', sampleRate: 48000, numberOfChannels: 2 }
export const opusSupported: Promise<boolean> = typeof AudioDecoder === 'undefined'
  ? Promise.resolve(false)
  : AudioDecoder.isConfigSupported(opusConfig).then(r => !!r.supported, () => false)

export class PcSound {
  private dec: AudioDecoder | null = null
  private ts = 0
  private constructor(private ctx: AudioContext, private node: AudioWorkletNode, private gain: GainNode) {}

  /** Must be called from a user gesture (iOS). */
  static async start(): Promise<PcSound> {
    const ctx = new AudioContext({ latencyHint: 'interactive' })
    try {
      await ctx.audioWorklet.addModule('/pcm-player.js')
      const node = new AudioWorkletNode(ctx, 'pcm-player', { outputChannelCount: [2] }), gain = ctx.createGain()
      node.connect(gain).connect(ctx.destination)
      await ctx.resume()
      return new PcSound(ctx, node, gain)
    } catch (e) { ctx.close().catch(() => {}); throw e }
  }

  resume() { return this.ctx.resume() }
  suspend() { return this.ctx.suspend() }
  /** 0..1, on this device only. */
  volume(v: number) { this.gain.gain.value = v }
  /** Delay this device's audio output adds, ms. */
  get outputMs() { return Math.round(((this.ctx.baseLatency || 0) + (this.ctx.outputLatency || 0)) * 1000) }

  close() {
    this.ctx.close().catch(() => {})
    try { this.dec?.close() } catch { /* already closed */ }
    this.dec = null
  }

  /** A binary message from the PC; ignores the ones that are not sound. */
  message(buf: ArrayBuffer) {
    if (buf.byteLength < 1) return
    const type = new Uint8Array(buf, 0, 1)[0]
    if (type === 6) return this.opus(new Uint8Array(buf, 1))
    if (type !== 4 || buf.byteLength < 8) return
    const pcmLen = (buf.byteLength - 6) & ~1
    const pcm = new Int16Array(buf.slice(6, 6 + pcmLen))
    this.node.port.postMessage({ pcm, rate: new DataView(buf).getUint32(1, true) }, [pcm.buffer])
  }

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
          this.node.port.postMessage({ pcm, rate: 48000 }, [pcm.buffer])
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
