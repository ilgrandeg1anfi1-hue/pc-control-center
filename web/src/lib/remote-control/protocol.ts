import type { CursorState, TouchContactOut } from './types'

/**
 * Little-Endian binary input protocol encoder/decoder matching
 * desktop_remote_control_research_spec.md §4.2 and src/Pcc/Remote/Control/BinaryInputProtocol.cs.
 */
export const InputOpcode = {
  MouseMoveRel: 0x01,
  MouseMoveAbs: 0x02,
  MouseButton: 0x03,
  MouseWheel: 0x04,
  KeyScancode: 0x10,
  KeyUnicode: 0x11,
  KeyModSync: 0x12,
  TouchFrame: 0x20,
  SystemCmd: 0x30,
  HostCursorState: 0x40,
} as const
export type InputOpcode = (typeof InputOpcode)[keyof typeof InputOpcode]

export const SystemCommand = {
  SendSas: 0x01,
  ReleaseAll: 0x02,
  SwitchMonitor: 0x03,
} as const
export type SystemCommand = (typeof SystemCommand)[keyof typeof SystemCommand]

export const MAX_TOUCH_CONTACTS = 10
export const MAX_UNICODE_UNITS = 120

// Reusable scratch buffers to avoid per-frame GC allocations for high-frequency packets.
const poolRel = new Uint8Array(7)
const viewRel = new DataView(poolRel.buffer)
const poolAbs = new Uint8Array(8)
const viewAbs = new DataView(poolAbs.buffer)
const poolWheel = new Uint8Array(8)
const viewWheel = new DataView(poolWheel.buffer)
const poolBtn = new Uint8Array(3)
const poolKey = new Uint8Array(4)
const viewKey = new DataView(poolKey.buffer)
const poolMod = new Uint8Array(2)
const poolSys = new Uint8Array(2)

export function clampNormToU16(v: number): number {
  if (!Number.isFinite(v)) return 0
  if (v <= 0) return 0
  if (v >= 1) return 65535
  return Math.round(v * 65535)
}

export function clampI16(v: number): number {
  if (!Number.isFinite(v)) return 0
  if (v < -32768) return -32768
  if (v > 32767) return 32767
  return Math.trunc(v)
}

export function encodeMouseMoveRel(seq: number, dx: number, dy: number, copy = true): Uint8Array {
  poolRel[0] = InputOpcode.MouseMoveRel
  viewRel.setUint16(1, seq & 0xffff, true)
  viewRel.setInt16(3, clampI16(dx), true)
  viewRel.setInt16(5, clampI16(dy), true)
  return copy ? poolRel.slice() : poolRel
}

export function encodeMouseMoveAbs(seq: number, monitorId: number, u: number, v: number, copy = true): Uint8Array {
  poolAbs[0] = InputOpcode.MouseMoveAbs
  viewAbs.setUint16(1, seq & 0xffff, true)
  poolAbs[3] = monitorId & 0xff
  viewAbs.setUint16(4, clampNormToU16(u), true)
  viewAbs.setUint16(6, clampNormToU16(v), true)
  return copy ? poolAbs.slice() : poolAbs
}

/** Wire button numbering: 0=L, 1=R, 2=M, 3=X1, 4=X2. */
export function encodeMouseButton(button: number, down: boolean, copy = true): Uint8Array {
  poolBtn[0] = InputOpcode.MouseButton
  poolBtn[1] = button & 0xff
  poolBtn[2] = down ? 1 : 0
  return copy ? poolBtn.slice() : poolBtn
}

export function encodeMouseWheel(seq: number, dx: number, dy: number, inertial = false, copy = true): Uint8Array {
  poolWheel[0] = InputOpcode.MouseWheel
  viewWheel.setUint16(1, seq & 0xffff, true)
  viewWheel.setInt16(3, clampI16(dx), true)
  viewWheel.setInt16(5, clampI16(dy), true)
  poolWheel[7] = inertial ? 1 : 0
  return copy ? poolWheel.slice() : poolWheel
}

