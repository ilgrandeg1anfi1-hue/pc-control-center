import { DirectTouchFSM } from './fsm-touch'
import { MouseEmulationFSM } from './fsm-mouse'
import { HapticEngine } from './haptics'
import { charToKeyCode, MOD_TO_BIT, MOD_TO_CODE, SCANCODES, StickyModifiers } from './keyboard'
import {
  encodeKeyModSync,
  encodeKeyScancode,
  encodeKeyUnicodePackets,
  encodeMouseButton,
  encodeMouseMoveAbs,
  encodeMouseMoveRel,
  encodeMouseWheel,
  encodeSystemCmd,
  encodeTouchFrame,
  SystemCommand,
} from './protocol'
import {
  DEFAULT_SETTINGS,
  type Aim,
  type Arm,
  type ControlCommand,
  type ControlSettings,
  type HostCapabilities,
  type ModifierId,
  type PointerSample,
  type Rect,
  type ShortcutAction,
  type ViewportTransform,
} from './types'
import { centreOn, clampTransform, clientToNorm, followPoint, isInsideRect, normToClient, panBy, reachEdge, stretch, zoomAroundPoint, zoomFreely } from './viewport'

const FAST_BUFFER_LIMIT = 4096
/** The last move may be lost on the unreliable channel: sent again on the reliable one after this pause. */
const RESEND_MS = 120
/** How high a line of the PC's text must be on the page to be read, px. */
const READABLE = 17
/** PointerEvent.buttons bit → protocol button. */
const MOUSE_BITS = [[1, 0], [2, 1], [4, 2], [8, 3], [16, 4]] as const
const SHORTCUTS: Record<ShortcutAction, string[]> = {
  'task-view': ['MetaLeft', 'Tab'],
  'alt-tab-next': ['AltLeft', 'Tab'],
  'alt-tab-prev': ['AltLeft', 'ShiftLeft', 'Tab'],
  'show-desktop': ['MetaLeft', 'KeyD'],
  'task-manager': ['ControlLeft', 'ShiftLeft', 'Escape'],
  'ctrl-c': ['ControlLeft', 'KeyC'],
  'ctrl-v': ['ControlLeft', 'KeyV'],
  'ctrl-z': ['ControlLeft', 'KeyZ'],
  'ctrl-a': ['ControlLeft', 'KeyA'],
}
const isMac = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.userAgent)

export interface TransportSink {
  /** Returns true if sent, false if unavailable/backpressured. */
  sendBinary: (reliable: boolean, data: Uint8Array) => boolean
  /** Current bufferedAmount on the unreliable fast channel (for bufferbloat protection §8.2). */
  fastBufferedAmount?: () => number
}

export interface ControllerCallbacks {
  onFeedback?: (kind: string, x?: number, y?: number) => void
  /** settle: the fingers are off the view, it goes there by itself. */
  onTransformChange?: (t: ViewportTransform, settle: boolean) => void
  onModifiersChange?: (state: StickyModifiers['state']) => void
  /** Where the pointer is, 0..1 of the PC's screen. */
  onCursor?: (u: number, v: number) => void
  onArm?: (arm: Arm) => void
  onAim?: (aim: Aim) => void
}

/**
 * Orchestrates the pure FSMs, rAF coalescing, immediate flush on click,
 * SCTP bufferbloat guard, inertial scrolling, sticky modifiers, and anti-stuck failsafes.
 */
export class RemoteControlEngine {
  readonly mouseFsm: MouseEmulationFSM
  readonly touchFsm: DirectTouchFSM
  readonly modifiers = new StickyModifiers()
  readonly haptics = new HapticEngine()

  settings: ControlSettings
  caps: HostCapabilities = { binaryInput: true, nativeTouch: false, sas: false }
  videoRect: Rect = { x: 0, y: 0, width: 1, height: 1 }
  transform: ViewportTransform = { zoom: 1, panX: 0, panY: 0 }

