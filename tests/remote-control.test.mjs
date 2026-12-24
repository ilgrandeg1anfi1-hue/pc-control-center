import './ts-loader.mjs'
import assert from 'node:assert/strict'
import { test } from 'node:test'

const proto = await import('../web/src/lib/remote-control/protocol.ts')
const vp = await import('../web/src/lib/remote-control/viewport.ts')
const { CursorBallistics, ScrollPhysics } = await import('../web/src/lib/remote-control/ballistics.ts')
const { MouseEmulationFSM } = await import('../web/src/lib/remote-control/fsm-mouse.ts')
const { DirectTouchFSM } = await import('../web/src/lib/remote-control/fsm-touch.ts')
const { StickyModifiers, textDiff } = await import('../web/src/lib/remote-control/keyboard.ts')
const { zoomAroundPoint, panBy, normToClient, clampTransform } = vp
globalThis.requestAnimationFrame = () => 1
globalThis.cancelAnimationFrame = () => {}
globalThis.window ??= globalThis
globalThis.localStorage ??= { data: {}, getItem(k) { return this.data[k] ?? null }, setItem(k, v) { this.data[k] = String(v) }, removeItem(k) { delete this.data[k] } }
const { RemoteControlEngine } = await import('../web/src/lib/remote-control/controller.ts')
const { SCANCODES } = await import('../web/src/lib/remote-control/keyboard.ts')
const keys = await import('../web/src/lib/remote-control/shortcuts.ts')
const { DEFAULT_SETTINGS } = await import('../web/src/lib/remote-control/types.ts')

test('protocol encodes all opcodes Little-Endian matching C# spec', () => {
  const rel = proto.encodeMouseMoveRel(0x1234, -12, 345)
  assert.equal(rel.byteLength, 7)
  const rdv = new DataView(rel.buffer)
  assert.equal(rel[0], 0x01)
  assert.equal(rdv.getUint16(1, true), 0x1234)
  assert.equal(rdv.getInt16(3, true), -12)
  assert.equal(rdv.getInt16(5, true), 345)

  const abs = proto.encodeMouseMoveAbs(7, 1, 0.5, 1.0)
  assert.equal(abs.byteLength, 8)
  const adv = new DataView(abs.buffer)
  assert.equal(abs[0], 0x02)
  assert.equal(abs[3], 1)
  assert.equal(adv.getUint16(4, true), 32768)
  assert.equal(adv.getUint16(6, true), 65535)

  const btn = proto.encodeMouseButton(1, true)
  assert.deepEqual([...btn], [0x03, 1, 1])

  const key = proto.encodeKeyScancode(0x1d, true, true)
  assert.deepEqual([...key], [0x10, 0x1d, 0x00, 0x03])

  const sample = 'perché, città €100 😀'
  const uniPkts = proto.encodeKeyUnicodePackets(sample)
  assert.equal(uniPkts.length, 1)
  assert.equal(uniPkts[0][0], 0x11)
  assert.equal(uniPkts[0][1], sample.length)

  const tf = proto.encodeTouchFrame([
    { id: 3, state: 0, u: 0.25, v: 0.75, width: 16, height: 18, pressure: 0.5 },
  ])
  assert.equal(tf.byteLength, 14)
  assert.equal(tf[0], 0x20)
  assert.equal(tf[1], 1)
  assert.equal(tf[2], 3)
  assert.equal(tf[3], 0)

  const cursor = new Uint8Array([0x40, 5, 0, 1, 2, 0, 0x80, 0xff, 0xff, 1])
  const parsed = proto.decodeHostCursorState(cursor)
  assert.equal(parsed.seq, 5)
  assert.equal(parsed.visible, true)
  assert.equal(parsed.shape, 2)
  assert.equal(parsed.monitorId, 1)
  assert.ok(Math.abs(parsed.u - 0.5) < 0.001)
  assert.equal(parsed.v, 1)

  assert.equal(proto.isSeqNewer(0, 65535, true), true)
  assert.equal(proto.isSeqNewer(65535, 0, true), false)
})

