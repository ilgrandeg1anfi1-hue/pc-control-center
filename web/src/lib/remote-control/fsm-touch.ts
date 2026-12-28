import { INERTIA_MAX_PAUSE_MS, ScrollPhysics } from './ballistics'
import { TwoFingers } from './two-fingers'
import {
  DEFAULT_SETTINGS,
  DEFAULT_THRESHOLDS,
  type Aim,
  type Arm,
  type ControlCommand,
  type ControlSettings,
  type GestureThresholds,
  type PointerSample,
  type Rect,
  type TouchContactOut,
  type ViewportTransform,
} from './types'
import { beside, clientToNorm } from './viewport'

interface TouchSlot {
  pointerId: number
  slotId: number
  startX: number
  startY: number
  x: number
  y: number
  startT: number
  t: number
  u: number
  v: number
  width: number
  height: number
  pressure: number
}

/** A still finger sends no events: without a repeat the PC's 1.5 s watchdog would take it for lost and lift it. */
const KEEPALIVE_MS = 100
/** In a zoomed view two fingers move it at a steady size, until they open or close by this much. */
const PAN_ZOOM_RATIO = 1.15

/**
 * Pure deterministic Direct Touch FSM — zero DOM dependencies.
 * Supports:
 *   - 'native': PT_TOUCH pass-through (up to 10 contacts) + 3-finger pinch for LOCAL viewport zoom
 *   - phone gestures (default): tap = click, slide = scroll, hold = right click, hold and move = aim (a finger is ten times as wide as
 *     a button of the PC: the point moves less than the finger, and the click lands where it is left), 2 fingers = zoom and move the view
 */
export class DirectTouchFSM {
  readonly scroll = new ScrollPhysics()
  private readonly slots = new Map<number, TouchSlot>()
  private readonly usedIds = new Set<number>()
  private settings: ControlSettings
  private thresholds: GestureThresholds
  private lastFrameAt = 0
  private localZoomActive = false
  private pinchLastDist = 0
  private smartState: 'IDLE' | 'PENDING_1F' | 'SCROLL' | 'HOLD' | 'AIM' | 'DRAG' | 'PENDING_2F' | 'VIEW_2F' = 'IDLE'
  /** What the next touch does instead of a left click. */
  arm: Arm = null
  private aimX = 0
  private aimY = 0
  private readonly pair = new TwoFingers()
  private zooming = false
  /** The contacts down now were sent to Windows as they are. */
  private native = false
  /** The last tap: a second one close to it lands on the same point, or Windows would see two clicks and not a double click. */
  private lastTap = { x: 0, y: 0, t: -1e9 }
  private smartDragDown = false
  /** From the first finger down to the last one up: it has already scrolled, dragged or been cut short, so a finger that comes or goes is not a tap. */
  private spent = false
  /** The finger came down in the empty room around the picture: alone it does nothing, with another it zooms. */
  private out = false
  private startCentroidX = 0
  private startCentroidY = 0
  private centroidX = 0
  private centroidY = 0

  constructor(settings: ControlSettings = DEFAULT_SETTINGS, thresholds: GestureThresholds = DEFAULT_THRESHOLDS) {
    this.settings = settings
    this.thresholds = thresholds
  }

  updateConfig(settings: ControlSettings, thresholds: GestureThresholds = this.thresholds) {
    this.settings = settings
    this.thresholds = thresholds
  }

  /** Fingers down: tick() is needed. */
  get busy() { return this.slots.size > 0 }

  /** The finger covers the point it acts on: the app shows what is under it. */
  get aim(): Aim { return this.smartState === 'HOLD' ? 'hold' : this.smartState === 'AIM' ? 'aim' : this.smartState === 'DRAG' ? 'drag' : null }

  /** Two fingers move the view when it is zoomed; at 1× there is nothing to move and they scroll. */
  private viewZoomed = false