  private sink: TransportSink
  private cb: ControllerCallbacks
  private seq = 0
  private relSeq = 0
  private wheelSeq = 0 // its own: the PC drops a wheel packet too far ahead of the last wheel one
  private view: Rect = { x: 0, y: 0, width: 1, height: 1 }
  private streamW = 1920
  private streamH = 1080
  /** This device's own pointer: moves show at once instead of after a round trip. */
  private cursor = { u: 0.5, v: 0.5 }
  private lastMoveAt = -1e9
  private resendAt = 0
  private mouseMask = 0
  /** Mouse buttons held with the keys of the page. */
  private readonly pressed = new Set<number>()
  private arm: Arm = null
  private aim: Aim = null
  /** The touch going on is passed to Windows as it is: not when a key is waiting for it. */
  private native = false
  private onPad = false
  private viewMoved = false
  /** What two fingers on the picture ask for, limits or not. */
  private asked: ViewportTransform | null = null
  /** While one writes on a small view, and until it has gone back. scale: page pixels for one of the PC; before: the view to go back to, in a picture this wide; fresh: the PC has not said yet where. */
  private writing: { on: boolean; scale: number; before: ViewportTransform; width: number; fresh: boolean } | null = null
  private caret: { u: number; v: number; h: number } | null = null
  private wroteAt = -1e9
  private approachTimer = 0
  private readonly held = new Set<string>()
  private pendingWheelDx = 0
  private pendingWheelDy = 0
  private pendingAbs: { u: number; v: number; monitorId: number } | null = null
  private pendingRel = { dx: 0, dy: 0 }
  /** No picture on this device: the trackpad moves the pointer by steps from wherever it is, across all the PC's monitors, and there is no view to zoom. */
  blind = false
  /** Round trip in ms, from the session's heartbeat. */
  rtt = 0
  private rafId = 0
  private timerId = 0
  private lastTick = 0
  /** For how long, since the finger came down, the page gave no frames. Its moves and its lifting wait for them, so this is not holding still: it would end in a right click. */
  private stuck = 0
  private activeUntil = 0
  private disposed = false

  constructor(sink: TransportSink, cb: ControllerCallbacks = {}, initial: ControlSettings = DEFAULT_SETTINGS) {
    this.sink = sink
    this.cb = cb
    this.settings = { ...initial }
    this.mouseFsm = new MouseEmulationFSM(this.settings)
    this.touchFsm = new DirectTouchFSM(this.touchSettings())
    this.syncHaptics()
  }

  private touchSettings(): ControlSettings { return { ...this.settings, scrollSpeed: this.settings.touchScrollSpeed } }

  updateSettings(next: ControlSettings) {
    this.settings = { ...next }
    this.mouseFsm.updateConfig(this.settings)
    this.touchFsm.updateConfig(this.touchSettings())
    this.syncHaptics()
  }

  setCapabilities(caps: HostCapabilities) {
    this.caps = { ...caps }
  }

  /** The picture, the area around it that a zoomed view can fill, and the PC screen's size. A turned device keeps its zoom. */
  setLayout(rect: Rect, view: Rect, streamW: number, streamH: number) {
    const old = this.videoRect
    this.videoRect = rect
    this.view = view
    this.streamW = Math.max(1, streamW)
    this.streamH = Math.max(1, streamH)
    if (this.writing) {
      if (rect.x === old.x && rect.y === old.y && rect.width === old.width && rect.height === old.height) return
      // the same look in the new place, and from there to where it goes (skip while a rect has no width: a layout transition would divide by zero)
      if (old.width > 0 && rect.width > 0) {
        const { zoom, panX, panY } = this.transform
        this.setTransform({ zoom: (zoom * old.width) / rect.width, panX: panX + old.x - rect.x, panY: panY + old.y - rect.y })
      }
      this.approach()
    } else if (this.transform.zoom > 1) {
      const { zoom, panX, panY } = this.transform
      this.setTransform(clampTransform(rect, { zoom, panX: panX * rect.width / Math.max(1, old.width), panY: panY * rect.height / Math.max(1, old.height) }, view))
      this.follow()
    }
  }