test('viewport maps letterboxing, zoom/pan, and negative-offset multi-monitor accurately', () => {
  // 16:9 stream on 19.5:9 portrait container (390x844)
  const rect = vp.computeContainedVideoRect({ x: 0, y: 0, width: 390, height: 844 }, 1920, 1080, true)
  assert.equal(rect.width, 390)
  assert.ok(Math.abs(rect.height - 219.375) < 0.01)
  assert.equal(rect.y, 0)

  const center = vp.clientToNorm(195, rect.height / 2, rect, { zoom: 1, panX: 0, panY: 0 })
  assert.ok(Math.abs(center.u - 0.5) < 0.001)
  assert.ok(Math.abs(center.v - 0.5) < 0.001)

  // Zoom 2.5x around center keeps center pinned
  const zoomed = vp.zoomAroundPoint(rect, { zoom: 1, panX: 0, panY: 0 }, 2.5, 195, rect.height / 2)
  assert.ok(Math.abs(zoomed.zoom - 2.5) < 0.001)
  const after = vp.clientToNorm(195, rect.height / 2, rect, zoomed)
  assert.ok(Math.abs(after.u - 0.5) < 0.002)
  assert.ok(Math.abs(after.v - 0.5) < 0.002)

  // Multi-monitor negative left edge
  const desk = vp.normToVirtualDesktop(0, 0.5, -1920, 0, 5760, 2160)
  assert.equal(desk.x, -1920)
  assert.ok(desk.y > 1070 && desk.y < 1090)
})

test('ballistics preserves slow sub-pixel movements and caps gain', () => {
  const b = new CursorBallistics()
  let total = 0
  for (let i = 0; i < 10; i++) {
    total += b.apply(0.4, 0, 16, 1.5, 1.35).dx
  }
  assert.ok(total >= 3, `expected sub-pixel accumulation >= 3, got ${total}`)

  const fast = b.apply(200, 0, 8, 4.0, 2.0)
  assert.ok(fast.dx <= 1200, `expected capped gain <= 6x (1200), got ${fast.dx}`)

  const s = new ScrollPhysics()
  const w1 = s.consume(2, 20, 16, true, 1.0)
  assert.equal(w1.dx, 0) // axis locked to vertical
  assert.ok(w1.dy > 0)
  assert.equal(s.hasInertia, false) // fingers still down
  assert.equal(s.beginInertia(), true)
  assert.equal(s.hasInertia, true)
  const wi = s.stepInertia(16, true, 1.0)
  assert.ok(wi && wi.dy > 0)
})

test('MouseEmulationFSM replay: tap, drag, 2f right-click, 3f swipe, pointercancel safety', () => {
  const fsm = new MouseEmulationFSM({ ...DEFAULT_SETTINGS, zeroDelayClick: true })
  const out = []
  const emit = c => out.push(c)

  // 1-finger tap -> immediate LMB down/up
  fsm.onPointerDown({ id: 1, x: 100, y: 100, t: 0 }, emit)
  fsm.onPointerUp({ id: 1, x: 102, y: 101, t: 80 }, emit)
  assert.equal(out.filter(c => c.type === 'button' && c.button === 0).length, 2)

  // Double-tap-and-hold drag -> LMB down, moves, pointercancel MUST release LMB
  out.length = 0
  fsm.onPointerDown({ id: 2, x: 100, y: 100, t: 180 }, emit)
  fsm.onPointerMove({ id: 2, x: 120, y: 100, t: 210 }, emit)
  assert.ok(out.some(c => c.type === 'button' && c.button === 0 && c.down === true))
  fsm.onPointerCancel({ id: 2, x: 120, y: 100, t: 240 }, emit)
  assert.ok(out.some(c => c.type === 'button' && c.button === 0 && c.down === false))

  // 2-finger tap (40 ms stagger) -> RMB click
  out.length = 0
  fsm.onPointerDown({ id: 10, x: 100, y: 100, t: 1000 }, emit)
  fsm.onPointerDown({ id: 11, x: 150, y: 100, t: 1040 }, emit)
  fsm.onPointerUp({ id: 10, x: 101, y: 100, t: 1120 }, emit)
  fsm.onPointerUp({ id: 11, x: 151, y: 100, t: 1130 }, emit)
  assert.equal(out.filter(c => c.type === 'button' && c.button === 1).length, 2)

  // 3-finger swipe up -> Task View shortcut
  out.length = 0
  fsm.onPointerDown({ id: 20, x: 100, y: 200, t: 2000 }, emit)
  fsm.onPointerDown({ id: 21, x: 140, y: 200, t: 2010 }, emit)
  fsm.onPointerDown({ id: 22, x: 180, y: 200, t: 2020 }, emit)
  fsm.onPointerMove({ id: 20, x: 100, y: 130, t: 2080 }, emit)
  fsm.onPointerMove({ id: 21, x: 140, y: 130, t: 2080 }, emit)
  fsm.onPointerMove({ id: 22, x: 180, y: 130, t: 2080 }, emit)
  assert.ok(out.some(c => c.type === 'shortcut' && c.action === 'task-view'))
})

