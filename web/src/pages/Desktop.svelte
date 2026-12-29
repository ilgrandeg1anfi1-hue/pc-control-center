<script lang="ts">
  import { onMount, tick } from 'svelte'
  import { get, post } from '../lib/api'
  import { askInput, attempt, dialog, toast } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import { dec, t, tc } from '../lib/i18n'
  import { leave, Mover, seg } from '../lib/motion'
  import { phone, speakerOff } from '../lib/phone.svelte'
  import { RemoteSession, type Info, type Net, type Quality, type Side, type State, type Summary } from '../lib/remote'
  import { back, fmt, navigate } from '../lib/state.svelte'
  import { RemoteControlEngine } from '../lib/remote-control/controller'
  import { canListen, listen } from '../lib/remote-control/dictation'
  import { downloadUrl, filesOfPc, filesToPc, openLink, savePicture, pick, sending, type PcFile } from '../lib/remote-control/exchange.svelte'
  import { loadTiles, saveTiles, tileOf, type Tile } from '../lib/remote-control/shortcuts'
  import { DEFAULT_SETTINGS, type Aim, type Arm, type ControlSettings, type HostCapabilities, type ModifierId, type ModifierState, type Rect, type ViewportTransform } from '../lib/remote-control/types'
  import { computeContainedVideoRect, normToClient } from '../lib/remote-control/viewport'
  import KeyboardBar from '../lib/remote-control/ui/KeyboardBar.svelte'
  import KeyGrid from '../lib/remote-control/ui/KeyGrid.svelte'
  import Loupe from '../lib/remote-control/ui/Loupe.svelte'
  import Panel from '../lib/Panel.svelte'
  import RoomLight from '../lib/RoomLight.svelte'
  import { ambient } from '../lib/ambient.svelte'
  import PlacePicker from '../lib/remote-control/ui/PlacePicker.svelte'
  import SettingsSheet, { type DisplayInfo, type DMode, type VolumeInfo } from '../lib/remote-control/ui/SettingsSheet.svelte'
  import StatsOverlay, { type RouteInfo } from '../lib/remote-control/ui/StatsOverlay.svelte'
  import WindowsMenu, { type WinItem } from '../lib/remote-control/ui/WindowsMenu.svelte'

  // extra: this device is a second monitor of the PC, not a view of the first
  let { extra = false }: { extra?: boolean } = $props()

  const coarse = matchMedia('(pointer: coarse)').matches
  // a finger: the PC above and the touchpad below, or, turned, the PC as high as the screen with the keys at its sides. A mouse: nothing but the picture and a bar that hides
  const readLayout = () => !coarse ? 'wide' : innerHeight > innerWidth ? 'portrait' : 'landscape'
  let layout = $state<'wide' | 'portrait' | 'landscape'>(readLayout())

  // a second screen is touched where the finger is: as a trackpad, a tap would click wherever the pointer was, often on the main monitor
  function loadSettings(): ControlSettings {
    const own: Partial<ControlSettings> = extra ? { mode: 'touch' } : {}
    const read = (key: string) => JSON.parse(localStorage.getItem(key) ?? '{}')
    try { return { ...DEFAULT_SETTINGS, ...read('rd.control'), ...own, ...(extra ? read('rd.control.extra') : {}), clickLock: false } } catch { return { ...DEFAULT_SETTINGS, ...own } }
  }
  // the screen is seen elsewhere (the PC itself, a tablet that is a second screen): this device is its trackpad and keyboard, and nothing is captured for it
  // svelte-ignore state_referenced_locally
  let padOnly = $state(coarse && !extra && localStorage.getItem('rd.padOnly') === '1')
  // svelte-ignore state_referenced_locally
  let settings = $state.raw<ControlSettings>(padOnly ? { ...loadSettings(), mode: 'mouse' } : loadSettings())
  let caps = $state.raw<HostCapabilities>({ binaryInput: true, nativeTouch: false, sas: false })
  let modifiers = $state.raw<Record<ModifierId, ModifierState>>({ ctrl: 'off', shift: 'off', alt: 'off', win: 'off' })
  let transform = $state.raw<ViewportTransform>({ zoom: 1, panX: 0, panY: 0 })
  let settling = $state(false) // the view goes to its place by itself
  let tiles = $state.raw(loadTiles())

  let status = $state<State>('connecting')
  let detail = $state('')
  let retries = $state(0)
  let ping = $state(0)
  let info = $state.raw<Info | null>(null)
  let net = $state.raw<Net>({ rtt: 0, kbps: 0, cap: 0, enc: 0, held: 0, page: 0 })
  let stats = $state.raw({ fps: 0, kbps: 0, dec: 0, codec: '' })
  let sum = $state.raw<Summary | null>(null)
  let route = $state.raw<RouteInfo | null>(null)
  let showStats = $state(localStorage.getItem('rd.stats') === '1')
  let quality = $state<Quality>((localStorage.getItem('rd.quality') as Quality) || 'medium')
  let withPicture = $state(false) // the sound that comes with the picture, and ends with this page
  // the speaker in Devices is the same sound: it shows as on here too, and the two never play one over the other
  const speaker = $derived(phone.speaker.state !== 'off' && phone.speaker.state !== 'error')
  const audio = $derived(withPicture || speaker)
  let pcClip = $state('') // text the PC just copied, offered to this device

  // svelte-ignore state_referenced_locally
  let panel = $state<'' | 'actions' | 'windows' | 'settings' | 'place' | 'files'>(extra && !localStorage.getItem('rd.place') ? 'place' : '')
  let origin = $state.raw<{ x: number; y: number } | null>(null)
  let editing = $state(false)
  let keyboardOpen = $state(false)
  let padActive = $state(false)
  let padHint = $state(localStorage.getItem('rd.padHint') !== '0')
  let aimHint = $state(localStorage.getItem('rd.aimHint') !== '0')
  let buttons = $state([false, false, false])
  let arm = $state<Arm>(null)
  let aim = $state<Aim>(null)
  let finger = $state.raw({ x: 0, y: 0 })
  let hud = $state('')
  let ripples = $state.raw<{ id: number; x: number; y: number; right: boolean }[]>([])
  let cursor = $state.raw({ u: 0.5, v: 0.5 })
  let shape = $state.raw<{ url: string; x: number; y: number; w: number; h: number } | null>(null)

  let stage: HTMLDivElement
  let pad = $state<HTMLElement>()
  let light = $state<HTMLElement>() // under the finger on the touchpad
  let canvas = $state() as HTMLCanvasElement
  let kbBar = $state<ReturnType<typeof KeyboardBar>>()
  let stageRect = $state.raw<Rect>({ x: 0, y: 0, width: 1, height: 1 })
  let video = $state.raw<Rect>({ x: 0, y: 0, width: 1, height: 1 })
  let visible = $state.raw<{ h: number; top: number } | null>(null) // what the phone's keyboard leaves of the page
  let session: RemoteSession
  let engine: RemoteControlEngine

  const live = $derived(status === 'live')
  const mode = $derived(settings.mode)
  const drop = $derived(mode === 'touch' ? 'pick' : 'press') // on the keys of the mouse: with direct touch one of the four is always chosen, and the drop of glass lies on it
  const bare = $derived(padOnly && live) // while it connects, or cannot, the messages need the picture's place
  const aspect = $derived(info ? info.srcW / info.srcH : 16 / 9)
  const secure = $derived(!!info && info.desktop.toLowerCase() !== 'default')
  const latched = $derived((['ctrl', 'alt', 'shift', 'win'] as const).filter(m => modifiers[m] !== 'off'))
  const pointer = $derived(normToClient(cursor.u, cursor.v, video, transform))
  // the picture's size on the page is that of all its pixels, and the scale does the rest: Safari draws a canvas at that size and then enlarges it, which on a strip was a blur
  const full = $derived((info?.w ?? 1920) / devicePixelRatio)
  const fit = $derived((video.height * aspect) / full) // from the height: with no picture that is what goes to nothing
  const shown = $derived((video.width / (info?.srcW ?? 1920)) * transform.zoom) // page pixels for one of the PC
  // here and not in the markup: the loupe still draws while it leaves, when what is written there has already stopped
  const loupeWidth = $derived(info?.srcW ?? 1920), loupeScale = $derived(Math.max(1, 2 * shown))
  // on a small screen the PC's pointer would be a few pixels: never less than 26
  const pointerScale = $derived(shape ? Math.max(shown, 26 / shape.h) : 1)

  // ---- layout: the picture fits the stage, clear of the notch; a zoomed view may use all of it
  function relayout() {
    const next = readLayout()
    if (next !== layout) { layout = next; releaseAll() } // the buttons and the touchpad go away from under the fingers: their pointerup never comes
    if (!stage) return
    const r = stage.getBoundingClientRect(), cs = getComputedStyle(stage)
    r.y -= glide?.x ?? 0 // on its way to its place: what counts is where it stops
    stageRect = { x: r.left, y: r.top, width: r.width, height: r.height }
    const l = parseFloat(cs.paddingLeft), tp = parseFloat(cs.paddingTop)
    const box = { x: r.left + l, y: r.top + tp, width: r.width - l - parseFloat(cs.paddingRight), height: r.height - tp - parseFloat(cs.paddingBottom) }
    video = computeContainedVideoRect(box, info?.srcW ?? 1920, info?.srcH ?? 1080)
    engine?.setLayout(video, stageRect, info?.srcW ?? 1920, info?.srcH ?? 1080)
    // upright, another mode or the keyboard give the picture another place: it goes there, from where it is seen now
    const y = live && !padOnly && layout === 'portrait' ? stage.parentElement!.offsetTop + video.y - stageRect.y : null
    if (y !== null && place !== null && Math.abs(y - place) > 8) {
      glide ??= new Mover(0, [[stage, y => ({ translate: `0 ${y.toFixed(1)}px` })]])
      glide.to(0, { from: place - y + glide.x, damping: 0.86, response: 0.4 }).then(landed => { if (landed) glide?.clear() })
    }
    place = y
  }
  let glide: Mover | null = null
  let place: number | null = null // the picture's, from the top of the page
  function readVisible() {
    const v = visualViewport
    // never past the bottom of the page: with its keyboard gone an iPhone can go on saying the view is moved, and the bar below would be cut
    const room = v ? Math.max(0, document.documentElement.clientHeight - v.height) : 0
    visible = v && coarse ? { h: Math.round(v.height), top: Math.round(Math.min(v.offsetTop, room)) } : null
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
  let settleTimer = 0
  function setView(v: ViewportTransform, settle: boolean) {
    clearTimeout(settleTimer)
    settling = settle
    if (settle) settleTimer = window.setTimeout(() => (settling = false), 380)
    transform = v
  }
  // a mouse: the bar comes down from its handle and leaves with the pointer
  let barOpen = $state(false)
  let barTimer = 0
  function openBar() { clearTimeout(barTimer); barOpen = true }
  function leaveBar() { clearTimeout(barTimer); barTimer = window.setTimeout(() => (barOpen = false), 500) }

  // ---- settings and modes
  function saveSettings(next: ControlSettings) {
    if (next.mode !== settings.mode) {
      releaseAll()
      next = { ...next, clickLock: false }
      if (pad) for (const [k, px] of [['--t', pad.offsetTop], ['--h', pad.offsetHeight]] as const) pad.style.setProperty(k, `${px}px`) // where it leaves from
    }
    settings = next
    localStorage.setItem(extra ? 'rd.control.extra' : 'rd.control', JSON.stringify(next))
    engine?.updateSettings(next)
    tick().then(relayout)
  }
  function setPadOnly(on: boolean) {
    padOnly = on
    localStorage.setItem('rd.padOnly', on ? '1' : '0')
    releaseAll()
    if (on) { engine.resetZoom(); saveSettings({ ...settings, mode: 'mouse' }) }
    engine.blind = on
    session.setPicture(!on)
    close()
    tick().then(relayout)
  }
  function releaseAll() {
    engine?.releaseAll()
    buttons = [false, false, false]
    if (settings.clickLock) { settings = { ...settings, clickLock: false }; engine?.updateSettings(settings) }
  }
  function toggleDrag() {
    const on = !settings.clickLock
    if (buttons[0] !== on) engine.setButton(0, on) // Left may be held already with the other hand
    buttons[0] = on
    settings = { ...settings, clickLock: on }
    engine.updateSettings(settings)
  }
  /** The four keys of the mouse. With the trackpad they are its buttons; with direct touch they choose what the next touch does. */
  function choose(next: Arm) {
    engine.setArm(arm === next ? null : next)
    if (arm) show(arm === 'right' ? t('Tap where to right-click') : arm === 'middle' ? t('Tap where to click the wheel') : t('Touch what to drag and move it'))
  }
  function changeTiles(ids: string[]) { tiles = ids; saveTiles(ids) }
  function resetTiles() {
    localStorage.removeItem('rd.keys')
    localStorage.removeItem('rd.keys.mouse')
    tiles = loadTiles()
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
      const was = [display, volume] // changed here while the answer was on its way: what was chosen stays
      get('/api/d/display').catch(() => null).then(d => { if (display === was[0]) display = d?.modes ? d : null })
      get('/api/d/volume').catch(() => null).then(v => { if (volume === was[1]) volume = typeof v?.level === 'number' ? v : null })
    }
  }
  const close = () => { panel = ''; editing = false }
  function openKeyboard() {
    if (keyboardOpen) return closeKeyboard()
    // the keys of the mouse go away from under the other hand: their pointerup never comes
    for (const b of [0, 1, 2] as const) if (buttons[b] && !(b === 0 && settings.clickLock)) { buttons[b] = false; engine.setButton(b, false) }
    panel = ''
    keyboardOpen = true
    if (coarse) kbBar?.focus() // inside the tap, or iOS keeps its keyboard closed
  }
  function closeKeyboard() {
    if (!keyboardOpen) return
    keyboardOpen = false
    kbBar?.blur()
  }

  // on its side the phone's keyboard leaves the picture a strip: the view comes close to what is being written
  const strip = $derived(live && coarse && keyboardOpen && layout === 'landscape' && !padOnly)
  $effect(() => {
    if (!strip) return
    engine.setWriting(true); session.send({ t: 'typing', on: true })
    return () => { engine.setWriting(false); session.send({ t: 'typing', on: false }) }
  })

  // ---- what a key does
  const available = (tile: Tile) => tile.act === 'sas' ? caps.sas : tile.act !== 'zoom' || !padOnly
  const active = (tile: Tile) => tile.act === 'zoom' ? transform.zoom > 1 : !!tile.act?.startsWith('mod-') && modifiers[tile.act.slice(4) as ModifierId] !== 'off'
  let copyAt = -1e9
  function run(tile: Tile) {
    if (!live) return
    if (!tile.act?.startsWith('mod-')) close() // what it did is seen on the PC's screen
    if (tile.keys) {
      if (tile.id === 'copy' || tile.id === 'cut') copyAt = performance.now()
      engine.combo(tile.keys)
      if (tile.next) void follow(tile.next)
      show(tile.label)
      return
    }
    switch (tile.act) {
      case 'zoom': return engine.toggleZoom()
      case 'release': releaseAll(); return show(t('Keys released'))
      case 'lock': return void attempt(() => post('/api/u/lock'), t('PC locked'))
      case 'sas': return sas()
      default: if (tile.act) engine.cycleModifier(tile.act.slice(4) as ModifierId)
    }
  }
  /** The rest of a sequence. Between two combinations the PC has the time to open what the first one asked for. */
  async function follow(steps: string[][]) {
    for (const keys of steps) {
      await new Promise(r => setTimeout(r, 250))
      if (!live) return
      engine.combo(keys)
    }
  }
  const runId = (id: string) => run(tileOf(id)!)
  const sas = () => void attempt(() => post('/api/remote/sas'), t('Ctrl+Alt+Del sent'))

  // ---- clipboard
  const MAX_CLIP = 100_000 // ClipboardSync.MaxChars: the PC cuts the rest
  /** Said, or the missing piece would be found out much later. */
  const cut = (text: string) => text.length >= MAX_CLIP && (toast(t('Long text: only the first 100,000 characters were copied'), 'warn'), true)
  async function paste() {
    if (!live) return
    let text: string | null = null
    try { text = await navigator.clipboard.readText() } catch { text = await askInput(t('Paste from phone'), t('Text to paste on the PC')) }
    if (!text) return
    session.paste(text.slice(0, MAX_CLIP), () => engine.combo(['ControlLeft', 'KeyV']))
    if (!cut(text)) show(t('Pasted'))
  }
  async function copyHere() {
    try { await navigator.clipboard.writeText(pcClip); if (!cut(pcClip)) toast(t('Copied to this device'), 'ok') }
    catch { toast(t('The browser does not allow copying: press and hold the text to select it'), 'error'); return }
    pcClip = ''
  }
  // only after "Copy" pressed here does the text come by itself: on someone else's computer, what is copied on the PC must not land in its clipboard
  function onClip(text: string) {
    pcClip = text
    if (performance.now() - copyAt > 3000) return
    copyAt = -1e9
    navigator.clipboard?.writeText(text).then(() => { pcClip = ''; if (!cut(text)) show(t('Copied to this device')) }, () => {}) // refused (iPhone): the button stays
  }

  // ---- files, pictures and links between the two devices
  let picker: HTMLInputElement
  // just sent, and pasted only when asked: after minutes of upload another window may be in front
  let arrived = $state.raw<string[]>([])
  async function sendPicked() {
    const files = [...(picker.files ?? [])]
    picker.value = '' // the same file can be chosen again
    if (files.length) arrived = await attempt(() => filesToPc(files)) ?? []
  }
  async function pasteFiles() {
    const paths = arrived
    arrived = []
    if (await attempt(() => post('/api/u/files/clipboard', { paths })) === undefined) return
    engine.combo(['ControlLeft', 'KeyV'])
    show(t('Pasted'))
  }
  let pcFiles = $state.raw<{ files: PcFile[]; folders: number; explorer: boolean } | null>(null)
  async function loadFiles() {
    pcFiles = null
    pcFiles = await attempt(() => filesOfPc(() => engine.combo(['ControlLeft', 'KeyC']))) ?? { files: [], folders: 0, explorer: false }
  }

  // ---- dictation: what is said to this device is written on the PC
  let heard = $state<string | null>(null) // the sentence so far, null when not listening
  let stopListening: (drop?: boolean) => void = () => {}
  let cannotListen = !canListen()
  function dictate() {
    if (heard !== null) return stopListening()
    if (!live) return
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

  const exchange = $derived([
    { icon: 'topc', tint: 'var(--accent)', label: t('Send a file'), on: false, run: () => { close(); pick(picker) } },
    { icon: 'tophone', tint: 'var(--accent)', label: t('Get a file'), on: false, run: (e: MouseEvent) => { open('files', e); void loadFiles() } },
    { icon: 'paste', tint: 'var(--c-files)', label: t('Paste text'), on: false, run: () => { close(); void paste() } },
    { icon: 'copy', tint: 'var(--c-files)', label: t('Copy text here'), on: false, run: () => { close(); runId('copy') } },
    ...(padOnly ? [] : [{ icon: 'shot', tint: 'var(--c-apps)', label: t('Picture of the screen'), on: false, run: () => { close(); if (live) savePicture(canvas) } }]),
    { icon: 'link', tint: 'var(--c-ai)', label: t('Open a link'), on: false, run: () => { close(); void openLink() } },
    { icon: 'mic', tint: 'var(--c-bell)', label: t('Dictate'), on: heard !== null, run: () => dictate() },
    { icon: 'volume', tint: 'var(--c-power)', label: t('Hear the PC'), on: audio, run: () => void toggleAudio() },
  ])

  // ---- windows open on the PC
  let wins = $state.raw<WinItem[] | null>(null)
  let winsFailed = $state(false)
  async function loadWins() {
    try { const w = await get<WinItem[]>('/api/u/windows'); wins = Array.isArray(w) ? w : []; winsFailed = false } catch { wins = []; winsFailed = true }
  }
  async function focusWin(w: WinItem) { close(); show(w.app || w.title); await attempt(() => post('/api/u/windows/focus', { handle: w.handle })) }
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
  function toggleStats() { showStats = !showStats; localStorage.setItem('rd.stats', showStats ? '1' : '0') }
  async function toggleAudio() {
    if (speaker) return speakerOff()
    withPicture = !withPicture
    try { await session.setAudio(withPicture) } catch { withPicture = false; toast(t('Audio not available in this browser'), 'error') }
  }
  const routeLabel = (r: RouteInfo) => r.direct ? t('Direct · {endpoint}', { endpoint: r.endpoint === 'lan' ? 'LAN' : 'Internet' }) : r.path === 'peer-relay' ? t('Peer relay') : t('Relay {region}', { region: r.region ?? r.relay ?? '' })
  $effect(() => {
    if (!live || !(showStats || panel === 'settings')) return // the report is copied from the settings, with the statistics closed too
    const load = () => get<{ client?: RouteInfo | null }>('/api/remote-access').then(r => (route = r.client ?? null)).catch(() => {})
    load()
    const timer = setInterval(load, 30000) // Tailscale may move from a relay to a direct path a few seconds in
    return () => clearInterval(timer)
  })
  // everything measured on this link, as JSON to paste: no IP addresses
  async function copyReport() {
    const r = { at: new Date().toISOString(), device: navigator.userAgent.match(/iPhone|iPad|Android|Windows|Macintosh|Linux/)?.[0] ?? '', link: session.summary(), speaker: phone.speaker.state,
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
  const exit = () => back(extra ? '/devices' : '/') // not a page more: the phone's back button would open the desktop again
  const connection = $derived(!live ? t('Offline') : [route && routeLabel(route), ping && `${ping} ms`].filter(Boolean).join(' · ') || t('Live'))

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
  /** Only the bar's own key closes the phone's keyboard, not a touch on the touchpad, the picture, a notice or the header. */
  function keepFocus(e: MouseEvent) { if (keyboardOpen && (e.target as HTMLElement).closest('.surface, .stage, .notices, .head')) e.preventDefault() }
  const track = (e: PointerEvent) => { finger = { x: e.clientX, y: e.clientY - (visible?.top ?? 0) } }
  let padAt = { x: 0, y: 0 }
  const shine = (e: PointerEvent) => { if (light && e.isPrimary) light.style.translate = `${e.clientX - padAt.x}px ${e.clientY - padAt.y}px` }
  function down(e: PointerEvent, onPad = false) {
    if (!live || (!onPad && glide?.moving)) return // on its way to another place, the picture would be clicked elsewhere than where it is seen
    if (onPad) { padActive = true; if (pad && e.isPrimary) padAt = pad.getBoundingClientRect() }
    else track(e)
    if (settling && fit > 0) { // caught on its way: it stays where it is seen; with only the touchpad there is no picture
      const m = new DOMMatrix(getComputedStyle(canvas).transform)
      engine.setTransform({ zoom: m.a / fit, panX: m.e, panY: m.f })
    }
    try { (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId) } catch { /* already lifted */ }
    engine.handlePointerDown(e, onPad)
    if (onPad) shine(e)
  }
  /** A finger on the picture that goes right takes the page away (Shell.svelte): upright, with the touchpad below and the whole screen in view. */
  const free = $derived(!live || (layout === 'portrait' && mode === 'mouse' && !settings.clickLock && transform.zoom <= 1.01))
  function move(e: PointerEvent) {
    if (!live) return
    if (free && e.pointerType !== 'mouse' && stage.closest('.view.moving')) return up(e, false, true) // it is moving the page, no longer the pointer
    if (mode === 'touch') track(e)
    engine.handlePointerMove(e)
  }
  function up(e: PointerEvent, onPad = false, canceled = false) {
    if (onPad) padActive = false
    if (canceled) engine.handlePointerCancel(e, onPad)
    else engine.handlePointerUp(e, onPad)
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
    // the phone's keyboard types into the field: characters (and the dead keys that begin one) arrive there as text, only the special keys go as keys
    if (field && (e.key.length === 1 || e.key === 'Dead') && !chord) return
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
        if (s !== 'live' || !live) releaseAll() // also when it comes back: what was pressed meanwhile never reached the PC
        status = s; detail = d ?? ''; retries = session.attempt
        if (s !== 'live') { closeKeyboard(); stopListening(true) }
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
      caret: c => engine.setCaret(c.x === undefined ? null : { u: c.x, v: c.y, h: c.h }),
      caps: c => { caps = c; engine.setCapabilities(c) },
      stats: s => { stats = s; sum = session.summary() },
      error: m => toast(t(m), 'error'),
      switched: () => { if (latched.length || buttons.includes(true)) releaseAll() }, // or the page would go on showing them held
    }, quality)
    session.extra = extraSize
    session.picture = !padOnly
    engine = new RemoteControlEngine(
      { sendBinary: (reliable, data) => session.sendBinary(reliable, data), fastBufferedAmount: () => session.fastBufferedAmount() },
      {
        onFeedback: ripple,
        onTransformChange: setView,
        onModifiersChange: m => { modifiers = m },
        onCursor: (u, v) => { cursor = { u, v } },
        onArm: a => { arm = a },
        onAim: a => { aim = a; if (a === 'aim' && aimHint) { aimHint = false; localStorage.setItem('rd.aimHint', '0') } },
      },
      settings,
    )
    engine.blind = padOnly
    readVisible()
    // measured while the page slides in, the picture is a few pixels away from where it stops, and every tap would land beside the finger
    for (const a of stage.closest('.view')?.getAnimations() ?? []) a.finished.then(relayout, () => {})
    session.connect()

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
      sending.stop?.()
      for (const x of [hudTimer, settleTimer, barTimer, hideTimer]) clearTimeout(x) // volTimer may still send the last level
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

{#snippet statusPill()}
  <button type="button" class="status" aria-label={t('Connection statistics')} aria-pressed={showStats} onclick={toggleStats}>
    {@render dot()}<span class="ellipsis">{live ? (ping > 0 ? `${ping} ms` : t('Live')) : status === 'connecting' ? t('Connecting…') : t('Offline')}</span>
  </button>
{/snippet}
{#snippet dot()}<span class="dot" class:ok={live} class:slow={live && ping > 300}></span>{/snippet}
{#snippet key(icon: string, label: string, run: (e: MouseEvent) => void, on = false)}
  <button type="button" class="key" class:on aria-label={label} onclick={run}><Icon name={icon} size={23} stroke={1.9} /><span>{label}</span></button>
{/snippet}
{#snippet mouseKey(b: 0 | 1 | 2, icon: string, name: string, label: string)}
  {#if mode === 'mouse'}
    <button type="button" class="key" class:on={buttons[b]} data-hold aria-label={label}
      onpointerdown={e => press(b, true, e)} onpointerup={e => press(b, false, e)} onpointercancel={e => press(b, false, e)} oncontextmenu={e => e.preventDefault()}><Icon name={icon} size={24} /><span>{name}</span></button>
  {:else}
    {@const next = ([null, 'right', 'middle'] as const)[b]}
    <button type="button" class="key" class:on={arm === next} aria-pressed={arm === next} aria-label={label} onclick={() => choose(next)}><Icon name={icon} size={24} /><span>{name}</span></button>
  {/if}
{/snippet}
{#snippet leftKey()}{@render mouseKey(0, 'lclick', tc('mouse', 'Left'), t('Left click'))}{/snippet}
{#snippet wheelKey()}{@render mouseKey(2, 'mclick', t('Wheel'), t('Middle click'))}{/snippet}
{#snippet rightKey()}{@render mouseKey(1, 'rclick', tc('mouse', 'Right'), t('Right click'))}{/snippet}
{#snippet seeScreen(look: string)}
  <button type="button" class={look} onclick={() => setPadOnly(false)}><Icon name="desktop" size={18} stroke={2} />{t('Show the screen')}</button>
{/snippet}
{#snippet dragKey()}
  {@const on = mode === 'mouse' ? settings.clickLock : arm === 'drag'}
  <button type="button" class="key" class:on aria-pressed={on} onclick={() => mode === 'mouse' ? toggleDrag() : choose('drag')}><Icon name="drag" size={24} /><span>{t('Drag')}</span></button>
{/snippet}
{#snippet mouseKeys()}{@render leftKey()}{@render wheelKey()}{@render rightKey()}{@render dragKey()}{/snippet}

<!-- svelte-ignore a11y_no_static_element_interactions -->
<div class="rc {layout}" onmousedown={keepFocus} class:mouse={mode === 'mouse'} class:bare class:kb={keyboardOpen} style:height={visible ? visible.h + 'px' : null} style:top={visible ? visible.top + 'px' : null} style:--ar={aspect} style:--room={ambient.tones?.[0]}
  style:--band="{video.x - stageRect.x}px">
  <RoomLight inside />
  {#if layout === 'wide'}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="top" class:open={barOpen || !live} onpointerenter={openBar} onpointerleave={leaveBar}>
      <div class="bar glass-bar" role="toolbar" aria-label={t('Remote desktop')} inert={!barOpen && live}>
        {@render key('back', t('Exit'), exit)}
        {@render statusPill()}
        {@render key('window', t('Windows'), e => open('windows', e))}
        {@render key('bolt', t('Actions'), e => open('actions', e))}
        {@render key('paste', t('Paste from this device'), () => void paste())}
        {@render key(audio ? 'volume' : 'mute', t('PC audio'), () => void toggleAudio(), audio)}
        {#if canFullscreen}{@render key('fullscreen', t('Full screen'), fullscreen)}{/if}
        {@render key('settings', t('Options'), e => open('settings', e))}
      </div>
      <button type="button" class="handle" aria-label={t('Show the controls')} onclick={openBar}><span></span></button>
    </div>
  {:else if layout === 'portrait'}
    <header class="head">
      <button type="button" class="exit" aria-label={t('Exit')} onclick={exit}><Icon name="back" size={18} stroke={2.4} /><span>{t('Exit')}</span></button>
      {@render statusPill()}
      {#if padOnly}{@render seeScreen('see')}{:else}
      <div class="modes seg" use:seg role="group" aria-label={t('Control mode')}>
        <button type="button" aria-pressed={mode === 'mouse'} onclick={() => saveSettings({ ...settings, mode: 'mouse' })}>Trackpad</button>
        <button type="button" aria-pressed={mode === 'touch'} onclick={() => saveSettings({ ...settings, mode: 'touch' })}>{t('Touch')}</button>
      </div>
      {/if}
    </header>
  {/if}

  <div class="screen">
    <!-- svelte-ignore a11y_no_noninteractive_element_interactions -->
    <div class="stage" data-own={free ? undefined : ''} bind:this={stage} role="application" aria-label={t('PC screen')}
      style:cursor={!coarse && live ? (shape && shape.w <= 128 ? `url(${shape.url}) ${shape.x} ${shape.y}, default` : 'default') : null}
      onclickcapture={ownTouches} onpointerdown={e => down(e)} onpointermove={move} onpointerup={e => up(e)} onpointercancel={e => up(e, false, true)}
      oncontextmenu={e => e.preventDefault()} onauxclick={e => e.preventDefault()} onmouseup={e => e.button > 2 && e.preventDefault()}>
      <canvas bind:this={canvas} data-free={free ? '' : undefined} class:settling style="left:{video.x - stageRect.x}px;top:{video.y - stageRect.y}px;width:{full}px;height:{full / aspect}px;transform:translate3d({transform.panX}px,{transform.panY}px,0) scale({transform.zoom * fit})"></canvas>

      {#if live && coarse && mode === 'mouse'}
        <div class="pointer" class:settling aria-hidden="true" style:transform="translate3d({pointer.x - stageRect.x}px,{pointer.y - stageRect.y}px,0)">
          {#if shape}<img src={shape.url} alt="" style="width:{shape.w * pointerScale}px;height:{shape.h * pointerScale}px;margin:{-shape.y * pointerScale}px 0 0 {-shape.x * pointerScale}px" />
          {:else}<svg width="26" height="26" viewBox="0 0 24 24"><path d="M1 1V19L6 14L9.5 21.5L12.5 20L9 13H15.5Z" fill="#fff" stroke="#0a0a0c" stroke-width="1.5" stroke-linejoin="round" /></svg>{/if}
        </div>
      {/if}
      {#each ripples as r (r.id)}<span class="ripple" class:right={r.right} style="left:{r.x}px;top:{r.y}px" aria-hidden="true"></span>{/each}
      {#if showStats && live && info}<StatsOverlay {stats} {info} {ping} {net} {route} {routeLabel} {sum} />{/if}
      {#if live && layout === 'portrait' && mode === 'touch' && aimHint && transform.zoom === 1}<p class="tip">{t('Hold and move to aim with the lens · two fingers to zoom')}</p>{/if}
      <p class="sr" aria-live="polite">{announce}</p>

      {#if !live}
        <div class="overlay" out:leave={{ scale: 1, duration: 320 }}>
          {#if status === 'connecting' || status === 'closed'}<span class="spinner" aria-hidden="true"></span>{/if}
          {#if status === 'connecting'}<p>{retries ? t('Reconnecting to the PC… (attempt {n})', { n: retries + 1 }) : t('Connecting to the PC…')}</p>
          {:else if status === 'closed'}
            <p>{t('Connection lost. Reconnecting…')}</p>
            {#if retries > 1}<p class="faint small">{t('Attempt {n}: check the phone’s network and that the PC is on.', { n: retries })}</p>{/if}
            <button type="button" onclick={() => session.reconnectNow()}>{t('Retry now')}</button>
          {:else if status === 'unsupported'}<p>{detail}</p>
          {:else}
            <p>{kickedText[detail] ?? t('The remote desktop was opened in another window, or on too many devices at once.')}</p>
            <button type="button" class="primary" onclick={() => session.connect()}>{t('Resume here')}</button>
          {/if}
        </div>
      {/if}
    </div>

    <!-- short notices, over the picture but outside it: a tap on them is not a click on the PC -->
    <div class="notices">
      {#if hud}<div class="notice glass-sheet hud" aria-hidden="true" out:leave>{hud}</div>{/if}
      {#if live}
        {#if padOnly && layout !== 'portrait'}{@render seeScreen('notice glass-sheet see')}{/if}
        <!-- upright, direct touch leaves room above the picture: the magnifier is there also before it is used -->
        {#if transform.zoom > 1.01 || (layout === 'portrait' && mode === 'touch')}
          {@const on = transform.zoom > 1.01}
          <button type="button" class="notice glass-sheet zoomed num" aria-label={on ? t('Show the whole screen') : t('Magnify the view')} onclick={() => engine.toggleZoom()} out:leave>{#if !on}<Icon name="zoom" size={17} stroke={2} />{/if}{on ? dec(transform.zoom, 1) : 1}×{#if on}<Icon name="close" size={15} stroke={2.4} />{/if}</button>
        {/if}
        {#if revertIn}
          <div class="notice glass-sheet" role="alertdialog" aria-label={t('Confirm resolution')} out:leave><span>{t('Keep this resolution? Reverting in {s} s', { s: revertIn })}</span>
            <button type="button" onclick={() => keepDisplay(false)}>{t('Revert')}</button><button type="button" class="primary" onclick={() => keepDisplay(true)}>{t('Keep')}</button></div>
        {/if}
        {#if secure}
          <div class="notice glass-sheet" role="status" out:leave><Icon name="lock" size={16} /><span>{t('Windows secure screen')}</span>{#if caps.sas}<button type="button" onclick={sas}>{t('Ctrl+Alt+Del')}</button>{/if}</div>
        {/if}
        {#if heard !== null}
          <div class="notice glass-sheet" role="status" out:leave><Icon name="mic" size={16} /><span class="ellipsis">{heard.length > 40 ? '…' + heard.slice(-40) : heard || t('Speak…')}</span><button type="button" class="primary" onclick={() => stopListening()}>{t('Stop')}</button></div>
        {/if}
        {#if pcClip}
          <div class="notice glass-sheet" role="status" out:leave><span class="ellipsis">{t('Copied on the PC: “{text}”', { text: pcClip.length > 40 ? pcClip.slice(0, 40) + '…' : pcClip })}</span>
            <button type="button" class="primary" onclick={copyHere}>{t('Copy here')}</button><button type="button" aria-label={t('Dismiss')} onclick={() => (pcClip = '')}><Icon name="close" size={16} /></button></div>
        {/if}
        {#if arrived.length}
          <div class="notice glass-sheet" role="status" out:leave><Icon name="topc" size={18} /><span class="ellipsis">{arrived.length > 1 ? t('{n} files in Download', { n: arrived.length }) : t('In Download: {name}', { name: arrived[0].split('\\').at(-1)! })}</span>
            <button type="button" class="primary" onclick={pasteFiles}>{t('Paste here')}</button><button type="button" aria-label={t('Dismiss')} onclick={() => (arrived = [])}><Icon name="close" size={16} /></button></div>
        {/if}
        {#if latched.length && !keyboardOpen}
          <div class="notice glass-sheet" role="status" out:leave><span>{t('Held: {keys}', { keys: latched.map(m => m[0].toUpperCase() + m.slice(1)).join(' + ') })}</span><button type="button" onclick={releaseAll}>{t('Release')}</button></div>
        {/if}
      {/if}
      {#if sending.waiting}
        <div class="notice glass-sheet" role="status" out:leave><span class="spinner" aria-hidden="true"></span><span class="ellipsis">{t('Preparing the files…')}</span>
          <button type="button" aria-label={t('Dismiss')} onclick={() => (sending.waiting = false)}><Icon name="close" size={16} /></button></div>
      {:else if sending.stop}
        <div class="notice glass-sheet" role="status" style:--part={sending.part} out:leave><Icon name="topc" size={18} /><span class="ellipsis">{sending.name}</span><b class="num">{Math.round(sending.part * 100)}%</b>
          <button type="button" aria-label={t('Stop')} onclick={sending.stop}><Icon name="close" size={16} /></button><i class="part" aria-hidden="true"></i></div>
      {/if}
    </div>
  </div>

  {#if mode === 'mouse' && (layout === 'portrait' || bare)}
    <!-- svelte-ignore a11y_no_static_element_interactions -->
    <div class="surface" data-own class:active={padActive} bind:this={pad} out:leave={{ y: 24, duration: 200 }} role="application" aria-label={t('Virtual trackpad')} onclickcapture={ownTouches} onpointerdown={e => down(e, true)} onpointermove={e => { if (live) { engine.handlePointerMove(e, true); shine(e) } }}
      onpointerup={e => up(e, true)} onpointercancel={e => up(e, true, true)} oncontextmenu={e => e.preventDefault()}>
      <i class="light" bind:this={light} aria-hidden="true"></i>
      {#if padHint}<p>{t('Move a finger · tap to click · two fingers to scroll')}</p>{/if}
    </div>
  {/if}

  {#if layout === 'portrait' && !keyboardOpen}
    <div class="foot" out:leave={{ y: 40, scale: 1, duration: 200 }}>
      <div class="buttons" data-own use:seg={drop} role="group" aria-label={t('Mouse buttons')}>{@render mouseKeys()}</div>
      <nav class="dock glass-bar" data-own use:seg={'press'} aria-label={t('Quick controls')}>
        {@render key('keyboard', t('Keyboard'), openKeyboard)}
        {@render key('window', t('Windows'), e => open('windows', e))}
        {@render key('bolt', t('Actions'), e => open('actions', e))}
        {@render key('settings', t('Options'), e => open('settings', e))}
      </nav>
    </div>
  {:else if layout === 'landscape' && !keyboardOpen}
    <!-- in the corners: the notch of a phone on its side is halfway up -->
    <div class="corner glass-bar" data-own use:seg={drop} out:leave={{ scale: 0.8 }} role="group" aria-label={t('Mouse buttons')}>{@render dragKey()}{@render wheelKey()}</div>
    <div class="corner low glass-bar" data-own use:seg={drop} out:leave={{ scale: 0.8 }} role="group" aria-label={t('Mouse buttons')}>{@render rightKey()}{@render leftKey()}</div>
    <nav class="corner right glass-bar" data-own use:seg={'press'} out:leave={{ scale: 0.8 }} aria-label={t('Quick controls')}>
      <button type="button" class="key" aria-label={t('Options')} onclick={e => open('settings', e)}><Icon name="settings" size={23} stroke={1.9} /><span>{t('Options')}</span>{@render dot()}</button>
      {@render key('bolt', t('Actions'), e => open('actions', e))}
    </nav>
    <nav class="corner right low glass-bar" data-own use:seg={'press'} out:leave={{ scale: 0.8 }} aria-label={t('Quick controls')}>
      {@render key('window', t('Windows'), e => open('windows', e))}
      {@render key('keyboard', t('Keyboard'), openKeyboard)}
    </nav>
  {/if}

  {#if live && aim}
    <Loupe source={canvas} {finger} u={cursor.u} v={cursor.v} pcWidth={loupeWidth} scale={loupeScale} {shape} area={{ ...stageRect, y: stageRect.y - (visible?.top ?? 0) }}
      caption={aim === 'drag' ? t('Drag') : arm === 'middle' ? t('Wheel') : arm === 'right' || aim === 'hold' ? t('Right click') : t('Click')} />
  {/if}

  <KeyboardBar bind:this={kbBar} open={keyboardOpen} wide={layout !== 'portrait'} {modifiers} listening={heard !== null} onDictate={dictate} onClose={closeKeyboard} onCycleMod={id => engine.cycleModifier(id)}
    onKey={code => engine.sendSpecialKey(code)} onText={text => engine.sendTextInput(text)} onCopy={() => runId('copy')} onPaste={() => void paste()} onUndo={() => runId('undo')} />
  <input type="file" multiple hidden bind:this={picker} onchange={sendPicked} />

  {#if panel === 'actions'}
    <Panel title={t('Actions')} {layout} {origin} onClose={close}>
      {#snippet actions()}<button type="button" onclick={() => { if (editing) resetTiles(); else editing = true }}>{editing ? t('Restore') : t('Edit')}</button>{/snippet}
      <KeyGrid {exchange} ids={tiles} bind:editing {active} {available} onRun={run} onChange={changeTiles} />
    </Panel>
  {:else if panel === 'files'}
    <Panel title={t('Get a file')} {layout} {origin} onClose={close}>
      {#if !pcFiles}
        <p class="faint small wait"><span class="spinner" aria-hidden="true"></span>{t('Looking for the files selected on the PC…')}</p>
      {:else}
        {#if pcFiles.files.length}
          <div class="group">
            {#each pcFiles.files as f}
              <a class="row" href={downloadUrl(f.path)} download={f.name}><span class="ib"><Icon name="file" size={17} stroke={2} /></span><span class="grow ellipsis">{f.name}</span><span class="end small num">{fmt.bytes(f.size)}</span><Icon name="download" size={18} /></a>
            {/each}
          </div>
        {:else if !pcFiles.folders}<p class="small muted">{t('No file is selected. On the PC select one or more files in a folder or on the desktop, then look again.')}</p>{/if}
        {#if pcFiles.folders}<p class="small muted">{t('A folder cannot be downloaded: open it and select its files.')}</p>{/if}
        <button type="button" onclick={() => void loadFiles()}><Icon name="refresh" size={18} />{t('Look again')}</button>
      {/if}
    </Panel>
  {:else if panel === 'windows'}
    <Panel title={t('Windows')} {layout} {origin} onClose={close}>
      <WindowsMenu {wins} failed={winsFailed} onfocus={focusWin} onshow={showWin} onclose={closeWin} ondesktop={() => { close(); runId('desktop') }} />
    </Panel>
  {:else if panel === 'settings'}
    <Panel title={t('Options')} {layout} {origin} onClose={close}>
      {#snippet actions()}{#if layout === 'landscape'}<button type="button" class="danger" onclick={exit}>{t('Exit')}</button>{/if}{/snippet}
      <SettingsSheet {settings} padOnly={coarse && !extra ? padOnly : null} onPadOnly={setPadOnly} {caps} {quality} {connection} {info} {volume} {display} {audio} stats={showStats} {coarse}
        extra={extra ? { sizes: extraSizes, size: extraSide, onSize: setExtraSide, sides, side, onSide: setSide } : null}
        onSettings={saveSettings} onQuality={setQuality} onMonitor={i => session.setMonitor(i)} onVolume={setVolume} onDisplay={setDisplay} onAudio={() => void toggleAudio()} onStats={toggleStats}
        onReport={copyReport} onRelease={() => { releaseAll(); close(); show(t('Keys released')) }} onWebcam={() => navigate('/desktop/webcam', true)} onFullscreen={canFullscreen && coarse ? fullscreen : null} onExit={exit} />
    </Panel>
  {:else if panel === 'place'}
    <Panel title={t('Where is this screen?')} {layout} {origin} onClose={close}>
      <p class="small muted">{t('Tap the side of the PC monitor where you keep it: the mouse will cross from there. Change it in the settings.')}</p>
      <PlacePicker {sides} {side} onset={setSide} />
    </Panel>
  {/if}
</div>

<style>
  .rc {
    position: fixed;
    inset: 0;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    background: var(--bg);
    /* the picture covers where the room is brightest: the touchpad and its keys carry the same colour further down */
    --tint: color-mix(in srgb, var(--room, hsl(216 55% 30%)) 40%, transparent);
    --bg: color-mix(in srgb, var(--room, hsl(216 55% 30%)) 24%, #0b0c0f);
    --glass-tint: color-mix(in srgb, var(--room, hsl(216 55% 30%)) 45%, rgba(34, 37, 46, 0.5));
    touch-action: none;
    overscroll-behavior: none;
    user-select: none;
    -webkit-user-select: none;
    -webkit-touch-callout: none;
  }

  :global(:root[data-theme='light']) .rc { --tint: color-mix(in srgb, var(--room, hsl(216 55% 30%)) 12%, transparent); --bg: color-mix(in srgb, var(--room, hsl(216 55% 30%)) 6%, #f1f2f6); --glass-tint: rgba(250, 251, 253, 0.58); }

  /* glass over the light of the room alone: with nothing sharp behind there is nothing to blur, and a blur beside a moving picture costs battery */
  .head > :global(*) { background: var(--glass-tint); box-shadow: var(--glass-edge), var(--lift); }
  .dock { -webkit-backdrop-filter: none; backdrop-filter: none; }

  /* ---- keys: a clear glyph and its name */
  .key { position: relative; min-width: 0; min-height: 52px; padding: 5px 2px 4px; flex-direction: column; gap: 3px; border-radius: 20px; background: none; box-shadow: none; font-size: 11px; font-weight: 600; letter-spacing: -0.01em; }
  .key span:not(.dot) { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .key :global(svg) { --g1: 0.42; --g2: 0.12; }
  .key > :global(*) { transition: scale 380ms var(--spring), rotate 700ms var(--bounce); }
  .key:active:not(:disabled) { transform: none; background-color: var(--pressed, var(--surface-press)); }
  .key:active > :global(svg) { scale: 0.86; transition-duration: 60ms; }
  .key.on { background: var(--gloss-lit), var(--accent); color: #fff; box-shadow: var(--key-edge); }
  /* where there is a drop of glass it shows what is pressed, and what is drawn under it grows, as under a lens */
  :global(.liquid) > .key { --pressed: transparent; }
  :global(.liquid) > .key > :global(svg) { scale: 1; }
  :global(.liquid) > .key:global([data-over]) > :global(*) { scale: 1.14; }
  .status { min-width: 0; min-height: 40px; padding: 4px 13px; font-size: var(--fs-foot); font-variant-numeric: tabular-nums; }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: var(--warn); }
  .dot.ok { background: var(--ok); }
  .dot.slow { background: var(--bad); }
  .key .dot { position: absolute; top: 5px; right: 6px; }

  /* ---- the PC's screen */
  .screen { position: relative; flex: 1 1 0; min-height: 0; }
  .stage { position: absolute; inset: 0; overflow: hidden; touch-action: none; }
  canvas { position: absolute; transform-origin: 0 0; will-change: transform; background: #000; }
  .settling { transition: transform 360ms var(--settle); }
  .pointer { position: absolute; left: 0; top: 0; pointer-events: none; will-change: transform; filter: drop-shadow(0 1px 3px rgba(0, 0, 0, 0.6)); }
  .pointer img, .pointer svg { display: block; max-width: none; }
  .ripple { position: absolute; width: 44px; height: 44px; margin: -22px 0 0 -22px; border-radius: 50%; border: 2px solid #fff; background: rgba(255, 255, 255, 0.22); pointer-events: none; animation: ripple 400ms var(--ease-out) forwards; }
  .ripple.right { border-color: #5eaeff; background: rgba(10, 132, 255, 0.3); }
  .overlay { position: absolute; inset: 0; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 10px; padding: 16px; text-align: center; background: color-mix(in srgb, var(--bg) 70%, transparent); -webkit-backdrop-filter: blur(24px) saturate(1.4); backdrop-filter: blur(24px) saturate(1.4); }
  .overlay p { max-width: 420px; }
  .tip { position: absolute; left: 16px; right: 16px; bottom: 6px; text-align: center; font-size: var(--fs-foot); color: var(--text-2); pointer-events: none; }
  .spinner { flex: none; width: 26px; height: 26px; border-radius: 50%; border: 2.5px solid var(--surface-3); border-top-color: var(--text); animation: spin 0.75s linear infinite; }
  .wait { display: flex; align-items: center; gap: 12px; }

  .notices { position: absolute; z-index: 30; left: 0; right: 0; top: max(8px, var(--safe-t)); display: grid; grid-template-columns: minmax(0, 1fr); justify-items: center; gap: 6px; padding: 0 12px; pointer-events: none; }
  .portrait .notices { top: 8px; }
  .notice { position: relative; pointer-events: auto; display: flex; align-items: center; gap: 8px; max-width: 100%; min-height: 40px; padding: 4px 5px 4px 14px; border-radius: 22px; font-size: var(--fs-foot); font-weight: 560; overflow: hidden; animation: drop var(--dur-3) var(--settle); }
  .notice > button { flex: none; min-height: 36px; min-width: 36px; padding: 4px 12px; font-size: var(--fs-foot); }
  .hud { pointer-events: none; padding: 4px 16px; white-space: nowrap; }
  .zoomed { padding: 4px 10px 4px 14px; gap: 6px; font-weight: 640; }
  .landscape.kb .zoomed { justify-self: end; margin-right: var(--safe-r); } /* off the lines being written */
  .part { position: absolute; left: 0; right: 0; bottom: 0; height: 3px; background: var(--accent); transform: scaleX(var(--part)); transform-origin: 0 0; transition: transform var(--dur-2) linear; }

  /* ---- upright: like a laptop, the screen above, the touchpad and its buttons below */
  .head { flex: none; z-index: 20; display: flex; align-items: center; justify-content: space-between; gap: 8px; padding: calc(6px + var(--safe-t)) 12px 8px; }
  .exit { min-height: 40px; padding: 4px 14px 4px 8px; font-size: var(--fs-sub); gap: 3px; }
  .modes { flex: none; }
  @media (max-width: 370px) { .exit span { display: none; } .exit { padding: 4px 11px; } .modes button { padding: 4px 10px; } }
  @media (max-width: 400px) { .head { gap: 6px; padding-left: 10px; padding-right: 10px; } .status { padding: 4px 8px; gap: 6px; } }
  .portrait.mouse .screen { flex: 0 0 auto; height: min(calc(100vw / var(--ar)), 46%); }
  .portrait.mouse.kb .screen { flex: 0 1 auto; }
  .surface { flex: 1 1 0; min-height: 0; margin: 10px 12px 0; position: relative; display: grid; place-items: center; overflow: hidden; touch-action: none; border-radius: 26px; background: linear-gradient(180deg, var(--tint), transparent 130%), var(--surface); box-shadow: var(--key-edge); transition: box-shadow var(--dur-2) var(--ease); animation: rise 420ms var(--settle); }
  .surface.active { box-shadow: var(--key-edge), inset 0 0 0 1.5px color-mix(in srgb, var(--accent) 60%, transparent); }
  /* leaving: held where it was, while the picture takes its place (--t, --h: saveSettings) */
  .surface:global([inert]) { position: absolute; inset: 0; }
  .portrait .surface:global([inert]) { inset: var(--t, 50%) 0 auto; height: var(--h, 0); margin-block: 0; }
  .light { position: absolute; left: -130px; top: -130px; width: 260px; height: 260px; border-radius: 50%; background: radial-gradient(circle, var(--glow), transparent 68%); opacity: 0; transition: opacity 480ms var(--ease); pointer-events: none; will-change: translate; }
  .active .light { opacity: 0.8; transition-duration: 80ms; }
  .surface p { position: relative; padding: 0 20px; text-align: center; font-size: var(--fs-foot); color: var(--text-2); pointer-events: none; }
  .kb .surface { margin-bottom: 10px; }
  .see { min-height: 40px; padding: 4px 14px; gap: 7px; font-size: var(--fs-foot); font-weight: 600; }
  /* no picture: the touchpad takes its room, turned too, between the keys */
  .rc.bare .screen { flex: none; height: 0; }
  .landscape .surface { margin: max(8px, var(--safe-t)) 74px max(10px, var(--safe-b)); }
  .landscape.kb .surface { margin: max(8px, var(--safe-t)) max(12px, var(--safe-r)) 10px max(12px, var(--safe-l)); }
  .foot { flex: none; animation: rise var(--dur-3) var(--settle); }
  .foot:global([inert]) { position: absolute; left: 0; right: 0; bottom: 0; }
  .buttons, .dock { display: grid; grid-template-columns: repeat(4, minmax(0, 1fr)); width: calc(100% - 24px); max-width: 560px; margin: 10px auto 0; }
  .buttons { gap: 8px; position: relative; isolation: isolate; }
  .buttons .key { --pressed: var(--surface-2); min-height: 58px; border-radius: 18px; touch-action: none; background: var(--gloss), linear-gradient(var(--tint), var(--tint)), var(--surface); box-shadow: var(--key-edge); }
  .buttons .key.on { background: var(--gloss-lit), var(--accent); }
  .dock { gap: 2px; padding: 6px; border-radius: 28px; margin-bottom: max(10px, var(--safe-b)); }
  .dock > :global(.lens) { --rise: 1.1 1.34; border-radius: 22px; }
  /* on the keys of the mouse the glass is blue: over the keys, under what is drawn on them. The one it lies on leaves the colour to it */
  .buttons, .corner:not(.right) { --lens: var(--gloss-lit), var(--accent); --lens-edge: var(--key-edge); }
  .buttons > :global(.lens) { z-index: 1; border-radius: 18px; }
  .buttons .key > :global(*) { position: relative; z-index: 2; }
  .buttons .key:global([data-over]), .rc:not(.mouse) .buttons:global(.lensed) .key.on { background: var(--gloss), linear-gradient(var(--tint), var(--tint)), var(--surface); }
  .corner .key:global([data-over]), .rc:not(.mouse) .corner:global(.lensed) .key.on { background: none; box-shadow: none; }
  .rc:not(.mouse) .buttons:global(.held) .key.on:global(:not([data-over])), .rc:not(.mouse) .corner:global(.held) .key.on:global(:not([data-over])) { color: var(--text); }
  .buttons .key:global([data-over]), .corner:not(.right) .key:global([data-over]) { color: #fff; }

  /* ---- on its side: the picture as high as the phone, and in the room left at its sides the keys, under the thumbs. Zoomed, it goes under them */
  .landscape .stage { padding: 0 70px; }
  .landscape.kb .stage { padding: 0 var(--safe-r) 0 var(--safe-l); }
  .corner { --out: max(10px, calc(var(--band) - 60px)); position: absolute; z-index: 20; left: var(--out); top: max(8px, var(--safe-t)); width: 52px; display: grid; gap: 2px; padding: 3px; border-radius: 20px; transform-origin: 0 50%; animation: grow var(--dur-3) var(--settle); }
  .corner.right { left: auto; right: var(--out); transform-origin: 100% 50%; }
  .corner.low { top: auto; bottom: max(10px, var(--safe-b)); }
  .corner .key { min-height: 50px; border-radius: 17px; font-size: 10px; letter-spacing: -0.02em; touch-action: none; }
  .corner > :global(.lens) { --rise: 1.2 1.1; border-radius: 17px; }
  /* a tablet */
  @media (min-height: 600px) {
    .landscape .stage { padding: 0 92px; }
    .corner { --out: max(10px, calc(var(--band) - 82px)); width: 74px; border-radius: 24px; }
    .corner .key { min-height: 66px; border-radius: 21px; font-size: 12px; }
    .corner > :global(.lens) { border-radius: 21px; }
    .landscape:not(.kb) .surface { margin-inline: 96px; }
  }

  /* ---- a mouse: the bar hides behind its handle */
  .top { position: absolute; z-index: 20; top: 0; left: 50%; translate: -50% 0; display: grid; justify-items: center; pointer-events: none; }
  .bar { display: flex; align-items: center; gap: 2px; padding: 5px; margin-top: 8px; border-radius: 26px; transform: translateY(calc(-100% - 12px)); transition: transform var(--dur-3) var(--ease-drawer); }
  .bar .key { flex: none; min-width: 62px; padding-inline: 9px; }
  .top.open { pointer-events: auto; } /* also in the gap above the bar: a mouse resting on the edge of the screen would open and close it without end */
  .top.open .bar { transform: none; }
  .handle { position: absolute; top: 0; width: 88px; min-height: 14px; height: 14px; padding: 0; border-radius: 0 0 12px 12px; background: rgba(28, 30, 40, 0.6); box-shadow: none; pointer-events: auto; transition: opacity 160ms ease; }
  .handle span { width: 34px; height: 4px; border-radius: 4px; background: rgba(255, 255, 255, 0.65); }
  .top.open .handle { opacity: 0; pointer-events: none; }
  .wide .notices { top: 82px; }

  @keyframes ripple { from { transform: scale(0.35); opacity: 1; } to { transform: scale(1.3); opacity: 0; } }
  @keyframes drop { from { opacity: 0; transform: translateY(-14px) scale(0.95); } }
  @keyframes rise { from { opacity: 0; transform: translateY(28px); } }
  @keyframes grow { from { opacity: 0; transform: scale(0.8); } }
  @keyframes spin { to { transform: rotate(360deg); } }
</style>