  reset(emit: (cmd: ControlCommand) => void) {
    if (this.slots.size > 0 && this.native) {
      const cancels: TouchContactOut[] = []
      for (const s of this.slots.values()) {
        cancels.push({ id: s.slotId, state: 3, u: s.u, v: s.v, width: s.width, height: s.height, pressure: 0 })
      }
      emit({ type: 'touch-frame', contacts: cancels, reliable: true })
    }
    if (this.smartDragDown) {
      emit({ type: 'button', button: 0, down: false })
      this.smartDragDown = false
    }
    this.slots.clear()
    this.usedIds.clear()
    this.arm = null
    this.localZoomActive = false
    this.smartState = 'IDLE'
    this.scroll.reset()
  }

  onPointerDown(
    p: PointerSample,
    videoRect: Rect,
    transform: ViewportTransform,
    nativeAvailable: boolean,
    emit: (cmd: ControlCommand) => void,
  ) {
    const caught = this.scroll.running
    this.scroll.stopInertia()
    if (!this.slots.size) this.out = beside(p.x, p.y, videoRect, transform)
    if (this.out && this.settings.nativeTouch && nativeAvailable) return // Windows is given only what touches its screen
    const slotId = this.allocSlotId()
    const slot: TouchSlot = {
      pointerId: p.id,
      slotId,
      startX: p.x,
      startY: p.y,
      x: p.x,
      y: p.y,
      startT: p.t,
      t: p.t,
      ...clientToNorm(p.x, p.y, videoRect, transform),
      width: Math.max(4, Math.min(200, Math.round(p.width ?? 16))),
      height: Math.max(4, Math.min(200, Math.round(p.height ?? 16))),
      pressure: p.pressure ?? 0.5,
    }
    this.slots.set(p.id, slot)

    this.native = this.settings.nativeTouch && nativeAvailable
    if (this.native) {
      // 3+ fingers switch to local viewport pinch zoom (disambiguation §6.2)
      if (this.slots.size >= 3 && !this.localZoomActive) {
        this.localZoomActive = true
        this.anchorZoom()
        // Cancel previously sent native contacts so Windows doesn't leave them stuck
        const cancels: TouchContactOut[] = []
        for (const s of this.slots.values()) {
          if (s.pointerId === p.id) continue
          const n = clientToNorm(s.x, s.y, videoRect, transform)
          cancels.push({ id: s.slotId, state: 3, u: n.u, v: n.v, width: s.width, height: s.height, pressure: 0 })
        }
        if (cancels.length > 0) emit({ type: 'touch-frame', contacts: cancels, reliable: true })
        return
      }
      if (this.localZoomActive) { this.anchorZoom(); return }

      const n = clientToNorm(p.x, p.y, videoRect, transform)
      this.lastFrameAt = p.t
      emit({
        type: 'touch-frame',
        contacts: [{ id: slot.slotId, state: 0, u: n.u, v: n.v, width: slot.width, height: slot.height, pressure: slot.pressure }],
        reliable: true,
      })
      emit({ type: 'feedback', kind: 'tap', x: p.x, y: p.y })
      return
    }

    // Phone gestures
    if (this.slots.size === 1) {
      this.smartState = this.out ? 'IDLE' : 'PENDING_1F'
      this.spent = caught || this.out
      this.scroll.reset()
    } else if (this.slots.size === 2) {
      if (this.smartState !== 'PENDING_1F') this.spent = true
      this.endSmartDrag(emit)
      this.anchorZoom()
      const [a, b] = this.firstTwo()
      this.pair.start(a, b)
      this.zooming = false
      this.startCentroidX = this.centroidX
      this.startCentroidY = this.centroidY
      this.viewZoomed = transform.zoom > 1.001
      this.scroll.reset()
      this.smartState = 'PENDING_2F'
    } else {
      this.localZoomActive = true
      this.anchorZoom()
    }
  }

