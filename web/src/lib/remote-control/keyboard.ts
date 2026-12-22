import type { ModifierId, ModifierState } from './types'

export interface Scancode {
  scan: number
  extended: boolean
}

/** Set 1 hardware scancodes matching Windows SendInput KEYEVENTF_SCANCODE. */
export const SCANCODES: Record<string, Scancode> = {
  Escape: { scan: 0x01, extended: false },
  Digit1: { scan: 0x02, extended: false },
  Digit2: { scan: 0x03, extended: false },
  Digit3: { scan: 0x04, extended: false },
  Digit4: { scan: 0x05, extended: false },
  Digit5: { scan: 0x06, extended: false },
  Digit6: { scan: 0x07, extended: false },
  Digit7: { scan: 0x08, extended: false },
  Digit8: { scan: 0x09, extended: false },
  Digit9: { scan: 0x0a, extended: false },
  Digit0: { scan: 0x0b, extended: false },
  Minus: { scan: 0x0c, extended: false },
  Equal: { scan: 0x0d, extended: false },
  Backspace: { scan: 0x0e, extended: false },
  Tab: { scan: 0x0f, extended: false },
  KeyQ: { scan: 0x10, extended: false },
  KeyW: { scan: 0x11, extended: false },
  KeyE: { scan: 0x12, extended: false },
  KeyR: { scan: 0x13, extended: false },
  KeyT: { scan: 0x14, extended: false },
  KeyY: { scan: 0x15, extended: false },
  KeyU: { scan: 0x16, extended: false },
  KeyI: { scan: 0x17, extended: false },
  KeyO: { scan: 0x18, extended: false },
  KeyP: { scan: 0x19, extended: false },
  BracketLeft: { scan: 0x1a, extended: false },
  BracketRight: { scan: 0x1b, extended: false },
  Enter: { scan: 0x1c, extended: false },
  ControlLeft: { scan: 0x1d, extended: false },
  KeyA: { scan: 0x1e, extended: false },
  KeyS: { scan: 0x1f, extended: false },
  KeyD: { scan: 0x20, extended: false },
  KeyF: { scan: 0x21, extended: false },
  KeyG: { scan: 0x22, extended: false },
  KeyH: { scan: 0x23, extended: false },
  KeyJ: { scan: 0x24, extended: false },
  KeyK: { scan: 0x25, extended: false },
  KeyL: { scan: 0x26, extended: false },
  Semicolon: { scan: 0x27, extended: false },
  Quote: { scan: 0x28, extended: false },
  Backquote: { scan: 0x29, extended: false },
  ShiftLeft: { scan: 0x2a, extended: false },
  Backslash: { scan: 0x2b, extended: false },
  KeyZ: { scan: 0x2c, extended: false },
  KeyX: { scan: 0x2d, extended: false },
  KeyC: { scan: 0x2e, extended: false },
  KeyV: { scan: 0x2f, extended: false },
  KeyB: { scan: 0x30, extended: false },
  KeyN: { scan: 0x31, extended: false },
  KeyM: { scan: 0x32, extended: false },
  Comma: { scan: 0x33, extended: false },
  Period: { scan: 0x34, extended: false },
  Slash: { scan: 0x35, extended: false },
  ShiftRight: { scan: 0x36, extended: false },
  AltLeft: { scan: 0x38, extended: false },
  Space: { scan: 0x39, extended: false },
  CapsLock: { scan: 0x3a, extended: false },
  F1: { scan: 0x3b, extended: false },
  F2: { scan: 0x3c, extended: false },
  F3: { scan: 0x3d, extended: false },
  F4: { scan: 0x3e, extended: false },
  F5: { scan: 0x3f, extended: false },
  F6: { scan: 0x40, extended: false },
  F7: { scan: 0x41, extended: false },
  F8: { scan: 0x42, extended: false },
  F9: { scan: 0x43, extended: false },
  F10: { scan: 0x44, extended: false },
  F11: { scan: 0x57, extended: false },
  F12: { scan: 0x58, extended: false },
  ControlRight: { scan: 0x1d, extended: true },
  AltRight: { scan: 0x38, extended: true },
  MetaLeft: { scan: 0x5b, extended: true },
  MetaRight: { scan: 0x5c, extended: true },
  Insert: { scan: 0x52, extended: true },
  Delete: { scan: 0x53, extended: true },
  Home: { scan: 0x47, extended: true },
  End: { scan: 0x4f, extended: true },
  PageUp: { scan: 0x49, extended: true },
  PageDown: { scan: 0x51, extended: true },
  ArrowUp: { scan: 0x48, extended: true },
  ArrowDown: { scan: 0x50, extended: true },
  ArrowLeft: { scan: 0x4b, extended: true },
  ArrowRight: { scan: 0x4d, extended: true },
  IntlBackslash: { scan: 0x56, extended: false },
  ContextMenu: { scan: 0x5d, extended: true },
  PrintScreen: { scan: 0x37, extended: true },
  ScrollLock: { scan: 0x46, extended: false },
  NumLock: { scan: 0x45, extended: true },
  Numpad7: { scan: 0x47, extended: false },
  Numpad8: { scan: 0x48, extended: false },
  Numpad9: { scan: 0x49, extended: false },
  NumpadSubtract: { scan: 0x4a, extended: false },
  Numpad4: { scan: 0x4b, extended: false },
  Numpad5: { scan: 0x4c, extended: false },
  Numpad6: { scan: 0x4d, extended: false },
  NumpadAdd: { scan: 0x4e, extended: false },
  Numpad1: { scan: 0x4f, extended: false },
  Numpad2: { scan: 0x50, extended: false },
  Numpad3: { scan: 0x51, extended: false },
  Numpad0: { scan: 0x52, extended: false },
  NumpadDecimal: { scan: 0x53, extended: false },
  NumpadMultiply: { scan: 0x37, extended: false },
  NumpadEnter: { scan: 0x1c, extended: true },
  NumpadDivide: { scan: 0x35, extended: true },
  AudioVolumeMute: { scan: 0x20, extended: true },
  AudioVolumeDown: { scan: 0x2e, extended: true },
  AudioVolumeUp: { scan: 0x30, extended: true },
  MediaPlayPause: { scan: 0x22, extended: true },
  MediaTrackPrevious: { scan: 0x10, extended: true },
  MediaTrackNext: { scan: 0x19, extended: true },
}