  /** The phone's keyboard leaves the picture a strip, and the whole screen in it would be a stamp: the view comes close enough to read, follows what is written, and goes back afterwards. */
  setWriting(on: boolean) {
    if (on === !!this.writing?.on) return
    if (this.writing) this.writing.on = on // on its way back: the view to go back to is still that one
    else this.writing = { on, scale: 0, before: this.transform, width: Math.max(1, this.videoRect.width), fresh: true }
    this.writeAt(this.streamH / 54) // about a line, until the PC tells
    this.writing.fresh = true
    this.caret = null
    this.approach()
  }

  /** Close enough to read a line this high on the PC, and no further than the view already was. */
  private writeAt(line: number) {
    const w = this.writing!, had = w.before.zoom > 1.01 ? (w.before.zoom * w.width) / this.streamW : 0
    w.scale = Math.max(had, READABLE / line)
  }

  /** Once the page has settled around the phone's keyboard. */
  private approach() {
    clearTimeout(this.approachTimer)
    this.approachTimer = window.setTimeout(() => {
      const w = this.writing, r = this.videoRect
      if (!w || this.disposed) return
      if (!w.on) {
        this.writing = null
        const k = r.width / w.width
        return this.setTransform(clampTransform(r, { zoom: w.before.zoom, panX: w.before.panX * k, panY: w.before.panY * k }, this.view), true)
      }
      const zoom = r.width > 0 ? (w.scale * this.streamW) / r.width : 1, at = this.caret ?? { u: this.cursor.u, v: this.cursor.v }
      this.setTransform(zoom < 1.4 ? { zoom: 1, panX: 0, panY: 0 } : centreOn(r, this.view, zoom, at.u, at.v), true)
    }, this.writing?.on ? 60 : 250)
  }

  /** The view was brought closer or further by hand: so it stays. */
  private keepScale() {
    if (!this.writing) return
    this.writing.fresh = false
    this.writing.scale = (this.transform.zoom * this.videoRect.width) / this.streamW
  }

  private wrote() {
    this.wroteAt = performance.now()
    this.toCaret()
  }

  /** Just enough to keep it in sight, or in the middle when it is elsewhere. */
  private toCaret() {
    const c = this.caret, r = this.videoRect, v = this.view
    if (!this.writing?.on || !c || this.asked) return
    const p = normToClient(c.u, c.v, r, this.transform)
    const next = isInsideRect(p.x, p.y, v) ? followPoint(r, v, this.transform, c.u, c.v) : centreOn(r, v, this.transform.zoom, c.u, c.v)
    if (next !== this.transform) this.setTransform(next, true)
  }

  /** Where one is writing on the PC, and how high its line is: parts of its screen. Null when the program does not say. */
  setCaret(caret: { u: number; v: number; h: number } | null) {
    this.caret = caret
    if (!this.writing?.on || !caret) return
    if (this.writing.fresh) {
      this.writing.fresh = false
      this.writeAt(Math.max(12, Math.min(80, caret.h * this.streamH)))
      this.approach()
    } else if (performance.now() - this.wroteAt < 1500) this.toCaret() // not when it moves because the page under it is scrolled
  }

  /** The PC's own report of its pointer. Ignored while this device is moving it: it is a round trip old and would pull it back. */
  hostCursor(u: number, v: number) {
    if (performance.now() - this.lastMoveAt < 200 + this.rtt || this.mouseFsm.busy) return
    this.cursor = { u, v }
    this.cb.onCursor?.(u, v)
  }

  private moveTo(u: number, v: number) {
    this.cursor = { u: Math.max(0, Math.min(1, u)), v: Math.max(0, Math.min(1, v)) }
    this.lastMoveAt = performance.now()
    this.pendingAbs = { ...this.cursor, monitorId: 0 }
    this.cb.onCursor?.(this.cursor.u, this.cursor.v)
  }

  private follow() {
    if (this.settings.mode !== 'mouse') return
    const next = followPoint(this.videoRect, this.view, this.transform, this.cursor.u, this.cursor.v)
    if (next !== this.transform) this.setTransform(next)
  }