test('DirectTouchFSM cancels native contacts on 3-finger pinch and supports smart fallback', () => {
  const rect = { x: 0, y: 0, width: 400, height: 225 }
  const t = { zoom: 1, panX: 0, panY: 0 }
  const fsm = new DirectTouchFSM({ ...DEFAULT_SETTINGS, mode: 'touch', nativeTouch: true })
  const out = []
  const emit = c => out.push(c)

  fsm.onPointerDown({ id: 1, x: 100, y: 100, t: 0 }, rect, t, true, emit)
  fsm.onPointerDown({ id: 2, x: 200, y: 100, t: 10 }, rect, t, true, emit)
  fsm.onPointerDown({ id: 3, x: 300, y: 100, t: 20 }, rect, t, true, emit)
  const cancels = out.filter(c => c.type === 'touch-frame' && c.contacts.some(k => k.state === 3))
  assert.ok(cancels.length >= 1, 'expected native contacts cancelled on 3-finger local zoom')

  fsm.reset(emit)
  out.length = 0
  fsm.updateConfig({ ...DEFAULT_SETTINGS, mode: 'touch', nativeTouch: false })
  fsm.onPointerDown({ id: 9, x: 200, y: 112.5, t: 500 }, rect, t, false, emit)
  fsm.onPointerUp({ id: 9, x: 200, y: 112.5, t: 560 }, rect, t, false, emit)
  assert.ok(out.some(c => c.type === 'move-abs'))
  assert.equal(out.filter(c => c.type === 'button' && c.button === 0).length, 2)
})

