// AudioWorklet: the microphone as 20 ms chunks of 16-bit mono PCM at the context's rate, with their peak (0..1).
class MicCapture extends AudioWorkletProcessor {
  constructor() {
    super()
    this.buf = new Int16Array(Math.round(sampleRate / 50))
    this.n = 0
    this.peak = 0
  }
  process([input]) {
    const x = input[0]
    if (!x) return true
    for (let i = 0; i < x.length; i++) {
      const v = Math.max(-1, Math.min(1, x[i]))
      this.peak = Math.max(this.peak, Math.abs(v))
      this.buf[this.n++] = v * 32767
      if (this.n === this.buf.length) {
        this.port.postMessage({ pcm: this.buf.slice().buffer, peak: this.peak })
        this.n = 0
        this.peak = 0
      }
    }
    return true
  }
}
registerProcessor('mic-capture', MicCapture)