export const MOD_TO_CODE: Record<ModifierId, string> = {
  ctrl: 'ControlLeft',
  shift: 'ShiftLeft',
  alt: 'AltLeft',
  win: 'MetaLeft',
}

// Bit positions match BinaryInputProtocol / ControlEngine KEY_MOD_SYNC mask
export const MOD_TO_BIT: Record<ModifierId, number> = {
  ctrl: 0x01,
  shift: 0x02,
  alt: 0x04,
  win: 0x08,
}

/** 3-state sticky modifier controller: OFF -> LATCHED (1 key) -> LOCKED (stays held). */
export class StickyModifiers {
  state: Record<ModifierId, ModifierState> = { ctrl: 'off', shift: 'off', alt: 'off', win: 'off' }

  cycle(id: ModifierId): ModifierState {
    const cur = this.state[id]
    const next: ModifierState = cur === 'off' ? 'latched' : cur === 'latched' ? 'locked' : 'off'
    this.state[id] = next
    return next
  }

  getMask(): number {
    let mask = 0
    for (const id of ['ctrl', 'shift', 'alt', 'win'] as const) {
      if (this.state[id] !== 'off') mask |= MOD_TO_BIT[id]
    }
    return mask
  }

  hasAnyActive(): boolean {
    return this.getMask() !== 0
  }

  hasShortcutMod(): boolean {
    return this.state.ctrl !== 'off' || this.state.alt !== 'off' || this.state.win !== 'off'
  }

  /** Consumes latched modifiers after one key press, returning true if the mask changed. */
  consumeLatched(): boolean {
    let changed = false
    for (const id of ['ctrl', 'shift', 'alt', 'win'] as const) {
      if (this.state[id] === 'latched') {
        this.state[id] = 'off'
        changed = true
      }
    }
    return changed
  }

  resetAll(): boolean {
    const had = this.hasAnyActive()
    this.state = { ctrl: 'off', shift: 'off', alt: 'off', win: 'off' }
    return had
  }
}

/** What the soft keyboard changed in its field: characters to delete, then text to type. Counts characters, not UTF-16 halves. */
export function textDiff(prev: string, now: string): { removed: number; added: string } {
  let p = 0
  while (p < now.length && p < prev.length && now[p] === prev[p]) p++
  if (p > 0 && /[\uD800-\uDBFF]/.test(prev[p - 1])) p-- // not in the middle of an emoji
  return { removed: [...prev.slice(p)].length, added: now.slice(p) }
}

/** Maps a single ASCII character to a physical key code for shortcut combos (Ctrl+C, Win+R, etc.). */
export function charToKeyCode(ch: string): string | null {
  if (!ch || ch.length !== 1) return null
  const upper = ch.toUpperCase()
  if (upper >= 'A' && upper <= 'Z') return `Key${upper}`
  if (ch >= '0' && ch <= '9') return `Digit${ch}`
  if (ch === ' ') return 'Space'
  if (ch === '\n' || ch === '\r') return 'Enter'
  if (ch === '\t') return 'Tab'
  return null
}