  /** The view was moved by hand: the pointer comes to it, rather than pulling it back where it was. */
  private fetchCursor() {
    this.viewMoved = false
    const p = normToClient(this.cursor.u, this.cursor.v, this.videoRect, this.transform), v = this.view
    const x = Math.max(v.x + 48, Math.min(v.x + v.width - 48, p.x)), y = Math.max(v.y + 48, Math.min(v.y + v.height - 48, p.y))
    if (this.transform.zoom > 1 && (x !== p.x || y !== p.y)) this.cursor = clientToNorm(x, y, this.videoRect, this.transform)
  }

  toggleZoom() {
    this.haptics.trigger('key')
    if (this.transform.zoom > 1) { this.resetZoom(); return this.keepScale() }
    // around the pointer, or the last point touched, and brought towards the middle: a corner too ends up in full view
    const at = normToClient(this.cursor.u, this.cursor.v, this.videoRect, this.transform)
    const next = zoomAroundPoint(this.videoRect, this.transform, 2.5, at.x, at.y, this.view)
    const v = this.view
    this.setTransform(panBy(this.videoRect, next, v.x + v.width / 2 - at.x, v.y + v.height / 2 - at.y, v), true)
    this.keepScale()
  }

  /** Direct touch: what the next touch does, instead of a left click. */
  setArm(arm: Arm) {
    this.touchFsm.arm = arm
    this.haptics.trigger('key')
    this.syncTouch()
  }

  private syncTouch() {
    if (this.arm !== this.touchFsm.arm) this.cb.onArm?.((this.arm = this.touchFsm.arm))
    if (this.aim !== this.touchFsm.aim) this.cb.onAim?.((this.aim = this.touchFsm.aim))
  }

  setTransform(t: ViewportTransform, settle = false) {
    this.transform = t
    this.cb.onTransformChange?.(t, settle)
  }

  resetZoom() {
    this.setTransform({ zoom: 1, panX: 0, panY: 0 }, true)
  }

  private syncHaptics() {
    this.haptics.hapticsEnabled = this.settings.hapticsEnabled
    this.haptics.audioEnabled = this.settings.audioFeedback
  }

  /** The loop runs only while there is something to do: a phone left on the page does not spend battery on it. */
  private wake() {
    this.activeUntil = performance.now() + 1000
    if (!this.rafId && !this.disposed) this.startLoop()
  }

  private startLoop() {
    this.lastTick = performance.now()
    const step = (now: number) => {
      if (this.disposed) return
      const dt = Math.max(1, Math.min(50, now - this.lastTick))
      this.stuck += Math.max(0, now - this.lastTick - 50)
      this.lastTick = now

      this.tick(now)

      // Step inertial scrolling
      const scrollPhysics = this.settings.mode === 'mouse' ? this.mouseFsm.scroll : this.touchFsm.scroll
      if (scrollPhysics.hasInertia) {
        const w = scrollPhysics.stepInertia(dt, this.settings.naturalScroll, this.settings.mode === 'mouse' ? this.settings.scrollSpeed : this.settings.touchScrollSpeed)
        if (w && (w.dx || w.dy)) {
          this.pendingWheelDx += w.dx
          this.pendingWheelDy += w.dy
        }
      }

      this.flushFast()
      if (this.resendAt && now >= this.resendAt) this.flushAbs(true)
      const pending = this.pendingAbs || this.resendAt || Math.abs(this.pendingRel.dx) >= 1 || Math.abs(this.pendingRel.dy) >= 1 || Math.abs(this.pendingWheelDx) >= 1 || Math.abs(this.pendingWheelDy) >= 1
      if (now < this.activeUntil || pending || scrollPhysics.hasInertia || this.mouseFsm.busy || this.touchFsm.busy) {
        this.rafId = requestAnimationFrame(step)
        return
      }
      this.rafId = 0
      clearInterval(this.timerId)
    }
    this.rafId = requestAnimationFrame(step)
    // Secondary timer guarantees long-press/double-tap timers keep advancing even if rAF is throttled
    this.timerId = window.setInterval(() => {
      if (this.disposed) return
      this.tick(performance.now())
    }, 35)
  }

