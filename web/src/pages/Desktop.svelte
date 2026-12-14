<script lang="ts">
  import { onMount } from 'svelte'
  import { navigate, live } from '../lib/state.svelte'
  import { get, post } from '../lib/api'
  import { attempt, toast } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import { leave, seg } from '../lib/motion'
  import { RemoteSession, qualities, transport, type Quality, type Info, type Net, type Side, type State, type Summary, type Transport } from '../lib/remote'
  import { t, dec } from '../lib/i18n'

  // extra: this device is a second monitor of the PC, not a view of the first
  let { extra = false }: { extra?: boolean } = $props()

  type Mode = 'touch' | 'trackpad'
  type Surface = 'screen' | 'pad'
  const coarse = matchMedia('(pointer: coarse)').matches
  // phones get their own layouts: portrait is a laptop (screen above, touchpad below), landscape gives the picture the whole height
  const portraitQ = matchMedia('(pointer: coarse) and (max-width: 600px) and (orientation: portrait)')
  const landscapeQ = matchMedia('(pointer: coarse) and (max-height: 500px) and (orientation: landscape)')
  const readLayout = () => (portraitQ.matches ? 'portrait' : landscapeQ.matches ? 'landscape' : 'wide')

  let canvas: HTMLCanvasElement
  let curCanvas: HTMLCanvasElement
  let viewport: HTMLDivElement
  let screenEl: HTMLDivElement
  let kbd: HTMLInputElement

  let layout = $state<'wide' | 'portrait' | 'landscape'>(readLayout())
  const phone = $derived(layout !== 'wide')
  let status = $state<State>('connecting')
  let detail = $state('')
  let retries = $state(0)
  let info = $state<Info | null>(null)
  let stats = $state({ fps: 0, kbps: 0, dec: 0, codec: '' })
  let net = $state<Net>({ rtt: 0, kbps: 0, cap: 0, enc: 0, held: 0 })
  let ping = $state(0)
  let sum = $state<Summary | null>(null)
  // Tailscale path of this device (direct or through a relay): the main cause of latency away from home
  type Route = { direct: boolean; path: 'direct' | 'derp' | 'peer-relay'; region: string | null; relay: string | null; endpoint: 'lan' | 'internet' | null }
  let route = $state<Route | null>(null)
  const routeLabel = (r: Route) => r.direct ? t('Direct · {endpoint}', { endpoint: r.endpoint === 'lan' ? 'LAN' : 'Internet' }) : r.path === 'peer-relay' ? t('Peer relay') : t('Relay {region}', { region: r.region ?? r.relay ?? '' })
  $effect(() => {
    if (status !== 'live') return
    const load = () => get<{ client?: Route | null }>('/api/remote-access').then(r => (route = r.client ?? null)).catch(() => {})
    load()
    const t = setInterval(load, 30000) // Tailscale may move from a relay to a direct path a few seconds in
    return () => clearInterval(t)
  })
  let showStats = $state(localStorage.getItem('rd.stats') === '1')
  // the key bar is always on with a real keyboard; on a phone it opens when needed (the touchpad needs the room)
  let shortcuts = $state(localStorage.getItem('rd.shortcuts') !== null ? localStorage.getItem('rd.shortcuts') !== '0' : readLayout() === 'wide')
  let pcClip = $state('') // text the PC just copied, offered to the phone
  let kickedBy = $state('')
  let cursor = $state({ x: 0.5, y: 0.5, visible: false })
  let hot = $state({ x: 0, y: 0, w: 0, h: 0 })
  let curUrl = $state('') // the PC's pointer shape as an image, for the mouse's own cursor
  let quality = $state<Quality>((localStorage.getItem('rd.quality') as Quality) || 'medium')
  let linkMode = $state<Transport>(transport())
  let mode = $state<Mode>((localStorage.getItem('rd.mode') as Mode) || 'touch')
  let speed = $state(+(localStorage.getItem('rd.speed') ?? '1') || 1) // pointer speed, 0.5 … 2.5
  let natural = $state(localStorage.getItem('rd.natural') !== '0') // content follows the fingers, like on the phone
  let audio = $state(false)
  // which side of the monitors this screen stands on: no phone can know it, so the user says it once
  // svelte-ignore state_referenced_locally
  let menu = $state<'' | 'settings' | 'windows' | 'place'>(extra && !localStorage.getItem('rd.place') ? 'place' : '')
  let keyboardOpen = $state(false)
  let volume = $state<{ level: number; muted: boolean; device: string } | null>(null)
  let vw = $state(0), vh = $state(0)
  let ox = $state(0), oy = $state(0) // the viewport's padding: the picture stays out of the safe areas, while touches there still reach its edge
  let flip = $state(localStorage.getItem('rd.flip') === '1') // landscape: the main controls on the left, exit and pointer tools on the right
  let zoom = $state({ s: 1, tx: 0, ty: 0 })
  let vv = $state<{ h: number; top: number } | null>(null) // visible area on a phone: shrinks when the soft keyboard opens
  let hud = $state('') // the command just sent, so the user sees what reached the PC
  // one live region that is always in the page: screen readers miss regions inserted together with their text
  const announce = $derived(hud || ({ closed: t('Connection lost. Reconnecting…'), kicked: t('Session closed'), unsupported: detail } as Record<string, string>)[status] || '')
  let ripples = $state<{ id: number; x: number; y: number; kind: 'tap' | 'right' | 'hold' }[]>([])
  let padHint = $state(localStorage.getItem('rd.padHint') !== '0')
  let dragLock = $state(false) // left button latched down: several strokes make one drag
  let precise = $state(false) // relative pointer: slow and without acceleration, for small targets

  let session: RemoteSession

  // the second monitor's size (short side; 16:9), turned with the device
  const extraSizes: Record<number, number> = { 720: 1280, 900: 1600, 1080: 1920, 1440: 2560 }
  let extraSide = $state(+(localStorage.getItem('rd.extra') ?? '720') || 720)
  const uprightQ = matchMedia('(pointer: coarse) and (orientation: portrait)')
  let upright = $state(uprightQ.matches)
  const sides: [Side, string][] = [['above', t('Above')], ['left', t('Left')], ['right', t('Right')], ['below', t('Below')]]
  let side = $state((localStorage.getItem('rd.place') ?? 'right') as Side)
  function setSide(s: Side) { side = s; localStorage.setItem('rd.place', s); if (menu === 'place') menu = '' }
  const extraSize = () => !extra ? null : upright ? { w: extraSide, h: extraSizes[extraSide], side } : { w: extraSizes[extraSide], h: extraSide, side }
  function setExtraSide(n: number) { extraSide = n; localStorage.setItem('rd.extra', String(n)) }
  $effect(() => { const s = extraSize(); session?.setExtra(s) })

  // ---- layout: fit the screen in the viewport, then zoom/pan on top
  const aspect = $derived(info ? info.srcW / info.srcH : 16 / 9)
  const tall = $derived(aspect < 1) // a portrait monitor takes the whole phone: no touchpad under it
  const dispW = $derived(Math.max(1, Math.min(vw, vh * aspect)))
  const dispH = $derived(dispW / aspect)
  const baseX = $derived(ox + (vw - dispW) / 2)
  const baseY = $derived(oy + (vh - dispH) / 2)
  const curScale = $derived(info ? dispW / info.srcW : 1)
  // relative pointing (touchpad, trackpad mode): the pointer is all the user has to aim with, so it is always drawn and never tiny
  const relative = $derived((layout === 'portrait' && !tall) || (coarse && mode === 'trackpad'))
  const curK = $derived(relative && hot.h ? Math.max(curScale, 28 / (hot.h * zoom.s)) : curScale)
  // a mouse: this device's own cursor wears the PC's pointer shape, so it moves with no delay at all (no overlay that trails the hand)
  const hwCursor = $derived(!coarse && status === 'live' && !!curUrl && hot.w <= 128 && hot.h <= 128)
  // a pointer the PC hides (no mouse plugged into it, typing) keeps a plain arrow here: never no pointer at all
  const viewCursor = $derived(hwCursor ? (cursor.visible ? `url(${curUrl}) ${hot.x} ${hot.y}, default` : 'default') : null)

  function clampZoom(z: { s: number; tx: number; ty: number }) {
    const s = Math.min(5, Math.max(1, z.s))
    const W = dispW * s, H = dispH * s
    const tx = W <= vw ? ox + (vw - W) / 2 - baseX : Math.min(ox - baseX, Math.max(ox + vw - W - baseX, z.tx))
    const ty = H <= vh ? oy + (vh - H) / 2 - baseY : Math.min(oy - baseY, Math.max(oy + vh - H - baseY, z.ty))
    return { s, tx, ty }
  }

  function norm(clientX: number, clientY: number) {
    const r = screenEl.getBoundingClientRect()
    return { x: Math.min(1, Math.max(0, (clientX - r.left) / r.width)), y: Math.min(1, Math.max(0, (clientY - r.top) / r.height)) }
  }

  // magnifier: 1× ↔ 2.5× centred on the pointer (the button alternative to a pinch); the view then follows the pointer
  function toggleZoom() {
    haptic()
    if (zoom.s > 1) { zoom = clampZoom({ s: 1, tx: 0, ty: 0 }); return }
    const s = 2.5
    zoom = clampZoom({ s, tx: ox + vw / 2 - baseX - cursor.x * dispW * s, ty: oy + vh / 2 - baseY - cursor.y * dispH * s })
  }

  // ---- input helpers
  const send = (o: object) => session?.send(o)
  let at = { x: 0, y: 0, t: -1e9 } // where this side last put the pointer, and when
  // clicks and wheel carry it, a move over UDP can be lost. Only while fresh: later, someone at the PC may have moved the pointer
  const where = () => performance.now() - at.t < 1000 ? { x: at.x, y: at.y } : {}
  function moveTo(x: number, y: number) {
    cursor = { ...cursor, x, y, visible: true } // drawn at once; the PC's own report follows a moment later
    at = { x, y, t: performance.now() }
    send({ t: 'm', x, y })
  }
  // modifiers latched on the key row (Ctrl, Alt, Shift, Win) apply to the next key, typed character or click: Ctrl+click, Shift+click, Ctrl+Shift+T…
  let mods = $state<string[]>([])
  let heldMods: string[] = []
  function button(b: number, d: boolean) {
    if (d && mods.length && !heldMods.length) { heldMods = mods; mods = []; for (const c of heldMods) send({ t: 'k', c, d: true }) }
    send({ t: 'b', b, d, ...where() })
    if (!d && heldMods.length) { for (const c of [...heldMods].reverse()) send({ t: 'k', c, d: false }); heldMods = [] }
  }
  function click(b = 0) { button(b, true); button(b, false) }
  const haptic = (ms = 8) => navigator.vibrate?.(ms)
  const keyNames: Record<string, string> = { ControlLeft: 'Ctrl', AltLeft: 'Alt', ShiftLeft: t('Shift'), MetaLeft: 'Win', Escape: 'Esc', Delete: t('Del'), Backspace: '⌫', Enter: t('Enter'),
    ArrowLeft: '←', ArrowUp: '↑', ArrowDown: '↓', ArrowRight: '→', PageUp: t('PgUp'), PageDown: t('PgDn'), End: t('End'), ContextMenu: t('Menu'), Space: t('Space') }
  const keyName = (c: string) => keyNames[c] ?? c.replace(/^(Key|Digit)/, '')
  let hudTimer = 0
  function show(label: string) { hud = label; clearTimeout(hudTimer); hudTimer = window.setTimeout(() => (hud = ''), 900) }
  function combo(...codes: string[]) {
    haptic()
    const all = [...new Set([...mods, ...codes])]
    mods = []
    show(all.map(keyName).join(' + '))
    for (const c of all) send({ t: 'k', c, d: true })
    for (const c of [...all].reverse()) send({ t: 'k', c, d: false })
  }
  function toggleMod(c: string) { haptic(); mods = mods.includes(c) ? mods.filter(m => m !== c) : [...mods, c] }
  async function sas() { await attempt(() => post('/api/remote/sas'), t('Ctrl+Alt+Del sent')) }
  async function lockPc() { await attempt(() => post('/api/u/lock'), t('PC locked')) }

  let rid = 0
  function ripple(clientX: number, clientY: number, kind: 'tap' | 'right' | 'hold') {
    const r = viewport.getBoundingClientRect(), id = ++rid
    ripples = [...ripples.slice(-4), { id, x: clientX - r.left, y: clientY - r.top, kind }]
    setTimeout(() => (ripples = ripples.filter(p => p.id !== id)), 500)
  }

  // ---- clipboard: PC → phone needs a tap (iOS allows writing only in a user gesture)
  async function copyFromPc() {
    try { await navigator.clipboard.writeText(pcClip); toast(t('Copied to the phone')) }
    catch { toast(t('The browser does not allow copying: press and hold the text to select it'), 'error'); return }
    pcClip = ''
  }
  async function pasteToPc() {
    let text: string | null = null
    try { text = await navigator.clipboard.readText() } catch { text = prompt(t('Text to paste on the PC')) }
    if (!text) return
    session.sendClip(text)
    setTimeout(() => combo('ControlLeft', 'KeyV'), 150) // let the PC clipboard update first
  }

  // ---- relative pointer (touchpad and trackpad mode): its own cursor, so movement is immediate
  let pad = { x: 0.5, y: 0.5 }, padStart = pad, padVel = 0
  function padMove(dxPx: number, dyPx: number, dtMs: number) {
    if (!info) return
    // PC pixels per finger pixel: about 1 when slow (precise), up to 4 when fast (across the screen in one swipe).
    // The speed is smoothed over a few events: one event's own speed (a few ms apart) jumps, and the pointer jerked with it
    const v = padVel = padVel * 0.6 + (Math.hypot(dxPx, dyPx) / Math.max(4, dtMs)) * 0.4
    const accel = precise ? 0.35 : 1.1 + 2.9 * Math.min(1, Math.max(0, (v - 0.12) / 1.3)) // precision: a third of a PC pixel per finger pixel, no acceleration
    const gain = speed * accel * Math.max(1, info.srcW / 1920) / Math.sqrt(zoom.s)
    pad = { x: Math.min(1, Math.max(0, pad.x + (dxPx * gain) / info.srcW)), y: Math.min(1, Math.max(0, pad.y + (dyPx * gain) / info.srcH)) }
    moveTo(pad.x, pad.y)
    if (zoom.s <= 1) return
    // keep the cursor inside the visible part when zoomed
    const px = baseX + zoom.tx + pad.x * dispW * zoom.s, py = baseY + zoom.ty + pad.y * dispH * zoom.s, m = 40
    let { tx, ty } = zoom
    if (px < ox + m) tx += ox + m - px; else if (px > ox + vw - m) tx -= px - (ox + vw - m)
    if (py < oy + m) ty += oy + m - py; else if (py > oy + vh - m) ty -= py - (oy + vh - m)
    zoom = clampZoom({ s: zoom.s, tx, ty })
  }

  // ---- scrolling with momentum: a flick keeps the page moving and slows down, as on the phone itself
  let acc = { x: 0, y: 0 }
  function wheelPx(dx: number, dy: number) {
    const k = natural ? -3 : 3 // wheel units per pixel of the fingers' centre
    acc.x += dx * k; acc.y += dy * k
    const sx = Math.trunc(acc.x), sy = Math.trunc(acc.y)
    if (!sx && !sy) return
    acc.x -= sx; acc.y -= sy
    send({ t: 'w', dy: sy, dx: sx, ...where() })
  }
  let fling = { vx: 0, vy: 0, raf: 0 }
  function stopFling() { cancelAnimationFrame(fling.raf); fling.raf = 0 }
  function startFling() {
    if (Math.hypot(fling.vx, fling.vy) < 0.3) return
    let last = performance.now()
    const step = (now: number) => {
      const dt = Math.min(32, now - last); last = now
      wheelPx(fling.vx * dt, fling.vy * dt)
      const f = Math.exp(-dt / 325)
      fling.vx *= f; fling.vy *= f
      fling.raf = Math.hypot(fling.vx, fling.vy) > 0.03 ? requestAnimationFrame(step) : 0
    }
    fling.raf = requestAnimationFrame(step)
  }

  // ---- pointer gestures, on the PC's picture ('screen': direct touch or trackpad) and on the touchpad ('pad': always relative)
  type P = { x: number; y: number; sx: number; sy: number; t: number; ax: number; ay: number } // ax, ay: finger position the pointer has followed to
  const pts = new Map<number, P>()
  let surf: Surface = 'screen'
  let surfEl: HTMLElement | null = null
  let gm: Mode = 'touch' // how the current gesture is read
  let gesture: 'none' | 'one' | 'drag' | 'two' | 'zoom' | 'scroll' | 'pan' | 'three' = 'none'
  let longTimer = 0, longFired = false, lastTapUp = 0, dragBtn = false, downAt = 0
  let lastTap = { x: 0, y: 0, cx: 0, cy: 0, t: 0 }
  let two = { d0: 1, cx: 0, cy: 0, lx: 0, ly: 0, lt: 0, z: { s: 1, tx: 0, ty: 0 }, moved: false, t: 0 }
  let three = { sx: 0, sy: 0, x: 0, y: 0, t: 0 }
  let mouseFrame = 0, pendingMouse: { x: number; y: number } | null = null

  function center() {
    const [a, b] = [...pts.values()]
    return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, d: Math.max(1, Math.hypot(a.x - b.x, a.y - b.y)) }
  }
  function centroid() {
    const all = [...pts.values()]
    return { x: all.reduce((a, p) => a + p.x, 0) / all.length, y: all.reduce((a, p) => a + p.y, 0) / all.length }
  }

  // a mouse: the buttons held are read from e.buttons on every event. A second button pressed while one is held comes as a
  // pointermove, not a pointerdown, and its release too: read from pointerdown/up alone, the first button stayed held on the PC
  let mouseMask = 0
  const maskBits: [number, number][] = [[1, 0], [4, 1], [2, 2], [8, 3], [16, 4]] // e.buttons bit → button number (left, middle, right, back, forward)
  function syncButtons(buttons: number) {
    for (const [bit, b] of maskBits) if ((buttons ^ mouseMask) & bit) button(b, !!(buttons & bit))
    mouseMask = buttons
  }

  // buttons drawn over the screen (Resume here, Copy here, the touchpad's keys) handle their own events: no capture, no input to the PC
  const onUi = (e: PointerEvent) => !!(e.target as Element).closest('button')
  // Chrome's touch adjustment moves a touch onto the nearest element that "responds to taps"; Svelte delegates pointerdown to the root,
  // so the picture and the touchpad did not count and a touch on their edge went to the rail or a touchpad key next to them
  function tapTarget(el: HTMLElement) { el.addEventListener('click', () => {}) }

  function down(e: PointerEvent, s: Surface) {
    if (menu) menu = ''
    if (onUi(e)) return
    // a first finger while fingers are still tracked: their up/cancel never arrived (rotation, a system gesture), so they would turn every tap into a two-finger gesture
    if (e.isPrimary && e.pointerType !== 'mouse' && pts.size) cancelAll()
    if (pts.size && s !== surf) return // one surface at a time
    e.preventDefault() // the soft keyboard stays open while clicking on the PC
    stopFling()
    const el = e.currentTarget as HTMLElement
    el.setPointerCapture(e.pointerId)
    if (e.pointerType === 'mouse' && s === 'screen') {
      const p = norm(e.clientX, e.clientY)
      moveTo(p.x, p.y)
      syncButtons(e.buttons)
      return
    }
    surf = s; surfEl = el
    if (s === 'pad' && padHint) { padHint = false; localStorage.setItem('rd.padHint', '0') }
    const r = el.getBoundingClientRect()
    const x = e.clientX - r.left, y = e.clientY - r.top
    pts.set(e.pointerId, { x, y, sx: x, sy: y, t: performance.now(), ax: x, ay: y })
    if (pts.size === 1) {
      gm = s === 'pad' ? 'trackpad' : mode
      gesture = 'one'
      longFired = false
      downAt = performance.now()
      dragBtn = gm === 'trackpad' && downAt - lastTapUp < 300 // tap, then touch again and move: drag (as on a laptop touchpad)
      if (gm === 'trackpad') { pad = padStart = { x: cursor.x, y: cursor.y }; padVel = 0 }
      clearTimeout(longTimer)
      longTimer = window.setTimeout(() => {
        if (gesture !== 'one') return
        if (gm === 'touch') {
          longFired = true; haptic(15)
          const p = norm(e.clientX, e.clientY)
          moveTo(p.x, p.y); click(2); ripple(e.clientX, e.clientY, 'right'); show(t('Right click'))
        } else if (!dragBtn && !dragLock) {
          // trackpad: hold, then lift for a right click or move to drag
          longFired = true; haptic(15)
          show(t('Release: right click · Move: drag'))
          if (s === 'screen') ripple(e.clientX, e.clientY, 'hold')
        }
      }, 500)
    } else if (pts.size === 2) {
      clearTimeout(longTimer)
      if (gm === 'touch' ? gesture === 'drag' : dragBtn && gesture === 'drag') button(0, false)
      dragBtn = false
      const c = center()
      two = { d0: c.d, cx: c.x, cy: c.y, lx: c.x, ly: c.y, lt: performance.now(), z: { ...zoom }, moved: false, t: performance.now() }
      fling.vx = fling.vy = 0
      gesture = 'two'
    } else if (pts.size === 3) {
      // three fingers: tap = middle click, swipe = window switching (as on a Windows touchpad)
      const c = centroid()
      three = { sx: c.x, sy: c.y, x: c.x, y: c.y, t: performance.now() }
      gesture = 'three'
    }
  }

  function move(e: PointerEvent) {
    if (e.pointerType === 'mouse' && !pts.has(e.pointerId)) {
      if (e.currentTarget !== viewport) return
      pendingMouse = norm(e.clientX, e.clientY)
      at = { ...pendingMouse, t: performance.now() }
      if (e.buttons !== mouseMask) { send({ t: 'm', ...pendingMouse }); syncButtons(e.buttons) } // a chorded press or release lands where the pointer is now
      if (!mouseFrame) mouseFrame = requestAnimationFrame(() => { mouseFrame = 0; if (pendingMouse) send({ t: 'm', ...pendingMouse }) })
      return
    }
    const p = pts.get(e.pointerId)
    if (!p || !surfEl) return
    const r = surfEl.getBoundingClientRect()
    const nx = e.clientX - r.left, ny = e.clientY - r.top, now = performance.now()
    const dx = nx - p.x, dy = ny - p.y, dt = now - p.t
    p.x = nx; p.y = ny; p.t = now
    if (gesture === 'one' || gesture === 'drag') {
      if (gm === 'trackpad') {
        // the pointer follows from the first pixel, so a small nudge moves it (a 10 px dead zone swallowed them); a drag waits
        // for the 10 px (same tap tolerance as direct touch: a thumb rolls more than 6 px while tapping), so it starts where it was
        const live = !dragBtn && !longFired
        if (live && gesture === 'one' && Math.hypot(p.x - p.sx, p.y - p.sy) >= 3) clearTimeout(longTimer) // aiming, not holding: lifting must not right-click
        if (gesture === 'one' && Math.hypot(p.x - p.sx, p.y - p.sy) > 10) {
          gesture = 'drag'; clearTimeout(longTimer)
          if (longFired) { dragBtn = true; show(t('Drag')) } // held, then moved: a drag
          if (dragBtn) button(0, true)
        }
        if (gesture === 'drag' || live) { padMove(p.x - p.ax, p.y - p.ay, gesture === 'drag' && !live && p.ax === p.sx && p.ay === p.sy ? now - downAt : dt); p.ax = p.x; p.ay = p.y }
      } else if (!longFired) {
        if (gesture === 'one' && Math.hypot(p.x - p.sx, p.y - p.sy) > 10) {
          gesture = 'drag'; clearTimeout(longTimer)
          const s = norm(p.sx + r.left, p.sy + r.top)
          moveTo(s.x, s.y); button(0, true)
        }
        if (gesture === 'drag') { const q = norm(e.clientX, e.clientY); moveTo(q.x, q.y) }
      }
    } else if (pts.size === 2 && gesture !== 'none') {
      const c = center()
      if (gesture === 'two') {
        if (surf === 'screen' && Math.abs(c.d / two.d0 - 1) > 0.1) gesture = 'zoom'
        else if (Math.hypot(c.x - two.cx, c.y - two.cy) > 10) {
          gesture = surf === 'screen' && zoom.s > 1 && gm === 'touch' ? 'pan' : 'scroll'
          if (gesture === 'scroll' && gm === 'touch') { const q = norm(c.x + r.left, c.y + r.top); moveTo(q.x, q.y) }
        }
        two.moved = gesture !== 'two'
      }
      if (gesture === 'zoom' || gesture === 'pan') {
        const s = Math.min(5, Math.max(1, gesture === 'zoom' ? two.z.s * (c.d / two.d0) : two.z.s))
        // keep the content point that was under the fingers' center under it
        const px = (two.cx - baseX - two.z.tx) / two.z.s, py = (two.cy - baseY - two.z.ty) / two.z.s
        zoom = clampZoom({ s, tx: c.x - baseX - px * s, ty: c.y - baseY - py * s })
      } else if (gesture === 'scroll') {
        const ddx = c.x - two.lx, ddy = c.y - two.ly, ddt = Math.max(1, now - two.lt)
        wheelPx(ddx, ddy)
        fling.vx = fling.vx * 0.6 + (ddx / ddt) * 0.4; fling.vy = fling.vy * 0.6 + (ddy / ddt) * 0.4
      }
      two.lx = c.x; two.ly = c.y; two.lt = now
    } else if (gesture === 'three') {
      const c = centroid()
      three.x = c.x; three.y = c.y
    }
  }

  function up(e: PointerEvent) {
    if (e.pointerType === 'mouse' && !pts.has(e.pointerId)) {
      if (!onUi(e) && e.currentTarget === viewport) { if (e.button > 2) e.preventDefault(); syncButtons(e.buttons) }
      return
    }
    const p = pts.get(e.pointerId)
    if (!p || !pts.delete(e.pointerId)) return
    clearTimeout(longTimer)
    if (gesture === 'three') {
      const dx = three.x - three.sx, dy = three.y - three.sy
      if (Math.hypot(dx, dy) < 30) { if (performance.now() - three.t < 400) { click(1); haptic(); show(t('Middle click')) } }
      else if (Math.abs(dy) > Math.abs(dx)) dy < 0 ? (combo('MetaLeft', 'Tab'), show(t('Task view'))) : (combo('MetaLeft', 'KeyD'), show(t('Desktop')))
      else dx > 0 ? (combo('AltLeft', 'Tab'), show(t('Next app'))) : (combo('AltLeft', 'ShiftLeft', 'Tab'), show(t('Previous app')))
    } else if (gesture === 'one' && dragLock && !longFired) {
      setDragLock(false) // a tap drops what the latched button was dragging
    } else if (gesture === 'one' && longFired && gm === 'trackpad') {
      click(2); show(t('Right click')) // held without moving: right click
      if (surf === 'screen') ripple(e.clientX, e.clientY, 'right')
    } else if (gesture === 'one' && !longFired) {
      if (gm === 'trackpad') {
        const moved = Math.hypot(p.ax - p.sx, p.ay - p.sy) >= 3
        if (moved && performance.now() - downAt >= 300) { gesture = 'none'; return } // a slow nudge to aim, not a tap
        if (moved) { pad = padStart; moveTo(pad.x, pad.y) } // a quick tap with a rolling thumb: the click lands where the pointer was
        click(); lastTapUp = performance.now() // a second quick tap makes it a double click
        if (surf === 'screen') ripple(e.clientX, e.clientY, 'tap')
      } else {
        // Windows counts a double click only within 4 PC pixels, and one phone pixel is several: a quick second tap nearby reuses the first point
        const t = performance.now(), near = t - lastTap.t < 500 && Math.hypot(e.clientX - lastTap.cx, e.clientY - lastTap.cy) < 24
        const q = near ? lastTap : norm(e.clientX, e.clientY)
        moveTo(q.x, q.y); click()
        ripple(near ? lastTap.cx : e.clientX, near ? lastTap.cy : e.clientY, 'tap')
        lastTap = { x: q.x, y: q.y, cx: near ? lastTap.cx : e.clientX, cy: near ? lastTap.cy : e.clientY, t }
      }
    } else if (gesture === 'one' || gesture === 'drag') {
      if (gm === 'touch' ? gesture === 'drag' : dragBtn) button(0, false)
    } else if (gesture === 'two' && !two.moved && performance.now() - two.t < 350) {
      // two-finger tap: right click (where the fingers are, in direct touch)
      if (gm === 'touch') { const r = surfEl!.getBoundingClientRect(); const q = norm(two.cx + r.left, two.cy + r.top); moveTo(q.x, q.y) }
      click(2); haptic(15); show(t('Right click'))
    } else if (gesture === 'scroll' && pts.size === 1) startFling()
    if (pts.size === 0) dragBtn = false
    gesture = 'none' // a finger left over from a two-finger gesture does nothing until lifted
  }

  // the browser took the touch (edge swipe, Control Center): end a drag, but never click on the PC
  function cancel(e: PointerEvent) {
    if (e.pointerType === 'mouse' && !pts.has(e.pointerId)) return up(e)
    if (pts.has(e.pointerId)) cancelAll()
  }
  function cancelAll() {
    pts.clear()
    clearTimeout(longTimer)
    if (gm === 'touch' ? gesture === 'drag' : dragBtn && gesture === 'drag') button(0, false)
    dragBtn = false
    gesture = 'none'
  }

  function setDragLock(on: boolean) {
    if (on === dragLock) return
    haptic(on ? 15 : 8)
    dragLock = on
    button(0, on)
    show(on ? t('Click locked: move to drag, tap to release') : t('Click released'))
  }

  // the touchpad's own keys: press is press, so holding the left key while moving a finger on the pad drags
  function padKey(e: PointerEvent, b: number, d: boolean) {
    const el = e.currentTarget as HTMLElement
    if (d) { el.setPointerCapture(e.pointerId); haptic(); if (padHint) { padHint = false; localStorage.setItem('rd.padHint', '0') } }
    else if (!el.hasPointerCapture(e.pointerId) && e.type !== 'pointercancel') return
    e.preventDefault()
    if (b === 0 && dragLock) { if (d) setDragLock(false); return } // the left key also drops a latched drag
    button(b, d)
  }

  function wheel(e: WheelEvent) {
    e.preventDefault()
    // a trackpad pinch arrives as Ctrl+wheel without the Ctrl key held: it zooms the view.
    // With the real Ctrl key held (forwarded to the PC), the wheel goes to the PC too: Ctrl+wheel zooms the app there, not this page
    if (e.ctrlKey && !pressed.has('ControlLeft') && !pressed.has('ControlRight')) { zoom = clampZoom({ ...zoom, s: zoom.s * (1 - e.deltaY / 200) }); return }
    const k = e.deltaMode === 1 ? 40 : e.deltaMode === 2 ? 400 : 1
    send({ t: 'w', dy: Math.round(e.deltaY * k), dx: Math.round(e.deltaX * k), ...where() })
  }

  // ---- keyboard
  const pressed = new Set<string>()
  function onKey(e: KeyboardEvent, d: boolean) {
    if (status !== 'live') return
    const t = e.target as HTMLElement
    if (t !== kbd && (t.tagName === 'INPUT' || t.tagName === 'SELECT' || t.tagName === 'TEXTAREA')) return
    // soft keyboard field: printable characters arrive as text (input event); only special keys go as key codes
    if (t === kbd && e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey) return
    if (!e.code || e.key === 'Unidentified' || e.key === 'Process') return
    e.preventDefault()
    if (t === kbd && d && mods.length) { combo(e.code); return } // Ctrl latched on the key row + Enter, ⌫…
    if (t === kbd && !d && !pressed.has(e.code)) return
    if (d) pressed.add(e.code); else pressed.delete(e.code)
    send({ t: 'k', c: e.code, d })
  }
  function releaseAll() {
    for (const c of pressed) send({ t: 'k', c, d: false })
    pressed.clear()
    if (heldMods.length) {
      for (const c of [...heldMods].reverse()) send({ t: 'k', c, d: false })
      heldMods = []
    }
    if (dragLock) setDragLock(false)
    if (dragBtn || gesture === 'drag') { button(0, false); dragBtn = false }
    if (mouseMask) syncButtons(0)
  }

  // The soft keyboard's field keeps a sentinel before the caret: Android sends no key event for ⌫ on an empty field.
  // Each change is compared with the previous text, so autocorrect, predictions and IME composition (Gboard) reach the PC
  // as the deletions and insertions they really are, instead of doubled or lost words.
  const SENTINEL = '··'
  let kbdPrev = SENTINEL, composing = false
  function resetKbd() { kbd.value = kbdPrev = SENTINEL; kbd.setSelectionRange(SENTINEL.length, SENTINEL.length) }
  const charCode = (ch: string) => /^[a-z]$/i.test(ch) ? 'Key' + ch.toUpperCase() : /^\d$/.test(ch) ? 'Digit' + ch : ch === ' ' ? 'Space' : null
  function onKbdInput() {
    const now = kbd.value
    let p = 0
    while (p < now.length && p < kbdPrev.length && now[p] === kbdPrev[p]) p++
    const removed = kbdPrev.length - p, added = now.slice(p)
    kbdPrev = now
    for (let i = 0; i < removed; i++) { send({ t: 'k', c: 'Backspace', d: true }); send({ t: 'k', c: 'Backspace', d: false }) }
    if (added) {
      const code = added.length === 1 && mods.length ? charCode(added) : null
      if (code) combo(code) // Ctrl latched + "c" typed: Ctrl+C
      else send({ t: 'txt', s: added })
    }
    if (!composing && (now.length < SENTINEL.length || now.length > 40 || !now.startsWith(SENTINEL))) resetKbd()
  }
  function toggleKeyboard() {
    keyboardOpen = !keyboardOpen
    if (keyboardOpen) { resetKbd(); kbd.focus() } else kbd.blur()
  }

  // ---- settings
  function setQuality(q: Quality) { quality = q; localStorage.setItem('rd.quality', q); session.setQuality(q) }
  function setLink(t: Transport) { linkMode = t; session.setTransport(t) }
  function setMode(m: Mode) { mode = m; localStorage.setItem('rd.mode', m) }
  function setSpeed(v: number) { speed = v; localStorage.setItem('rd.speed', String(v)) }
  function toggleNatural() { natural = !natural; localStorage.setItem('rd.natural', natural ? '1' : '0') }
  // everything measured on this link, as JSON to paste: compares the old and new connection from the phone itself, no IP addresses
  async function copyReport() {
    const r = { at: new Date().toISOString(), device: navigator.userAgent.match(/iPhone|iPad|Android|Windows|Macintosh|Linux/)?.[0] ?? '', link: session.summary(), path: route && { path: route.path, region: route.region, endpoint: route.endpoint }, stats, net,
      video: info && { w: info.w, h: info.h, encoder: info.encoder, hardware: info.hardware } }
    try { await navigator.clipboard.writeText(JSON.stringify(r, null, 1)); toast(t('Report copied'), 'ok') } catch { toast(t('Copy not available'), 'warn') }
  }
  function toggleStats() { showStats = !showStats; localStorage.setItem('rd.stats', showStats ? '1' : '0') }
  function toggleFlip() { flip = !flip; localStorage.setItem('rd.flip', flip ? '1' : '0') }
  function toggleShortcuts() { shortcuts = !shortcuts; localStorage.setItem('rd.shortcuts', shortcuts ? '1' : '0') }
  async function toggleAudio() {
    audio = !audio
    try { await session.setAudio(audio) } catch { audio = false; toast(t('Audio not available in this browser'), 'error') }
  }
  // the menus grow out of the button that opened them (desktop bar; the phone layouts set their own origin in CSS)
  let menuOx = $state(0)
  function aim(e: MouseEvent) {
    const b = (e.currentTarget as HTMLElement).getBoundingClientRect(), r = (e.currentTarget as HTMLElement).closest('.remote')!.getBoundingClientRect()
    menuOx = b.left + b.width / 2 - r.left - 8 // the menu starts 8 px into the view
  }
  async function openSettings() {
    menu = menu === 'settings' ? '' : 'settings'
    if (menu === 'settings') {
      get('/api/d/display').then(d => (display = d)).catch(() => (display = null))
      volume = await get('/api/d/volume').catch(() => null)
    }
  }

  // ---- open windows on the PC: bring one to the front, minimize, maximize, close
  type Win = { handle: number; title: string; process: string }
  let wins = $state<Win[] | null>(null)
  let winsFailed = $state(false) // shown as such, not as "no windows"
  async function loadWins() { try { wins = await get<Win[]>('/api/u/windows'); winsFailed = false } catch { wins = []; winsFailed = true } }
  function openWindows() {
    menu = menu === 'windows' ? '' : 'windows'
    if (menu === 'windows') { wins = null; loadWins() }
  }
  async function focusWin(w: Win) { haptic(); menu = ''; show(w.title); await attempt(() => post('/api/u/windows/focus', { handle: w.handle })) }
  async function showWin(w: Win, how: 'min' | 'max') {
    haptic()
    if (await attempt(() => post('/api/u/windows/show', { handle: w.handle, show: how })) !== undefined) show(how === 'min' ? t('Minimized') : t('Maximized'))
  }
  async function closeWin(w: Win) {
    haptic()
    // like the window's X: the app can still ask to save
    if (await attempt(() => post('/api/u/windows/close', { handle: w.handle })) === undefined) return
    show(t('Closed: {title}', { title: w.title }))
    setTimeout(loadWins, 600)
  }
  function winAction(...codes: string[]) { menu = ''; combo(...codes) }

  // PC monitor resolution: applied for 15 s, kept only if confirmed (a mode the monitor can't show reverts by itself)
  type DMode = { width: number; height: number; hz: number }
  let display = $state<{ current: DMode; modes: DMode[]; revertIn: number | null } | null>(null)
  let revertAt = $state(0)
  let nowTick = $state(Date.now())
  let revertTimer = 0 // stopped when leaving the page, so no stray toast or request afterwards
  const modeKey = (m: DMode) => `${m.width}x${m.height}@${m.hz}`
  async function setDisplay(key: string) {
    const m = display?.modes.find(x => modeKey(x) === key)
    if (!m || !display || key === modeKey(display.current)) return
    if (await attempt(() => post('/api/d/display', m)) === undefined) return
    revertAt = Date.now() + 15000
    display = { ...display, current: m }
    clearInterval(revertTimer)
    const iv = revertTimer = window.setInterval(() => {
      nowTick = Date.now()
      if (nowTick >= revertAt) { clearInterval(iv); if (revertAt) { revertAt = 0; get('/api/d/display').then(d => (display = d)).catch(() => {}); toast(t('Resolution reverted')) } }
    }, 250)
  }
  async function keepDisplay(keep: boolean) {
    revertAt = 0
    clearInterval(revertTimer)
    await attempt(() => post(keep ? '/api/d/display/confirm' : '/api/d/display/revert'), keep ? t('Resolution saved') : t('Resolution reverted'))
    display = await get('/api/d/display').catch(() => display)
  }
  let volTimer = 0
  function setVolume(level: number, muted = volume?.muted ?? false) {
    if (volume) volume = { ...volume, level, muted }
    clearTimeout(volTimer)
    volTimer = window.setTimeout(() => post('/api/d/volume', { level, muted }).catch(() => {}), 120)
  }
  const root = document.documentElement as HTMLElement & { webkitRequestFullscreen?: () => void }
  const canFullscreen = !!(root.requestFullscreen || root.webkitRequestFullscreen)
  // Keyboard Lock (Chrome/Edge, full screen only): Win, Alt+Tab and Esc go to the PC instead of this computer
  const kb = (navigator as Navigator & { keyboard?: { lock?: () => Promise<void>; unlock?: () => void } }).keyboard
  function fullscreen() {
    if (document.fullscreenElement) { kb?.unlock?.(); document.exitFullscreen() }
    else if (root.requestFullscreen) root.requestFullscreen().then(() => { if (!coarse) kb?.lock?.().catch(() => {}) }).catch(() => {})
    else root.webkitRequestFullscreen?.()
  }

  function drawCursor(img: ImageBitmap, hx: number, hy: number) {
    curCanvas.width = img.width
    curCanvas.height = img.height
    curCanvas.getContext('2d')!.drawImage(img, 0, 0)
    // read the size before close(): a closed bitmap reports 0×0, and the pointer was drawn 0 px wide from the PC's first shape on
    hot = { x: hx, y: hy, w: img.width, h: img.height }
    img.close() // drawn: free the decoded bitmap (cursor shapes change often)
    if (!coarse) curUrl = curCanvas.toDataURL()
  }

  // link lost: nothing may stay pressed, latched or scrolling on this side (the PC releases its side by itself)
  function endInput() {
    clearTimeout(longTimer); stopFling()
    pts.clear(); gesture = 'none'; dragBtn = false; dragLock = false
    mods = []; heldMods = []; pressed.clear(); mouseMask = 0; at.t = -1e9
  }

  onMount(() => {
    // a plain arrow until the PC sends its pointer's shape (it sends none while Windows hides the pointer, e.g. with no mouse plugged in)
    curCanvas.width = curCanvas.height = 32
    const g = curCanvas.getContext('2d')!, arrow = new Path2D('M1 1V23L7 17L11 26L15 24L11 16H19Z')
    g.fillStyle = '#fff'; g.fill(arrow); g.lineWidth = 1.5; g.stroke(arrow)
    hot = { x: 1, y: 1, w: 32, h: 32 }
    session = new RemoteSession(canvas, {
      state: (s, d) => {
        status = s; detail = d ?? ''; retries = session.attempt
        if (s === 'kicked') kickedBy = d ?? ''
        if (s !== 'live') endInput()
        if (s === 'live') pressed.clear() // the PC releases held keys when a session ends: start clean
      },
      net: n => { net = n },
      ping: ms => { ping = ms },
      clip: t => { pcClip = t },
      info: i => { info = i },
      cursorShape: drawCursor,
      // while dragging, the local cursor is ahead of the PC's report; a hidden pointer's position is not valid (DXGI), keep the last one
      cursorPos: c => { if (gesture !== 'drag') cursor = c.visible ? c : { ...cursor, visible: false } },
      stats: s => { stats = s; sum = session.summary() },
      error: m => toast(t(m), 'error'),
    }, quality)
    session.extra = extraSize()
    session.connect()
    const ro = new ResizeObserver(() => {
      const cs = getComputedStyle(viewport)
      ox = parseFloat(cs.paddingLeft); oy = parseFloat(cs.paddingTop)
      vw = viewport.clientWidth - ox - parseFloat(cs.paddingRight); vh = viewport.clientHeight - oy - parseFloat(cs.paddingBottom)
      zoom = clampZoom(zoom)
    })
    ro.observe(viewport)
    const kd = (e: KeyboardEvent) => onKey(e, true), ku = (e: KeyboardEvent) => onKey(e, false)
    addEventListener('keydown', kd)
    addEventListener('keyup', ku)
    addEventListener('blur', releaseAll)
    viewport.addEventListener('wheel', wheel, { passive: false })
    // the soft keyboard covers the bottom of the page on iOS: follow the visible area so the dock and key row stay above it
    const readVV = () => {
      const v = window.visualViewport
      vv = v && layout !== 'wide' ? { h: Math.round(v.height), top: Math.round(v.offsetTop) } : null
      if (vv && scrollY) scrollTo(0, 0)
    }
    const relayout = () => { layout = readLayout(); readVV() }
    readVV()
    const turn = () => { upright = uprightQ.matches }
    uprightQ.addEventListener('change', turn)
    portraitQ.addEventListener('change', relayout)
    landscapeQ.addEventListener('change', relayout)
    visualViewport?.addEventListener('resize', readVV)
    visualViewport?.addEventListener('scroll', readVV)
    // back from another app or back online: reconnect now instead of waiting out the backoff
    // out of sight (another app, the phone locked) a second screen is only in the way on the PC: it goes, and comes back with the page.
    // A suspended page runs no timer: there the PC hears the silence
    let hideTimer = 0
    const wake = () => {
      clearTimeout(hideTimer)
      if (document.visibilityState === 'visible') { session.reconnectNow(); return }
      releaseAll(); endInput()
      if (extra) hideTimer = window.setTimeout(() => session.suspend(), 5000)
    }
    const online = () => session.reconnectNow()
    document.addEventListener('visibilitychange', wake)
    addEventListener('online', online)
    return () => {
      releaseAll()
      stopFling()
      clearInterval(revertTimer)
      clearTimeout(longTimer); clearTimeout(hudTimer); clearTimeout(hideTimer); cancelAnimationFrame(mouseFrame) // volTimer may still send the last level
      kb?.unlock?.() // Win and Esc belong to this device again once the remote desktop is left
      session.close()
      ro.disconnect()
      removeEventListener('keydown', kd)
      removeEventListener('keyup', ku)
      removeEventListener('blur', releaseAll)
      uprightQ.removeEventListener('change', turn)
      portraitQ.removeEventListener('change', relayout)
      landscapeQ.removeEventListener('change', relayout)
      visualViewport?.removeEventListener('resize', readVV)
      visualViewport?.removeEventListener('scroll', readVV)
      document.removeEventListener('visibilitychange', wake)
      removeEventListener('online', online)
    }
  })

  // shortcut bar: the combinations a phone keyboard cannot type, in groups so a row wraps instead of scrolling sideways
  const keyGroups: [string, [string, () => void][]][] = [
    [t('Windows'), [
      ['Alt+Tab', () => combo('AltLeft', 'Tab')],
      ['Win', () => combo('MetaLeft')],
      [t('Desktop'), () => combo('MetaLeft', 'KeyD')],
      [t('Task view'), () => combo('MetaLeft', 'Tab')],
      [t('File Explorer'), () => combo('MetaLeft', 'KeyE')],
      ['Alt+F4', () => combo('AltLeft', 'F4')],
    ]],
    [t('Edit'), [
      [t('Copy'), () => combo('ControlLeft', 'KeyC')],
      [t('Paste from phone'), pasteToPc],
      [t('Undo'), () => combo('ControlLeft', 'KeyZ')],
      [t('Select all'), () => combo('ControlLeft', 'KeyA')],
      [t('Del'), () => combo('Delete')],
      ['Tab', () => combo('Tab')],
    ]],
    [t('Navigation'), [
      ['Esc', () => combo('Escape')],
      ['F5', () => combo('F5')],
      ['←', () => combo('ArrowLeft')], ['↑', () => combo('ArrowUp')], ['↓', () => combo('ArrowDown')], ['→', () => combo('ArrowRight')],
    ]],
    [t('System'), [
      [t('Screenshot'), () => combo('MetaLeft', 'ShiftLeft', 'KeyS')],
      [t('Task Manager'), () => combo('ControlLeft', 'ShiftLeft', 'Escape')],
      [t('Lock PC'), lockPc],
      [t('Ctrl+Alt+Del'), sas],
    ]],
  ]
  let keyGroup = $state(0)
  const arrows: Record<string, [string, string]> = { '←': ['back', t('Left arrow')], '↑': ['up', t('Up arrow')], '↓': ['down', t('Down arrow')], '→': ['chevron', t('Right arrow')] }
  const secure = $derived(!!info && info.desktop.toLowerCase() !== 'default')

  // a phone's key row: latching modifiers, then the keys a soft keyboard lacks (scrolls sideways, like a keyboard's accessory bar)
  const modKeys: [string, string, string][] = [['Ctrl', 'ControlLeft', 'Ctrl'], ['Alt', 'AltLeft', 'Alt'], ['⇧', 'ShiftLeft', t('Shift')], ['Win', 'MetaLeft', 'Win']]
  const rowKeys: [string, string][] = [['Esc', 'Escape'], ['Tab', 'Tab'], ['←', 'ArrowLeft'], ['↑', 'ArrowUp'], ['↓', 'ArrowDown'], ['→', 'ArrowRight'], [t('Del'), 'Delete'],
    ['Home', 'Home'], [t('End'), 'End'], [t('PgUp'), 'PageUp'], [t('PgDn'), 'PageDown'], [t('Menu'), 'ContextMenu'],
    ...Array.from({ length: 12 }, (_, i): [string, string] => ['F' + (i + 1), 'F' + (i + 1)])]
  const keyRow = $derived(coarse && status === 'live' && (keyboardOpen || shortcuts))
  const slow = $derived(status === 'live' && ping > 300)
  const udp = $derived(sum?.transport === 'WebRTC (UDP)')
  const ms = (v: number) => (v < 10 ? dec(v, 1) : Math.round(v)) + ' ms'
  // keeps the soft keyboard open: the tap must not move the focus away from its field
  const keepFocus = (e: PointerEvent) => e.preventDefault()
