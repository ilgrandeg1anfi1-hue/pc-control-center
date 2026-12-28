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
  touch.arm = 'drag'
  touch.onPointerDown({ id: 1, x: 100, y: 100, t: 0 }, rect, view, false, emit)
  touch.onPointerMove({ id: 1, x: 140, y: 100, t: 20 }, rect, view, false, emit)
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

test('while the page is stuck a finger is not holding still: neither its move nor its tap ends in a right click', t => {
  let clock = 1000, frame
  t.mock.method(performance, 'now', () => clock)
  t.mock.method(globalThis, 'requestAnimationFrame', f => { frame = f; return 1 })
  t.mock.timers.enable({ apis: ['setInterval'] })
  for (const mode of ['mouse', 'touch']) {
    const { engine, sent, ev } = setup({ mode, nativeTouch: false })
    engine.caps = { ...engine.caps, nativeTouch: true } // the PC could take the fingers as they are: not asked for
    const touch = o => ev({ pointerType: 'touch', ...o }), pad = mode === 'mouse'
    engine.handlePointerDown(touch(), pad)
    for (let i = 0; i < 20; i++) { clock += 35; t.mock.timers.tick(35) } // no frame comes, and the browser holds the moves back with it
    frame(clock)
    engine.handlePointerMove(touch({ clientX: 240 }), pad)
    engine.handlePointerUp(touch({ clientX: 240 }), pad)
    assert.deepEqual(buttonsOf(sent), [], mode)
    clock += 1000
    engine.handlePointerDown(touch({ timeStamp: clock - 700 }), pad) // a tap that was waiting for the page
    clock += 5; frame(clock)
    engine.handlePointerUp(touch({ timeStamp: clock - 640 }), pad)
    assert.deepEqual(buttonsOf(sent), [[0, 1], [0, 0]], mode)
    sent.length = 0
    clock += 1000
    engine.handlePointerDown(touch(), pad) // still, while the frames come: this is a long press
    for (let i = 0; i < 40; i++) { clock += 16; frame(clock) }
    engine.handlePointerUp(touch(), pad)
    assert.deepEqual(buttonsOf(sent), [[1, 1], [1, 0]], mode)
    engine.dispose()
  }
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

test('two fingers: together they scroll, whatever line they are on; apart, or around a still thumb, they zoom', () => {
  const rect = { x: 0, y: 0, width: 400, height: 225 }, view = { zoom: 1, panX: 0, panY: 0 }
  // the moves of the two fingers arrive one at a time; the first ones may be slow, and the fingers may come down far apart in time
  const play = (mode, at, { gap = 5, speed = i => i * 14, ms = 16 } = {}) => {
    const out = [], emit = c => out.push(c.type)
    const fsm = mode === 'mouse' ? new MouseEmulationFSM({ ...DEFAULT_SETTINGS }) : new DirectTouchFSM({ ...DEFAULT_SETTINGS, mode })
    const go = (what, id, [x, y], t) => mode === 'mouse' ? fsm[what]({ id, x, y, t }, emit) : fsm[what]({ id, x, y, t }, rect, view, false, emit)
    const [a, b] = at(0)
    go('onPointerDown', 1, a, 1000); go('onPointerDown', 2, b, 1000 + gap)
    for (let i = 1; i <= 8; i++) at(speed(i)).forEach((p, k) => (p[0] !== [a, b][k][0] || p[1] !== [a, b][k][1]) && go('onPointerMove', k + 1, p, 1000 + gap + i * ms))
    return [...new Set(out.filter(x => x === 'wheel' || x === 'zoom-delta'))].join()
  }
  for (const mode of ['mouse', 'touch']) {
    const slide = d => [[100, 100 + d], [150, 160 + d]]
    assert.equal(play(mode, slide), 'wheel', mode + ': slide')
    assert.equal(play(mode, slide, { speed: i => i < 4 ? i * 2 : i * 26 }), 'wheel', mode + ': slide that speeds up')
    assert.equal(play(mode, slide, { gap: 300 }), 'wheel', mode + ': second finger late')
    assert.equal(play(mode, slide, { ms: 90 }), 'wheel', mode + ': slide on a phone that stutters')
    assert.equal(play(mode, d => [[100, 100 - d], [150, 160 + d]]), 'zoom-delta', mode + ': apart')
    assert.equal(play(mode, d => [[100, 100], [150, 160 + d]]), 'zoom-delta', mode + ': a still thumb')
  }
})

test('two fingers that move a zoomed view leave its zoom alone', () => {
  const { engine, ev } = setup({ mode: 'touch' })
  engine.setTransform({ zoom: 2.5, panX: -300, panY: -150 })
  const f = (what, id, x, y, timeStamp) => engine[what](ev({ pointerType: 'touch', pointerId: id, clientX: x, clientY: y, timeStamp }))
  f('handlePointerDown', 1, 150, 100, 1000); f('handlePointerDown', 2, 230, 110, 1005)
  for (let i = 1; i <= 10; i++) { f('handlePointerMove', 1, 150 + i * 16, 100 + i * 3, 1005 + i * 16); f('handlePointerMove', 2, 230 + i * 16.6, 110 + i * 3, 1005 + i * 16) }
  assert.equal(engine.transform.zoom, 2.5)
  assert.ok(engine.transform.panX > -180)
  engine.dispose()
})

test('the trackpad does not swallow a small slow move, and a tap that rolls is still a tap', () => {
  const run = (moves, up) => {
    const fsm = new MouseEmulationFSM({ ...DEFAULT_SETTINGS })
    let dx = 0, clicks = 0
    const emit = c => { if (c.type === 'move-rel') dx += c.dx; if (c.type === 'button' && c.down) clicks++ }
    fsm.onPointerDown({ id: 1, x: 100, y: 100, t: 0 }, emit)
    for (const [x, t] of moves) fsm.onPointerMove({ id: 1, x: 100 + x, y: 100, t }, emit)
    fsm.onPointerUp({ id: 1, x: 100 + moves.at(-1)[0], y: 100, t: up }, emit)
    return [dx, clicks]
  }
  const [dx, clicks] = run([[2, 230], [4, 260], [6, 290], [8, 320]], 340)
  assert.ok(dx >= 8, `finger moved 8 px, pointer ${dx}`)
  assert.equal(clicks, 0)
  assert.deepEqual(run([[7, 60]], 90), [0, 1])
})

test('a turned device keeps its zoom', () => {
  const { engine } = setup({ mode: 'touch' })
  engine.setTransform({ zoom: 2, panX: -200, panY: -100 })
  const wide = { x: 0, y: 0, width: 800, height: 450 }
  engine.setLayout(wide, wide, 1920, 1080)
  assert.deepEqual(engine.transform, { zoom: 2, panX: -400, panY: -200 })
  engine.dispose()
})

test('direct touch: right, wheel and drag wait for the next touch and serve it alone, also when Windows gets the fingers as they are', () => {
  for (const nativeTouch of [false, true]) {
    const armed = []
    const { engine, sent, ev } = setup({ mode: 'touch', nativeTouch })
    engine.cb.onArm = a => armed.push(a)
    engine.setCapabilities({ binaryInput: true, nativeTouch: true, sas: false })
    const touch = (what, o = {}) => engine[what](ev({ pointerType: 'touch', ...o }))
    for (const [arm, button] of [['right', 1], ['middle', 2]]) {
      sent.length = 0
      engine.setArm(arm)
      touch('handlePointerDown'); touch('handlePointerMove', { clientX: 210 }); touch('handlePointerUp')
      assert.deepEqual(buttonsOf(sent), [[button, 1], [button, 0]])
      assert.equal(sent.some(p => p.op === 0x20), false)
    }
    sent.length = 0
    engine.setArm('drag')
    touch('handlePointerDown'); touch('handlePointerMove', { clientX: 240 }); touch('handlePointerMove', { clientX: 280 })
    assert.deepEqual(sent.slice(0, 2).map(p => p.op), [0x02, 0x03]) // pressed where the finger came down
    assert.equal(new DataView(Uint8Array.from(sent[0].d).buffer).getUint16(4, true), 32768)
    touch('handlePointerUp', { clientX: 280 })
    assert.deepEqual(buttonsOf(sent), [[0, 1], [0, 0]])
    assert.deepEqual(armed, ['right', null, 'middle', null, 'drag', null])
    if (nativeTouch) { touch('handlePointerDown'); assert.equal(sent.at(-1).op, 0x20) }
    engine.dispose()
  }
})

test('keys: a release without its press is not sent, a combination closes in reverse, a click uses up a latched Ctrl', () => {
  const { engine, sent } = setup()
  assert.equal(engine.key('KeyA', false), false)
  assert.equal(engine.key('NoSuchKey', true), false)
  engine.combo(['ControlLeft', 'KeyC'])
  assert.deepEqual(keysOf(sent), [[0x1d, 1], [0x2e, 1], [0x2e, 0], [0x1d, 0]])
  engine.cycleModifier('ctrl')
  engine.setButton(0, true); engine.setButton(0, false)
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
  assert.ok(keys.DEFAULT_TILES.every(keys.tileOf))
  const own = keys.comboId([['ControlLeft', 'ShiftLeft', 'KeyT']], ' Tab: old ')
  assert.deepEqual(keys.tileOf(own).keys, ['ControlLeft', 'ShiftLeft', 'KeyT'])
  assert.equal(keys.tileOf(own).label, 'Tab: old')
  assert.equal(own, 'combo:ControlLeft+ShiftLeft+KeyT: Tab: old'.replace(': ', ':'), 'a single one is written as before 1.9')
  assert.equal(keys.tileOf(own).next, undefined)
  const steps = keys.tileOf(keys.comboId([['MetaLeft', 'KeyR'], ['KeyC'], ['Enter']]))
  assert.deepEqual([steps.keys, steps.next, steps.label], [['MetaLeft', 'KeyR'], [['KeyC'], ['Enter']], 'Win+R, C, Enter'])
  for (const bad of ['combo:KeyA,:x', 'combo:,KeyA:x', 'combo:KeyA,toString:x', keys.comboId(Array(9).fill(['KeyA']))]) assert.equal(keys.tileOf(bad), null, bad)
  localStorage.setItem('rd.keys.mouse', JSON.stringify(['esc', own, 'esc', 'paste', 'combo:toString:x', 7])) // "paste" is a key of its own since 1.6
  assert.deepEqual(keys.loadTiles(), ['esc', own], 'the ones chosen before 1.6 are kept')
  keys.saveTiles(['undo'])
  assert.deepEqual(keys.loadTiles(), ['undo'])
  localStorage.setItem('rd.keys', '{broken')
  assert.deepEqual(keys.loadTiles(), keys.DEFAULT_TILES)
})

test('without the picture the trackpad moves by steps, keeps the fractions and never zooms', () => {
  const { engine, sent, views } = setup()
  engine.blind = true
  for (let i = 0; i < 4; i++) { engine.dispatch({ type: 'move-rel', dx: 0.6, dy: -10 }); engine.flushFast() }
  const steps = sent.map(p => [p.op, new DataView(Uint8Array.from(p.d).buffer).getInt16(3, true), new DataView(Uint8Array.from(p.d).buffer).getInt16(5, true)])
  assert.ok(steps.every(s => s[0] === proto.InputOpcode.MouseMoveRel))
  assert.deepEqual([steps.reduce((a, s) => a + s[1], 0), steps.reduce((a, s) => a + s[2], 0)], [2, -40])
  engine.dispatch({ type: 'zoom-delta', scaleFactor: 2, centerX: 100, centerY: 100, dx: 0, dy: 0 })
  assert.equal(views.length, 0)
  engine.dispose()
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

test('direct touch as on a phone: slide scrolls, hold is the right button, hold and move aims, a double tap stays on one point', () => {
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

  // a finger that settled by a few pixels before the hold is still held: the smallest movement after it does not aim
  go('onPointerDown', 5, 100, 100, 2000); go('onPointerMove', 5, 107, 100, 2100); fsm.tick(2600, rect, view, true, emit)
  go('onPointerMove', 5, 107.5, 100, 2650); go('onPointerUp', 5, 107.5, 100, 2700)
  assert.deepEqual(took().slice(-3), ['move-abs', 'b1d', 'b1u'])

  // held, then moved: the point moves less than the finger, and the click lands there
  go('onPointerDown', 3, 100, 100, 3000); fsm.tick(3600, rect, view, true, emit)
  assert.equal(fsm.aim, 'hold')
  for (let i = 1; i <= 8; i++) go('onPointerMove', 3, 100 + i * 5, 100, 3600 + i * 50)
  assert.equal(fsm.aim, 'aim')
  go('onPointerUp', 3, 140, 100, 4100)
  const aimed = out.filter(c => c.type === 'move-abs').at(-1).u * 400 - 100
  assert.ok(aimed > 8 && aimed < 20, `a slow finger moved 40 px, the point ${aimed}`)
  s = took()
  assert.ok(s.slice(0, -2).every(x => x === 'move-abs'))
  assert.deepEqual(s.slice(-2), ['b0d', 'b0u'])
  assert.equal(fsm.aim, null)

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

test('pulled past its limits the view gives way a little, and settles back when the fingers lift', () => {
  const { engine, ev } = setup({ mode: 'touch' })
  const shown = []
  engine.cb.onTransformChange = (t, settle) => shown.push({ ...t, settle })
  let t = 0
  const f = (what, id, x) => engine[what](ev({ pointerType: 'touch', pointerId: id, clientX: x, timeStamp: t }))
  const pull = (from, to) => { t += 1000; f('handlePointerDown', 1, from[0]); f('handlePointerDown', 2, from[1]); for (let i = 1; i <= 8; i++) { t += 16; [1, 2].forEach(k => f('handlePointerMove', k, from[k - 1] + (to[k - 1] - from[k - 1]) * i / 8)) } }
  pull([100, 300], [180, 220]) // a pinch that closes at 1×: smaller, but never as much as the fingers ask
  assert.ok(shown.at(-1).zoom < 0.95 && shown.at(-1).zoom > 0.6, `${shown.at(-1).zoom}`)
  assert.equal(engine.transform.zoom, 1) // where a tap would land does not change
  f('handlePointerUp', 1, 180); f('handlePointerUp', 2, 220)
  assert.deepEqual(shown.at(-1), { zoom: 1, panX: 0, panY: 0, settle: true })
  engine.setTransform({ zoom: 2, panX: 0, panY: 0 })
  pull([100, 160], [340, 400])
  assert.ok(shown.at(-1).panX > engine.transform.panX + 10)
  assert.equal(shown.at(-1).settle, false)
  f('handlePointerUp', 1, 340); f('handlePointerUp', 2, 400)
  assert.deepEqual(shown.at(-1), { ...engine.transform, settle: true })
  engine.toggleZoom()
  assert.deepEqual(shown.at(-1), { zoom: 1, panX: 0, panY: 0, settle: true })
  // caught by a tap while it was still on its way back: it goes to rest all the same
  engine.setTransform({ zoom: 0.9, panX: 20, panY: 10 })
  t += 1000
  f('handlePointerDown', 7, 200); f('handlePointerUp', 7, 200)
  assert.deepEqual(shown.at(-1), { zoom: 1, panX: 0, panY: 0, settle: true })
  // the gesture is cut short (the phone is turned, a call comes in): no finger is ever lifted, and the view must not stay small
  pull([100, 300], [180, 220])
  assert.ok(shown.at(-1).zoom < 0.95)
  engine.releaseAll()
  assert.deepEqual(shown.at(-1), { zoom: 1, panX: 0, panY: 0, settle: true })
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

test('a finger that comes or goes is not a tap, and the one left goes on moving the pointer', () => {
  const at = { 1: [100, 100], 2: [220, 120], 3: [160, 200] }
  /** d1 a finger comes down, u1 lifts, c1 cancelled, x1 moves by 60, x12 two of them, a number is a pause */
  const play = (settings, steps, prepare = () => {}) => {
    const { engine, sent, ev } = setup(settings)
    prepare(engine); sent.length = 0
    let t = 5000
    const pos = structuredClone(at), go = (what, id) => engine[what](ev({ pointerId: id, pointerType: 'touch', clientX: pos[id][0], clientY: pos[id][1], timeStamp: t }), settings.mode === 'mouse')
    for (const s of steps.split(' ')) {
      if (+s) { t += +s; engine.lastTick = t; engine.stuck = 0; engine.tick(t); continue }
      const ids = [...s.slice(1)].map(Number)
      if (s[0] === 'x') for (let i = 0; i < 5; i++) { t += 16; for (const id of ids) { pos[id][0] += 12; go('handlePointerMove', id) } }
      else for (const id of ids) { go({ d: 'handlePointerDown', u: 'handlePointerUp', c: 'handlePointerCancel' }[s[0]], id); t += 8 }
    }
    engine.flushFast(true)
    const said = sent.map(p => p.op === 3 ? `b${p.d[1]}${p.d[2] ? 'd' : 'u'}` : p.op === 2 ? 'm' : p.op === 4 ? 'w' : p.op === 0x10 ? 'k' : '').filter((x, i, l) => x && x !== l[i - 1]).join(' ')
    engine.dispose()
    return said
  }
  const pad = { mode: 'mouse' }, touch = { mode: 'touch' }
  assert.equal(play(pad, 'd1 d2 u1 u2'), 'b1d b1u')
  assert.equal(play(pad, 'd1 d2 d3 u1 u2 u3'), 'b2d b2u')
  assert.equal(play(pad, 'd1 x1 d2 u1 u2'), 'm', 'the next finger lands before the first has gone: no right click')
  assert.equal(play(pad, 'd1 d2 u1 x2 u2'), 'm', 'and it moves the pointer')
  assert.equal(play(pad, 'd1 600 x1 100 x1 u1'), 'b1d b1u m', 'also after a long press')
  assert.equal(play(pad, 'd1 600 d2 u2 u1'), 'b1d b1u')
  assert.equal(play(pad, 'd1 d2 c2 u1'), '', 'cut short by the system')
  assert.equal(play(pad, 'd1 d2 x12 300 d3 x123 u3 x12 u1 u2'), 'w', 'a third finger that brushes the touchpad does not stop a scroll, nor opens the task view')
  // a mouse button held by the other hand stays held, whatever the finger does
  const hold = e => e.setButton(0, true)
  for (const steps of ['d1 u1', 'd1 600 u1', 'd1 d2 u1 u2', 'd1 u1 100 d1 u1', 'd1 u1 100 d1 300 u1']) assert.equal(play(pad, steps, hold), '', steps)
  assert.equal(play(pad, 'd1 600 x1 u1', hold), 'm')
  const lock = e => { e.setButton(0, true); e.updateSettings({ ...e.settings, clickLock: true }) }
  assert.equal(play(pad, 'd1 u1', lock), 'b0u', 'a tap drops what Drag holds')
  assert.equal(play(pad, 'd1 d2 u1 u2', lock), '')

  assert.equal(play(touch, 'd1 d2 u1 u2'), 'm b1d b1u')
  assert.equal(play(touch, 'd1 d2 d3 u1 u2 u3'), 'm b2d b2u')
  assert.equal(play(touch, 'd1 x1 d2 u1 u2'), 'm w')
  assert.equal(play(touch, 'd1 x1 d2 u1 u2', e => e.setArm('drag')), 'm b0d m b0u')
  assert.equal(play(touch, 'd1 d2 c1 u2'), '')
})

test('two fingers scroll, pause and lift one after the other: the wheel does not jump', () => {
  const { engine, sent, ev } = setup({ mode: 'touch' })
  const go = (what, id, x, y, t) => engine[what](ev({ pointerId: id, pointerType: 'touch', clientX: x, clientY: y, timeStamp: t }))
  go('handlePointerDown', 1, 100, 100, 5000); go('handlePointerDown', 2, 300, 100, 5005)
  for (let i = 1; i <= 5; i++) for (const id of [1, 2]) go('handlePointerMove', id, id === 1 ? 100 : 300, 100 + i * 10, 5005 + i * 16)
  engine.flushFast(); sent.length = 0
  go('handlePointerUp', 1, 100, 150, 5300)
  go('handlePointerMove', 2, 302, 150, 5320)
  engine.flushFast()
  assert.equal(sent.filter(p => p.op === 4).length, 0)
  engine.dispose()
})

test('a button goes after a move that cannot get lost, even when that move had already been sent', () => {
  const { engine, sent, ev } = setup()
  engine.handlePointerDown(ev({ pointerType: 'touch', timeStamp: 5000 }), true)
  engine.handlePointerMove(ev({ pointerType: 'touch', clientX: 260, timeStamp: 5050 }), true)
  engine.flushFast()
  assert.deepEqual(sent.map(p => [p.op, p.reliable]), [[2, false]])
  engine.setButton(0, true); engine.setButton(0, false)
  assert.deepEqual(sent.map(p => [p.op, p.reliable]), [[2, false], [2, true], [3, true], [3, true]])
  assert.deepEqual(sent[1].d.slice(4), sent[0].d.slice(4))
  engine.dispose()
})

test('a real mouse button let go outside the window does not swallow the next click', () => {
  const { engine, sent, ev } = setup()
  const mouse = (type, buttons) => engine[type](ev({ pointerType: 'mouse', buttons, timeStamp: performance.now() }))
  mouse('handlePointerDown', 1)
  engine.releaseAll()
  sent.length = 0
  mouse('handlePointerDown', 1); mouse('handlePointerUp', 0)
  assert.deepEqual(buttonsOf(sent), [[0, 1], [0, 0]])
  engine.dispose()
})

test('two fingers throw the page as fast as they were going', () => {
  for (const [mode, fsm] of [['mouse', 'mouseFsm'], ['touch', 'touchFsm']]) {
    const { engine, ev } = setup({ mode })
    let t = 5000, y = 200
    const go = (what, id) => engine[what](ev({ pointerId: id, pointerType: 'touch', clientX: 100 + id * 60, clientY: y, timeStamp: t }), mode === 'mouse')
    go('handlePointerDown', 1); go('handlePointerDown', 2)
    for (let i = 0; i < 10; i++) { t += 16; y -= 8; go('handlePointerMove', 1); go('handlePointerMove', 2) } // 0.5 px/ms
    go('handlePointerUp', 1); go('handlePointerUp', 2)
    assert.ok(Math.abs(engine[fsm].scroll.vy + 0.5) < 0.05, `${mode}: ${engine[fsm].scroll.vy} px/ms`)
    engine.dispose()
  }
})

test('what is held on a real keyboard stays held after a shortcut or a modifier of the page', () => {
  const { engine, sent } = setup()
  const syncs = () => sent.splice(0).filter(p => p.op === 0x12).map(p => p.d[1])
  engine.key('ControlLeft', true); engine.combo(['ControlLeft', 'KeyC'])
  assert.deepEqual(syncs(), [0, 0x01], 'the shortcut let go its own Ctrl: the held one is pressed again')
  engine.key('ControlLeft', false); engine.key('AltRight', true); engine.key('ShiftRight', true)
  engine.cycleModifier('ctrl')
  assert.deepEqual(syncs(), [0x01 | 0x20 | 0x40])
  engine.sendSpecialKey('Enter') // the latched Ctrl is used up, AltGr and the right Shift are not
  assert.deepEqual(syncs(), [0x20 | 0x40])
  engine.key('AltRight', false); engine.key('ShiftRight', false); syncs()
  engine.cycleModifier('ctrl'); engine.key('ControlLeft', true); syncs()
  engine.key('ControlLeft', false)
  assert.deepEqual(syncs(), [0x01], 'latched on screen, it is still held once the real one is let go')
  engine.dispose()
})

test('a finger in the empty room around the picture touches nothing on the PC, just beside it touches the edge', () => {
  for (const nativeTouch of [false, true]) {
    const { engine, sent, ev } = setup({ mode: 'touch', nativeTouch })
    engine.setCapabilities({ binaryInput: true, nativeTouch, sas: false })
    engine.setLayout({ x: 0, y: 200, width: 400, height: 225 }, { x: 0, y: 0, width: 400, height: 600 }, 1920, 1080)
    const tap = (y, t) => { for (const [what, at] of [['handlePointerDown', t], ['handlePointerUp', t + 50]]) engine[what](ev({ pointerType: 'touch', clientY: y, timeStamp: at })); engine.flushFast(true); return sent.splice(0).length }
    assert.equal(tap(150, 5000), 0, `50 px above, native ${nativeTouch}`)
    assert.ok(tap(188, 7000) > 0, `12 px above, native ${nativeTouch}`)
    engine.dispose()
  }
})

test('on its side, the view comes close enough to read what is written, follows it and goes back', async () => {
  const wait = ms => new Promise(r => setTimeout(r, ms))
  const whole = { x: 126, y: 0, width: 600, height: 337.5 }, strip = { x: 337, y: 0, width: 178, height: 100 }, wide = h => ({ x: 0, y: 0, width: 852, height: h })
  const { engine, views } = setup({ mode: 'touch' })
  const line = () => 20 * strip.width / 1920 * views.at(-1).zoom // a line of 20 px of the PC, on the page
  const seen = (u, v) => { const p = vp.normToClient(u, v, strip, views.at(-1)); return vp.isInsideRect(p.x, p.y, wide(100)) }
  engine.setLayout(whole, wide(337.5), 1920, 1080)
  engine.setWriting(true)
  engine.setLayout(strip, wide(100), 1920, 1080)
  const { zoom, panX } = views.at(-1), at = vp.normToClient(0.5, 0.5, strip, views.at(-1))
  assert.ok(Math.abs(zoom * strip.width - whole.width) < 0.01 && Math.abs(at.x - 426) < 0.01, `the picture jumps: ${zoom} ${panX}`)
  await wait(100)
  assert.ok(Math.abs(line() - 17) < 0.1, `before the PC tells: ${line()} px`)
  engine.setCaret({ u: 0.1, v: 0.9, h: 40 / 1080 }); await wait(100) // a large text needs less
  assert.ok(Math.abs(line() - 8.5) < 0.1 && seen(0.1, 0.9), `${line()} px`)
  engine.sendTextInput('a'); engine.setCaret({ u: 0.7, v: 0.2, h: 20 / 1080 })
  assert.ok(seen(0.7, 0.2) && Math.abs(line() - 8.5) < 0.1, 'it goes where one writes, and stays as close')
  engine.wroteAt = -1e9
  const still = views.length
  engine.setCaret({ u: 0.7, v: 0.9, h: 20 / 1080 })
  assert.equal(views.length, still, 'the page on the PC was only scrolled')
  engine.toggleZoom(); engine.sendTextInput('b')
  assert.equal(views.at(-1).zoom, 1, 'who wants the whole screen keeps it')
  engine.setWriting(false); engine.setLayout(whole, wide(337.5), 1920, 1080); await wait(320)
  assert.deepEqual(views.at(-1), { zoom: 1, panX: 0, panY: 0 })
  // zoomed by hand before: never further than that, and the same view comes back
  engine.setTransform(vp.clampTransform(whole, { zoom: 4, panX: -900, panY: -500 }, wide(337.5)))
  const before = views.at(-1)
  engine.setWriting(true); engine.setLayout(strip, wide(100), 1920, 1080); engine.setCaret({ u: 0.5, v: 0.5, h: 20 / 1080 }); await wait(100)
  assert.ok(Math.abs(views.at(-1).zoom * strip.width - 2400) < 0.1)
  engine.setWriting(false); engine.setLayout(whole, wide(337.5), 1920, 1080); await wait(320)
  assert.ok(Math.abs(views.at(-1).zoom - 4) < 1e-9 && Math.abs(views.at(-1).panX - before.panX) < 1e-6 && Math.abs(views.at(-1).panY - before.panY) < 1e-6)
  engine.dispose()
})

test('S15: a relative move queued in blind mode is dropped by ReleaseAll, not sent after it', t => {
  let clock = 1000, frame
  t.mock.method(performance, 'now', () => clock)
  t.mock.method(globalThis, 'requestAnimationFrame', f => { frame = f; return 1 })
  const { engine, sent } = setup({ mode: 'mouse' })
  engine.blind = true // no picture: the trackpad moves by relative steps
  engine.dispatch({ type: 'move-rel', dx: 80, dy: 0 })
  engine.releaseAll()
  sent.length = 0
  clock += 20; if (frame) frame(clock)
  clock += 20; if (frame) frame(clock)
  assert.deepEqual(sent.filter(p => p.op === 0x01), [], 'no stale relative move after ReleaseAll')
  engine.dispose()
})

test('S10: a layout with no width while writing keeps the transform finite (no NaN/Infinity)', async () => {
  const wait = ms => new Promise(r => setTimeout(r, ms))
  const { engine, views } = setup({ mode: 'touch' })
  engine.setLayout({ x: 0, y: 0, width: 600, height: 337.5 }, { x: 0, y: 0, width: 852, height: 337.5 }, 1920, 1080)
  engine.setWriting(true)
  engine.setLayout({ x: 0, y: 0, width: 0, height: 0 }, { x: 0, y: 0, width: 0, height: 0 }, 1920, 1080) // mid-transition, container not measured
  await wait(120)
  const v = views.at(-1)
  assert.ok(Number.isFinite(v.zoom) && Number.isFinite(v.panX) && Number.isFinite(v.panY), `transform must stay finite: ${JSON.stringify(v)}`)
  engine.dispose()
})

test('S12: a third finger brushing a two-finger scroll is dropped, not kept to re-anchor the gesture', () => {
  const fsm = new MouseEmulationFSM({ ...DEFAULT_SETTINGS })
  const emit = () => {}
  fsm.onPointerDown({ id: 1, x: 100, y: 200, t: 0 }, emit)
  fsm.onPointerDown({ id: 2, x: 140, y: 200, t: 10 }, emit)
  fsm.onPointerMove({ id: 1, x: 100, y: 150, t: 60 }, emit) // both up: a two-finger scroll
  fsm.onPointerMove({ id: 2, x: 140, y: 150, t: 60 }, emit)
  fsm.onPointerDown({ id: 3, x: 300, y: 150, t: 400 }, emit) // brushes well after 200 ms: ignored, must not be retained
  fsm.onPointerUp({ id: 1, x: 100, y: 150, t: 420 }, emit)
  assert.equal(fsm.ptrs.size, 1, 'only the remaining original finger stays')
})

test('S12: no three-finger shortcut fires while a mouse button is held', () => {
  const fsm = new MouseEmulationFSM({ ...DEFAULT_SETTINGS })
  const out = []
  const emit = c => out.push(c)
  fsm.holding = true // a Left/Right/Wheel button is held from the on-screen control
  fsm.onPointerDown({ id: 20, x: 100, y: 200, t: 2000 }, emit)
  fsm.onPointerDown({ id: 21, x: 140, y: 200, t: 2010 }, emit)
  fsm.onPointerDown({ id: 22, x: 180, y: 200, t: 2020 }, emit)
  fsm.onPointerMove({ id: 20, x: 100, y: 130, t: 2080 }, emit)
  fsm.onPointerMove({ id: 21, x: 140, y: 130, t: 2080 }, emit)
  fsm.onPointerMove({ id: 22, x: 180, y: 130, t: 2080 }, emit)
  assert.ok(!out.some(c => c.type === 'shortcut'), 'no shortcut with a button held')
})