  private tick(now: number) {
    const seen = Math.min(now, this.lastTick + 50) - this.stuck
    this.mouseFsm.tick(seen, cmd => this.dispatch(cmd))
    this.touchFsm.tick(this.settings.nativeTouch && this.native ? now : seen, this.videoRect, this.transform, this.native, cmd => this.dispatch(cmd)) // the fingers Windows gets as they are must be repeated, frames or not
    this.syncTouch()
  }

  /** pad: the event comes from the touchpad area, where a mouse too drags like a finger. */
  handlePointerDown(ev: PointerEvent, pad = false) {
    this.wake()
    if (ev.pointerType === 'mouse' && !pad) {
      this.mouseMask = 0 // it comes for the first button only: one let go outside the window would swallow this click
      return this.onMouse(ev, ev.buttons)
    }
    const sample = this.toSample(ev)
    // without frames nothing was seen moving: this finger does not stop a scroll, it taps
    if (sample.t - this.lastTick > 100) for (const f of [this.mouseFsm, this.touchFsm]) f.scroll.stopInertia()
    this.lastTick = performance.now()
    this.stuck = Math.max(0, this.lastTick - sample.t)
    this.onPad = pad
    if (this.settings.mode === 'mouse') {
      this.mouseFsm.onPointerDown(sample, cmd => this.dispatch(cmd))
      return
    }
    if (!this.touchFsm.busy) this.native = this.caps.nativeTouch && !this.touchFsm.arm
    this.touchFsm.onPointerDown(sample, this.videoRect, this.transform, this.native, cmd => this.dispatch(cmd))
    this.syncTouch()
  }

  handlePointerMove(ev: PointerEvent, pad = false) {
    if (ev.pointerType === 'mouse' && !pad) { this.wake(); return this.onMouse(ev, ev.buttons) }
    this.wake()
    const coalesced = typeof ev.getCoalescedEvents === 'function' ? ev.getCoalescedEvents() : null
    const list = coalesced && coalesced.length > 0 ? coalesced : [ev]
    for (const item of list) {
      const sample = this.toSample(item)
      if (this.settings.mode === 'mouse') {
        this.mouseFsm.onPointerMove(sample, cmd => this.dispatch(cmd))
      } else {
        this.touchFsm.onPointerMove(sample, this.videoRect, this.transform, this.native, cmd => this.dispatch(cmd))
      }
    }
    this.syncTouch()
  }

  handlePointerUp(ev: PointerEvent, pad = false) {
    this.endPointer(ev, pad, false)
  }

  handlePointerCancel(ev: PointerEvent, pad = false) {
    this.endPointer(ev, pad, true)
  }

  private endPointer(ev: PointerEvent, pad: boolean, canceled: boolean) {
    this.wake()
    if (ev.pointerType === 'mouse' && !pad) return this.onMouse(ev, canceled ? 0 : ev.buttons)
    const sample = this.toSample(ev)
    if (this.settings.mode !== 'mouse') {
      this.touchFsm.onPointerUp(sample, this.videoRect, this.transform, this.native, cmd => this.dispatch(cmd), canceled)
      this.syncTouch()
    } else if (canceled) {
      this.mouseFsm.onPointerCancel(sample, cmd => this.dispatch(cmd))
    } else {
      this.mouseFsm.onPointerUp(sample, cmd => this.dispatch(cmd))
    }
    // the view goes to rest inside its limits, also when a finger had caught it on its way; almost at 1× the edges would stay cut by a few pixels
    const now = this.transform, rest = clampTransform(this.videoRect, now.zoom < 1.08 ? { zoom: 1, panX: 0, panY: 0 } : now, this.view)
    if (this.asked || rest.zoom !== now.zoom || rest.panX !== now.panX || rest.panY !== now.panY) this.setTransform(rest, true)
    this.asked = null
  }

  /** A real mouse, in both modes: it points where it is, hover included. A zoomed view slides with it, so every point stays reachable. */
  private onMouse(ev: PointerEvent, buttons: number) {
    const r = this.videoRect
    const u = Math.max(0, Math.min(1, (ev.clientX - r.x) / Math.max(1, r.width)))
    const v = Math.max(0, Math.min(1, (ev.clientY - r.y) / Math.max(1, r.height)))
    const zoom = this.transform.zoom
    if (zoom > 1) this.setTransform({ zoom, panX: -u * (zoom - 1) * r.width, panY: -v * (zoom - 1) * r.height })
    if (u !== this.cursor.u || v !== this.cursor.v) this.moveTo(u, v)
    // a second button pressed while the first is down comes as a move, not as a press: the mask tells
    for (const [bit, button] of MOUSE_BITS) {
      if ((buttons ^ this.mouseMask) & bit) this.dispatch({ type: 'button', button, down: !!(buttons & bit) })
    }
    this.mouseMask = buttons
  }

