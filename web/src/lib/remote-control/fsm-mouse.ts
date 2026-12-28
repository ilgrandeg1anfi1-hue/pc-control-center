import { CursorBallistics, INERTIA_MAX_PAUSE_MS, ScrollPhysics } from './ballistics'
import { TwoFingers } from './two-fingers'
import {
  DEFAULT_SETTINGS,
  DEFAULT_THRESHOLDS,
  type ControlCommand,
  type ControlSettings,
  type GestureThresholds,
  type PointerSample,
} from './types'

type MouseState =
  | 'IDLE'
  | 'PENDING_1F'
  | 'MOVE_CURSOR'
  | 'WAIT_DOUBLE_TAP'
  | 'PENDING_DOUBLE_TAP'
  | 'DRAG_ACTIVE'
  | 'PENDING_2F'
  | 'SCROLL_2F'
  | 'LOCAL_PINCH_ZOOM'
  | 'PENDING_3F'
  | 'SWIPE_3F'

interface ActivePtr {
  id: number
  startX: number
  startY: number
  x: number
  y: number
  startT: number
  t: number
}

/**
 * Pure deterministic Mouse Emulation (Touchpad) FSM — zero DOM dependencies.
 * Matches desktop_remote_control_research_spec.md §6.3.
 */
export class MouseEmulationFSM {
  state: MouseState = 'IDLE'
  /** Fingers down or a timer running: tick() is needed. */
  get busy() { return this.ptrs.size > 0 || this.state !== 'IDLE' }
  readonly scroll = new ScrollPhysics()
  private readonly ballistics = new CursorBallistics()
  private readonly ptrs = new Map<number, ActivePtr>()
  private primaryId: number | null = null
  private lastTapUpAt = -1e9
  private firstTapEmitted = false
  private longPressFired = false
  private dragButtonDown = false
  private readonly pair = new TwoFingers()
  private pinchLastDist = 0
  private centroidX = 0
  private centroidY = 0
  private startCentroidX = 0
  private startCentroidY = 0
  private swipe3Fired = false
  /** From the first finger down to the last one up: it has already moved, scrolled or clicked, so a finger that comes or goes is not a tap. */
  private spent = false
  /** The finger left of several, and since when: it moves the pointer again. */
  private left: { x: number; y: number; t: number } | null = null
  /** A mouse button is held on the keys of the page: what the finger does on the touchpad only moves or scrolls. */
  holding = false
  private settings: ControlSettings
  private thresholds: GestureThresholds

  constructor(settings: ControlSettings = DEFAULT_SETTINGS, thresholds: GestureThresholds = DEFAULT_THRESHOLDS) {
    this.settings = settings
    this.thresholds = thresholds
  }

  updateConfig(settings: ControlSettings, thresholds: GestureThresholds = this.thresholds) {
    this.settings = settings
    this.thresholds = thresholds
  }

  reset(emit: (cmd: ControlCommand) => void) {
    if (this.dragButtonDown) {
      emit({ type: 'button', button: 0, down: false })
      emit({ type: 'feedback', kind: 'drag-end' })
      this.dragButtonDown = false
    }
    this.ptrs.clear()
    this.primaryId = null
    this.firstTapEmitted = false
    this.longPressFired = false
    this.swipe3Fired = false
    this.left = null
    this.ballistics.reset()
    this.scroll.reset()
    this.state = 'IDLE'
  }

