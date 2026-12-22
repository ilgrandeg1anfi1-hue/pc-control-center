/**
 * Cross-platform HapticEngine (§3.2):
 * - Android Chrome: navigator.vibrate()
 * - iOS Safari (26.5+ blocked checkbox switch hack): clean visual-only feedback + optional ultra-low-latency WebAudio click.
 */
export type HapticKind = 'tap' | 'right-click' | 'drag-start' | 'drag-end' | 'middle-click' | 'key'

export class HapticEngine {
  private audioCtx: AudioContext | null = null
  hapticsEnabled = true
  audioEnabled = false

  trigger(kind: HapticKind) {
    if (this.hapticsEnabled && typeof navigator !== 'undefined' && typeof navigator.vibrate === 'function') {
      try {
        switch (kind) {
          case 'tap':
          case 'key':
            navigator.vibrate(8)
            break
          case 'right-click':
          case 'middle-click':
            navigator.vibrate([12, 24, 10])
            break
          case 'drag-start':
            navigator.vibrate(14)
            break
          case 'drag-end':
            navigator.vibrate(6)
            break
        }
      } catch { /* ignored when blocked before gesture */ }
    }

    if (this.audioEnabled && typeof AudioContext !== 'undefined') {
      this.playClick(kind === 'right-click' ? 760 : kind === 'drag-start' ? 520 : 1040)
    }
  }

  private playClick(freq: number) {
    try {
      this.audioCtx ??= new AudioContext()
      const ctx = this.audioCtx
      if (ctx.state === 'suspended') void ctx.resume()
      const osc = ctx.createOscillator()
      const gain = ctx.createGain()
      osc.type = 'sine'
      osc.frequency.value = freq
      gain.gain.setValueAtTime(0.035, ctx.currentTime)
      gain.gain.exponentialRampToValueAtTime(0.0001, ctx.currentTime + 0.025)
      osc.connect(gain)
      gain.connect(ctx.destination)
      osc.start()
      osc.stop(ctx.currentTime + 0.028)
    } catch { /* ignore audio errors */ }
  }

  dispose() {
    if (this.audioCtx) {
      void this.audioCtx.close().catch(() => {})
      this.audioCtx = null
    }
  }
}