  onPointerMove(
    p: PointerSample,
    videoRect: Rect,
    transform: ViewportTransform,
    nativeAvailable: boolean,
    emit: (cmd: ControlCommand) => void,
  ) {
    const slot = this.slots.get(p.id)
    if (!slot) return
    const dt = Math.max(1, p.t - slot.t)
    const stepX = p.x - slot.x
    const stepY = p.y - slot.y
    slot.t = p.t
    slot.x = p.x
    slot.y = p.y
    if (p.width !== undefined) slot.width = Math.max(4, Math.min(200, Math.round(p.width)))
    if (p.height !== undefined) slot.height = Math.max(4, Math.min(200, Math.round(p.height)))
    if (p.pressure !== undefined) slot.pressure = p.pressure

    const useNative = this.settings.nativeTouch && nativeAvailable
    if (useNative) {
      if (this.localZoomActive) { this.zoomStep(emit); return }
      const n = clientToNorm(p.x, p.y, videoRect, transform)
      slot.u = n.u
      slot.v = n.v
      this.lastFrameAt = p.t
      emit({
        type: 'touch-frame',
        contacts: [{ id: slot.slotId, state: 1, u: n.u, v: n.v, width: slot.width, height: slot.height, pressure: slot.pressure }],
        reliable: false,
      })
      return
    }

    // Phone gestures
    if (Math.hypot(p.x - slot.startX, p.y - slot.startY) > this.thresholds.tapMaxMovePx) this.spent = true
    if (this.localZoomActive) { this.zoomStep(emit); return }

    if (this.slots.size === 1) {
      // held: from where the finger was then, or one that had settled by a few pixels would aim at once, a left click instead of a right one
      const moved = this.smartState === 'HOLD' ? Math.hypot(slot.x - this.centroidX, slot.y - this.centroidY) > 4
        : Math.hypot(slot.x - slot.startX, slot.y - slot.startY) > this.thresholds.tapMaxMovePx
      if (moved && (this.smartState === 'PENDING_1F' || this.smartState === 'HOLD')) {
        // a drag is pressed, and the wheel turned, where the finger came down: not where it has got to
        if (this.smartState === 'PENDING_1F') emit({ type: 'move-abs', ...clientToNorm(slot.startX, slot.startY, videoRect, transform) })
        if (this.arm === 'drag') {
          this.smartState = 'DRAG'
          this.smartDragDown = true
          emit({ type: 'button', button: 0, down: true })
          emit({ type: 'feedback', kind: 'drag-start', x: slot.x, y: slot.y })
        } else if (this.smartState === 'HOLD') {
          this.smartState = 'AIM'
          this.aimX = slot.startX
          this.aimY = slot.startY
        } else {
          this.smartState = 'SCROLL'
          this.centroidX = slot.startX
          this.centroidY = slot.startY
        }
      }
      if (this.smartState === 'DRAG') {
        const n = clientToNorm(slot.x, slot.y, videoRect, transform)
        emit({ type: 'move-abs', u: n.u, v: n.v })
      } else if (this.smartState === 'AIM') {
        // slow is fine, fast covers ground
        const k = Math.min(1, 0.25 + 0.5 * Math.hypot(stepX, stepY) / dt)
        const left = videoRect.x + transform.panX, top = videoRect.y + transform.panY
        this.aimX = Math.max(left, Math.min(left + videoRect.width * transform.zoom, this.aimX + stepX * k))
        this.aimY = Math.max(top, Math.min(top + videoRect.height * transform.zoom, this.aimY + stepY * k))
        emit({ type: 'move-abs', ...clientToNorm(this.aimX, this.aimY, videoRect, transform) })
      } else if (this.smartState === 'SCROLL') {
        this.scrollTo(slot.x, slot.y, dt, emit)
      }
      return
    }

    const [a, b] = this.firstTwo()
    const step = Math.hypot(stepX, stepY)
    const cx = (a.x + b.x) / 2
    const cy = (a.y + b.y) / 2
    const dist = Math.hypot(b.x - a.x, b.y - a.y)
    if (this.smartState === 'PENDING_2F') {
      const kind = this.pair.judge(a, b, step, dt, this.thresholds)
      if (kind === 'pinch' || (kind && this.viewZoomed)) {
        this.centroidX = cx
        this.centroidY = cy
        this.zooming = kind === 'pinch'
        this.pinchLastDist = dist
        this.smartState = 'VIEW_2F'
      } else if (kind) {
        const n = clientToNorm(this.startCentroidX, this.startCentroidY, videoRect, transform)
        emit({ type: 'move-abs', u: n.u, v: n.v })
        this.smartState = 'SCROLL'
      }
    }
    if (this.smartState === 'SCROLL') this.scrollTo(cx, cy, Math.min(32, dt) / 2, emit)
    else if (this.smartState === 'VIEW_2F' && this.pinchLastDist > 1 && dist > 1) {
      if (!this.zooming && this.pair.paired(a, b, step, dt) && this.pair.ratio(a, b) >= PAN_ZOOM_RATIO) { this.zooming = true; this.pinchLastDist = dist }
      emit({ type: 'zoom-delta', scaleFactor: this.zooming ? dist / this.pinchLastDist : 1, centerX: cx, centerY: cy, dx: cx - this.centroidX, dy: cy - this.centroidY })
      this.pinchLastDist = dist
      this.centroidX = cx
      this.centroidY = cy
    }
  }