  handleWheel(ev: WheelEvent) {
    this.wake()
    // a laptop trackpad's pinch arrives as Ctrl+wheel without the Ctrl key: it zooms the view. With the real Ctrl the PC gets it
    if (ev.ctrlKey && !this.held.has('ControlLeft') && !this.held.has('ControlRight')) {
      this.setTransform(zoomAroundPoint(this.videoRect, this.transform, Math.exp(-ev.deltaY / 100), ev.clientX, ev.clientY, this.view))
      return
    }
    const k = ev.deltaMode === 1 ? 40 : ev.deltaMode === 2 ? 400 : 1
    this.pendingWheelDx += ev.deltaX * k
    this.pendingWheelDy -= ev.deltaY * k
  }

  /** Direct virtual button control (Portrait Dock LMB / MID / RMB). */
  setButton(button: 0 | 1 | 2 | 3 | 4, down: boolean) {
    this.press(button, down)
    this.flushFast(true) // force pending movement before click!
    this.sink.sendBinary(true, encodeMouseButton(button, down))
    if (down) this.haptics.trigger(button === 1 ? 'right-click' : button === 2 ? 'middle-click' : 'tap')
    else this.consumeLatchedMods()
  }

  private press(button: number, down: boolean) {
    if (down) this.pressed.add(button)
    else this.pressed.delete(button)
    this.mouseFsm.holding = this.pressed.size > 0
  }

  cycleModifier(id: ModifierId) {
    this.modifiers.cycle(id)
    this.sink.sendBinary(true, encodeKeyModSync(this.modMask()))
    this.cb.onModifiersChange?.({ ...this.modifiers.state })
    this.haptics.trigger('key')
  }

  sendSpecialKey(code: string) {
    const sc = SCANCODES[code]
    if (!sc) return
    this.wrote()
    this.sink.sendBinary(true, encodeKeyScancode(sc.scan, true, sc.extended))
    this.sink.sendBinary(true, encodeKeyScancode(sc.scan, false, sc.extended))
    this.consumeLatchedMods()
    this.haptics.trigger('key')
  }

  /** Dual-strategy text sender: uses scancode when Ctrl/Alt/Win is active, Unicode otherwise (§3.4). */
  sendTextInput(text: string) {
    if (!text) return
    this.wrote()
    if (this.modifiers.hasShortcutMod() && text.length === 1) {
      const code = charToKeyCode(text)
      if (code && SCANCODES[code]) {
        this.sendSpecialKey(code)
        return
      }
    }
    const packets = encodeKeyUnicodePackets(text)
    for (const pkt of packets) this.sink.sendBinary(true, pkt)
    this.consumeLatchedMods()
  }

  sendShortcut(action: ShortcutAction) {
    this.combo(SHORTCUTS[action])
  }

  /** Presses the keys together, then releases them in reverse. */
  combo(codes: string[]) {
    this.wrote()
    const keys = codes.map(c => SCANCODES[c]).filter(Boolean)
    for (const k of keys) this.sink.sendBinary(true, encodeKeyScancode(k.scan, true, k.extended))
    for (const k of [...keys].reverse()) this.sink.sendBinary(true, encodeKeyScancode(k.scan, false, k.extended))
    // the combination released its own Ctrl, Alt…: put back the ones the user locked, or holds on a real keyboard
    this.consumeLatchedMods()
    const mask = this.modMask()
    if (mask) {
      this.sink.sendBinary(true, encodeKeyModSync(0))
      this.sink.sendBinary(true, encodeKeyModSync(mask))
    }
    this.haptics.trigger('key')
  }