test('no gesture leaves the left button down', () => {
  const rect = { x: 0, y: 0, width: 400, height: 225 }, view = { zoom: 1, panX: 0, panY: 0 }
  let down = false
  const emit = c => { if (c.type === 'button' && c.button === 0) down = c.down }

  // drag, then two more fingers land
  const mouse = new MouseEmulationFSM({ ...DEFAULT_SETTINGS })
  mouse.onPointerDown({ id: 1, x: 100, y: 100, t: 0 }, emit)
  mouse.onPointerUp({ id: 1, x: 100, y: 100, t: 50 }, emit)
  mouse.onPointerDown({ id: 2, x: 100, y: 100, t: 120 }, emit)
  mouse.onPointerMove({ id: 2, x: 130, y: 100, t: 140 }, emit)
  assert.equal(down, true)
  mouse.onPointerDown({ id: 3, x: 200, y: 100, t: 160 }, emit)
  mouse.onPointerDown({ id: 4, x: 250, y: 100, t: 170 }, emit)
  for (const id of [2, 3, 4]) mouse.onPointerUp({ id, x: 200, y: 100, t: 200 }, emit)
  assert.equal(down, false)

  // the dragging finger is cancelled while another one is down
  mouse.onPointerDown({ id: 5, x: 100, y: 100, t: 1000 }, emit)
  mouse.onPointerUp({ id: 5, x: 100, y: 100, t: 1050 }, emit)
  mouse.onPointerDown({ id: 6, x: 100, y: 100, t: 1120 }, emit)
  mouse.onPointerMove({ id: 6, x: 130, y: 100, t: 1140 }, emit)
  mouse.onPointerDown({ id: 7, x: 200, y: 100, t: 1160 }, emit)
  mouse.onPointerCancel({ id: 6, x: 130, y: 100, t: 1180 }, emit)
  mouse.onPointerUp({ id: 7, x: 200, y: 100, t: 1200 }, emit)
  assert.equal(down, false)

  // smart touch: a second finger during a drag
  const touch = new DirectTouchFSM({ ...DEFAULT_SETTINGS, mode: 'touch', nativeTouch: false })
  touch.onPointerDown({ id: 1, x: 100, y: 100, t: 0 }, rect, view, false, emit)
  touch.tick(600, rect, view, false, emit)
  touch.onPointerMove({ id: 1, x: 140, y: 100, t: 620 }, rect, view, false, emit)
  assert.equal(down, true)
  touch.onPointerDown({ id: 2, x: 200, y: 100, t: 640 }, rect, view, false, emit)
  touch.onPointerUp({ id: 1, x: 140, y: 100, t: 660 }, rect, view, false, emit)
  touch.onPointerUp({ id: 2, x: 200, y: 100, t: 680 }, rect, view, false, emit)
  assert.equal(down, false)
})

test('native touch repeats a still finger and stays silent after a three-finger zoom', () => {
  const rect = { x: 0, y: 0, width: 400, height: 225 }, view = { zoom: 1, panX: 0, panY: 0 }
  const fsm = new DirectTouchFSM({ ...DEFAULT_SETTINGS, mode: 'touch', nativeTouch: true })
  const frames = []
  const emit = c => { if (c.type === 'touch-frame') frames.push(c) }
  fsm.onPointerDown({ id: 1, x: 100, y: 90, t: 0 }, rect, view, true, emit)
  frames.length = 0
  fsm.tick(50, rect, view, true, emit)
  assert.equal(frames.length, 0)
  fsm.tick(120, rect, view, true, emit)
  assert.deepEqual(frames.map(f => [f.contacts[0].state, f.contacts[0].u, f.reliable]), [[1, 0.25, false]])

  fsm.onPointerDown({ id: 2, x: 200, y: 90, t: 130 }, rect, view, true, emit)
  fsm.onPointerDown({ id: 3, x: 300, y: 90, t: 140 }, rect, view, true, emit)
  fsm.onPointerUp({ id: 2, x: 200, y: 90, t: 200 }, rect, view, true, emit)
  fsm.onPointerUp({ id: 3, x: 300, y: 90, t: 210 }, rect, view, true, emit)
  frames.length = 0
  fsm.onPointerMove({ id: 1, x: 120, y: 90, t: 220 }, rect, view, true, emit)
  fsm.tick(500, rect, view, true, emit)
  assert.equal(frames.length, 0) // its contact was already cancelled on the PC
})

test('textDiff turns soft keyboard edits into deletions and insertions', () => {
  assert.deepEqual(textDiff('··', '·'), { removed: 1, added: '' }) // Android ⌫ on an empty field
  assert.deepEqual(textDiff('··teh', '··the '), { removed: 2, added: 'he ' }) // autocorrect
  assert.deepEqual(textDiff('··😀', '··'), { removed: 1, added: '' })
  assert.deepEqual(textDiff('··😀', '··😁'), { removed: 1, added: '😁' })
})

test('StickyModifiers cycles OFF -> LATCHED -> LOCKED -> OFF and consumes only latched', () => {
  const m = new StickyModifiers()
  assert.equal(m.cycle('ctrl'), 'latched')
  assert.equal(m.cycle('shift'), 'latched')
  assert.equal(m.cycle('shift'), 'locked')
  assert.equal(m.getMask(), 0x03)
  assert.equal(m.consumeLatched(), true)
  assert.equal(m.state.ctrl, 'off')
  assert.equal(m.state.shift, 'locked')
  assert.equal(m.getMask(), 0x02)
  assert.equal(m.resetAll(), true)
  assert.equal(m.getMask(), 0)
})

