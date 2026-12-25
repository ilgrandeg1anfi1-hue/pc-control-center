export type ControlMode = 'touch' | 'mouse'
export type ModifierId = 'ctrl' | 'shift' | 'alt' | 'win'
export type ModifierState = 'off' | 'latched' | 'locked'
export type HandSide = 'left' | 'right'
/** Direct touch: what the next touch does instead of a left click. */
export type Arm = 'right' | 'middle' | 'drag' | null
/** Direct touch: a held finger (`hold`: lifted here it is a right click), one that aims, one that drags. */
export type Aim = 'hold' | 'aim' | 'drag' | null

export interface Rect {
  x: number
  y: number
  width: number
  height: number
}

export interface ViewportTransform {
  zoom: number
  panX: number
  panY: number
}

export interface PointerSample {
  id: number
  x: number
  y: number
  t: number
  width?: number
  height?: number
  pressure?: number
  pointerType?: string
}

export interface GestureThresholds {
  tapMaxDurationMs: number
  tapMaxMovePx: number
  doubleTapWindowMs: number
  longPressMs: number
  scrollDeadzonePx: number
  pinchThresholdRatio: number
}

export const DEFAULT_THRESHOLDS: GestureThresholds = {
  tapMaxDurationMs: 220,
  tapMaxMovePx: 10,
  doubleTapWindowMs: 260,
  longPressMs: 450,
  scrollDeadzonePx: 6,
  pinchThresholdRatio: 1.08,
}

export interface ControlSettings {
  mode: ControlMode
  /** Direct touch sends the fingers to Windows as they are, instead of phone gestures (tap, scroll, hold and drag). */
  nativeTouch: boolean
  sensitivity: number
  acceleration: number
  naturalScroll: boolean
  scrollSpeed: number
  /** Scrolling in direct touch, kept apart from the trackpad's. */
  touchScrollSpeed: number
  dominantHand: HandSide
  zeroDelayClick: boolean
  showLocalCursor: 'auto' | 'on' | 'off'
  hapticsEnabled: boolean
  audioFeedback: boolean
  clickLock: boolean
}

export const DEFAULT_SETTINGS: ControlSettings = {
  mode: 'mouse',
  nativeTouch: false,
  sensitivity: 1.6,
  acceleration: 1.35,
  naturalScroll: true,
  scrollSpeed: 1.0,
  touchScrollSpeed: 1.0,
  dominantHand: 'right',
  zeroDelayClick: true,
  showLocalCursor: 'on',
  hapticsEnabled: true,
  audioFeedback: false,
  clickLock: false,
}

export interface HostCapabilities {
  binaryInput: boolean
  nativeTouch: boolean
  sas: boolean
}

export interface CursorState {
  seq: number
  visible: boolean
  shape: number
  u: number
  v: number
  monitorId: number
}

export type ShortcutAction =
  | 'task-view'
  | 'alt-tab-next'
  | 'alt-tab-prev'
  | 'show-desktop'
  | 'task-manager'
  | 'ctrl-c'
  | 'ctrl-v'
  | 'ctrl-z'
  | 'ctrl-a'

export type ControlCommand =
  | { type: 'move-rel'; dx: number; dy: number }
  | { type: 'move-abs'; u: number; v: number; monitorId?: number }
  | { type: 'button'; button: 0 | 1 | 2 | 3 | 4; down: boolean }
  | { type: 'wheel'; dx: number; dy: number; inertial?: boolean }
  | { type: 'touch-frame'; contacts: TouchContactOut[]; reliable: boolean }
  | { type: 'shortcut'; action: ShortcutAction }
  | { type: 'zoom-delta'; scaleFactor: number; centerX: number; centerY: number; dx: number; dy: number }
  | { type: 'feedback'; kind: 'tap' | 'right-click' | 'long-press-start' | 'drag-start' | 'drag-end' | 'middle-click'; x?: number; y?: number }

export interface TouchContactOut {
  id: number
  state: 0 | 1 | 2 | 3 // DOWN, MOVE, UP, CANCEL
  u: number
  v: number
  width: number
  height: number
  pressure: number
}
