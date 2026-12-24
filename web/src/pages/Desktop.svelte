<script lang="ts">
  import { onMount, tick } from 'svelte'
  import { get, post } from '../lib/api'
  import { askInput, attempt, dialog, toast } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import { t } from '../lib/i18n'
  import { leave } from '../lib/motion'
  import { RemoteSession, transport, type Info, type Net, type Quality, type Side, type State, type Summary, type Transport } from '../lib/remote'
  import { navigate } from '../lib/state.svelte'
  import { RemoteControlEngine } from '../lib/remote-control/controller'
  import { canListen, listen } from '../lib/remote-control/dictation'
  import { loadTiles, saveTiles, tileOf, type Tile } from '../lib/remote-control/shortcuts'
  import { DEFAULT_SETTINGS, type ControlMode, type ControlSettings, type HostCapabilities, type ModifierId, type ModifierState, type Rect, type ViewportTransform } from '../lib/remote-control/types'
  import { computeContainedVideoRect, normToClient } from '../lib/remote-control/viewport'
  import KeyboardBar from '../lib/remote-control/ui/KeyboardBar.svelte'
  import KeyGrid from '../lib/remote-control/ui/KeyGrid.svelte'
  import KeyTile from '../lib/remote-control/ui/KeyTile.svelte'
  import Panel from '../lib/remote-control/ui/Panel.svelte'
  import PlacePicker from '../lib/remote-control/ui/PlacePicker.svelte'
  import SettingsSheet, { type DisplayInfo, type DMode, type VolumeInfo } from '../lib/remote-control/ui/SettingsSheet.svelte'
  import StatsOverlay, { type RouteInfo } from '../lib/remote-control/ui/StatsOverlay.svelte'
  import WindowsMenu, { type WinItem } from '../lib/remote-control/ui/WindowsMenu.svelte'

  // extra: this device is a second monitor of the PC, not a view of the first
  let { extra = false }: { extra?: boolean } = $props()

  const coarse = matchMedia('(pointer: coarse)').matches
  // a finger: the PC above and the touchpad below, or the picture between two columns of keys. A mouse: nothing but the picture and a bar that hides
  const readLayout = () => !coarse ? 'wide' : innerHeight > innerWidth ? 'portrait' : 'landscape'
  let layout = $state<'wide' | 'portrait' | 'landscape'>(readLayout())

  // a second screen is touched where the finger is: as a trackpad, a tap would click wherever the pointer was, often on the main monitor
  function loadSettings(): ControlSettings {
    const own: Partial<ControlSettings> = extra ? { mode: 'touch' } : {}
    const read = (key: string) => JSON.parse(localStorage.getItem(key) ?? '{}')
    try { return { ...DEFAULT_SETTINGS, ...read('rd.control'), ...own, ...(extra ? read('rd.control.extra') : {}), clickLock: false } } catch { return { ...DEFAULT_SETTINGS, ...own } }
  }
  let settings = $state.raw<ControlSettings>(loadSettings())
  let caps = $state.raw<HostCapabilities>({ binaryInput: true, nativeTouch: false, sas: false })
  let modifiers = $state.raw<Record<ModifierId, ModifierState>>({ ctrl: 'off', shift: 'off', alt: 'off', win: 'off' })
  let transform = $state.raw<ViewportTransform>({ zoom: 1, panX: 0, panY: 0 })
  let tiles = $state.raw<Record<ControlMode, string[]>>({ mouse: loadTiles('mouse'), touch: loadTiles('touch') })

  let status = $state<State>('connecting')
  let detail = $state('')
  let retries = $state(0)
  let ping = $state(0)
  let info = $state.raw<Info | null>(null)
  let net = $state.raw<Net>({ rtt: 0, kbps: 0, cap: 0, enc: 0, held: 0 })
  let stats = $state.raw({ fps: 0, kbps: 0, dec: 0, codec: '' })
  let sum = $state.raw<Summary | null>(null)
  let route = $state.raw<RouteInfo | null>(null)
  let showStats = $state(localStorage.getItem('rd.stats') === '1')
  let quality = $state<Quality>((localStorage.getItem('rd.quality') as Quality) || 'medium')
  let link = $state<Transport>(transport())
  let audio = $state(false)
  let pcClip = $state('') // text the PC just copied, offered to this device

  // svelte-ignore state_referenced_locally
  let panel = $state<'' | 'keys' | 'windows' | 'settings' | 'place'>(extra && !localStorage.getItem('rd.place') ? 'place' : '')
  let origin = $state.raw<{ x: number; y: number } | null>(null)
  let editing = $state(false)
  let keyboardOpen = $state(false)
  let padActive = $state(false)
  let padHint = $state(localStorage.getItem('rd.padHint') !== '0')
  let buttons = $state([false, false, false])
  let armRight = $state(false)
  let hud = $state('')
  let ripples = $state.raw<{ id: number; x: number; y: number; right: boolean }[]>([])
  let cursor = $state.raw({ u: 0.5, v: 0.5 })
  let shape = $state.raw<{ url: string; x: number; y: number; w: number; h: number } | null>(null)

  let stage: HTMLDivElement
  let canvas: HTMLCanvasElement
  let kbBar = $state<ReturnType<typeof KeyboardBar>>()
  let stageRect = $state.raw<Rect>({ x: 0, y: 0, width: 1, height: 1 })
  let video = $state.raw<Rect>({ x: 0, y: 0, width: 1, height: 1 })
  let visible = $state.raw<{ h: number; top: number } | null>(null) // what the phone's keyboard leaves of the page
  let session: RemoteSession
  let engine: RemoteControlEngine

  const live = $derived(status === 'live')
  const mode = $derived(settings.mode)
  const aspect = $derived(info ? info.srcW / info.srcH : 16 / 9)
  const secure = $derived(!!info && info.desktop.toLowerCase() !== 'default')
  const latched = $derived((['ctrl', 'alt', 'shift', 'win'] as const).filter(m => modifiers[m] !== 'off'))
  const strip = $derived(tiles[mode].map(tileOf).filter((x): x is Tile => !!x))
  const pointer = $derived(normToClient(cursor.u, cursor.v, video, transform))
  // on a small screen the PC's pointer would be a few pixels: never less than 26
  const pointerScale = $derived(shape ? Math.max((video.width / (info?.srcW ?? 1920)) * transform.zoom, 26 / shape.h) : 1)

  // ---- layout: the picture fits the stage, clear of the notch; a zoomed view may use all of it
  function relayout() {
    const next = readLayout()
    if (next !== layout) { layout = next; releaseAll() } // the buttons and the touchpad go away from under the fingers: their pointerup never comes
    if (!stage) return
    const r = stage.getBoundingClientRect(), cs = getComputedStyle(stage)
    stageRect = { x: r.left, y: r.top, width: r.width, height: r.height }
    const l = parseFloat(cs.paddingLeft), tp = parseFloat(cs.paddingTop)
    const box = { x: r.left + l, y: r.top + tp, width: r.width - l - parseFloat(cs.paddingRight), height: r.height - tp - parseFloat(cs.paddingBottom) }
    video = computeContainedVideoRect(box, info?.srcW ?? 1920, info?.srcH ?? 1080)
    engine?.setLayout(video, stageRect, info?.srcW ?? 1920, info?.srcH ?? 1080)
  }
  function readVisible() {
    const v = visualViewport
    visible = v && coarse ? { h: Math.round(v.height), top: Math.round(v.offsetTop) } : null
    if (scrollY) scrollTo(0, 0)
    relayout()
    tick().then(relayout)
  }

  // ---- feedback
  let hudTimer = 0
  function show(text: string) { hud = text; clearTimeout(hudTimer); hudTimer = window.setTimeout(() => (hud = ''), 900) }
  let rippleId = 0
  function ripple(kind: string, x?: number, y?: number) {
    if (kind === 'drag-end' && settings.clickLock) { // a tap dropped it
      buttons[0] = false
      settings = { ...settings, clickLock: false }
      engine.updateSettings(settings)
    }
    if (x === undefined || y === undefined || !/tap|click/.test(kind)) return
    // on the touchpad the finger hides the ripple: it goes where the click lands
    const at = mode === 'mouse' ? pointer : { x, y }
    const id = ++rippleId
    ripples = [...ripples.slice(-3), { id, x: at.x - stageRect.x, y: at.y - stageRect.y, right: kind === 'right-click' }]
    setTimeout(() => { ripples = ripples.filter(r => r.id !== id) }, 420)
    if (padHint && mode === 'mouse') { padHint = false; localStorage.setItem('rd.padHint', '0') }
  }
  // landscape: the keys fade while the picture is being used, and come back at the first touch on them
  let idle = $state(false)
  let idleTimer = 0
  function wakeKeys() { idle = false; clearTimeout(idleTimer); idleTimer = window.setTimeout(() => (idle = true), 3500) }
  // a mouse: the bar comes down from its handle and leaves with the pointer
  let barOpen = $state(false)
  let barTimer = 0
  function openBar() { clearTimeout(barTimer); barOpen = true }
  function leaveBar() { clearTimeout(barTimer); barTimer = window.setTimeout(() => (barOpen = false), 500) }

  // ---- settings and modes
  function saveSettings(next: ControlSettings) {
    if (next.mode !== settings.mode) { releaseAll(); next = { ...next, clickLock: false } }
    settings = next
    localStorage.setItem(extra ? 'rd.control.extra' : 'rd.control', JSON.stringify(next))
    engine?.updateSettings(next)
    tick().then(relayout)
  }
  function releaseAll() {
    engine?.releaseAll()
    buttons = [false, false, false]
    if (settings.clickLock) { settings = { ...settings, clickLock: false }; engine?.updateSettings(settings) }
  }
  function toggleDrag() {
    const on = !settings.clickLock
    engine.setButton(0, on)
    buttons[0] = on
    settings = { ...settings, clickLock: on }
    engine.updateSettings(settings)
  }
  function changeTiles(ids: string[]) { tiles = { ...tiles, [mode]: ids }; saveTiles(mode, ids) }
  function resetTiles() {
    localStorage.removeItem(`rd.keys.${mode}`)
    tiles = { ...tiles, [mode]: loadTiles(mode) }
  }

  // ---- panels
  function open(which: typeof panel, e?: { currentTarget: EventTarget | null }) {
    const r = (e?.currentTarget as HTMLElement | undefined)?.getBoundingClientRect()
    origin = r ? { x: r.left + r.width / 2, y: r.top + r.height / 2 } : null
    if (which) closeKeyboard()
    editing = false
    panel = panel === which ? '' : which
    if (panel === 'windows') { wins = null; loadWins() }
    if (panel === 'settings') {
      get('/api/d/display').then(d => (display = d?.modes ? d : null)).catch(() => (display = null))
      get('/api/d/volume').then(v => (volume = typeof v?.level === 'number' ? v : null)).catch(() => (volume = null))
    }
  }
  const close = () => { panel = ''; editing = false }
  function openKeyboard() {
    if (keyboardOpen) return closeKeyboard()
    panel = ''
    keyboardOpen = true
    if (coarse) kbBar?.focus() // inside the tap, or iOS keeps its keyboard closed
  }
  function closeKeyboard() {
    if (!keyboardOpen) return
    keyboardOpen = false
    kbBar?.blur()
  }

  // hold a key of the strip to edit them all. Timed here: iOS sends no contextmenu for a button
  let holdTimer = 0
  function holdKey(e: PointerEvent) {
    const el = e.currentTarget as HTMLElement
    clearTimeout(holdTimer)
    holdTimer = window.setTimeout(() => { open('keys', { currentTarget: el }); editing = true; navigator.vibrate?.(12) }, 480)
  }
  const endHold = () => clearTimeout(holdTimer)

  // ---- what a key does
  const available = (tile: Tile) => tile.act === 'sas' ? caps.sas : tile.act === 'fullscreen' ? canFullscreen : tile.act !== 'drag' || mode === 'mouse'
  const active = (tile: Tile) => tile.act === 'drag' ? settings.clickLock : tile.act === 'right' ? armRight : tile.act === 'zoom' ? transform.zoom > 1 : tile.act === 'audio' ? audio : tile.act === 'dictate' ? heard !== null
    : tile.act === 'keyboard' ? keyboardOpen : !!tile.act?.startsWith('mod-') && modifiers[tile.act.slice(4) as ModifierId] !== 'off'
  let copyAt = -1e9
  function run(tile: Tile, e?: MouseEvent) {
    if (!live) return
    if (tile.keys) {
      if (tile.id === 'copy' || tile.id === 'cut') copyAt = performance.now()
      engine.combo(tile.keys)
      show(tile.label)
      return
    }
    switch (tile.act) {
      case 'paste': return void paste()
      case 'dictate': return dictate()
      case 'windows': return open('windows', e)
      case 'keyboard': return openKeyboard()
      case 'right':
        if (mode === 'mouse') { engine.tapButton(1); show(tile.label) }
        else { engine.setArmRight(!armRight); if (armRight) { close(); show(t('Tap where to right-click')) } }
        return
      case 'middle': engine.tapButton(2); return show(tile.label)
      case 'drag': return toggleDrag()
      case 'zoom': return engine.toggleZoom()
      case 'audio': return void toggleAudio()
      case 'release': releaseAll(); return show(t('Keys released'))
      case 'fullscreen': return fullscreen()
      case 'lock': return void attempt(() => post('/api/u/lock'), t('PC locked'))
      case 'sas': return sas()
      default: if (tile.act) engine.cycleModifier(tile.act.slice(4) as ModifierId)
    }
  }
  const sas = () => void attempt(() => post('/api/remote/sas'), t('Ctrl+Alt+Del sent'))

  // ---- clipboard
  async function paste() {
    let text: string | null = null
    try { text = await navigator.clipboard.readText() } catch { text = await askInput(t('Paste from phone'), t('Text to paste on the PC')) }
    if (!text) return
    session.paste(text, () => engine.combo(['ControlLeft', 'KeyV']))
    show(t('Pasted'))
  }
  async function copyHere() {
    try { await navigator.clipboard.writeText(pcClip); toast(t('Copied to this device'), 'ok') }
    catch { toast(t('The browser does not allow copying: press and hold the text to select it'), 'error'); return }
    pcClip = ''
  }
  // only after "Copy" pressed here does the text come by itself: on someone else's computer, what is copied on the PC must not land in its clipboard
  function onClip(text: string) {
    pcClip = text
    if (performance.now() - copyAt > 3000) return
    copyAt = -1e9
    navigator.clipboard?.writeText(text).then(() => { pcClip = ''; show(t('Copied to this device')) }, () => {}) // refused (iPhone): the button stays
  }

  // ---- dictation: what is said to this device is written on the PC
  let heard = $state<string | null>(null) // the sentence so far, null when not listening
  let stopListening: (drop?: boolean) => void = () => {}
  let cannotListen = !canListen()
  function dictate() {
    if (heard !== null) return stopListening()
    close()
    if (cannotListen) {
      if (!coarse) return toast(t('Dictation is not available in this browser'), 'warn')
      if (keyboardOpen) kbBar?.focus()
      else openKeyboard()
      return toast(t('Press the microphone of the phone keyboard and speak'))
    }
    heard = ''
    stopListening = listen({
      heard: text => { heard = text },
      write: text => { heard = ''; engine.sendTextInput(text) },
      ended: error => {
        heard = null
        if (error === 'not-allowed') toast(t('Microphone permission denied: allow it in the browser settings'), 'error')
        else if (error === 'no-speech') toast(t('Nothing heard'))
        else if (error && error !== 'aborted') {
          cannotListen = coarse // on a computer there is no other way: the next press tries again, the error may have been the network
          toast(coarse ? t('This browser cannot listen: press the microphone again to use the one of the phone keyboard') : t('Dictation is not available in this browser'), 'warn')
        }
      },
    })
  }

  // ---- windows open on the PC
  let wins = $state.raw<WinItem[] | null>(null)
  let winsFailed = $state(false)
  async function loadWins() {
    try { const w = await get<WinItem[]>('/api/u/windows'); wins = Array.isArray(w) ? w : []; winsFailed = false } catch { wins = []; winsFailed = true }
  }
  async function focusWin(w: WinItem) { close(); show(w.title); await attempt(() => post('/api/u/windows/focus', { handle: w.handle })) }
  async function showWin(w: WinItem, how: 'min' | 'max') {
    if (await attempt(() => post('/api/u/windows/show', { handle: w.handle, show: how })) !== undefined) show(how === 'min' ? t('Minimized') : t('Maximized'))
  }
  async function closeWin(w: WinItem) {
    // like the window's X: the app can still ask to save
    if (await attempt(() => post('/api/u/windows/close', { handle: w.handle })) === undefined) return
    show(t('Closed: {title}', { title: w.title }))
    setTimeout(loadWins, 600)
  }

  // ---- volume, and the monitor's resolution: applied for 15 s, kept only if confirmed (a mode the monitor can't show reverts by itself)
  let volume = $state.raw<VolumeInfo | null>(null)
  let volTimer = 0
  function setVolume(level: number, muted: boolean) {
    if (volume) volume = { ...volume, level, muted }
    clearTimeout(volTimer)
    volTimer = window.setTimeout(() => post('/api/d/volume', { level, muted }).catch(() => {}), 120)
  }
  let display = $state.raw<DisplayInfo | null>(null)
  let revertIn = $state(0)
  let revertTimer = 0
  async function setDisplay(m: DMode) {
    if (await attempt(() => post('/api/d/display', m)) === undefined) return
    if (display) display = { ...display, current: m }
    close()
    const until = Date.now() + 15000
    clearInterval(revertTimer)
    revertIn = 15
    revertTimer = window.setInterval(() => {
      revertIn = Math.max(0, Math.ceil((until - Date.now()) / 1000))
      if (!revertIn) { clearInterval(revertTimer); toast(t('Resolution reverted')) }
    }, 250)
  }
  async function keepDisplay(keep: boolean) {
    revertIn = 0
    clearInterval(revertTimer)
    await attempt(() => post(keep ? '/api/d/display/confirm' : '/api/d/display/revert'), keep ? t('Resolution saved') : t('Resolution reverted'))
  }

  // ---- session
  function setQuality(q: Quality) { quality = q; localStorage.setItem('rd.quality', q); session.setQuality(q) }
  function setLink(v: Transport) { link = v; session.setTransport(v) }
  function toggleStats() { showStats = !showStats; localStorage.setItem('rd.stats', showStats ? '1' : '0') }
  async function toggleAudio() {
    audio = !audio
    try { await session.setAudio(audio) } catch { audio = false; toast(t('Audio not available in this browser'), 'error') }
  }
  const routeLabel = (r: RouteInfo) => r.direct ? t('Direct · {endpoint}', { endpoint: r.endpoint === 'lan' ? 'LAN' : 'Internet' }) : r.path === 'peer-relay' ? t('Peer relay') : t('Relay {region}', { region: r.region ?? r.relay ?? '' })
  $effect(() => {
    if (!live || !showStats) return
    const load = () => get<{ client?: RouteInfo | null }>('/api/remote-access').then(r => (route = r.client ?? null)).catch(() => {})
    load()
    const timer = setInterval(load, 30000) // Tailscale may move from a relay to a direct path a few seconds in
    return () => clearInterval(timer)
  })
  // everything measured on this link, as JSON to paste: no IP addresses
  async function copyReport() {
    const r = { at: new Date().toISOString(), device: navigator.userAgent.match(/iPhone|iPad|Android|Windows|Macintosh|Linux/)?.[0] ?? '', link: session.summary(),
      path: route && { path: route.path, region: route.region, endpoint: route.endpoint }, stats, net, video: info && { w: info.w, h: info.h, encoder: info.encoder, hardware: info.hardware } }
    try { await navigator.clipboard.writeText(JSON.stringify(r, null, 1)); toast(t('Report copied'), 'ok') } catch { toast(t('Copy not available'), 'warn') }
  }
  const root = document.documentElement as HTMLElement & { webkitRequestFullscreen?: () => void }
  const canFullscreen = !!(root.requestFullscreen || root.webkitRequestFullscreen)
  // Keyboard Lock (Chrome/Edge, full screen only): Win, Alt+Tab and Esc go to the PC instead of this computer
  const kbLock = (navigator as Navigator & { keyboard?: { lock?: () => Promise<void>; unlock?: () => void } }).keyboard
  function fullscreen() {
    if (document.fullscreenElement) { kbLock?.unlock?.(); document.exitFullscreen() }
    else if (root.requestFullscreen) root.requestFullscreen().then(() => { if (!coarse) kbLock?.lock?.().catch(() => {}) }).catch(() => {})
    else root.webkitRequestFullscreen?.()
  }
  const exit = () => navigate(extra ? '/devices' : '/')

  // ---- this device as a second monitor: the sizes the PC's virtual screen offers, turned with the device
  const extraSizes: Record<number, number> = { 720: 1280, 900: 1600, 1080: 1920, 1440: 2560 }
  const sides: [Side, string][] = [['above', t('Above')], ['left', t('Left')], ['right', t('Right')], ['below', t('Below')]]
  let side = $state((localStorage.getItem('rd.place') ?? 'right') as Side)
  let extraSide = $state(+(localStorage.getItem('rd.extra') ?? '720') || 720)
  const extraSize = $derived(!extra ? null : layout === 'portrait' ? { w: extraSide, h: extraSizes[extraSide], side } : { w: extraSizes[extraSide], h: extraSide, side })
  $effect(() => { const s = extraSize; session?.setExtra(s) })
  function setSide(s: Side) { side = s; localStorage.setItem('rd.place', s); if (panel === 'place') close() }
  function setExtraSide(n: number) { extraSide = n; localStorage.setItem('rd.extra', String(n)) }

  // ---- pointer events
  /** A touch on the touchpad or the picture must not close the phone's keyboard. */
  function keepFocus(e: MouseEvent) { if (keyboardOpen && (e.target as HTMLElement).closest('.surface, .stage, .mbs')) e.preventDefault() }
  function down(e: PointerEvent, pad = false) {
    if (!live) return
    if (pad) padActive = true
    try { (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId) } catch { /* already lifted */ }
    engine.handlePointerDown(e, pad)
  }
  function up(e: PointerEvent, pad = false, canceled = false) {
    if (pad) padActive = false
    if (canceled) engine.handlePointerCancel(e, pad)
    else engine.handlePointerUp(e, pad)
  }
  /** On the picture and the touchpad. Without a click listener of its own on the element, the browser hands a touch near a button to that button.
   *  Svelte listens for plain onclick at the root, so it must be the capture one. */
  const ownTouches = () => {}
  function press(b: 0 | 1 | 2, on: boolean, e: PointerEvent) {
    if (on) (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId)
    if (buttons[b] === on || (b === 0 && settings.clickLock)) return
    buttons[b] = on
    engine.setButton(b, on)
  }

  // ---- real keyboard
  function onKey(e: KeyboardEvent, isDown: boolean) {
    // a release always goes through (false when its press was not sent): a panel opened meanwhile must not leave the key down on the PC
    if (!isDown && engine.key(e.code, false)) return e.preventDefault()
    if (!live || panel || dialog.password || dialog.confirm || dialog.input) return
    const el = e.target as HTMLElement, field = el.classList.contains('kb-bridge')
    if (!field && /^(INPUT|SELECT|TEXTAREA)$/.test(el.tagName)) return
    if (!e.code || e.isComposing || e.key === 'Unidentified' || e.key === 'Process') return
    const chord = e.ctrlKey || e.altKey || e.metaKey
    // the phone's keyboard types into the field: characters arrive there as text, only the special keys go as keys
    if (field && e.key.length === 1 && !chord) return
    if (field && !chord && !/^(Control|Shift|Alt|Meta)/.test(e.code)) {
      e.preventDefault()
      if (isDown) engine.sendSpecialKey(e.code)
      return
    }
    if (engine.key(e.code, isDown)) e.preventDefault()
  }

  onMount(() => {
    session = new RemoteSession(canvas, {
      state: (s, d) => {
        status = s; detail = d ?? ''; retries = session.attempt
        if (s !== 'live') { releaseAll(); closeKeyboard(); stopListening(true) }
        else tick().then(relayout)
      },
      net: n => { net = n },
      ping: ms => { ping = ms; engine.rtt = ms },
      clip: onClip,
      info: i => { info = i; tick().then(relayout) },
      cursorShape: (img, x, y) => {
        const c = document.createElement('canvas')
        c.width = img.width; c.height = img.height
        c.getContext('2d')!.drawImage(img, 0, 0)
        shape = { url: c.toDataURL(), x, y, w: img.width, h: img.height }
        img.close()
      },
      cursorPos: c => { if (c.visible) engine.hostCursor(c.x, c.y) }, // a hidden pointer's position is not valid (DXGI)
      cursorState: (u, v, shown) => { if (shown) engine.hostCursor(u, v) },
      caps: c => { caps = c; engine.setCapabilities(c) },
      stats: s => { stats = s; sum = session.summary() },
      error: m => toast(t(m), 'error'),
      switched: () => { if (latched.length || buttons.includes(true)) releaseAll() }, // or the page would go on showing them held
    }, quality)
    session.extra = extraSize
    engine = new RemoteControlEngine(
      { sendBinary: (reliable, data) => session.sendBinary(reliable, data), fastBufferedAmount: () => session.fastBufferedAmount() },
      {
        onFeedback: ripple,
        onTransformChange: v => { transform = v },
        onModifiersChange: m => { modifiers = m },
        onCursor: (u, v) => { cursor = { u, v } },
        onArmRight: on => { armRight = on },
      },
      settings,
    )
    readVisible()
    // measured while the page slides in, the picture is a few pixels away from where it stops, and every tap would land beside the finger
    for (const a of stage.closest('.view')?.getAnimations() ?? []) a.finished.then(relayout, () => {})
    session.connect()
    wakeKeys()

    const kd = (e: KeyboardEvent) => onKey(e, true), ku = (e: KeyboardEvent) => onKey(e, false)
    const wheel = (e: WheelEvent) => { e.preventDefault(); if (live) engine.handleWheel(e) }
    // out of sight a second screen is only in the way on the PC: it goes, and comes back with the page
    let hideTimer = 0
    const visibility = () => {
      clearTimeout(hideTimer)
      if (!document.hidden) return session.reconnectNow()
      releaseAll()
      stopListening(true)
      if (extra) hideTimer = window.setTimeout(() => session.suspend(), 5000)
    }
    const online = () => session.reconnectNow()
    const ro = new ResizeObserver(relayout)
    ro.observe(stage)
    addEventListener('keydown', kd)
    addEventListener('keyup', ku)
    addEventListener('blur', releaseAll)
    addEventListener('resize', readVisible)
    addEventListener('online', online)
    document.addEventListener('visibilitychange', visibility)
    visualViewport?.addEventListener('resize', readVisible)
    visualViewport?.addEventListener('scroll', readVisible)
    stage.addEventListener('wheel', wheel, { passive: false })
    return () => {
      ro.disconnect()
      removeEventListener('keydown', kd)
      removeEventListener('keyup', ku)
      removeEventListener('blur', releaseAll)
      removeEventListener('resize', readVisible)
      removeEventListener('online', online)
      document.removeEventListener('visibilitychange', visibility)
      visualViewport?.removeEventListener('resize', readVisible)
      visualViewport?.removeEventListener('scroll', readVisible)
      for (const x of [hudTimer, holdTimer, idleTimer, barTimer, hideTimer]) clearTimeout(x) // volTimer may still send the last level
      clearInterval(revertTimer)
      kbLock?.unlock?.() // Win and Esc belong to this device again
      stopListening(true)
      engine.dispose()
      session.close()
    }
  })

  const kickedText: Record<string, string> = {
    pause: t('PC Control Center is paused: the remote desktop was closed.'),
    pc: t('The session was closed by the PC.'),
  }
  const announce = $derived(hud || ({ closed: t('Connection lost. Reconnecting…'), kicked: t('Session closed'), unsupported: detail } as Record<string, string>)[status] || '')