export function encodeKeyScancode(scancode: number, down: boolean, extended: boolean, copy = true): Uint8Array {
  poolKey[0] = InputOpcode.KeyScancode
  viewKey.setUint16(1, scancode & 0xffff, true)
  poolKey[3] = (down ? 0x01 : 0) | (extended ? 0x02 : 0)
  return copy ? poolKey.slice() : poolKey
}

/** Splits arbitrary text into valid UTF-16 packets (max 120 code units each, never splitting surrogate pairs). */
export function encodeKeyUnicodePackets(text: string): Uint8Array[] {
  if (!text) return []
  const packets: Uint8Array[] = []
  let i = 0
  while (i < text.length) {
    let end = Math.min(text.length, i + MAX_UNICODE_UNITS)
    if (end < text.length) {
      const code = text.charCodeAt(end - 1)
      if (code >= 0xd800 && code <= 0xdbff) end-- // keep high+low surrogate pair intact
    }
    const len = end - i
    const buf = new Uint8Array(2 + len * 2)
    const dv = new DataView(buf.buffer)
    buf[0] = InputOpcode.KeyUnicode
    buf[1] = len
    for (let j = 0; j < len; j++) {
      dv.setUint16(2 + j * 2, text.charCodeAt(i + j), true)
    }
    packets.push(buf)
    i = end
  }
  return packets
}

export function encodeKeyModSync(mask: number, copy = true): Uint8Array {
  poolMod[0] = InputOpcode.KeyModSync
  poolMod[1] = mask & 0xff
  return copy ? poolMod.slice() : poolMod
}

export function encodeTouchFrame(contacts: readonly TouchContactOut[]): Uint8Array {
  const count = Math.min(contacts.length, MAX_TOUCH_CONTACTS)
  const buf = new Uint8Array(2 + count * 12)
  const dv = new DataView(buf.buffer)
  buf[0] = InputOpcode.TouchFrame
  buf[1] = count
  let off = 2
  for (let i = 0; i < count; i++) {
    const c = contacts[i]
    buf[off] = c.id & 0xff
    buf[off + 1] = c.state & 0xff
    dv.setUint16(off + 2, clampNormToU16(c.u), true)
    dv.setUint16(off + 4, clampNormToU16(c.v), true)
    dv.setUint16(off + 6, Math.max(0, Math.min(65535, Math.round(c.width))), true)
    dv.setUint16(off + 8, Math.max(0, Math.min(65535, Math.round(c.height))), true)
    buf[off + 10] = Math.max(0, Math.min(255, Math.round(c.pressure * 255)))
    buf[off + 11] = 0
    off += 12
  }
  return buf
}

export function encodeSystemCmd(cmd: SystemCommand, copy = true): Uint8Array {
  poolSys[0] = InputOpcode.SystemCmd
  poolSys[1] = cmd & 0xff
  return copy ? poolSys.slice() : poolSys
}

export function decodeHostCursorState(data: ArrayBuffer | Uint8Array): CursorState | null {
  const u8 = data instanceof Uint8Array ? data : new Uint8Array(data)
  if (u8.byteLength < 10 || u8[0] !== InputOpcode.HostCursorState) return null
  const dv = new DataView(u8.buffer, u8.byteOffset, u8.byteLength)
  return {
    seq: dv.getUint16(1, true),
    visible: u8[3] !== 0,
    shape: u8[4],
    u: dv.getUint16(5, true) / 65535,
    v: dv.getUint16(7, true) / 65535,
    monitorId: u8[9],
  }
}

export function isSeqNewer(seq: number, lastSeen: number, hasSeen: boolean): boolean {
  if (!hasSeen) return true
  const diff = (seq - lastSeen + 65536) & 0xffff
  return diff > 0 && diff < 32768
}