  onPointerDown(p: PointerSample, emit: (cmd: ControlCommand) => void) {
    const caught = this.scroll.running
    this.scroll.stopInertia()
    const entry: ActivePtr = { id: p.id, startX: p.x, startY: p.y, x: p.x, y: p.y, startT: p.t, t: p.t }
    this.ptrs.set(p.id, entry)
    const count = this.ptrs.size
    this.left = null

    if (count === 1) {
      this.primaryId = p.id
      this.longPressFired = false
      this.spent = caught
      this.ballistics.reset()

      if (this.settings.clickLock || this.holding) {
        this.state = 'MOVE_CURSOR'
        return
      }

      if (this.state === 'WAIT_DOUBLE_TAP' && p.t - this.lastTapUpAt <= this.thresholds.doubleTapWindowMs) {
        this.state = 'PENDING_DOUBLE_TAP'
        return
      }
      this.state = 'PENDING_1F'
      return
    }

    if (this.dragButtonDown) return // more fingers do not end a drag: its button would stay down
    // one that brushes the touchpad does not stop the two that are scrolling. A swipe of three may land a little apart.
    // Drop it from ptrs: left in, it would wrongly re-anchor the two-finger gesture (jump) when one of the original two lifts.
    if ((this.state === 'SCROLL_2F' || this.state === 'LOCAL_PINCH_ZOOM') && p.t - this.ptrs.values().next().value!.startT > 200) { this.ptrs.delete(p.id); return }

    if (this.state === 'MOVE_CURSOR') this.spent = true

    if (count === 2) {
      this.initTwoFinger()
      this.state = 'PENDING_2F'
      return
    }

    if (count >= 3) {
      this.initCentroid()
      this.swipe3Fired = false
      this.state = 'PENDING_3F'
    }
  }

