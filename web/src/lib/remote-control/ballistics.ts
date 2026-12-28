/**
 * Cursor ballistics curve (§6.3) with sub-pixel remainder accumulation
 * plus inertial scroll decay with soft axis locking.
 */
const V0_PX_PER_MS = 0.35
const G_MAX = 6.0
const INERTIA_LAMBDA = 4.5 // s^-1
const INERTIA_START_THRESHOLD = 0.2 // px/ms
const INERTIA_STOP_THRESHOLD = 0.02 // px/ms
const AXIS_UNLOCK_PX = 24
/** Fingers that stopped before lifting do not throw the page. */
export const INERTIA_MAX_PAUSE_MS = 80

export class CursorBallistics {
  private remX = 0
  private remY = 0

  reset() {
    this.remX = 0
    this.remY = 0
  }

  /** Computes integer delta pixels using the spec precision+velocity curve while preserving fractional remainders. */
  apply(dx: number, dy: number, dtMs: number, sensitivity: number, acceleration: number): { dx: number; dy: number } {
    if (!Number.isFinite(dx) || !Number.isFinite(dy) || (dx === 0 && dy === 0)) return { dx: 0, dy: 0 }
    const dt = Math.max(1, Math.min(64, Number.isFinite(dtMs) ? dtMs : 16))
    const dist = Math.hypot(dx, dy)
    const v = dist / dt

    const S = Math.max(0.5, Math.min(4.0, sensitivity))
    const alpha = Math.max(1.0, Math.min(2.0, acceleration))

    let gain: number
    if (v < V0_PX_PER_MS) {
      gain = S * 0.65
    } else {
      gain = S * Math.pow(v / V0_PX_PER_MS, alpha - 1)
    }
    gain = Math.min(gain, G_MAX)

    const fx = dx * gain + this.remX
    const fy = dy * gain + this.remY
    const ix = Math.trunc(fx)
    const iy = Math.trunc(fy)
    this.remX = fx - ix
    this.remY = fy - iy
    return { dx: ix, dy: iy }
  }
}

export class ScrollPhysics {
  private lockedAxis: 'none' | 'x' | 'y' = 'none'
  private secAccum = 0
  private remX = 0
  private remY = 0
  private vx = 0 // px/ms
  private vy = 0 // px/ms
  private coasting = false // fingers lifted: without it the inertia would add to a scroll still under way

  reset() {
    this.lockedAxis = 'none'
    this.secAccum = 0
    this.remX = 0
    this.remY = 0
    this.stopInertia()
  }

  stopInertia() {
    this.coasting = false
    this.vx = 0
    this.vy = 0
  }

  get hasInertia(): boolean {
    return this.coasting && Math.hypot(this.vx, this.vy) >= INERTIA_STOP_THRESHOLD
  }

  /** Thrown, and still going fast enough to be seen: a finger that lands now stops it, and clicks nothing. */
  get running(): boolean {
    return this.coasting && Math.hypot(this.vx, this.vy) > 0.1
  }

  /** Applies soft axis locking and converts CSS pixel scroll deltas into Windows wheel units (120 = 1 notch).
   *  With two fingers each event moves their middle by half of the way: dtMs is half of the time of that finger, or the throw goes at half speed. */
  consume(
    dx: number,
    dy: number,
    dtMs: number,
    natural: boolean,
    speed: number,
  ): { dx: number; dy: number } {
    const dt = Math.max(1, Math.min(64, dtMs))
    let lx = dx
    let ly = dy

    if (this.lockedAxis === 'none') {
      if (Math.abs(ly) > 2 * Math.abs(lx) && Math.abs(ly) > 2) {
        this.lockedAxis = 'y'
        lx = 0
      } else if (Math.abs(lx) > 2 * Math.abs(ly) && Math.abs(lx) > 2) {
        this.lockedAxis = 'x'
        ly = 0
      }
    } else if (this.lockedAxis === 'y') {
      this.secAccum += Math.abs(lx)
      if (this.secAccum > AXIS_UNLOCK_PX) {
        this.lockedAxis = 'none'
        this.secAccum = 0
      } else {
        lx = 0
      }
    } else if (this.lockedAxis === 'x') {
      this.secAccum += Math.abs(ly)
      if (this.secAccum > AXIS_UNLOCK_PX) {
        this.lockedAxis = 'none'
        this.secAccum = 0
      } else {
        ly = 0
      }
    }

    // Track velocity for inertial release (smoothed EMA)
    this.vx = this.vx * 0.4 + (lx / dt) * 0.6
    this.vy = this.vy * 0.4 + (ly / dt) * 0.6

    return this.toWheelUnits(lx, ly, natural, speed)
  }

  beginInertia(): boolean {
    if (Math.hypot(this.vx, this.vy) < INERTIA_START_THRESHOLD) {
      this.vx = 0
      this.vy = 0
      return false
    }
    this.coasting = true
    return true
  }

  stepInertia(dtMs: number, natural: boolean, speed: number): { dx: number; dy: number } | null {
    const v = Math.hypot(this.vx, this.vy)
    if (v < INERTIA_STOP_THRESHOLD) {
      this.vx = 0
      this.vy = 0
      return null
    }
    const dt = Math.max(1, Math.min(50, dtMs))
    const decay = Math.exp(-INERTIA_LAMBDA * (dt / 1000))
    const dx = this.vx * dt
    const dy = this.vy * dt
    this.vx *= decay
    this.vy *= decay
    return this.toWheelUnits(dx, dy, natural, speed)
  }

  private toWheelUnits(lx: number, ly: number, natural: boolean, speed: number): { dx: number; dy: number } {
    // Windows WHEEL_DELTA: +120 scrolls UP, -120 scrolls DOWN.
    // Natural scroll (phone): dragging finger UP (ly < 0) scrolls content UP -> page moves down -> wheel DOWN (-120).
    const signY = natural ? 1 : -1
    const signX = natural ? -1 : 1
    const scale = 3.2 * Math.max(0.3, Math.min(3.0, speed))
    const fy = ly * scale * signY + this.remY
    const fx = lx * scale * signX + this.remX
    const iy = Math.trunc(fy)
    const ix = Math.trunc(fx)
    this.remY = fy - iy
    this.remX = fx - ix
    return { dx: ix, dy: iy }
  }
}
