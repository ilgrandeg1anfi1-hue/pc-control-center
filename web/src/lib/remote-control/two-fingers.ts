import type { GestureThresholds } from './types'

type Finger = { x: number; y: number; t: number }
const apart = (a: { x: number; y: number }, b: { x: number; y: number }) => Math.hypot(b.x - a.x, b.y - a.y)
/** A finger that has sent no moves for this long, and for more than a frame of the other, is still and not late: a phone that stutters makes both wait. */
const STILL_MS = 60

/** Two fingers: do they slide or pinch? Each reports its own move, one after the other: in between, a slide looks like a pinch. */
export class TwoFingers {
  private a = { x: 0, y: 0 }
  private b = { x: 0, y: 0 }

  start(a: Finger, b: Finger) {
    this.a = { x: a.x, y: a.y }
    this.b = { x: b.x, y: b.y }
  }

  /** Both are known at the same moment. step, dt: how far the one that has just moved went and in how long, a short step cannot deceive. */
  paired(a: Finger, b: Finger, step: number, dt: number) {
    const gap = Math.abs(a.t - b.t)
    return step < 4 || gap < 4 || gap > Math.max(STILL_MS, dt + 4)
  }

  /** How much they have opened or closed since the start, from 1 up. */
  ratio(a: Finger, b: Finger) {
    const from = Math.max(1, apart(this.a, this.b)), to = Math.max(1, apart(a, b))
    return Math.max(to / from, from / to)
  }

  judge(a: Finger, b: Finger, step: number, dt: number, th: GestureThresholds): 'slide' | 'pinch' | null {
    if (!this.paired(a, b, step, dt)) return null
    const slid = Math.hypot(a.x + b.x - this.a.x - this.b.x, a.y + b.y - this.a.y - this.b.y) / 2
    if (Math.abs(apart(a, b) - apart(this.a, this.b)) > slid) return this.ratio(a, b) >= th.pinchThresholdRatio ? 'pinch' : null
    return slid > th.scrollDeadzonePx ? 'slide' : null
  }
}