</script>

<div class="remote {layout}" class:flip class:tall style:--ar={aspect} style:height={vv ? vv.h + 'px' : null} style:top={vv ? vv.top + 'px' : null}>
  {#snippet place()}
    <div class="place" role="group" aria-label={t('Side of the PC monitor')}>
      <span class="pc" aria-hidden="true"><Icon name="desktop" size={26} /></span>
      {#each sides as [s, name]}<button class={s} aria-pressed={side === s} onclick={() => setSide(s)}>{name}</button>{/each}
    </div>
  {/snippet}
  {#snippet exit()}<button class="exit" aria-label={t('Exit remote desktop')} onclick={() => navigate(extra ? '/devices' : '/')}><Icon name="close" size={16} stroke={2.4} /><span>{t('Exit')}</span></button>{/snippet}
  <!-- phone landscape: exit and the pointer tools on one side, the main controls on the other, both outside the picture -->
  {#if layout === 'landscape'}
    <div class="rail" role="toolbar" aria-label={t('Exit and pointer tools')}>
      {@render exit()}
      {#if status === 'live'}<div class="tools">{@render tools()}</div>{/if}
    </div>
  {/if}
  <div class="bar" role="toolbar" aria-label={t('Remote desktop')}>
    {#if layout !== 'landscape'}{@render exit()}{/if}
    {#if coarse}
      <button class="icon" aria-label={t('Keyboard')} aria-pressed={keyboardOpen} onpointerdown={keepFocus} onclick={toggleKeyboard}><Icon name="keyboard" size={20} /></button>
    {/if}
    <button class="plain" aria-pressed={shortcuts} onpointerdown={keepFocus} onclick={toggleShortcuts}>{t('Keys')}</button>
    <button class="icon" aria-label={t('Open windows on the PC')} aria-expanded={menu === 'windows'} onclick={e => { aim(e); openWindows() }}><Icon name="window" size={20} /></button>
    <button class="icon" aria-label={audio ? t('Turn off audio') : t('Turn on audio')} aria-pressed={audio} onclick={toggleAudio}><Icon name={audio ? 'volume' : 'mute'} size={20} /></button>
    <button class="icon" aria-label={t('Remote desktop settings')} aria-expanded={menu === 'settings'} onclick={e => { aim(e); openSettings() }}><Icon name="settings" size={20} /></button>
    {#if canFullscreen}<button class="icon fs" aria-label={t('Full screen')} onclick={fullscreen}><Icon name="fullscreen" size={20} /></button>{/if}
    <!-- a tablet in trackpad mode: the pointer tools in the bar, never over the PC's picture (its Start button is there) -->
    {#if layout === 'wide' && relative && status === 'live'}{@render tools()}{/if}
    <span class="state small num">
      {#if status === 'live'}{#if route && !route.direct}<span class="relay">{routeLabel(route)}</span> · {/if}{stats.fps} fps{#if ping || net.rtt}, {udp ? 'UDP ' : ''}{ping || net.rtt} ms{/if}{/if}
    </span>
  </div>

  {#if menu === 'settings'}
    <div class="menu settings" style="--ox: {menuOx}px" out:leave>
      <div class="field"><span class="small muted">{t('Quality')}</span>
        <div class="seg" use:seg role="group" aria-label={t('Quality')}>
          {#each Object.entries(qualities) as [q, v]}<button aria-pressed={quality === q} onclick={() => setQuality(q as Quality)}>{v.label}</button>{/each}
        </div>
      </div>
      <div class="field"><span class="small muted">{t('Connection')}{#if status === 'live'}: {t('{link} in use', { link: udp ? 'WebRTC' : 'WebSocket' })}{/if}</span>
        <div class="seg" use:seg role="group" aria-label={t('Connection')}>
          {#each [['auto', t('Automatic')], ['rtc', 'WebRTC'], ['ws', 'WebSocket']] as [v, name]}<button aria-pressed={linkMode === v} onclick={() => setLink(v as Transport)}>{name}</button>{/each}
        </div>
      </div>
      {#if coarse}
        <div class="field"><span class="small muted">{layout === 'portrait' ? t('Touch on the PC screen') : t('Control')}</span>
          <div class="seg" use:seg role="group" aria-label={t('Control')}>
            <button aria-pressed={mode === 'touch'} onclick={() => setMode('touch')}>{t('Direct touch')}</button>
            <button aria-pressed={mode === 'trackpad'} onclick={() => setMode('trackpad')}>Trackpad</button>
          </div>
        </div>
        <div class="field"><label class="small muted" for="speed">{t('Pointer speed: {speed}×', { speed: dec(speed, 1) })}</label>
          <input id="speed" type="range" min="0.5" max="2.5" step="0.1" value={speed} oninput={e => setSpeed(+(e.target as HTMLInputElement).value)} />
        </div>
        <label class="check"><input type="checkbox" checked={natural} onchange={toggleNatural} /> {t('Natural scrolling (content follows the fingers)')}</label>
        {#if layout === 'landscape'}<label class="check"><input type="checkbox" checked={flip} onchange={toggleFlip} /> {t('Main controls on the left')}</label>{/if}
      {/if}
      {#if volume}
        <div class="field"><label class="small muted" for="vol">{volume.muted ? t('PC volume: muted') : t('PC volume: {level}%', { level: volume.level })}</label>
          <div class="vol">
            <button class="icon" aria-label={volume.muted ? t('Unmute PC audio') : t('Mute the PC')} onclick={() => setVolume(volume!.level, !volume!.muted)}><Icon name={volume.muted ? 'mute' : 'volume'} size={20} /></button>
            <input id="vol" type="range" min="0" max="100" value={volume.level} oninput={e => setVolume(+(e.target as HTMLInputElement).value)} />
          </div>
        </div>
      {/if}
      {#if phone}<div class="media"><MediaCard compact /></div>{/if}
      {#if extra}
        <div class="field"><span class="small muted">{t('Second screen: position')}</span>{@render place()}</div>
        <div class="field"><span class="small muted">{t('Second screen: size')}</span>
          <div class="seg" use:seg role="group" aria-label={t('Size of the second screen')}>
            {#each Object.entries(extraSizes) as [side, long]}<button aria-pressed={extraSide === +side} onclick={() => setExtraSide(+side)}>{long}×{side}</button>{/each}
          </div>
        </div>
      {:else if info && info.monitors > 1}
        <div class="field"><span class="small muted">{t('PC screen')}</span>
          <div class="seg" use:seg role="group" aria-label={t('PC screen')}>
            {#each Array.from({ length: info.monitors }, (_, i) => i) as i}<button aria-pressed={info.monitor === i} onclick={() => session.setMonitor(i)}>{i === 0 ? t('Main') : t('Screen {n}', { n: i + 1 })}</button>{/each}
          </div>
        </div>
      {/if}
      {#if display && !extra}
        <div class="field"><label class="small muted" for="res">{t('PC monitor resolution')}</label>
          <select id="res" value={modeKey(display.current)} onchange={e => setDisplay(e.currentTarget.value)}>
            {#each display.modes as m}<option value={modeKey(m)}>{m.width}×{m.height}, {m.hz} Hz</option>{/each}
          </select>
        </div>
      {/if}
      <button class="tinted" onclick={() => navigate('/desktop/webcam')}><Icon name="camera" size={18} />{t('PC webcam')}</button>
      <label class="check"><input type="checkbox" checked={showStats} onchange={toggleStats} /> {t('Show statistics on screen')}</label>
      <button class="tinted" onclick={copyReport}>{t('Copy connection report')}</button>
      {#if info}<p class="small faint num">{t('{w}×{h} from {srcW}×{srcH}, {encoder}', { w: info.w, h: info.h, srcW: info.srcW, srcH: info.srcH, encoder: info.encoder })}</p>{/if}
      {#if coarse}
        <p class="small faint">
          {#if layout === 'portrait'}{t('Touchpad: move a finger to move the pointer, tap to click, tap twice for a double click. Hold and release for the right button, or hold and move to drag (also: tap, then tap again and move). Two fingers: scroll, or tap for the right button.')}{/if}
          {mode === 'touch' ? t('On the screen: tap to click, hold for the right button, drag to move. Two fingers: scroll; pinch to zoom.') : t('On the screen as a trackpad: move a finger to move the pointer, tap to click, hold and release for the right button, hold and move to drag. Two fingers: tap for the right button, drag to scroll.')}
          {t('Three fingers: tap for the middle click, swipe up for Task view, down for the desktop, sideways to switch apps. The lock keeps the click held to drag across several passes; a mouse turns on the precision pointer.')}
        </p>
      {/if}
    </div>
  {:else if menu === 'place'}
    <div class="menu ask" style="--ox: {menuOx}px" out:leave role="dialog" aria-label={t('Where is this screen?')}>
      <b>{t('Where is this screen?')}</b>
      <p class="small faint">{t('Tap the side of the PC monitor where you keep it: the mouse will cross from there. Change it in the settings.')}</p>
      {@render place()}
    </div>
  {:else if menu === 'windows'}
    <div class="menu windows" style="--ox: {menuOx}px" out:leave role="dialog" aria-label={t('Open windows on the PC')}>
      <div class="win-actions">
        <button onclick={() => winAction('MetaLeft', 'KeyD')}>{t('Desktop')}</button>
        <button onclick={() => winAction('MetaLeft', 'Tab')}>{t('Task view')}</button>
        <button onclick={() => winAction('MetaLeft', 'KeyE')}>{t('File Explorer')}</button>
      </div>
      {#if wins === null}<p class="small faint">{t('Loading windows…')}</p>
      {:else if winsFailed}<p class="small faint">{t('List not available: the PC did not respond.')}</p>
      {:else if !wins.length}<p class="small faint">{t('No open windows.')}</p>
      {:else}
        <ul class="wins">
          {#each wins as w (w.handle)}
            <li>
              <button class="win" onclick={() => focusWin(w)}><span class="t">{w.title}</span><span class="small faint">{w.process}</span></button>
              <button class="icon" aria-label={t('Minimize: {title}', { title: w.title })} onclick={() => showWin(w, 'min')}><Icon name="minimize" size={18} /></button>
              <button class="icon" aria-label={t('Maximize: {title}', { title: w.title })} onclick={() => showWin(w, 'max')}><Icon name="fullscreen" size={18} /></button>
              <button class="icon" aria-label={t('Close: {title}', { title: w.title })} onclick={() => closeWin(w)}><Icon name="close" size={18} /></button>
            </li>
          {/each}
        </ul>
      {/if}
    </div>
  {/if}

  {#if revertAt}
    <div class="menu keep" role="alertdialog" out:leave aria-label={t('Confirm resolution')}>
      <span class="grow">{t('Keep this resolution? Reverting in {s} s', { s: Math.max(0, Math.ceil((revertAt - nowTick) / 1000)) })}</span>
      <button onclick={() => keepDisplay(false)}>{t('Revert')}</button>
      <button class="primary" onclick={() => keepDisplay(true)}>{t('Keep')}</button>
    </div>
  {/if}

  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="viewport" bind:this={viewport} use:tapTarget onpointerdown={e => down(e, 'screen')} onpointermove={move} onpointerup={up} onpointercancel={cancel}
    oncontextmenu={e => e.preventDefault()} onauxclick={e => e.preventDefault()} onmouseup={e => e.button > 2 && e.preventDefault()} style:cursor={viewCursor}>
    <div class="screen" bind:this={screenEl}
      style="width:{dispW}px;height:{dispH}px;left:{baseX + zoom.tx}px;top:{baseY + zoom.ty}px;transform:scale({zoom.s})">
      <canvas bind:this={canvas} aria-label={t('PC screen')}></canvas>
      <canvas class="cursor" bind:this={curCanvas} class:hidden={!(cursor.visible || relative) || status !== 'live' || hwCursor}
        style="left:{cursor.x * dispW - hot.x * curK}px;top:{cursor.y * dispH - hot.y * curK}px;width:{hot.w * curK}px;height:{hot.h * curK}px"></canvas>
    </div>
    {#each ripples as r (r.id)}<span class="ripple {r.kind}" style="left:{r.x}px;top:{r.y}px" aria-hidden="true"></span>{/each}

    {#if status !== 'live'}
      <div class="overlay">
        {#if status === 'connecting'}<span class="spinner" aria-hidden="true"></span><p>{retries ? t('Reconnecting to the PC… (attempt {n})', { n: retries + 1 }) : t('Connecting to the PC…')}</p>
        {:else if status === 'closed'}
          <span class="spinner" aria-hidden="true"></span>
          <p>{t('Connection lost. Reconnecting…')}{#if retries > 1}<br /><span class="small faint">{t('Attempt {n}: check the phone’s network and that the PC is on.', { n: retries })}</span>{/if}</p>
          <button onclick={() => session.reconnectNow()}>{t('Retry now')}</button>
        {:else if status === 'unsupported'}<p>{detail}</p>
        {:else if status === 'kicked'}
          <p>{kickedBy === 'pause' ? t('PC Control Center is paused: the remote desktop was closed.') : kickedBy === 'password' ? t('The remote desktop needs the password.') : kickedBy === 'pc' ? t('The session was closed by the PC.') : t('The remote desktop was opened on another device.')}</p>
          <button class="primary" onclick={() => session.connect()}>{t('Resume here')}</button>
        {/if}
      </div>
    {:else if pcClip}
      <div class="chip small" role="status">
        <span class="clip-text">{t('Copied on the PC: “{text}”', { text: pcClip.length > 40 ? pcClip.slice(0, 40) + '…' : pcClip })}</span>
        <button class="plain" onclick={copyFromPc}>{t('Copy here')}</button>
        <button class="icon" aria-label={t('Dismiss')} onclick={() => (pcClip = '')}><Icon name="close" size={16} /></button>
      </div>
    {:else if secure}
      <div class="secure small" role="status">
        <Icon name="lock" size={16} /><span>{t('Windows secure screen')}</span>
        <button class="plain" onclick={sas}>{t('Ctrl+Alt+Del')}</button>
      </div>
    {:else if slow}
      <div class="chip small slow" role="status"><span class="dot" aria-hidden="true"></span>{t('Slow connection: {ping} ms', { ping })}</div>
    {/if}
    {#if hud}<div class="hud" aria-hidden="true">{hud}</div>{/if}
    <p class="sr" aria-live="polite">{announce}</p>
  </div>
  {#snippet tools()}
    {#if relative}
      <button class="icon" aria-label={t('Lock click to drag')} aria-pressed={dragLock} onclick={() => setDragLock(!dragLock)}><Icon name="lock" size={18} /></button>
      <button class="icon" aria-label={t('Precision pointer')} aria-pressed={precise} onclick={() => { haptic(); precise = !precise; show(precise ? t('Precision: slow pointer') : t('Normal pointer')) }}><Icon name="mouse" size={18} /></button>
    {/if}
    {#if layout !== 'wide'}<button class="zoom icon" aria-label={zoom.s > 1 ? t('Zoom out') : t('Zoom in around the pointer')} aria-pressed={zoom.s > 1} onclick={toggleZoom}><Icon name="zoom" size={20} /></button>{/if}
  {/snippet}

  {#if layout === 'portrait' && !tall}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="pad" use:tapTarget onpointerdown={e => down(e, 'pad')} onpointermove={move} onpointerup={up} onpointercancel={cancel} oncontextmenu={e => e.preventDefault()}>
      {#if status === 'live'}<div class="tools">{@render tools()}</div>{/if}
      {#if padHint}<p class="hint small">Touchpad<br /><span>{t('Move a finger · tap to click · two fingers to scroll')}</span></p>{/if}
      <div class="pad-keys">
        <button aria-label={t('Left mouse button')} onpointerdown={e => padKey(e, 0, true)} onpointerup={e => padKey(e, 0, false)} onpointercancel={e => padKey(e, 0, false)}></button>
        <button aria-label={t('Right mouse button')} onpointerdown={e => padKey(e, 2, true)} onpointerup={e => padKey(e, 2, false)} onpointercancel={e => padKey(e, 2, false)}></button>
      </div>
    </div>
  {/if}

  {#if showStats && status === 'live' && info}
    <div class="stats small num" aria-hidden="true">
      <span>{stats.fps} fps · {info.w}×{info.h} · {stats.codec || 'H.264'} {info.hardware ? 'GPU' : 'CPU'}</span>
      <span>{t('network (ping) {ping} ms · full frame {rtt} ms', { ping, rtt: net.rtt })}</span>
      {#if route}<span>{t('Tailscale path: {route}', { route: routeLabel(route) })}</span>{/if}
      {#if sum}<span>{sum.transport} · ping TCP p50 {sum.rtt.p50} · p95 {sum.rtt.p95} · jitter {sum.rtt.jitter} ms{#if sum.lostPings} · {t('lost {lost}/{sent}', { lost: sum.lostPings, sent: sum.sentPings })}{/if}</span>{/if}
      {#if sum?.rtc}<span>{t('UDP ping p50 {p50} · p95 {p95} · ICE {ice} ms · loss {loss}% · opened in {open} ms', { p50: sum.rtc.p50, p95: sum.rtc.p95, ice: sum.rtc.pairRtt, loss: sum.rtc.loss, open: sum.rtc.openMs })}</span>{/if}
      <span>{t('capture {cap} · encoding {enc} · decoding {dec}', { cap: ms(net.cap), enc: ms(net.enc), dec: ms(stats.dec) })}</span>
      <span>{stats.kbps >= 1000 ? dec(stats.kbps / 1000, 1) + ' Mbit/s' : stats.kbps + ' kbit/s'}{#if net.kbps} / {dec(net.kbps / 1000, 1)}{/if}{#if net.held} · {t('waiting {held}%', { held: net.held })}{/if}</span>
      {#if live.metrics}<span>{t('PC: CPU {cpu}%', { cpu: Math.round(live.metrics.cpu?.load ?? 0) })}{#if live.metrics.gpus?.[0]} · GPU {Math.round(live.metrics.gpus[0].load ?? 0)}%{/if}</span>{/if}
    </div>
  {/if}

  {#if keyRow}
    <div class="keyrow" role="toolbar" aria-label={t('Modifier and special keys')}>
      {#each modKeys as [label, code, name]}
        <button class="mod" aria-label={name} aria-pressed={mods.includes(code)} onpointerdown={keepFocus} onclick={() => toggleMod(code)}>{label}</button>
      {/each}
      <span class="sep" aria-hidden="true"></span>
      <div class="rowkeys">
        {#each rowKeys as [label, code]}
          {#if arrows[label]}<button aria-label={arrows[label][1]} onpointerdown={keepFocus} onclick={() => combo(code)}><Icon name={arrows[label][0]} size={18} stroke={2.2} /></button>
          {:else}<button onpointerdown={keepFocus} onclick={() => combo(code)}>{label}</button>{/if}
        {/each}
        <button onpointerdown={keepFocus} onclick={pasteToPc}>{t('Paste')}</button>
      </div>
    </div>
  {/if}

  {#if shortcuts}
    <div class="shortcuts" role="toolbar" aria-label={t('Keyboard shortcuts')}>
      <div class="seg" use:seg role="group" aria-label={t('Shortcut groups')}>
        {#each keyGroups as [name], i}<button aria-pressed={keyGroup === i} onpointerdown={keepFocus} onclick={() => (keyGroup = i)}>{name}</button>{/each}
      </div>
      <div class="keys">
        {#each keyGroups[keyGroup][1] as [label, fn]}
          {#if arrows[label]}<button class="arrow" aria-label={arrows[label][1]} onpointerdown={keepFocus} onclick={fn}><Icon name={arrows[label][0]} size={20} stroke={2.2} /></button>
          {:else}<button onpointerdown={keepFocus} onclick={fn}>{label}</button>{/if}
        {/each}
      </div>
    </div>
  {/if}

  <input class="kbd" bind:this={kbd} oninput={onKbdInput} onblur={() => (keyboardOpen = false)}
    oncompositionstart={() => (composing = true)} oncompositionend={() => { composing = false; onKbdInput() }}
    autocomplete="off" autocapitalize="off" autocorrect="off" spellcheck="false" enterkeyhint="send" aria-label={t('Remote desktop keyboard')} />
</div>

<style>
  /* "Exit" closes the remote view: an X with its word, so it is never mistaken for a "back" inside the PC */
  .exit { gap: 5px; min-height: max(36px, var(--tap)); padding: 6px 14px 6px 10px; margin-right: 4px; font-size: 14px; font-weight: 650; color: #fff; background: rgba(255, 255, 255, 0.14);
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.14); }
  /* the remote view is always dark: the PC's screen sets the light, the chrome stays out of its way */
  .remote { position: relative; display: flex; flex-direction: column; height: 100vh; height: 100dvh; background: #05070b; color: #fff;
    --chrome: rgba(18, 22, 31, 0.96); --chrome-edge: rgba(255, 255, 255, 0.08); }
  /* no blur on the bars: they never sit over the moving picture, and a blur there would cost a repaint per frame */
  .bar {
    display: flex; align-items: center; gap: 2px; padding: calc(5px + var(--safe-t)) calc(8px + var(--safe-r)) 5px calc(8px + var(--safe-l));
    background: var(--chrome); box-shadow: inset 0 -1px 0 var(--chrome-edge); flex-shrink: 0; z-index: 3;
    container-type: inline-size;
  }
  .bar > :global(button) { flex-shrink: 0; }
  .bar :global(button) { box-shadow: none; }
  /* narrow bars: the fps / latency readout gives its room to the buttons (it is also in the on-screen statistics) */
  @container (max-width: 360px) { .state { display: none; } }
  .bar :global(button.icon) { color: rgba(255, 255, 255, 0.92); border-radius: 50%; }
  .bar :global(button[aria-pressed='true']), .bar :global(button[aria-expanded='true']) { color: #7db6ff; background: rgba(47, 139, 255, 0.18); }
  .bar .plain { color: #fff; font-weight: 600; }
  .state { margin-left: auto; color: rgba(235, 240, 250, 0.62); white-space: nowrap; padding: 4px 10px; border-radius: 999px; background: rgba(255, 255, 255, 0.06); font-size: 12px; }
  .state:empty { display: none; }
  .state .relay { color: var(--warn); }
  .viewport { position: relative; flex: 1; min-height: 0; overflow: hidden; touch-action: none; user-select: none; -webkit-user-select: none; -webkit-touch-callout: none; }
  .screen { position: absolute; transform-origin: 0 0; box-shadow: 0 0 0 1px rgba(255, 255, 255, 0.06), 0 30px 80px -20px rgba(0, 0, 0, 0.9); }
  .screen canvas { width: 100%; height: 100%; display: block; }
  .screen .cursor { position: absolute; pointer-events: none; image-rendering: pixelated; box-shadow: none; }
  .hidden { display: none !important; }
  .overlay { position: absolute; inset: 0; display: flex; flex-direction: column; gap: 14px; align-items: center; justify-content: center; text-align: center; padding: 24px;
    background: radial-gradient(60% 50% at 50% 50%, rgba(47, 139, 255, 0.12), transparent 70%), rgba(5, 7, 11, 0.6); font-size: 16px; }
  .overlay p { margin: 0; }
  .overlay :global(button:not(.primary)) { background: rgba(255, 255, 255, 0.14); color: #fff; }
  .spinner { width: 26px; height: 26px; border-radius: 50%; border: 2.5px solid rgba(255, 255, 255, 0.18); border-top-color: #7db6ff; animation: spin 0.9s linear infinite; }
  @keyframes spin { to { transform: rotate(360deg); } }
  @media (prefers-reduced-motion: reduce) { .spinner { animation-duration: 2.4s !important; } } /* beats the global 0.01ms, which would make it flicker */
  .sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
  .secure { position: absolute; top: 12px; left: 50%; transform: translateX(-50%); display: flex; align-items: center; gap: 8px; padding: 4px 6px 4px 14px; border-radius: 999px;
    background: var(--chrome); box-shadow: inset 0 0 0 1px var(--chrome-edge), 0 10px 30px -10px rgba(0, 0, 0, 0.8); white-space: nowrap; }
  .secure .plain { color: #7db6ff; }
  .menu {
    position: absolute; top: calc(54px + var(--safe-t)); left: calc(8px + var(--safe-l)); right: calc(8px + var(--safe-r)); z-index: 4; max-width: 460px;
    max-height: calc(100% - 70px - var(--safe-t)); overflow-y: auto; overscroll-behavior: contain;
    /* floats over the PC's screen: dark glass in both themes; it is open only briefly, so its blur costs little */
    background: rgba(30, 35, 48, 0.74); -webkit-backdrop-filter: blur(24px) saturate(1.6); backdrop-filter: blur(24px) saturate(1.6);
    border-radius: 26px; padding: 14px; box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.16), inset 0 0 0 1px rgba(255, 255, 255, 0.08), 0 24px 60px -12px rgba(0, 0, 0, 0.7); color: #fff;
    /* a menu is a dropdown, not a toy: strong ease-out, no overshoot (springs are for toggles and lenses) */
    animation: menu-in 220ms var(--ease-out); transform-origin: var(--ox, 50%) top;
  }
  @keyframes menu-in { from { opacity: 0; transform: scale(0.96) translateY(-6px); } }
  @media (prefers-reduced-transparency: reduce) { .menu { background: rgb(30, 35, 48); -webkit-backdrop-filter: none; backdrop-filter: none; } }
  /* a group picker and that group's keys; rows wrap, nothing scrolls sideways */
  .shortcuts {
    display: flex; flex-wrap: wrap; align-items: center; gap: 8px 10px; flex-shrink: 0;
    padding: 8px calc(10px + var(--safe-r)) calc(8px + var(--safe-b)) calc(10px + var(--safe-l));
    background: var(--chrome); box-shadow: inset 0 1px 0 var(--chrome-edge);
  }
  .shortcuts .seg { background: rgba(255, 255, 255, 0.07); box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.06); }
  .shortcuts .seg button { color: rgba(235, 240, 250, 0.7); }
  /* the selected capsule (and the gliding lens of use:seg) takes its color from --lens */
  .shortcuts .seg { --lens: rgba(255, 255, 255, 0.18); --lens-edge: none; }
  .shortcuts .seg button[aria-pressed='true'] { color: #fff; }
  .keys { display: flex; flex-wrap: wrap; gap: 6px; min-width: 0; }
  .keys button, .keyrow button { background: rgba(255, 255, 255, 0.09); color: #fff; min-height: 40px; padding: 6px 15px; font-weight: 550; white-space: nowrap;
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.1), inset 0 0 0 1px rgba(255, 255, 255, 0.05); }
  .keys button.arrow { padding: 6px; min-width: 44px; }
  @media (hover: hover) and (pointer: fine) { .keys button:hover { background: rgba(255, 255, 255, 0.16); } }
  /* a phone's key row: the modifiers stay put, the other keys scroll sideways under the thumb */
  .keyrow { display: flex; align-items: center; gap: 6px; flex-shrink: 0; padding: 6px calc(8px + var(--safe-r)) 6px calc(8px + var(--safe-l));
    background: var(--chrome); box-shadow: inset 0 1px 0 var(--chrome-edge); }
  .keyrow button { min-height: 40px; min-width: 44px; padding: 6px 11px; flex-shrink: 0; }
  .keyrow .mod[aria-pressed='true'] { background: #2f8bff; color: #fff; box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.25); }
  .keyrow .sep { width: 1px; align-self: stretch; margin: 4px 2px; background: rgba(255, 255, 255, 0.12); flex-shrink: 0; }
  .rowkeys { display: flex; gap: 6px; overflow-x: auto; scrollbar-width: none; touch-action: pan-x; overscroll-behavior-x: contain; min-width: 0; flex: 1;
    mask-image: linear-gradient(90deg, #000 calc(100% - 24px), transparent); }
  .rowkeys::-webkit-scrollbar { display: none; }
  .stats { position: absolute; right: calc(10px + var(--safe-r)); top: calc(60px + var(--safe-t)); z-index: 2; display: grid; gap: 2px; padding: 8px 12px; border-radius: 14px;
    background: rgba(5, 7, 11, 0.66); color: rgba(255, 255, 255, 0.86); pointer-events: none; font-size: 12px; }
  .chip { position: absolute; top: 12px; left: 50%; transform: translateX(-50%); display: flex; align-items: center; gap: 6px; max-width: calc(100% - 20px); padding: 4px 4px 4px 14px; border-radius: 999px;
    background: var(--chrome); box-shadow: inset 0 0 0 1px var(--chrome-edge), 0 10px 30px -10px rgba(0, 0, 0, 0.8); animation: chip-in 220ms var(--ease-out); }
  /* keeps the centering translate: with menu-in the chip slid sideways by half its width while it appeared */
  @keyframes chip-in { from { opacity: 0; transform: translate(-50%, -6px) scale(0.96); } }
  .chip .clip-text { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .chip .plain { color: #7db6ff; white-space: nowrap; }
  .chip :global(button.icon) { color: #fff; }
  .chip.slow { padding: 6px 14px; pointer-events: none; white-space: nowrap; }
  .chip .dot { width: 8px; height: 8px; border-radius: 50%; background: #ffb340; }
  /* what was just sent to the PC: a key cap that fades, never in the way of a touch */
  .hud { position: absolute; left: 50%; bottom: 14px; transform: translateX(-50%); pointer-events: none; z-index: 2; padding: 7px 16px; border-radius: 12px; max-width: 70%;
    overflow: hidden; text-overflow: ellipsis; white-space: nowrap; background: rgba(18, 22, 31, 0.88); box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.12); font-weight: 600; font-size: 14px;
    animation: hud-in var(--dur-2) var(--ease); }
  @keyframes hud-in { from { opacity: 0; transform: translate(-50%, 6px); } }
  /* where a tap reached the PC */
  .ripple { position: absolute; width: 44px; height: 44px; margin: -22px 0 0 -22px; border-radius: 50%; pointer-events: none; z-index: 1;
    border: 2px solid rgba(125, 182, 255, 0.9); background: rgba(47, 139, 255, 0.18); animation: ripple 450ms var(--ease) forwards; }
  .ripple.right { border-color: rgba(255, 179, 64, 0.95); background: rgba(255, 179, 64, 0.18); }
  .ripple.hold { border-style: dashed; }
  @keyframes ripple { from { transform: scale(0.4); opacity: 1; } to { transform: scale(1.3); opacity: 0; } }
  @media (prefers-reduced-motion: reduce) { .ripple { animation: none; opacity: 0.8; } }
  /* the pointer tools never sit on the PC's picture where they could hide something: on the touchpad's top edge, in the landscape rail, or in a tablet's bar */
  .tools { position: absolute; z-index: 2; top: 8px; right: 8px; display: flex; gap: 6px; }
  .tools :global(button.icon) { color: #fff; background: rgba(255, 255, 255, 0.08); border-radius: 50%; box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.1); }
  .tools :global(button.icon[aria-pressed='true']) { background: #2f8bff; }
  /* the PC's picture keeps its touches: toasts float over it without taking them (they leave by themselves) */
  :global(body:has(.remote) .toast) { pointer-events: none; }
  .check { display: flex; align-items: center; gap: 8px; color: #fff; }
  .settings, .ask { display: grid; gap: 14px; align-content: start; }
  .ask p { margin: 0; }
  /* the PC's monitor with this screen's four possible places around it */
  .place { display: grid; grid-template: '. above .' 'left pc right' '. below .' / 1fr 1fr 1fr; gap: 6px; max-width: 330px; justify-self: center; width: 100%; }
  .place .pc { grid-area: pc; display: grid; place-items: center; min-height: 44px; border-radius: 12px; color: rgba(255, 255, 255, 0.8); box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.25); }
  .place button { min-height: 44px; padding: 4px 8px; border-radius: 12px; font-size: 14px; color: #fff; background: rgba(255, 255, 255, 0.09); box-shadow: none; }
  .place button[aria-pressed='true'] { background: var(--accent); }
  .place .above { grid-area: above; } .place .below { grid-area: below; } .place .left { grid-area: left; } .place .right { grid-area: right; }
  .field { display: grid; gap: 6px; }
  .field input[type='range'] { padding: 0; accent-color: #2f8bff; }
  .settings .seg { background: rgba(255, 255, 255, 0.07); box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.06); }
  .settings .seg button { color: rgba(255, 255, 255, 0.78); }
  .settings .seg { --lens: rgba(255, 255, 255, 0.2); --lens-edge: none; }
  .settings .seg button[aria-pressed='true'] { color: #fff; }
  .settings .tinted { color: #7db6ff; background: rgba(47, 139, 255, 0.18); box-shadow: none; }
  .vol { display: flex; align-items: center; gap: 8px; }
  .settings select { background: rgba(255, 255, 255, 0.09); color: #fff; box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.08); }
  .settings select option { background: #1b2030; }
  .keep { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; z-index: 5; }
  .keep .grow { flex: 1; min-width: 180px; }
  .keep :global(button:not(.primary)) { background: rgba(255, 255, 255, 0.12); color: #fff; }
  .vol input { flex: 1; padding: 0; accent-color: #2f8bff; }
  .vol :global(button.icon) { color: #fff; }
  .muted, .faint { color: rgba(235, 240, 250, 0.62); }
  .windows { display: grid; gap: 10px; }
  .win-actions { display: flex; flex-wrap: wrap; gap: 6px; }
  .win-actions button { background: rgba(255, 255, 255, 0.1); color: #fff; box-shadow: none; min-height: 40px; }
  .wins { list-style: none; margin: 0; padding: 0; display: grid; gap: 2px; }
  .wins li { display: flex; align-items: center; gap: 2px; }
  .wins li :global(button.icon) { color: rgba(255, 255, 255, 0.8); flex-shrink: 0; }
  .wins .win { flex: 1; min-width: 0; display: grid; justify-items: start; justify-content: stretch; gap: 1px; text-align: left; background: none; box-shadow: none; color: #fff; padding: 8px 10px; min-height: 48px; border-radius: 14px; }
  .wins .win .t { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  @media (hover: hover) and (pointer: fine) { .wins .win:hover { background: rgba(255, 255, 255, 0.08); } }
  /* the soft keyboard's field: invisible, at the top, so iOS has no reason to scroll the page to show it */
  .kbd { position: absolute; left: 0; top: 0; width: 1px; height: 1px; opacity: 0; border: 0; padding: 0; font-size: 16px; box-shadow: none; min-height: 0; pointer-events: none; }

  /* ---- phones: the view is pinned to the visible area (which shrinks above the soft keyboard) */
  .portrait, .landscape { position: fixed; left: 0; right: 0; top: 0; }

  /* phone portrait: a laptop. The PC's screen on top at full width, the touchpad under it, the controls in a dock under the thumb */
  .portrait .viewport { order: 1; flex: 0 0 auto; width: 100%; aspect-ratio: var(--ar); max-height: 52%; margin-top: var(--safe-t); }
  .portrait.tall .viewport { flex: 1; aspect-ratio: auto; max-height: none; min-height: 0; }
  .portrait .pad { order: 2; }
  .portrait .shortcuts { order: 3; padding-bottom: 8px; }
  .portrait .keyrow { order: 4; }
  /* away from the edges: Android's back gesture lives on the sides, the home gesture at the bottom (also in full screen, where no inset is reported) */
  .portrait .bar { order: 5; justify-content: space-between; gap: 4px; padding: 6px max(10px, var(--safe-r)) max(10px, calc(6px + var(--safe-b))) max(10px, var(--safe-l));
    box-shadow: inset 0 1px 0 var(--chrome-edge); }
  .portrait .state { display: none; }
  /* seven controls must fit 360 px without scrolling sideways */
  .portrait .exit { margin-right: 0; padding-right: 12px; }
  .portrait .menu { top: auto; bottom: calc(60px + var(--safe-b)); max-height: calc(100% - 80px - var(--safe-t) - var(--safe-b)); transform-origin: bottom center; }
  .portrait .stats { top: calc(10px + var(--safe-t)); }

  .pad { position: relative; flex: 1; min-height: 0; margin: 10px 10px 8px; border-radius: 22px; touch-action: none; user-select: none; -webkit-user-select: none; -webkit-touch-callout: none;
    background: radial-gradient(120% 80% at 50% 0%, rgba(255, 255, 255, 0.06), transparent 60%), #0d1118;
    box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.07), inset 0 1px 0 rgba(255, 255, 255, 0.06); container-type: size; overflow: hidden; }
  .hint { position: absolute; inset: 0 0 64px; margin: 0; display: grid; place-content: center; text-align: center; gap: 6px; pointer-events: none; color: rgba(235, 240, 250, 0.6);
    font-weight: 600; letter-spacing: 0.02em; padding: 0 16px; }
  .hint span { font-weight: 450; color: rgba(235, 240, 250, 0.45); }
  .pad-keys { position: absolute; left: 0; right: 0; bottom: 0; height: 58px; display: flex; border-top: 1px solid rgba(255, 255, 255, 0.08); }
  .pad-keys button { flex: 1; height: 100%; min-height: 0; border-radius: 0; background: rgba(255, 255, 255, 0.04); box-shadow: none; touch-action: none; }
  .pad-keys button + button { box-shadow: inset 1px 0 0 rgba(255, 255, 255, 0.08); }
  .pad-keys button:active { background: rgba(47, 139, 255, 0.28); transform: none; transition-duration: 0s; }
  @container (max-height: 150px) { .hint { display: none; } .pad-keys { height: 44px; } }
  /* soft keyboard open on a small phone: the whole remaining strip is touchpad (a tap clicks anyway) */
  @container (max-height: 120px) { .pad-keys, .pad .tools { display: none; } }

  /* phone landscape: the picture gets the whole height between two rails, in the black margins a wide screen leaves anyway.
     Exit and the pointer tools on one side, the main controls on the other: one per thumb, never over the picture */
  .landscape { display: grid; grid-template-columns: auto minmax(0, 1fr) auto; grid-template-rows: minmax(0, 1fr) auto auto;
    grid-template-areas: 'rail view bar' 'rail short bar' 'rail row bar'; container-type: size; }
  .landscape.flip { grid-template-areas: 'bar view rail' 'bar short rail' 'bar row rail'; }
  /* the picture stays out of the notch and the home bar; a touch there still reaches the PC's edge (the position is clamped) */
  .landscape .viewport { grid-area: view; padding: var(--safe-t) 0 var(--safe-b); }
  .landscape:has(.keyrow, .shortcuts) .viewport { padding-bottom: 0; }
  .landscape .shortcuts { grid-area: short; }
  .landscape .keyrow + .shortcuts { padding-bottom: 8px; }
  .landscape .keyrow { grid-area: row; padding-bottom: calc(6px + var(--safe-b)); }
  .landscape .shortcuts, .landscape .keyrow { padding-left: 8px; padding-right: 8px; } /* the rails take the side insets */
  /* both rails: 48 px targets 8 px apart, at least 14 px from the sides (Android's back gesture) and out of the safe areas.
     Centred only while they fit ("safe"): the old centred rail cut its first and last buttons, out of reach, on short phones */
  .landscape .bar, .rail { display: grid; grid-auto-rows: 48px; grid-template-columns: 48px; gap: 8px; justify-content: center; align-content: start; align-content: safe center;
    padding: max(10px, var(--safe-t)) 8px max(10px, var(--safe-b)); overflow-y: auto; background: var(--chrome); z-index: 3; }
  .landscape .bar { grid-area: bar; padding-right: max(14px, var(--safe-r)); box-shadow: inset 1px 0 0 var(--chrome-edge); container-type: normal; /* a size container has no width of its own in an auto column */ }
  .rail { grid-area: rail; padding-left: max(14px, var(--safe-l)); box-shadow: inset -1px 0 0 var(--chrome-edge); grid-template-rows: 48px 1fr; align-content: stretch; }
  .flip .bar { padding-right: 8px; padding-left: max(14px, var(--safe-l)); box-shadow: inset -1px 0 0 var(--chrome-edge); }
  .flip .rail { padding-left: 8px; padding-right: max(14px, var(--safe-r)); box-shadow: inset 1px 0 0 var(--chrome-edge); }
  /* too short for six in a column (Chrome's toolbar, a small phone): two columns, never a rail that scrolls under the thumb */
  @container (max-height: 380px) { .landscape .bar { grid-template-columns: 48px 48px; } }
  .landscape .bar :global(button), .rail :global(button) { width: 48px; height: 48px; min-width: 0; min-height: 0; padding: 0; margin: 0; border-radius: 50%; }
  .rail .tools { position: static; flex-direction: column; justify-content: center; gap: 8px; }
  .landscape .exit span, .landscape .state { display: none; }
  .landscape .bar .plain { font-size: 13px; }
  .portrait .bar .plain, .portrait .bar .exit { min-height: 44px; }
  /* seven 44 px targets 4 px apart: the exit shows only its ✕ (as in landscape) and "Keys" is tighter, so they fit from 360 px;
     narrower phones drop full screen here (it stays in More): the bar overflowed and the last buttons were cut */
  .portrait .exit span { display: none; }
  .portrait .bar .exit { min-width: 44px; padding: 0; justify-content: center; }
  .portrait .bar .plain { min-width: 44px; padding-inline: 6px; font-size: 13px; }
  @media (max-width: 355px) { .portrait .bar .fs { display: none; } }
  /* panels open in the picture's column, beside the rail that opened them */
  .landscape .menu { grid-column: view; grid-row: 1 / -1; /* the named area: a bare "2" ends an absolute box at the container edge, over the bar */ top: max(8px, var(--safe-t)); bottom: max(8px, var(--safe-b)); left: auto; right: 8px; width: min(380px, calc(100% - 16px)); max-height: none;
    transform-origin: right center; }
  .landscape.flip .menu { right: auto; left: 8px; transform-origin: left center; }
  .landscape .stats { grid-column: view; grid-row: 1; top: max(10px, var(--safe-t)); right: 10px; }
</style>
