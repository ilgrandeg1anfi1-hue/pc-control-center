// AudioWorklet: plays interleaved stereo (16-bit PCM or float) pushed from the page, resampling linearly to the context rate.
class PcmPlayer extends AudioWorkletProcessor {
  constructor() {
    super()
    this.buf = new Float32Array(sampleRate * 2 * 2) // 2 s stereo ring
    this.read = 0
    this.write = 0
    this.pos = 0 // fractional read position for resampling
    this.ratio = 1
    this.port.onmessage = e => {
      const { pcm, rate } = e.data
      this.ratio = rate / sampleRate
      const n = this.buf.length
      const k = pcm instanceof Float32Array ? 1 : 1 / 32768 // Opus arrives decoded as float, PCM as 16-bit
      for (let i = 0; i < pcm.length; i++) { this.buf[this.write] = pcm[i] * k; this.write = (this.write + 1) % n }
      // keep latency low: if more than ~250 ms is queued, skip ahead
      const queued = (this.write - this.read + n) % n
      if (queued > sampleRate * this.ratio * 2 * 0.25) this.read = (this.write - 2 * Math.floor(sampleRate * this.ratio * 0.08) + n) % n
    }
  }
  process(_inputs, outputs) {
    const [l, r] = outputs[0]
    const n = this.buf.length
    for (let i = 0; i < l.length; i++) {
      const queued = (this.write - this.read + n) % n
      // room for a whole step: past what was written, the last 2 s would play again (a PC at 192 kHz)
      if (queued < 4 * Math.max(1, this.ratio)) { l[i] = r[i] = 0; continue }
      l[i] = this.buf[this.read]
      r[i] = this.buf[(this.read + 1) % n]
      this.pos += this.ratio
      const step = Math.floor(this.pos)
      this.pos -= step
      this.read = (this.read + step * 2) % n
    }
    return true
  }
}
registerProcessor('pcm-player', PcmPlayer)
