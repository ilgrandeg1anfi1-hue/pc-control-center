// AudioWorklet: the microphone as 20 ms packets, with their peak (0..1). 16-bit mono PCM at the context's rate, or with
// processorOptions {half, adpcm}: at half the rate, and/or 4 bits a sample (IMA ADPCM). Each ADPCM packet starts with its own decoder
// state (int16 last sample, uint8 step, 0), so a lost one is not heard in the next. Done here and not by the browser's Opus encoder
// because that one differs from phone to phone, and on some the voice came out badly.
const STEPS = [7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767]
const NEXT = [-1, -1, -1, -1, 2, 4, 6, 8]
const TAPS = 63 // low-pass before dropping every other sample: flat to 9 kHz, nothing folds back from above 12

class MicCapture extends AudioWorkletProcessor {
  constructor({ processorOptions: o = {} } = {}) {
    super()
    this.adpcm = !!o.adpcm
    this.half = !!o.half
    // Even sample count so 4-bit ADPCM packs cleanly without truncating the last sample (e.g. 44.1 kHz half-rate = 440, not 441)
    this.buf = new Int16Array(Math.max(2, Math.round(sampleRate / (o.half ? 100 : 50)) & ~1))
    this.n = 0
    this.peak = 0
    this.last = 0 // what the decoder will have
    this.step = 0
    this.past = new Float32Array(TAPS)
    this.at = 0
    this.odd = false
    const mid = (TAPS - 1) / 2, fc = 10500 / sampleRate
    this.h = Float32Array.from({ length: TAPS }, (_, i) => {
      const x = i - mid, w = 0.42 - 0.5 * Math.cos(2 * Math.PI * i / (TAPS - 1)) + 0.08 * Math.cos(4 * Math.PI * i / (TAPS - 1))
      return w * (x ? Math.sin(2 * Math.PI * fc * x) / (Math.PI * x) : 2 * fc)
    })
    const sum = this.h.reduce((a, b) => a + b)
    this.h = this.h.map(v => v / sum)
  }
  pack() {
    if (!this.adpcm) return this.buf.slice().buffer
    const out = new Uint8Array(4 + this.buf.length / 2)
    new DataView(out.buffer).setInt16(0, this.last, true)
    out[2] = this.step
    for (let i = 0; i < this.buf.length; i++) {
      const s = STEPS[this.step]
      let d = this.buf[i] - this.last, code = 0, got = s >> 3
      if (d < 0) { code = 8; d = -d }
      if (d >= s) { code |= 4; d -= s; got += s }
      if (d >= s >> 1) { code |= 2; d -= s >> 1; got += s >> 1 }
      if (d >= s >> 2) { code |= 1; got += s >> 2 }
      this.last = Math.max(-32768, Math.min(32767, this.last + (code & 8 ? -got : got)))
      this.step = Math.max(0, Math.min(88, this.step + NEXT[code & 7]))
      out[4 + (i >> 1)] |= i & 1 ? code << 4 : code
    }
    return out.buffer
  }
  add(x) {
    const v = Math.max(-1, Math.min(1, x))
    this.peak = Math.max(this.peak, Math.abs(v))
    this.buf[this.n++] = v * 32767
    if (this.n < this.buf.length) return
    this.port.postMessage({ data: this.pack(), peak: this.peak })
    this.n = 0
    this.peak = 0
  }
  process([input]) {
    const x = input[0]
    if (!x) return true
    for (let i = 0; i < x.length; i++) {
      if (!this.half) { this.add(x[i]); continue }
      this.past[this.at] = x[i]
      this.at = (this.at + 1) % TAPS
      if ((this.odd = !this.odd)) continue
      let y = 0
      for (let k = 0; k < TAPS; k++) y += this.h[k] * this.past[(this.at + k) % TAPS] // symmetric: the order does not matter
      this.add(y)
    }
    return true
  }
}
registerProcessor('mic-capture', MicCapture)