// ---- the controller, with a fake transport: what reaches the PC
function setup(settings = {}) {
  const sent = [], cursors = [], views = []
  const engine = new RemoteControlEngine(
    { sendBinary: (reliable, d) => { sent.push({ reliable, op: d[0], d: [...d] }); return true } },
    { onCursor: (u, v) => cursors.push([u, v]), onTransformChange: v => views.push(v) },
    { ...DEFAULT_SETTINGS, hapticsEnabled: false, ...settings },
  )
  engine.setLayout({ x: 0, y: 0, width: 400, height: 225 }, { x: 0, y: 0, width: 400, height: 225 }, 1920, 1080)
  const ev = (o = {}) => ({ pointerId: 1, pointerType: 'mouse', clientX: 200, clientY: 112.5, buttons: 0, timeStamp: performance.now(), ...o })
  return { engine, sent, cursors, views, ev }
}
const buttonsOf = sent => sent.filter(p => p.op === 0x03).map(p => [p.d[1], p.d[2]])
const keysOf = sent => sent.filter(p => p.op === 0x10).map(p => [p.d[1], p.d[3] & 1])

test('a real mouse points where it is and its buttons follow the mask, a second one included', () => {
  const { engine, sent, cursors, ev } = setup({ mode: 'touch' })
  engine.handlePointerMove(ev({ clientX: 100, clientY: 45 }))
  assert.deepEqual(cursors.at(-1), [0.25, 0.2])
  engine.handlePointerDown(ev({ clientX: 100, clientY: 45, buttons: 1 }))
  assert.deepEqual(sent.map(p => p.op), [0x02, 0x03]) // the position first, then the press
  engine.handlePointerMove(ev({ clientX: 100, clientY: 45, buttons: 3 })) // right pressed while left is down
  engine.handlePointerUp(ev({ clientX: 100, clientY: 45, buttons: 0 }))
  assert.deepEqual(buttonsOf(sent), [[0, 1], [1, 1], [0, 0], [1, 0]])
  engine.handlePointerDown(ev({ buttons: 1 }))
  sent.length = 0
  engine.releaseAll()
  engine.handlePointerMove(ev({ clientX: 120, buttons: 1 })) // still held here: not a new press
  assert.deepEqual(buttonsOf(sent), [])
  engine.dispose()
})

test('the trackpad pointer is not pulled back by a late report, and a zoomed view follows it', () => {
  const { engine, cursors, views } = setup()
  engine.hostCursor(0.5, 0.5)
  engine.setTransform({ zoom: 2, panX: -200, panY: -112.5 })
  engine.dispatch({ type: 'move-rel', dx: 1300, dy: 0 })
  const [u] = cursors.at(-1)
  assert.ok(u > 0.9)
  assert.ok(views.at(-1).panX < -400) // the right half, its edge clear of the screen's
  engine.hostCursor(0.5, 0.5)
  assert.equal(cursors.at(-1)[0], u)
  engine.dispose()
})

test('a turned device keeps its zoom', () => {
  const { engine } = setup({ mode: 'touch' })
  engine.setTransform({ zoom: 2, panX: -200, panY: -100 })
  const wide = { x: 0, y: 0, width: 800, height: 450 }
  engine.setLayout(wide, wide, 1920, 1080)
  assert.deepEqual(engine.transform, { zoom: 2, panX: -400, panY: -200 })
  engine.dispose()
})