  onPointerMove(p: PointerSample, emit: (cmd: ControlCommand) => void) {
    const entry = this.ptrs.get(p.id)
    if (!entry) return
    const prevX = entry.x
    const prevY = entry.y
    const dt = Math.max(1, p.t - entry.t)
    entry.x = p.x
    entry.y = p.y
    entry.t = p.t
    const far = Math.hypot(p.x - entry.startX, p.y - entry.startY) > this.thresholds.tapMaxMovePx + 4
    if (far) this.spent = true

    if (this.left && this.ptrs.size === 1) {
      const { x, y, t } = this.left
      // after a scroll the fingers do not lift together: the last one is still following the throw
      if (this.state !== 'PENDING_2F' && p.t - t < 100) { this.left = { x: p.x, y: p.y, t }; return }
      if (Math.hypot(p.x - x, p.y - y) <= this.thresholds.tapMaxMovePx) return
      this.left = null
      this.spent = true
      this.primaryId = p.id
      this.ballistics.reset()
      this.state = 'MOVE_CURSOR'
    }

    if (this.state === 'PENDING_1F' && p.id === this.primaryId) {
      // too long for a tap: a small move is meant. Either way the pointer gets all of it, or short moves would be lost
      const slop = p.t - entry.startT > this.thresholds.tapMaxDurationMs ? 5 : this.thresholds.tapMaxMovePx
      if (Math.hypot(entry.x - entry.startX, entry.y - entry.startY) > slop) {
        this.state = 'MOVE_CURSOR'
        const d = this.ballistics.apply(entry.x - entry.startX, entry.y - entry.startY, Math.max(1, p.t - entry.startT), this.settings.sensitivity, this.settings.acceleration)
        if (d.dx || d.dy) emit({ type: 'move-rel', dx: d.dx, dy: d.dy })
      }
      return
    }

    if (this.state === 'MOVE_CURSOR' && p.id === this.primaryId) {
      const d = this.ballistics.apply(entry.x - prevX, entry.y - prevY, dt, this.settings.sensitivity, this.settings.acceleration)
      if (d.dx || d.dy) emit({ type: 'move-rel', dx: d.dx, dy: d.dy })
      return
    }

    if (this.state === 'PENDING_DOUBLE_TAP' && p.id === this.primaryId) {
      if (Math.hypot(entry.x - entry.startX, entry.y - entry.startY) > 6) {
        this.beginDrag(emit)
        const d = this.ballistics.apply(entry.x - prevX, entry.y - prevY, dt, this.settings.sensitivity, this.settings.acceleration)
        if (d.dx || d.dy) emit({ type: 'move-rel', dx: d.dx, dy: d.dy })
      }
      return
    }

    if (this.state === 'DRAG_ACTIVE' && p.id === this.primaryId) {
      const d = this.ballistics.apply(entry.x - prevX, entry.y - prevY, dt, this.settings.sensitivity, this.settings.acceleration)
      if (d.dx || d.dy) emit({ type: 'move-rel', dx: d.dx, dy: d.dy })
      return
    }

    if (this.state === 'PENDING_3F' && this.ptrs.size === 2 && far) this.state = 'PENDING_2F' // the third is gone: the two scroll

    if (this.state === 'PENDING_2F' && this.ptrs.size >= 2) {
      const [a, b] = this.firstTwo()
      const kind = this.pair.judge(a, b, Math.hypot(entry.x - prevX, entry.y - prevY), dt, this.thresholds)
      const cx = (a.x + b.x) / 2
      const cy = (a.y + b.y) / 2
      if (kind === 'pinch') {
        this.pinchLastDist = Math.hypot(b.x - a.x, b.y - a.y)
        this.centroidX = cx
        this.centroidY = cy
        this.spent = true
        this.state = 'LOCAL_PINCH_ZOOM'
      } else if (kind === 'slide') {
        this.scroll.reset()
        const dx = cx - this.centroidX
        const dy = cy - this.centroidY
        this.centroidX = cx
        this.centroidY = cy
        this.spent = true
        this.state = 'SCROLL_2F'
        const w = this.scroll.consume(dx, dy, dt / 2, this.settings.naturalScroll, this.settings.scrollSpeed)
        if (w.dx || w.dy) emit({ type: 'wheel', dx: w.dx, dy: w.dy })
      }
      return
    }

    if (this.state === 'SCROLL_2F' && this.ptrs.size >= 2) {
      const [a, b] = this.firstTwo()
      const cx = (a.x + b.x) / 2
      const cy = (a.y + b.y) / 2
      const dx = cx - this.centroidX
      const dy = cy - this.centroidY
      this.centroidX = cx
      this.centroidY = cy
      const w = this.scroll.consume(dx, dy, dt / 2, this.settings.naturalScroll, this.settings.scrollSpeed)
      if (w.dx || w.dy) emit({ type: 'wheel', dx: w.dx, dy: w.dy })
      return
    }

    if (this.state === 'LOCAL_PINCH_ZOOM' && this.ptrs.size >= 2) {
      const [a, b] = this.firstTwo()
      const dist = Math.hypot(b.x - a.x, b.y - a.y)
      if (this.pinchLastDist > 1 && dist > 1) {
        const scaleFactor = dist / this.pinchLastDist
        const cx = (a.x + b.x) / 2
        const cy = (a.y + b.y) / 2
        this.pinchLastDist = dist
        emit({ type: 'zoom-delta', scaleFactor, centerX: cx, centerY: cy, dx: cx - this.centroidX, dy: cy - this.centroidY })
        this.centroidX = cx
        this.centroidY = cy
      }
      return
    }

    if ((this.state === 'PENDING_3F' || this.state === 'SWIPE_3F') && !this.swipe3Fired && this.ptrs.size >= 3 && !this.holding && !this.dragButtonDown) {
      const c = this.currentCentroid()
      const dx = c.x - this.startCentroidX
      const dy = c.y - this.startCentroidY
      if (Math.hypot(dx, dy) > 42) {
        this.swipe3Fired = true
        this.spent = true
        this.state = 'SWIPE_3F'
        if (Math.abs(dy) > Math.abs(dx)) {
          emit({ type: 'shortcut', action: dy < 0 ? 'task-view' : 'show-desktop' })
        } else {
          emit({ type: 'shortcut', action: dx > 0 ? 'alt-tab-next' : 'alt-tab-prev' })
        }
      }
    }
  }