  /** A key of a real keyboard. False when the PC has no such key, or for a release whose press was not sent. */
  key(code: string, down: boolean): boolean {
    const sc = SCANCODES[code]
    if (!sc || (!down && !this.held.has(code))) return false
    if (down) { this.held.add(code); this.wrote() }
    else this.held.delete(code)
    this.sink.sendBinary(true, encodeKeyScancode(sc.scan, down, sc.extended))
    const mod = /^(Control|Shift|Alt|Meta)/.test(code)
    if (down && !mod) this.consumeLatchedMods()
    if (!down && mod && this.modifiers.hasAnyActive()) this.sink.sendBinary(true, encodeKeyModSync(this.modMask())) // the same one may be latched on screen
    // macOS sends no key-up for keys released while Cmd is down
    if (!down && isMac && code.startsWith('Meta')) for (const c of [...this.held]) if (!/^(Control|Shift|Alt)/.test(c)) this.key(c, false)
    return true
  }

  /** Modifiers held on the PC: the ones latched on screen and the ones down on a real keyboard. */
  private modMask() {
    let mask = this.modifiers.getMask()
    for (const id of ['ctrl', 'shift', 'alt', 'win'] as const) {
      if (this.held.has(MOD_TO_CODE[id])) mask |= MOD_TO_BIT[id]
      if (this.held.has(MOD_TO_CODE[id].replace('Left', 'Right'))) mask |= MOD_TO_BIT[id] << 4 // AltGr too: left out, the PC would let it go
    }
    return mask
  }

  /** Anti-stuck failsafe: cancels active FSM drags/contacts, resets modifiers, and sends RELEASE_ALL. */
  releaseAll() {
    this.held.clear()
    this.pressed.clear()
    this.mouseFsm.holding = false
    if (this.asked) this.setTransform(this.transform, true) // cut short by a turn or a call: no finger will be lifted to put the view back
    this.asked = null
    this.pendingWheelDx = 0
    this.pendingWheelDy = 0
    this.pendingAbs = null
    this.pendingRel.dx = this.pendingRel.dy = 0 // otherwise step() flushes a stale relative move after ReleaseAll
    this.resendAt = 0
    this.mouseFsm.reset(cmd => this.dispatch(cmd))
    this.touchFsm.reset(cmd => this.dispatch(cmd))
    this.syncTouch()
    if (this.modifiers.resetAll()) {
      this.cb.onModifiersChange?.({ ...this.modifiers.state })
    }
    this.sink.sendBinary(true, encodeSystemCmd(SystemCommand.ReleaseAll))
  }

  private consumeLatchedMods() {
    if (this.modifiers.consumeLatched()) {
      this.sink.sendBinary(true, encodeKeyModSync(this.modMask()))
      this.cb.onModifiersChange?.({ ...this.modifiers.state })
    }
  }