test('direct touch: an armed right click takes the next tap only', () => {
  const { engine, sent, ev } = setup({ mode: 'touch', nativeTouch: true })
  engine.setCapabilities({ binaryInput: true, nativeTouch: true, sas: false })
  engine.setArmRight(true)
  engine.handlePointerDown(ev({ pointerType: 'touch' }))
  engine.handlePointerMove(ev({ pointerType: 'touch', clientX: 210 }))
  engine.handlePointerUp(ev({ pointerType: 'touch' }))
  assert.deepEqual(buttonsOf(sent), [[1, 1], [1, 0]])
  assert.equal(sent.some(p => p.op === 0x20), false)
  engine.handlePointerDown(ev({ pointerType: 'touch' }))
  assert.equal(sent.at(-1).op, 0x20)
  engine.dispose()
})

test('keys: a release without its press is not sent, a combination closes in reverse, a click uses up a latched Ctrl', () => {
  const { engine, sent } = setup()
  assert.equal(engine.key('KeyA', false), false)
  assert.equal(engine.key('NoSuchKey', true), false)
  engine.combo(['ControlLeft', 'KeyC'])
  assert.deepEqual(keysOf(sent), [[0x1d, 1], [0x2e, 1], [0x2e, 0], [0x1d, 0]])
  engine.cycleModifier('ctrl')
  engine.tapButton(0)
  assert.equal(engine.modifiers.state.ctrl, 'off')
  assert.deepEqual(sent.filter(p => p.op === 0x12).map(p => p.d[1]), [1, 0])
  engine.dispose()
})

test('three fingers zoom and also move a zoomed view', () => {
  const rect = { x: 0, y: 0, width: 400, height: 225 }, view = { zoom: 2, panX: -100, panY: -50 }
  const fsm = new DirectTouchFSM({ ...DEFAULT_SETTINGS, mode: 'touch', nativeTouch: true })
  const out = []
  for (const id of [1, 2, 3]) fsm.onPointerDown({ id, x: id * 60, y: 100, t: id }, rect, view, true, c => out.push(c))
  out.length = 0
  for (const id of [1, 2, 3]) fsm.onPointerMove({ id, x: id * 60 + 30, y: 100, t: 50 }, rect, view, true, c => out.push(c))
  assert.ok(Math.abs(out.reduce((n, c) => n + c.dx, 0) - 30) < 0.001)
})

test('every shortcut can be sent, and stored layouts drop what is not valid', () => {
  const all = keys.CATALOG.flatMap(g => g.tiles)
  assert.equal(new Set(all.map(x => x.id)).size, all.length)
  for (const tile of all) {
    assert.ok(tile.icon || tile.text, tile.id)
    assert.ok(tile.act || tile.keys.every(c => SCANCODES[c]), tile.id)
  }
  for (const mode of ['mouse', 'touch']) assert.ok(keys.DEFAULT_TILES[mode].every(keys.tileOf), mode)
  const own = keys.comboId(['ControlLeft', 'ShiftLeft', 'KeyT'], ' Tab: old ')
  assert.deepEqual(keys.tileOf(own).keys, ['ControlLeft', 'ShiftLeft', 'KeyT'])
  assert.equal(keys.tileOf(own).label, 'Tab: old')
  localStorage.setItem('rd.keys.mouse', JSON.stringify(['esc', own, 'esc', 'gone', 'combo:toString:x', 7]))
  assert.deepEqual(keys.loadTiles('mouse'), ['esc', own])
  localStorage.setItem('rd.keys.mouse', '{broken')
  assert.deepEqual(keys.loadTiles('mouse'), keys.DEFAULT_TILES.mouse)
})

test('the wheel has its own packet count: the PC compares it only with other wheel packets, and drops one that is 32768 or more ahead', () => {
  const sent = []
  const engine = new RemoteControlEngine({ sendBinary: (_, d) => sent.push(d) }, {}, { ...DEFAULT_SETTINGS, mode: 'mouse' })
  const wheel = () => { engine.handleWheel({ deltaMode: 0, deltaX: 0, deltaY: 100, ctrlKey: false }); engine.flushFast() }
  wheel()
  for (let i = 0; i < 40000; i++) { engine.moveTo(i % 2, 0); engine.flushFast() }
  wheel()
  const seqs = sent.filter(d => d[0] === proto.InputOpcode.MouseWheel).map(d => new DataView(d.buffer, d.byteOffset).getUint16(1, true))
  assert.equal(seqs.length, 2)
  assert.equal(seqs[1] - seqs[0], 1)
})