  onPointerUp(p: PointerSample, emit: (cmd: ControlCommand) => void) {
    const entry = this.ptrs.get(p.id)
    if (!entry) return
    this.ptrs.delete(p.id)
    const dur = p.t - entry.startT
    const moved = Math.hypot(p.x - entry.startX, p.y - entry.startY)
    this.keepLast(p.t)
    if (this.ptrs.size >= 2) this.initTwoFinger()

    if (this.settings.clickLock && !this.spent && this.state === 'MOVE_CURSOR' && dur <= this.thresholds.tapMaxDurationMs && moved <= this.thresholds.tapMaxMovePx) {
      // a tap drops what the drag lock is holding
      emit({ type: 'button', button: 0, down: false })
      emit({ type: 'feedback', kind: 'drag-end' })
      this.state = 'IDLE'
      this.primaryId = null
      return
    }

    if (this.state === 'PENDING_1F') {
      if (!this.spent && !this.holding && !this.longPressFired && dur <= this.thresholds.tapMaxDurationMs && moved <= this.thresholds.tapMaxMovePx) {
        if (this.settings.zeroDelayClick) {
          emit({ type: 'button', button: 0, down: true })
          emit({ type: 'button', button: 0, down: false })
          emit({ type: 'feedback', kind: 'tap', x: p.x, y: p.y })
          this.firstTapEmitted = true
        } else {
          this.firstTapEmitted = false
        }
        this.lastTapUpAt = p.t
        this.state = 'WAIT_DOUBLE_TAP'
      } else {
        this.state = 'IDLE'
      }
      this.primaryId = null
      return
    }

    if (this.state === 'PENDING_DOUBLE_TAP') {
      if (!this.holding && dur <= this.thresholds.tapMaxDurationMs) {
        if (this.firstTapEmitted) {
          // Second click triggers Windows double-click
          emit({ type: 'button', button: 0, down: true })
          emit({ type: 'button', button: 0, down: false })
        } else {
          emit({ type: 'button', button: 0, down: true })
          emit({ type: 'button', button: 0, down: false })
          emit({ type: 'button', button: 0, down: true })
          emit({ type: 'button', button: 0, down: false })
        }
        emit({ type: 'feedback', kind: 'tap', x: p.x, y: p.y })
      }
      this.firstTapEmitted = false
      this.state = 'IDLE'
      this.primaryId = null
      return
    }

    if (this.state === 'DRAG_ACTIVE' && p.id === this.primaryId) {
      if (this.dragButtonDown) {
        emit({ type: 'button', button: 0, down: false })
        emit({ type: 'feedback', kind: 'drag-end' })
        this.dragButtonDown = false
      }
      this.state = 'IDLE'
      this.primaryId = null
      return
    }

    if (this.state === 'PENDING_2F' && this.ptrs.size === 0) {
      if (!this.spent && !this.holding && dur <= this.thresholds.tapMaxDurationMs && moved <= this.thresholds.tapMaxMovePx + 4) {
        emit({ type: 'button', button: 1, down: true })
        emit({ type: 'button', button: 1, down: false })
        emit({ type: 'feedback', kind: 'right-click', x: p.x, y: p.y })
      }
      this.state = 'IDLE'
      this.primaryId = null
      return
    }

    if (this.state === 'SCROLL_2F' && this.ptrs.size === 0) {
      if (p.t - entry.t < INERTIA_MAX_PAUSE_MS) this.scroll.beginInertia()
      else this.scroll.stopInertia()
      this.state = 'IDLE'
      this.primaryId = null
      return
    }

    if (this.state === 'PENDING_3F' && this.ptrs.size === 0) {
      if (!this.spent && !this.holding && dur <= this.thresholds.tapMaxDurationMs + 60) {
        emit({ type: 'button', button: 2, down: true })
        emit({ type: 'button', button: 2, down: false })
        emit({ type: 'feedback', kind: 'middle-click', x: p.x, y: p.y })
      }
      this.state = 'IDLE'
      this.primaryId = null
      return
    }

    if (this.ptrs.size === 0) {
      this.state = 'IDLE'
      this.primaryId = null
      this.ballistics.reset()
    }
  }