  private scrollTo(x: number, y: number, dt: number, emit: (cmd: ControlCommand) => void) {
    const w = this.scroll.consume(x - this.centroidX, y - this.centroidY, dt, this.settings.naturalScroll, this.settings.scrollSpeed)
    this.centroidX = x
    this.centroidY = y
    if (w.dx || w.dy) emit({ type: 'wheel', dx: w.dx, dy: w.dy })
  }

  onPointerUp(
    p: PointerSample,
    videoRect: Rect,
    transform: ViewportTransform,
    nativeAvailable: boolean,
    emit: (cmd: ControlCommand) => void,
    canceled = false,
  ) {
    const slot = this.slots.get(p.id)
    if (!slot) return
    this.slots.delete(p.id)
    this.usedIds.delete(slot.slotId)
    if (this.localZoomActive) this.anchorZoom() // one finger less: neither a pinch nor a pan

    const useNative = this.settings.nativeTouch && nativeAvailable
    if (useNative) {
      if (!this.localZoomActive) {
        const n = clientToNorm(p.x, p.y, videoRect, transform)
        emit({
          type: 'touch-frame',
          contacts: [{ id: slot.slotId, state: canceled ? 3 : 2, u: n.u, v: n.v, width: slot.width, height: slot.height, pressure: 0 }],
          reliable: true,
        })
      }
      if (this.slots.size === 0) this.localZoomActive = false
      return
    }

    // Phone gestures
    if (canceled) this.spent = true
    const dur = p.t - slot.startT
    const moved = Math.hypot(p.x - slot.startX, p.y - slot.startY)
    if (this.smartState === 'PENDING_1F' && !canceled) {
      if (!this.spent && dur < this.thresholds.longPressMs && moved <= this.thresholds.tapMaxMovePx) {
        // where the finger came down: lifting, it rolls by a few pixels, which on the PC are five times as many
        const down = { x: slot.startX, y: slot.startY }
        const again = p.t - this.lastTap.t < 500 && Math.hypot(down.x - this.lastTap.x, down.y - this.lastTap.y) < 24
        const at = again ? this.lastTap : down
        this.lastTap = { x: at.x, y: at.y, t: p.t }
        this.click(0, at.x, at.y, videoRect, transform, emit)
      }
    } else if (this.smartState === 'HOLD' && !canceled) {
      this.click(1, slot.startX, slot.startY, videoRect, transform, emit)
    } else if (this.smartState === 'AIM' && !canceled) {
      this.click(0, this.aimX, this.aimY, videoRect, transform, emit)
    } else if (this.smartState === 'DRAG') {
      this.endSmartDrag(emit)
    } else if (this.smartState === 'PENDING_2F' && this.slots.size === 0 && !this.spent) {
      if (dur <= this.thresholds.tapMaxDurationMs + 80) this.click(this.localZoomActive ? 2 : 1, this.startCentroidX, this.startCentroidY, videoRect, transform, emit)
    } else if (this.smartState === 'SCROLL' && !canceled && p.t - slot.t < INERTIA_MAX_PAUSE_MS) {
      this.scroll.beginInertia()
    }

    if (this.slots.size === 0) {
      this.smartState = 'IDLE'
      this.localZoomActive = false
    } else if (this.smartState === 'SCROLL') this.smartState = 'IDLE' // the other finger of two, still down, does not scroll on
  }