test('direct touch as on a phone: slide scrolls, hold is the right button, hold and move drags, a double tap stays on one point', () => {
  const rect = { x: 0, y: 0, width: 400, height: 225 }, view = { zoom: 1, panX: 0, panY: 0 }
  const fsm = new DirectTouchFSM({ ...DEFAULT_SETTINGS, mode: 'touch' })
  let out = []
  const emit = c => out.push(c)
  const go = (what, id, x, y, t) => fsm[what]({ id, x, y, t }, rect, view, true, emit)
  const took = () => { const s = out.filter(c => c.type !== 'feedback').map(c => c.type === 'button' ? `b${c.button}${c.down ? 'd' : 'u'}` : c.type); out = []; return s }

  go('onPointerDown', 1, 100, 150, 0)
  for (let i = 1; i <= 6; i++) go('onPointerMove', 1, 100, 150 - i * 12, i * 16)
  go('onPointerUp', 1, 100, 78, 100)
  let s = took()
  assert.equal(s[0], 'move-abs') // the wheel goes to what is under the finger
  assert.ok(s.slice(1).length > 2 && s.slice(1).every(x => x === 'wheel'))

  go('onPointerDown', 2, 100, 100, 1000); fsm.tick(1600, rect, view, true, emit); go('onPointerUp', 2, 101, 100, 1700)
  assert.deepEqual(took().slice(-3), ['move-abs', 'b1d', 'b1u'])

  go('onPointerDown', 3, 100, 100, 3000); fsm.tick(3600, rect, view, true, emit)
  go('onPointerMove', 3, 160, 100, 3650); go('onPointerUp', 3, 160, 100, 3700)
  assert.deepEqual(took(), ['move-abs', 'b0d', 'move-abs', 'b0u'])

  for (const [x, t] of [[100, 5000], [108, 5200]]) { go('onPointerDown', 4, x, 100, t); go('onPointerUp', 4, x, 100, t + 50) }
  assert.deepEqual(new Set(out.filter(c => c.type === 'move-abs').map(c => c.u)).size, 1)
  assert.deepEqual(took().filter(x => x !== 'move-abs'), ['b0d', 'b0u', 'b0d', 'b0u'])
})

test('direct touch: a tap lands where the finger came down, and the edge of the device reaches the last pixel of the PC', () => {
  const { engine, sent, ev } = setup({ mode: 'touch' })
  const at = (x, y, dx = 0) => {
    sent.length = 0
    engine.handlePointerDown(ev({ pointerType: 'touch', clientX: x, clientY: y, timeStamp: (at.t = (at.t ?? 0) + 5000) }))
    engine.handlePointerUp(ev({ pointerType: 'touch', clientX: x + dx, clientY: y, timeStamp: at.t + 60 }))
    const d = new DataView(Uint8Array.from(sent.find(p => p.op === 2).d).buffer)
    return [d.getUint16(4, true) / 65535, d.getUint16(6, true) / 65535]
  }
  // the picture fills the width of the device; above and below there is room for the finger
  const rect = { x: 0, y: 200, width: 400, height: 225 }, view = { x: 0, y: 0, width: 400, height: 700 }
  engine.setLayout(rect, view, 1920, 1080)
  const near = (a, b) => assert.ok(Math.abs(a - b) < 0.001, `${a} instead of ${b}`)
  near(at(200, 300, 8)[0], 0.5)
  assert.equal(at(2, 300)[0], 0)
  assert.equal(at(398, 300)[0], 1)
  near(at(100, 204)[1], 4 / 225) // not at the edge of the device: exactly under the finger
  near(at(370, 300)[0], 370 / 400)
  let last = -1
  for (let x = 0; x <= 40; x++) { const u = at(x, 300)[0]; assert.ok(u >= last && Math.abs(u - x / 400) <= 3 / 400 + 1e-4); last = u }
  // zoomed, with the edge of the PC out of sight: nothing is stretched
  engine.setTransform({ zoom: 2, panX: -200, panY: -100 })
  near(at(2, 300)[0], 202 / 800)
  engine.dispose()
})