</script>

{#snippet modes()}
  <div class="modes" role="group" aria-label={t('Control mode')} class:second={mode === 'touch'}>
    <button type="button" aria-pressed={mode === 'mouse'} onclick={() => saveSettings({ ...settings, mode: 'mouse' })}>Trackpad</button>
    <button type="button" aria-pressed={mode === 'touch'} onclick={() => saveSettings({ ...settings, mode: 'touch' })}>{t('Touch')}</button>
  </div>
{/snippet}
{#snippet statusPill()}
  <button type="button" class="status" aria-label={t('Connection statistics')} aria-pressed={showStats} onclick={toggleStats}>
    <span class="dot" class:ok={live} class:slow={live && ping > 300}></span>{live ? (ping > 0 ? `${ping} ms` : t('Live')) : status === 'connecting' ? t('Connecting…') : t('Offline')}
  </button>
{/snippet}
{#snippet ctl(icon: string, label: string, run: (e: MouseEvent) => void, on = false, main = false)}
  <button type="button" class="ctl" class:on class:main aria-label={label} onclick={run}><Icon name={icon} size={23} stroke={1.9} /><span>{label}</span></button>
{/snippet}
{#snippet mouseButton(b: 0 | 1 | 2, label: string)}
  <button type="button" class="mb" class:mid={b === 2} class:on={buttons[b]} aria-label={label}
    onpointerdown={e => press(b, true, e)} onpointerup={e => press(b, false, e)} onpointercancel={e => press(b, false, e)} oncontextmenu={e => e.preventDefault()}>{#if b !== 2}<Icon name={b ? 'rclick' : 'lclick'} size={24} />{/if}</button>
{/snippet}

<!-- svelte-ignore a11y_no_static_element_interactions -->
<div class="rc {layout}" onmousedown={keepFocus} class:mouse={mode === 'mouse'} class:kb={keyboardOpen} style:height={visible ? visible.h + 'px' : null} style:top={visible ? visible.top + 'px' : null} style:--ar={aspect}>
  {#if layout === 'wide'}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="top" class:open={barOpen || !live} onpointerenter={openBar} onpointerleave={leaveBar}>
      <div class="bar" role="toolbar" aria-label={t('Remote desktop')} inert={!barOpen && live}>
        <button type="button" class="ctl" aria-label={t('Exit')} onclick={exit}><Icon name="back" size={20} /><span>{t('Exit')}</span></button>
        {@render statusPill()}
        {@render ctl('window', t('Windows'), e => open('windows', e))}
        {@render ctl('keycap', t('Keys'), e => open('keys', e))}
        {@render ctl('paste', t('Paste from this device'), () => void paste())}
        {@render ctl(audio ? 'volume' : 'mute', t('PC audio'), () => void toggleAudio(), audio)}
        {#if canFullscreen}{@render ctl('fullscreen', t('Full screen'), fullscreen)}{/if}
        {@render ctl('settings', t('Options'), e => open('settings', e))}
      </div>
      <button type="button" class="handle" aria-label={t('Show the controls')} onclick={openBar}><span></span></button>
    </div>
  {:else}
    <header class="head" class:idle={layout === 'landscape' && idle && live}>
      <button type="button" class="exit" aria-label={t('Exit')} onclick={exit}><Icon name="back" size={18} stroke={2.4} /><span>{t('Exit')}</span></button>
      {@render statusPill()}
      {@render modes()}
    </header>
  {/if}

  <!-- svelte-ignore a11y_no_noninteractive_element_interactions -->
  <div class="stage" bind:this={stage} role="application" aria-label={t('PC screen')}
    style:cursor={!coarse && live ? (shape && shape.w <= 128 ? `url(${shape.url}) ${shape.x} ${shape.y}, default` : 'default') : null}
    onclickcapture={ownTouches} onpointerdown={e => down(e)} onpointermove={e => live && engine.handlePointerMove(e)} onpointerup={e => up(e)} onpointercancel={e => up(e, false, true)}
    oncontextmenu={e => e.preventDefault()} onauxclick={e => e.preventDefault()} onmouseup={e => e.button > 2 && e.preventDefault()}>
    <canvas bind:this={canvas} style="left:{video.x - stageRect.x}px;top:{video.y - stageRect.y}px;width:{video.width}px;height:{video.height}px;transform:translate3d({transform.panX}px,{transform.panY}px,0) scale({transform.zoom})"></canvas>

    {#if live && coarse && mode === 'mouse'}
      <div class="pointer" aria-hidden="true" style:transform="translate3d({pointer.x - stageRect.x}px,{pointer.y - stageRect.y}px,0)">
        {#if shape}<img src={shape.url} alt="" style="width:{shape.w * pointerScale}px;height:{shape.h * pointerScale}px;margin:{-shape.y * pointerScale}px 0 0 {-shape.x * pointerScale}px" />
        {:else}<svg width="26" height="26" viewBox="0 0 24 24"><path d="M1 1V19L6 14L9.5 21.5L12.5 20L9 13H15.5Z" fill="#fff" stroke="#0a0a0c" stroke-width="1.5" stroke-linejoin="round" /></svg>{/if}
      </div>
    {/if}
    {#each ripples as r (r.id)}<span class="ripple" class:right={r.right} style="left:{r.x}px;top:{r.y}px" aria-hidden="true"></span>{/each}
    {#if showStats && live && info}<StatsOverlay {stats} {info} {ping} {net} {route} {routeLabel} {sum} />{/if}
    {#if hud}<div class="hud" aria-hidden="true" out:leave>{hud}</div>{/if}
    <p class="sr" aria-live="polite">{announce}</p>

    {#if !live}
      <div class="overlay">
        {#if status === 'connecting' || status === 'closed'}<span class="spinner" aria-hidden="true"></span>{/if}
        {#if status === 'connecting'}<p>{retries ? t('Reconnecting to the PC… (attempt {n})', { n: retries + 1 }) : t('Connecting to the PC…')}</p>
        {:else if status === 'closed'}
          <p>{t('Connection lost. Reconnecting…')}</p>
          {#if retries > 1}<p class="faint">{t('Attempt {n}: check the phone’s network and that the PC is on.', { n: retries })}</p>{/if}
          <button type="button" onclick={() => session.reconnectNow()}>{t('Retry now')}</button>
        {:else if status === 'unsupported'}<p>{detail}</p>
        {:else}
          <p>{kickedText[detail] ?? t('The remote desktop was opened on another device.')}</p>
          <button type="button" class="primary" onclick={() => session.connect()}>{t('Resume here')}</button>
        {/if}
      </div>
    {/if}
  </div>

  <!-- short notices, over the picture but outside it: a tap on them is not a click on the PC -->
  {#if live && (heard !== null || pcClip || secure || latched.length || revertIn)}
    <div class="notices">
      {#if revertIn}
        <div class="notice" role="alertdialog" aria-label={t('Confirm resolution')}><span>{t('Keep this resolution? Reverting in {s} s', { s: revertIn })}</span>
          <button type="button" onclick={() => keepDisplay(false)}>{t('Revert')}</button><button type="button" class="strong" onclick={() => keepDisplay(true)}>{t('Keep')}</button></div>
      {/if}
      {#if secure}
        <div class="notice" role="status"><Icon name="lock" size={16} /><span>{t('Windows secure screen')}</span>{#if caps.sas}<button type="button" onclick={sas}>{t('Ctrl+Alt+Del')}</button>{/if}</div>
      {/if}
      {#if heard !== null}
        <div class="notice" role="status"><Icon name="mic" size={16} /><span class="clip">{heard.length > 40 ? '…' + heard.slice(-40) : heard || t('Speak…')}</span><button type="button" class="strong" onclick={() => stopListening()}>{t('Stop')}</button></div>
      {/if}
      {#if pcClip}
        <div class="notice" role="status"><span class="clip">{t('Copied on the PC: “{text}”', { text: pcClip.length > 40 ? pcClip.slice(0, 40) + '…' : pcClip })}</span>
          <button type="button" class="strong" onclick={copyHere}>{t('Copy here')}</button><button type="button" aria-label={t('Dismiss')} onclick={() => (pcClip = '')}><Icon name="close" size={16} /></button></div>
      {/if}
      {#if latched.length && !keyboardOpen}
        <div class="notice" role="status"><span>{t('Held: {keys}', { keys: latched.map(m => m[0].toUpperCase() + m.slice(1)).join(' + ') })}</span><button type="button" onclick={releaseAll}>{t('Release')}</button></div>
      {/if}
    </div>
  {/if}

  {#if layout === 'portrait' && mode === 'mouse'}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="pad" class:active={padActive}>
      <div class="surface" role="application" aria-label={t('Virtual trackpad')} onclickcapture={ownTouches} onpointerdown={e => down(e, true)} onpointermove={e => live && engine.handlePointerMove(e, true)}
        onpointerup={e => up(e, true)} onpointercancel={e => up(e, true, true)} oncontextmenu={e => e.preventDefault()}>
        {#if padHint}<p>{t('Move a finger · tap to click · two fingers to scroll')}</p>{/if}
      </div>
      {#if settings.showMouseDock}
        <div class="mbs" role="group" aria-label={t('Mouse buttons')}>{@render mouseButton(0, t('Left click'))}{@render mouseButton(2, t('Middle click'))}{@render mouseButton(1, t('Right click'))}</div>
      {/if}
    </div>
  {/if}

  {#if layout === 'portrait' && !keyboardOpen}
    <div class="strip" role="toolbar" aria-label={t('Your keys')} style:--face="50px" style:--lines="1">
      {#each strip as tile (tile.id)}
        <button type="button" aria-label={tile.label} aria-pressed={active(tile) || undefined} disabled={!available(tile)} onclick={e => { if (!panel) run(tile, e) }}
          onpointerdown={holdKey} onpointerup={endHold} onpointercancel={endHold} oncontextmenu={e => e.preventDefault()}><KeyTile {tile} active={active(tile)} /></button>
      {/each}
    </div>
    <nav class="dock" aria-label={t('Quick controls')}>
      {@render ctl('keyboard', t('Keyboard'), openKeyboard, false, true)}
      {@render ctl('window', t('Windows'), e => open('windows', e))}
      {@render ctl('keycap', t('Keys'), e => open('keys', e))}
      {@render ctl('settings', t('Options'), e => open('settings', e))}
    </nav>
  {:else if layout === 'landscape' && !keyboardOpen}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="corners" class:idle={idle && live} onpointerdowncapture={wakeKeys}>
      <div class="corner" role="group" aria-label={t('Mouse buttons')}>
        {#if mode === 'mouse'}
          {@render ctl('drag', t('Drag lock'), toggleDrag, settings.clickLock)}
          {#if settings.showMouseDock}{@render mouseButton(1, t('Right click'))}{@render mouseButton(0, t('Left click'))}{/if}
        {:else}
          {@render ctl('zoom', t('Zoom'), () => engine.toggleZoom(), transform.zoom > 1)}
          {@render ctl('rclick', t('Right click'), () => run(tileOf('right')!), armRight, true)}
        {/if}
      </div>
      <nav class="corner" aria-label={t('Quick controls')}>
        {@render ctl('settings', t('Options'), e => open('settings', e))}
        {@render ctl('keycap', t('Keys'), e => open('keys', e))}
        {@render ctl('window', t('Windows'), e => open('windows', e))}
        {@render ctl('keyboard', t('Keyboard'), openKeyboard, false, true)}
      </nav>
    </div>
  {/if}

  <KeyboardBar bind:this={kbBar} open={keyboardOpen} oneRow={layout !== 'portrait'} {modifiers} listening={heard !== null} onDictate={dictate} onClose={closeKeyboard} onCycleMod={id => engine.cycleModifier(id)}
    onKey={code => engine.sendSpecialKey(code)} onText={text => engine.sendTextInput(text)} onPaste={() => void paste()} />

  {#if panel === 'keys'}
    <Panel title={t('Your keys')} {layout} {origin} onClose={close}>
      {#snippet actions()}
        {#if editing}<button type="button" class="link" onclick={resetTiles}>{t('Restore')}</button>{:else}<button type="button" class="link" onclick={() => (editing = true)}>{t('Edit')}</button>{/if}
      {/snippet}
      <KeyGrid ids={tiles[mode]} bind:editing {active} {available} onRun={run} onChange={changeTiles} />
    </Panel>
  {:else if panel === 'windows'}
    <Panel title={t('Open windows on the PC')} {layout} {origin} onClose={close}>
      <WindowsMenu {wins} failed={winsFailed} onfocus={focusWin} onshow={showWin} onclose={closeWin} onaction={(...codes) => { close(); engine.combo(codes) }} />
    </Panel>
  {:else if panel === 'settings'}
    <Panel title={t('Remote desktop options')} {layout} {origin} onClose={close}>
      <SettingsSheet {settings} {caps} {quality} {link} linkInUse={live ? (sum?.transport === 'WebRTC (UDP)' ? 'WebRTC' : 'WebSocket') : ''} {info} {volume} {display} {audio} stats={showStats} {coarse}
        extra={extra ? { sizes: extraSizes, size: extraSide, onSize: setExtraSide, sides, side, onSide: setSide } : null}
        onSettings={saveSettings} onQuality={setQuality} onLink={setLink} onMonitor={i => session.setMonitor(i)} onVolume={setVolume} onDisplay={setDisplay} onAudio={() => void toggleAudio()} onStats={toggleStats}
        onReport={copyReport} onRelease={() => { releaseAll(); close(); show(t('Keys released')) }} onWebcam={() => navigate('/desktop/webcam')} />
    </Panel>
  {:else if panel === 'place'}
    <Panel title={t('Where is this screen?')} {layout} {origin} onClose={close}>
      <p class="faint">{t('Tap the side of the PC monitor where you keep it: the mouse will cross from there. Change it in the settings.')}</p>
      <PlacePicker {sides} {side} onset={setSide} />
    </Panel>
  {/if}
</div>

<style>
  .rc {
    --glass: rgba(34, 37, 48, 0.62);
    --rim: inset 0 0 0 1px rgba(255, 255, 255, 0.13), inset 0 1px 0 rgba(255, 255, 255, 0.28);
    /* always dark: the icon tiles keep the hues of the dark theme */
    --c-desk: #7d7aff; --c-files: #40c8e0; --c-ai: #bf5af2; --c-apps: #ff9f0a; --c-bell: #ff453a;
    position: fixed;
    inset: 0;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    color: #fff;
    background: radial-gradient(120% 60% at 50% 0%, #27304a 0%, #12141d 55%, #0a0b10 100%);
    touch-action: none;
    overscroll-behavior: none;
    user-select: none;
    -webkit-user-select: none;
    -webkit-touch-callout: none;
  }

  /* ---- controls shared by every layout */
  .ctl { flex: none; min-width: 48px; min-height: 48px; padding: 4px 8px; flex-direction: column; gap: 2px; border-radius: 18px; background: transparent; box-shadow: none; color: #fff; font-size: 11px; font-weight: 600; transition: transform 380ms var(--spring), background-color 180ms ease; }
  .ctl:hover:not(:disabled) { background: rgba(255, 255, 255, 0.1); }
  .ctl:active:not(:disabled), .mb:active:not(:disabled) { transform: scale(0.9); background: rgba(255, 255, 255, 0.26); transition: transform 60ms ease-out; }
  .ctl.main { background: rgba(255, 255, 255, 0.2); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.3); }
  .ctl.on { background: #0a84ff; }
  .status { flex: none; min-height: 36px; padding: 4px 12px; background: rgba(255, 255, 255, 0.1); box-shadow: none; color: #fff; font-size: 13px; font-variant-numeric: tabular-nums; }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: #ff9f0a; }
  .dot.ok { background: #30d158; }
  .dot.slow { background: #ff453a; }
  .modes { flex: none; position: relative; display: grid; grid-template-columns: 1fr 1fr; padding: 3px; border-radius: 99px; background: rgba(0, 0, 0, 0.34); }
  .modes::before { content: ''; position: absolute; inset: 3px 50% 3px 3px; border-radius: 99px; background: rgba(255, 255, 255, 0.94); transition: transform 360ms var(--spring); }
  .modes.second::before { transform: translateX(100%); }
  .modes button { position: relative; min-height: 38px; padding: 4px 12px; background: none; box-shadow: none; color: rgba(255, 255, 255, 0.78); font-size: 13px; }
  .modes button[aria-pressed='true'] { color: #111; }

  /* ---- the PC's screen */
  .stage { position: relative; flex: 1 1 0; min-height: 0; overflow: hidden; background: #000; touch-action: none; }
  canvas { position: absolute; transform-origin: 0 0; will-change: transform; }
  .pointer { position: absolute; left: 0; top: 0; pointer-events: none; will-change: transform; filter: drop-shadow(0 1px 3px rgba(0, 0, 0, 0.6)); }
  .pointer img, .pointer svg { display: block; max-width: none; }
  .ripple { position: absolute; width: 44px; height: 44px; margin: -22px 0 0 -22px; border-radius: 50%; border: 2px solid #fff; background: rgba(255, 255, 255, 0.22); pointer-events: none; animation: ripple 400ms var(--ease-out) forwards; }
  .ripple.right { border-color: #5eaeff; background: rgba(10, 132, 255, 0.3); }
  .hud { position: absolute; left: 50%; top: 50%; translate: -50% -50%; max-width: 80%; padding: 10px 18px; border-radius: 16px; background: rgba(20, 22, 30, 0.72); -webkit-backdrop-filter: blur(20px); backdrop-filter: blur(20px); font-size: 15px; font-weight: 600; pointer-events: none; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; animation: pop 260ms var(--spring); }
  .overlay { position: absolute; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 10px; padding: 16px; text-align: center; background: rgba(10, 11, 16, 0.72); }
  .overlay p { margin: 0; max-width: 420px; }
  .faint { margin: 0; font-size: 13px; color: rgba(255, 255, 255, 0.68); }
  .spinner { width: 26px; height: 26px; border-radius: 50%; border: 2.5px solid rgba(255, 255, 255, 0.22); border-top-color: #fff; animation: spin 0.75s linear infinite; }

  .notices { position: absolute; z-index: 30; left: 0; right: 0; top: calc(64px + var(--safe-t)); display: grid; grid-template-columns: minmax(0, 1fr); justify-items: center; gap: 6px; padding: 0 12px; pointer-events: none; }
  .notice { pointer-events: auto; display: flex; align-items: center; gap: 8px; max-width: 100%; padding: 5px 6px 5px 14px; border-radius: 24px; background: rgba(28, 30, 40, 0.86); -webkit-backdrop-filter: blur(24px); backdrop-filter: blur(24px); box-shadow: var(--rim), 0 8px 24px rgba(0, 0, 0, 0.35); font-size: 13px; animation: drop 320ms var(--ease-drawer); }
  .notice button { flex: none; min-height: 36px; min-width: 36px; padding: 4px 12px; background: rgba(255, 255, 255, 0.14); box-shadow: none; color: #fff; font-size: 13px; }
  .notice .strong { background: #0a84ff; }
  .clip { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .link { min-height: 36px; padding: 6px 12px; background: rgba(255, 255, 255, 0.12); box-shadow: none; color: #fff; font-size: 14px; }

  /* ---- portrait: like a laptop, the screen above and the touchpad below */
  .head { flex: none; z-index: 20; display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: calc(6px + var(--safe-t)) 12px 6px; }
  .exit { min-height: 40px; padding: 4px 14px 4px 8px; background: rgba(255, 255, 255, 0.12); box-shadow: var(--rim); color: #fff; font-size: 14px; gap: 3px; }
  @media (max-width: 370px) { .exit span { display: none; } .exit { padding: 4px 11px; } .modes button { padding: 4px 9px; } }
  .portrait.mouse .stage { flex: 0 0 auto; height: min(calc(100vw / var(--ar)), 46%); }
  .portrait.mouse.kb .stage { flex: 0 1 auto; }
  .pad { flex: 1 1 0; min-height: 0; margin: 10px 12px 0; display: flex; flex-direction: column; overflow: hidden; border-radius: 28px; background: linear-gradient(180deg, rgba(255, 255, 255, 0.13), rgba(255, 255, 255, 0.05)); box-shadow: var(--rim); transition: box-shadow 200ms ease; }
  .pad.active { box-shadow: inset 0 0 0 1px rgba(120, 185, 255, 0.55), inset 0 1px 0 rgba(255, 255, 255, 0.35), 0 0 34px -8px rgba(10, 132, 255, 0.5); }
  .surface { flex: 1; min-height: 0; display: grid; place-items: center; touch-action: none; }
  .surface p { margin: 0; padding: 0 20px; text-align: center; font-size: 13px; color: rgba(255, 255, 255, 0.55); pointer-events: none; }
  .mbs { flex: none; display: flex; border-top: 1px solid rgba(255, 255, 255, 0.12); }
  .kb .mbs { display: none; }
  .mb { flex: 1; min-height: 52px; min-width: 0; border-radius: 0; color: rgba(255, 255, 255, 0.88); background: transparent; box-shadow: none; touch-action: none; transition: background-color 180ms ease; }
  .mb:active:not(:disabled) { transform: none; }
  .mb.mid { flex: 0 0 64px; border-inline: 1px solid rgba(255, 255, 255, 0.12); }
  .mb.mid::after { content: ''; width: 4px; height: 16px; border-radius: 4px; background: rgba(255, 255, 255, 0.5); }
  .mb.on { background: rgba(10, 132, 255, 0.75); color: #fff; }
  .strip { flex: none; display: flex; gap: 4px; margin-top: 10px; padding: 2px 10px; overflow-x: auto; touch-action: pan-x; overscroll-behavior-x: contain; scrollbar-width: none; }
  .strip::-webkit-scrollbar { display: none; }
  .strip button { flex: 0 0 68px; min-width: 0; display: grid; justify-items: center; gap: 4px; padding: 3px 0; background: none; box-shadow: none; color: #fff; border-radius: 16px; touch-action: pan-x; transition: transform 380ms var(--spring); }
  .strip button:first-child { margin-left: auto; }
  .strip button:last-child { margin-right: auto; }
  .strip button:active:not(:disabled) { transform: scale(0.86); transition: transform 60ms ease-out; }
  .dock { flex: none; display: grid; grid-template-columns: 1.5fr repeat(3, 1fr); gap: 4px; width: calc(100% - 24px); max-width: 560px; margin: 8px auto max(10px, var(--safe-b)); padding: 5px; border-radius: 26px; background: var(--glass); box-shadow: var(--rim), 0 10px 28px rgba(0, 0, 0, 0.35); }

  /* ---- landscape: two columns of keys under the thumbs and the picture between them, so its edges can be touched too; zoomed, it goes under them */
  .landscape { --col: 62px; }
  .landscape .stage { padding: calc(max(8px, var(--safe-t)) + 46px) calc(max(12px, var(--safe-r)) + var(--col) + 8px) 0 calc(max(12px, var(--safe-l)) + var(--col) + 8px); }
  .landscape.kb .stage { padding: 0 var(--safe-r) 0 var(--safe-l); }
  .landscape .head { position: absolute; left: 0; right: 0; top: 0; padding: max(8px, var(--safe-t)) max(12px, var(--safe-r)) 0 max(12px, var(--safe-l)); pointer-events: none; }
  .landscape .head > :global(*) { pointer-events: auto; }
  .landscape .modes { margin-left: auto; }
  .landscape .exit, .landscape .status, .landscape .modes { background-color: rgba(28, 30, 40, 0.8); }
  .head, .corners { transition: opacity 400ms ease; }
  .head.idle, .corners.idle { opacity: 0.6; }
  .corners { position: absolute; z-index: 20; left: 0; right: 0; bottom: 0; display: flex; justify-content: space-between; align-items: flex-end; gap: 12px; padding: 0 max(12px, var(--safe-r)) max(10px, var(--safe-b)) max(12px, var(--safe-l)); pointer-events: none; }
  .corner { pointer-events: auto; display: flex; flex-direction: column; gap: 3px; padding: 4px; border-radius: 24px; background: rgba(28, 30, 40, 0.8); -webkit-backdrop-filter: blur(24px) saturate(180%); backdrop-filter: blur(24px) saturate(180%); box-shadow: var(--rim), 0 8px 24px rgba(0, 0, 0, 0.35); }
  .corner .ctl span { display: none; }
  .corner .ctl { min-width: 54px; }
  .corner .ctl.main { min-height: 58px; }
  .corner .mb { flex: none; width: 54px; min-height: 54px; border-radius: 18px; color: #fff; background: rgba(255, 255, 255, 0.12); }
  .corner .mb:last-child { min-height: 66px; background: rgba(255, 255, 255, 0.24); }
  .corner .mb.on { background: #0a84ff; }
  @media (max-height: 340px) { .corner .ctl { min-height: 42px; } .corner .ctl.main { min-height: 48px; } .corner .mb, .corner .mb:last-child { min-height: 46px; } }
  /* a tablet has room for the names */
  @media (min-height: 600px) and (min-width: 900px) { .landscape { --col: 82px; } .corner .ctl { min-width: 74px; min-height: 58px; } .corner .ctl span { display: block; } .corner .mb { width: 74px; min-height: 66px; } }

  /* ---- a mouse: the bar hides behind its handle */
  .top { position: absolute; z-index: 20; top: 0; left: 50%; translate: -50% 0; display: grid; justify-items: center; pointer-events: none; }
  .bar { display: flex; align-items: center; gap: 2px; padding: 5px; margin-top: 8px; border-radius: 26px; background: var(--glass); -webkit-backdrop-filter: blur(24px) saturate(180%); backdrop-filter: blur(24px) saturate(180%); box-shadow: var(--rim), 0 10px 30px rgba(0, 0, 0, 0.4); transform: translateY(calc(-100% - 12px)); transition: transform 320ms var(--ease-drawer); }
  .top.open .bar { transform: none; pointer-events: auto; }
  .handle { position: absolute; top: 0; width: 88px; min-height: 14px; height: 14px; padding: 0; border-radius: 0 0 12px 12px; background: rgba(28, 30, 40, 0.6); box-shadow: none; pointer-events: auto; transition: opacity 160ms ease; }
  .handle span { width: 34px; height: 4px; border-radius: 4px; background: rgba(255, 255, 255, 0.65); }
  .top.open .handle { opacity: 0; pointer-events: none; }
  .wide .notices { top: 74px; }

  @keyframes ripple { from { transform: scale(0.35); opacity: 1; } to { transform: scale(1.3); opacity: 0; } }
  @keyframes pop { from { opacity: 0; transform: scale(0.8); } }
  @keyframes drop { from { opacity: 0; transform: translateY(-14px); } }
  @keyframes spin { to { transform: rotate(360deg); } }
  @media (prefers-reduced-transparency: reduce) { .dock, .corner, .bar { background: #1c1e28; } }
</style>