  private click(plain: 0 | 1 | 2, x: number, y: number, videoRect: Rect, transform: ViewportTransform, emit: (cmd: ControlCommand) => void) {
    const button = this.arm === 'right' ? 1 : this.arm === 'middle' ? 2 : plain
    this.arm = null
    const n = clientToNorm(x, y, videoRect, transform)
    emit({ type: 'move-abs', u: n.u, v: n.v })
    emit({ type: 'button', button, down: true })
    emit({ type: 'button', button, down: false })
    emit({ type: 'feedback', kind: button === 1 ? 'right-click' : button ? 'middle-click' : 'tap', x, y })
  }

  tick(nowMs: number, videoRect: Rect, transform: ViewportTransform, nativeAvailable: boolean, emit: (cmd: ControlCommand) => void) {
    if (this.settings.nativeTouch && nativeAvailable) {
      if (this.slots.size === 0 || this.localZoomActive || nowMs - this.lastFrameAt < KEEPALIVE_MS) return
      this.lastFrameAt = nowMs
      const contacts = [...this.slots.values()].map((s): TouchContactOut => ({ id: s.slotId, state: 1, u: s.u, v: s.v, width: s.width, height: s.height, pressure: s.pressure }))
      emit({ type: 'touch-frame', contacts, reliable: false })
      return
    }
    if (this.smartState === 'PENDING_1F' && this.slots.size === 1) {
      const slot = this.slots.values().next().value!
      if (nowMs - slot.startT >= this.thresholds.longPressMs) {
        // the pointer goes there at once, so the app can show what is under the finger
        this.smartState = 'HOLD'
        this.centroidX = slot.x
        this.centroidY = slot.y
        emit({ type: 'move-abs', ...clientToNorm(slot.startX, slot.startY, videoRect, transform) })
        emit({ type: 'feedback', kind: 'long-press-start', x: slot.x, y: slot.y })
      }
    }
  }

  private endSmartDrag(emit: (cmd: ControlCommand) => void) {
    if (!this.smartDragDown) return
    this.smartDragDown = false
    this.arm = null
    emit({ type: 'button', button: 0, down: false })
    emit({ type: 'feedback', kind: 'drag-end' })
  }

  private zoomStep(emit: (cmd: ControlCommand) => void) {
    const spread = this.meanSpread()
    if (this.slots.size < 2 || this.pinchLastDist <= 1 || spread <= 1) return
    const c = this.centroid()
    emit({ type: 'zoom-delta', scaleFactor: spread / this.pinchLastDist, centerX: c.x, centerY: c.y, dx: c.x - this.centroidX, dy: c.y - this.centroidY })
    this.anchorZoom()
  }

  /** The next zoom step is measured from where the fingers are now. */
  private anchorZoom() {
    const c = this.centroid()
    this.pinchLastDist = this.meanSpread()
    this.centroidX = c.x
    this.centroidY = c.y
  }

  private allocSlotId(): number {
    for (let id = 0; id < 10; id++) {
      if (!this.usedIds.has(id)) {
        this.usedIds.add(id)
        return id
      }
    }
    return 0
  }

  private firstTwo(): [TouchSlot, TouchSlot] {
    const it = this.slots.values()
    return [it.next().value!, it.next().value!]
  }

  private centroid(): { x: number; y: number } {
    let sx = 0
    let sy = 0
    let n = 0
    for (const s of this.slots.values()) { sx += s.x; sy += s.y; n++ }
    return n > 0 ? { x: sx / n, y: sy / n } : { x: 0, y: 0 }
  }

  private meanSpread(): number {
    const c = this.centroid()
    let sum = 0
    let n = 0
    for (const s of this.slots.values()) { sum += Math.hypot(s.x - c.x, s.y - c.y); n++ }
    return n > 0 ? sum / n : 0
  }
}