test('a zoomed view shows every corner clear of the edges, and an almost closed pinch goes back to the whole picture', () => {
  const rect = { x: 0, y: 200, width: 400, height: 225 }, view = { x: 0, y: 0, width: 400, height: 700 }
  for (const [u, v] of [[0, 0], [1, 0], [0, 1], [1, 1]]) {
    const z = zoomAroundPoint(rect, { zoom: 1, panX: 0, panY: 0 }, 2.5, rect.x + u * 400, rect.y + v * 225, view)
    const t = panBy(rect, z, u ? -100 : 100, 0, view)
    const p = normToClient(u, v, rect, t)
    assert.ok(p.x > 50 && p.x < 350 && p.y > 50 && p.y < 650, `${u},${v} at ${p.x},${p.y}`)
  }
  assert.deepEqual(clampTransform(rect, { zoom: 1, panX: 50, panY: 50 }, view), { zoom: 1, panX: 0, panY: 0 })
  const { engine, ev } = setup({ mode: 'touch' })
  engine.handlePointerDown(ev({ pointerType: 'touch' }))
  engine.setTransform({ zoom: 1.05, panX: -5, panY: -5 })
  engine.handlePointerUp(ev({ pointerType: 'touch' }))
  assert.equal(engine.transform.zoom, 1)
  engine.dispose()
})

test('dictation: a sentence is written once at its end, a silence ends it, a drop writes nothing', async () => {
  const { listen, canListen } = await import('../web/src/lib/remote-control/dictation.ts')
  assert.equal(canListen(), false)
  const made = []
  globalThis.SpeechRecognition = class {
    constructor() { made.push(this) }
    start() { this.onstart() }
    stop() { this.onend() }
    abort() {}
    say(...parts) { this.onresult({ results: parts.map(transcript => [{ transcript }]) }) }
  }
  const run = () => { const log = []; made.length = 0; return [log, listen({ heard: x => log.push('~' + x), write: x => log.push(x), ended: e => log.push('end:' + e) })] }
  try {
    assert.equal(canListen(), true)
    let [log] = run()
    made[0].say('ciao'); made[0].say('ciao a', ' tutti'); made[0].onend(); made[0].onend() // Safari can end twice
    assert.equal(made.length, 2) // listening on
    made[0].say('late') // a result after the end is not written again
    made[1].onerror({ error: 'no-speech' }); made[1].onend()
    assert.deepEqual(log, ['~ciao', '~ciao a tutti', 'ciao a tutti ', 'end:'])

    let stop
    ;[log, stop] = run()
    made[0].say('fino a qui'); stop(); stop()
    assert.deepEqual(log, ['~fino a qui', 'fino a qui ', 'end:'])

    ;[log, stop] = run()
    made[0].say('non scrivere'); stop(true); made[0].onend()
    assert.deepEqual(log, ['~non scrivere', 'end:'])

    ;[log] = run()
    made[0].onerror({ error: 'not-allowed' }); made[0].onend()
    assert.deepEqual(log, ['end:not-allowed'])
    assert.equal(made.length, 1)
  } finally { delete globalThis.SpeechRecognition }
})

test('dictation: a recognition that never answers is given up', async t => {
  const { listen } = await import('../web/src/lib/remote-control/dictation.ts')
  t.mock.timers.enable({ apis: ['setTimeout'] })
  let aborted = 0
  globalThis.webkitSpeechRecognition = class { start() { this.onstart() } stop() {} abort() { aborted++ } }
  try {
    const log = []
    listen({ heard() {}, write: x => log.push(x), ended: e => log.push('end:' + e) })
    t.mock.timers.tick(12_000); t.mock.timers.tick(1000)
    assert.deepEqual(log, ['end:stuck'])
    assert.equal(aborted, 1)
  } finally { delete globalThis.webkitSpeechRecognition }
})