  private dispatch(cmd: ControlCommand) {
    switch (cmd.type) {
      case 'move-rel': {
        if (this.blind) {
          const gain = Math.max(1, this.streamW / 1920)
          this.pendingRel.dx += cmd.dx * gain
          this.pendingRel.dy += cmd.dy * gain
          break
        }
        // sent as a position: nothing accumulates, so what this device shows and where the PC's pointer is stay the same
        if (this.viewMoved) this.fetchCursor()
        const gain = Math.max(1, this.streamW / 1920) / Math.sqrt(this.transform.zoom)
        this.moveTo(this.cursor.u + (cmd.dx * gain) / this.streamW, this.cursor.v + (cmd.dy * gain) / this.streamH)
        this.follow()
        break
      }
      case 'move-abs': { // only from a finger on the picture
        const { u, v } = reachEdge(cmd, this.videoRect, this.transform, this.view)
        this.moveTo(u, v)
        break
      }
      case 'wheel':
        this.pendingWheelDx += cmd.dx
        this.pendingWheelDy += cmd.dy
        break
      case 'button':
        this.flushFast(true) // flush pending deltas on reliable ordering before button
        this.sink.sendBinary(true, encodeMouseButton(cmd.button, cmd.down))
        if (!cmd.down) { this.press(cmd.button, false); this.consumeLatchedMods() } // a tap drops what Drag was holding
        break
      case 'touch-frame':
        this.sink.sendBinary(cmd.reliable, encodeTouchFrame(cmd.contacts.map(c => ({ ...c, ...reachEdge(c, this.videoRect, this.transform, this.view) }))))
        break
      case 'shortcut':
        this.sendShortcut(cmd.action)
        break
      case 'zoom-delta':
        if (this.blind) break
        if (this.onPad) {
          // the fingers are on the touchpad, not on the picture: the pointer is the centre
          const p = normToClient(this.cursor.u, this.cursor.v, this.videoRect, this.transform)
          this.setTransform(zoomAroundPoint(this.videoRect, this.transform, cmd.scaleFactor, p.x, p.y, this.view))
          this.follow()
        } else {
          const to = zoomFreely(this.videoRect, this.asked ?? this.transform, cmd.scaleFactor, cmd.centerX, cmd.centerY)
          this.asked = { zoom: to.zoom, panX: to.panX + cmd.dx, panY: to.panY + cmd.dy }
          this.transform = clampTransform(this.videoRect, this.asked, this.view)
          this.cb.onTransformChange?.(stretch(this.videoRect, this.view, this.transform, this.asked), false)
          this.viewMoved = true
        }
        this.keepScale()
        break
      case 'feedback':
        this.haptics.trigger(cmd.kind === 'long-press-start' ? 'drag-start' : cmd.kind)
        this.cb.onFeedback?.(cmd.kind, cmd.x, cmd.y)
        break
    }
  }

  private flushFast(forceReliable = false) {
    const fastBuffered = this.sink.fastBufferedAmount?.() ?? 0
    const canSendFast = forceReliable || fastBuffered < FAST_BUFFER_LIMIT
    if (!canSendFast) return
    this.flushAbs(forceReliable)
    this.flushRel(forceReliable)

    if (this.pendingWheelDx !== 0 || this.pendingWheelDy !== 0) {
      const dx = Math.max(-32768, Math.min(32767, Math.trunc(this.pendingWheelDx)))
      const dy = Math.max(-32768, Math.min(32767, Math.trunc(this.pendingWheelDy)))
      if (dx !== 0 || dy !== 0) {
        this.pendingWheelDx -= dx
        this.pendingWheelDy -= dy
        this.wheelSeq = (this.wheelSeq + 1) & 0xffff
        this.sink.sendBinary(false, encodeMouseWheel(this.wheelSeq, dx, dy))
      }
    }
  }

  private flushAbs(reliable: boolean) {
    // also before a button: it would be pressed or let go where the pointer was, if the last move got lost
    const abs = this.pendingAbs ?? (reliable && this.resendAt ? { ...this.cursor, monitorId: 0 } : null)
    if (!abs) return
    this.pendingAbs = null
    this.resendAt = reliable ? 0 : performance.now() + RESEND_MS
    const seq = (this.seq = (this.seq + 1) & 0xffff)
    this.sink.sendBinary(reliable, encodeMouseMoveAbs(seq, abs.monitorId, abs.u, abs.v))
  }

  private flushRel(reliable: boolean) {
    const rel = this.pendingRel, dx = Math.trunc(rel.dx), dy = Math.trunc(rel.dy)
    if (!dx && !dy) return
    rel.dx -= dx
    rel.dy -= dy
    this.relSeq = (this.relSeq + 1) & 0xffff
    this.sink.sendBinary(reliable, encodeMouseMoveRel(this.relSeq, dx, dy))
  }

  private toSample(ev: PointerEvent): PointerSample {
    return {
      id: ev.pointerId,
      x: ev.clientX,
      y: ev.clientY,
      t: ev.timeStamp || performance.now(),
      width: ev.width || 16,
      height: ev.height || 16,
      pressure: ev.pressure || 0.5,
      pointerType: ev.pointerType,
    }
  }

  dispose() {
    if (this.disposed) return
    this.disposed = true
    cancelAnimationFrame(this.rafId)
    clearInterval(this.timerId)
    clearTimeout(this.approachTimer)
    this.releaseAll()
    this.haptics.dispose()
  }
}