  onPointerCancel(p: PointerSample, emit: (cmd: ControlCommand) => void) {
    this.ptrs.delete(p.id)
    if (this.ptrs.size === 0 || p.id === this.primaryId) {
      this.reset(emit)
      return
    }
    this.spent = true
    this.keepLast(p.t)
    if (this.ptrs.size >= 2) this.initTwoFinger()
  }

  private keepLast(t: number) {
    if (this.ptrs.size !== 1 || (this.dragButtonDown && this.ptrs.has(this.primaryId!))) return
    const { x, y } = this.ptrs.values().next().value!
    this.left = { x, y, t }
  }

  /** Periodic tick to advance long-press, double-tap timeout, and hold-to-drag timers. */
  tick(nowMs: number, emit: (cmd: ControlCommand) => void) {
    if (this.state === 'PENDING_1F' && !this.longPressFired && this.primaryId !== null) {
      const p = this.ptrs.get(this.primaryId)
      if (p && this.holding) this.state = 'MOVE_CURSOR'
      else if (p && nowMs - p.startT >= this.thresholds.longPressMs) {
        this.longPressFired = true
        this.spent = true
        this.left = { x: p.x, y: p.y, t: nowMs }
        emit({ type: 'button', button: 1, down: true })
        emit({ type: 'button', button: 1, down: false })
        emit({ type: 'feedback', kind: 'right-click', x: p.x, y: p.y })
        this.state = 'IDLE'
      }
      return
    }

    if (this.state === 'WAIT_DOUBLE_TAP' && nowMs - this.lastTapUpAt >= this.thresholds.doubleTapWindowMs) {
      if (!this.firstTapEmitted) {
        emit({ type: 'button', button: 0, down: true })
        emit({ type: 'button', button: 0, down: false })
        emit({ type: 'feedback', kind: 'tap' })
      }
      this.firstTapEmitted = false
      this.state = 'IDLE'
      return
    }

    if (this.state === 'PENDING_DOUBLE_TAP' && this.primaryId !== null) {
      const p = this.ptrs.get(this.primaryId)
      if (p && nowMs - p.startT >= 180) {
        this.beginDrag(emit)
      }
      return
    }
  }

  private beginDrag(emit: (cmd: ControlCommand) => void) {
    this.spent = true
    if (this.holding) { this.state = 'MOVE_CURSOR'; return }
    if (!this.dragButtonDown) {
      this.dragButtonDown = true
      emit({ type: 'button', button: 0, down: true })
      emit({ type: 'feedback', kind: 'drag-start' })
    }
    this.state = 'DRAG_ACTIVE'
  }

  /** The next step is measured from where the first two fingers are now. */
  private initTwoFinger() {
    const [a, b] = this.firstTwo()
    this.pair.start(a, b)
    this.pinchLastDist = Math.hypot(b.x - a.x, b.y - a.y)
    this.centroidX = (a.x + b.x) / 2
    this.centroidY = (a.y + b.y) / 2
  }

  private initCentroid() {
    const c = this.currentCentroid()
    this.startCentroidX = c.x
    this.startCentroidY = c.y
    this.centroidX = c.x
    this.centroidY = c.y
  }

  private currentCentroid(): { x: number; y: number } {
    let sx = 0
    let sy = 0
    let n = 0
    for (const p of this.ptrs.values()) { sx += p.x; sy += p.y; n++ }
    return n > 0 ? { x: sx / n, y: sy / n } : { x: 0, y: 0 }
  }

  private firstTwo(): [ActivePtr, ActivePtr] {
    const it = this.ptrs.values()
    return [it.next().value!, it.next().value!]
  }
}
