<script lang="ts">
  import { flushSync, onMount, tick, untrack } from 'svelte'
  import { MediaQuery } from 'svelte/reactivity'
  import { route, navigate, back, inner, live, auth, fmt, setMode, on } from '../lib/state.svelte'
  import { above, backFrom, depth, folderOf, pageOf, sectionOf } from '../lib/pages'
  import Icon from '../lib/Icon.svelte'
  import Dashboard from './Dashboard.svelte'
  import Monitor from './Monitor.svelte'
  import Desktop from './Desktop.svelte'
  import Webcam from './Webcam.svelte'
  import Apps from './Apps.svelte'
  import Files from './Files.svelte'
  import Ai from './Ai.svelte'
  import Tools from './Tools.svelte'
  import Power from './Power.svelte'
  import Notifications from './Notifications.svelte'
  import Settings from './Settings.svelte'
  import Devices from './Devices.svelte'
  import Call from './Call.svelte'
  import Share from './Share.svelte'
  import More from './More.svelte'
  import Now, { openNow } from './Now.svelte'
  import Offline from '../lib/Offline.svelte'
  import CommandPalette from '../lib/CommandPalette.svelte'
  import Jobs from '../lib/Jobs.svelte'
  import { post } from '../lib/api'
  import { attempt, confirm, dialog, toast } from '../lib/confirm.svelte'
  import { camOn, handheld, phone } from '../lib/phone.svelte'
  import { answer, call, hangUp, listen, onPc } from '../lib/call.svelte'
  import { slide } from 'svelte/transition'
  import { cubicOut } from 'svelte/easing'
  import { drag, leave, Mover, project, reduce, rubber, seg, type Part } from '../lib/motion'
  import CallTime from '../lib/CallTime.svelte'
  import RoomLight from '../lib/RoomLight.svelte'
  import { canFullscreen, screenState, toggleFullscreen } from '../lib/fullscreen.svelte'
  import { loadPush } from '../lib/push.svelte'
  import { t, say } from '../lib/i18n'

  // each section has its own badge color, like a settings app: blue stays the color of actions
  const primary = [
    { path: '/', icon: 'dashboard', label: t('Dashboard'), c: 'var(--c-dash)' },
    { path: '/now', icon: 'now', label: t('Now'), c: 'var(--ok)' },
    { path: '/desktop', icon: 'desktop', label: t('Desktop'), c: 'var(--c-desk)' },
    { path: '/apps', icon: 'apps', label: t('Apps'), c: 'var(--c-apps)' },
    { path: '/files', icon: 'folder', label: t('Files'), c: 'var(--c-files)' },
  ]
  // on a phone: five, the ones within the thumb's reach. Now opens from the Dashboard and from More
  const tabs = [...primary.filter(x => x.path !== '/now'), { path: '/more', icon: 'more', label: t('More'), c: '' }]
  const secondary = [
    { path: '/call', icon: 'call', label: t('Call'), c: 'var(--ok)' },
    { path: '/share', icon: 'upload', label: t('Share'), c: 'var(--c-files)' },
    { path: '/devices', icon: 'mic', label: t('Devices'), c: 'var(--c-desk)' },
    { path: '/ai', icon: 'ai', label: t('AI agents'), c: 'var(--c-ai)' },
    { path: '/tools', icon: 'tools', label: t('Tools'), c: 'var(--c-tools)' },
    { path: '/power', icon: 'power', label: t('Power'), c: 'var(--c-power)' },
    { path: '/notifications', icon: 'bell', label: t('Notifications'), c: 'var(--c-bell)' },
    { path: '/settings', icon: 'settings', label: t('Settings'), c: 'var(--c-gear)' },
  ]
  const section = $derived(sectionOf(route.path))
  const isActive = (p: string) => section === p || (p === '/more' && secondary.some(s => s.path === section)) || (p === '/' && section === '/monitor')
  async function resume() {
    const r = await attempt(() => post('/api/mode', { mode: 'active' }))
    if (r) setMode(r)
  }
  // the PC asks for this phone's camera: it starts only if the person here says so
  onMount(() => on('ask-camera', async () => {
    if (document.hidden || !handheld || (phone.cam.state !== 'off' && phone.cam.state !== 'error')) return
    // not in place of a question already there: the finger on its way to that one would start the camera
    if (dialog.confirm || dialog.password || dialog.input) return toast(t('The PC asks to use this device as a webcam.'))
    if (await confirm(t('Use the camera?'), t('The PC asks to use this device as a webcam.'), t('Start'))) { camOn(); navigate('/devices') }
  }))
  onMount(listen)
  onMount(() => { loadPush().catch(() => {}) })
  // what rings a phone with the app closed (Core/Push.cs) shows up here while it is open, unless its own page is in front already
  onMount(() => on('event', e => { if (e.notify && section !== (e.kind === 'agent' ? '/ai' : '/notifications')) toast(say(e), e.level === 'warn' || e.level === 'error' ? e.level : 'ok') }))
  let powerOn = $state(false) // the user asked to switch the PC on: the offline screen takes the page's place
  $effect(() => { if (live.online) powerOn = false })
  // the offline notice promised to keep trying: when the PC answers again after a real outage, say so (a blip of a second stays silent)
  let lostAt = 0
  $effect(() => {
    if (!live.online) lostAt ||= Date.now()
    else { if (lostAt && Date.now() - lostAt > 3000 && !document.hidden) toast(t('Connected to the PC again'), 'ok'); lostAt = 0 }
  })
  // notices open and close by unfolding, so the page below moves with them instead of jumping (global: they go when their outer block goes)
  const unfold = { duration: reduce ? 0 : 280, easing: cubicOut }
  // ---- the pages. At most two at a time: while one takes the place of the other, both are there and move together
  class Page {
    static count = 0
    id = Page.count++
    path = $state('')
    pinned = $state(false) // out of the flow, still where it was in the window
    y: number // how far down it is
    enter: string // how it comes in when it comes alone (CSS)
    constructor(path: string, y = 0, enter = 'none', pinned = false) { this.path = path; this.y = y; this.enter = enter; this.pinned = pinned }
  }
  const compact = new MediaQuery('(max-width: 600px), (max-height: 500px)')
  /** The remote desktop covers the whole window, bars included. */
  const whole = (p: string) => sectionOf(p) === '/desktop'
  let pages = $state.raw([new Page(route.path, 0, '')]) // from the bottom up
  let main: HTMLElement | undefined = $state()
  const els = new Map<number, HTMLElement>()
  const hold = (node: HTMLElement, id: number) => { els.set(id, node); return { destroy: () => { els.delete(id) } } }
  const seen = new Map<string, number>() // how far down each page was when it was left

  /** Two pages on the move: k is 0 while `over` covers `under`, 1 when it has gone. flow: the one that holds the scroll, the other is pinned where it was. */
  let trip = $state.raw<{ over: Page; under: Page; flow: Page; goal: Page; mover: Mover; size: number; side: boolean } | null>(null)
  const current = () => trip?.goal ?? pages[pages.length - 1]

  const pin = (p: Page, top: number, box: DOMRect) => Object.assign(els.get(p.id)!.style, { top: `${top}px`, left: `${box.left}px`, width: `${box.width}px` })
  /** Back where it was; what the page loads may still be on its way, so for a moment it is tried again, unless somebody scrolls. */
  function restore(y: number) {
    scrollTo(0, y)
    if (scrollY >= y - 1) return
    const until = performance.now() + 1500, stop = new AbortController()
    for (const e of ['pointerdown', 'wheel', 'keydown']) addEventListener(e, () => stop.abort(), { signal: stop.signal, passive: true })
    const again = () => { if (stop.signal.aborted || performance.now() > until) return stop.abort(); scrollTo(0, y); if (scrollY < y - 1) requestAnimationFrame(again); else stop.abort() }
    requestAnimationFrame(again)
  }

  /** What each of the two looks like along the way: from the side, up from below, or out of the thing that was touched. */
  function looks(over: HTMLElement, under: HTMLElement, how: 'side' | 'rise' | DOMRect): Part[] {
    const H = innerHeight, o = over.getBoundingClientRect(), u = under.getBoundingClientRect()
    const dim = (k: number) => (0.45 + 0.55 * Math.min(1, Math.max(0, k))).toFixed(3)
    if (how === 'side') return [
      [over, k => ({ transform: `translateX(${(k * 100).toFixed(3)}%)` })],
      [under, k => ({ transform: `translateX(${((k - 1) * 30).toFixed(3)}%)`, opacity: dim(k) })],
    ]
    under.style.transformOrigin = `50% ${H / 2 - u.top}px`
    const sink: Part = [under, k => ({ transform: `scale(${(0.93 + 0.07 * k).toFixed(4)})`, opacity: dim(k) })]
    if (how === 'rise') return [[over, k => ({ transform: `translateY(${(k * H).toFixed(1)}px)` })], sink]
    const r = how, top = Math.max(0, o.top), at = top - o.top, tall = over.offsetHeight, s = r.width / o.width
    over.style.transformOrigin = `0 ${at}px`
    return [[over, k => {
      const z = 1 + (s - 1) * k, low = Math.max(0, tall - at - H) + Math.max(0, H - r.height / s) * k
      return { transform: `translate(${((r.left - o.left) * k).toFixed(1)}px, ${((r.top - top) * k).toFixed(1)}px) scale(${z.toFixed(4)})`,
        clipPath: `inset(${at}px 0 ${low.toFixed(1)}px 0 round ${((26 * Math.min(1, k * 4)) / z).toFixed(1)}px)`, opacity: Math.min(1, (1 - k) * 3.2).toFixed(3) }
    }], sink]
  }
  /** The thing on the page below that the one above was opened from (data-zoom), if it is in sight. */
  function source(under: HTMLElement, path: string) {
    const all = [...under.querySelectorAll<HTMLElement>('[data-zoom]')]
    const r = (all.find(n => n.dataset.zoom === path) ?? all.find(n => pageOf(n.dataset.zoom!) === pageOf(path)))?.getBoundingClientRect()
    return r && r.width && r.bottom > 40 && r.top < innerHeight - 40 ? r : null
  }

  /** Two pages take their places. was: the one on the screen until now, at `box`. flow: the one that holds the scroll. */
  function begin(over: Page, under: Page, was: Page, flow: Page, box: DOMRect, base: number, side = false) {
    const o = els.get(over.id), u = els.get(under.id)
    if (!o || !u) return false
    if (flow !== was) scrollTo(0, flow.y)
    else { // the new one waits below, at the height it was left at; what it loads can change how far that is
      const n = els.get(under.id)!
      const place = () => pin(under, base - Math.min(under.y, Math.max(0, base + n.offsetHeight - innerHeight)), box)
      place()
      const ro = new ResizeObserver(() => { trip?.flow === flow ? place() : ro.disconnect() })
      ro.observe(n)
    }
    const r = o.getBoundingClientRect()
    o.style.setProperty('--ox', `${-r.left}px`)
    o.style.setProperty('--oy', `${-r.top}px`)
    const how = side ? 'side' : ['/now', '/call'].includes(sectionOf(over.path)) ? 'rise' : source(u, over.path) ?? (compact.current ? 'side' : 'rise')
    const mover = new Mover(was === over ? 0 : 1, looks(o, u, how), 0.0015)
    mover.set(mover.x)
    trip = { over, under, flow, goal: flow, size: how === 'side' ? box.width : innerHeight, side: how === 'side', mover }
    return true
  }
  /** Sends the two pages to where they are going, and cleans up when they are there. */
  async function run(goal: Page, how: { v?: number; response?: number } = {}) {
    if (!trip) return
    trip = { ...trip, goal }
    const mine = trip.mover
    if (await mine.to(goal === trip.over ? 0 : 1, { response: 0.3, ...how }) && trip?.mover === mine) land()
  }
  function land() {
    const t = trip
    if (!t) return
    t.mover.clear()
    for (const p of [t.over, t.under]) { const n = els.get(p.id); if (n) Object.assign(n.style, { transformOrigin: '', top: '', left: '', width: '' }) }
    flushSync(() => { t.goal.pinned = false; trip = null; pages = [t.goal] })
    if (t.goal !== t.flow) restore(t.goal.y)
    dispatchEvent(new Event('resize')) // what measured itself on the way was smaller, or elsewhere
  }

  $effect.pre(() => { const path = route.path; queueMicrotask(() => arrive(path)) }) // not inside the effect: pages are put in place at once (flushSync)
  async function arrive(path: string) {
    const from = current()
    if (pageOf(from.path) === pageOf(path)) { from.path = path; return }
    if (trip) {
      const other = trip.over === from ? trip.under : trip.over
      if (pageOf(other.path) === pageOf(path)) { other.path = path; run(other); return } // turned round half way
      land() // on to a third page: the one we were going to is where we are
    }
    const d = depth(path) - depth(from.path), y = d < 0 ? seen.get(path) ?? 0 : 0
    from.y = scrollY
    seen.set(from.path, scrollY)
    const travels = !reduce && !route.shown && !document.hidden && d !== 0 && (compact.current || whole(path) || whole(from.path) || sectionOf(d > 0 ? path : from.path) === '/monitor')
    const box = els.get(from.id)?.getBoundingClientRect()
    if (!travels || !box) {
      pages = [new Page(path, y, route.shown ? 'none' : d ? (d > 0 ? 'deeper' : 'higher') : compact.current ? (order(path) < order(from.path) ? 'before' : 'after') : '')]
      await tick()
      restore(y)
      return
    }
    const next = new Page(path, y), [over, under] = d < 0 ? [from, next] : [next, from]
    pin(from, box.top, box)
    from.pinned = true
    pages = [under, over]
    await tick()
    if (pages[0] === under && begin(over, under, from, next, box, box.top + from.y)) run(next)
  }
  const order = (p: string) => [...tabs, ...secondary].findIndex(x => x.path === sectionOf(p))

  // where "back" leads, on the pages that have something above
  const upPath = $derived(backFrom(route.path, route.from))
  const labelOf = (p: string) => folderOf(p).split('\\').filter(Boolean).pop() ?? [...primary, ...secondary].find(x => x.path === sectionOf(p))?.label ?? t('More')
  const up = $derived(upPath && !whole(route.path) && section !== '/now' ? { path: upPath, label: labelOf(upPath) } : null)

  const closing = $derived(inner.path === route.path ? inner.close : null)

  // a finger that goes right, anywhere on the page, takes it away and uncovers the one below; Now is pulled down instead. In the remote desktop,
  // where it does nothing on the PC (data-own: the touchpad, the keys, the picture touched directly).
  // The edge of the screen belongs to the phone, which has a gesture of its own there
  $effect(() => {
    if (!main) return
    const gesture = (axis: 'x' | 'y') => {
      let was: Page, held = 0 // held: how far the page had already gone when it was caught
      return drag(main!, {
        axis,
        can: (dir, at) => {
          if (trip) return axis === 'x' && trip.side // caught half way
          if (dir < 0 || !compact.current || !upPath) return false
          if (axis === 'x' && closing && at.clientX > 34) { closing(); return false }
          return axis === 'y' ? section === '/now' && scrollY <= 0 : section !== '/now' && at.clientX > 34
        },
        start: () => {
          held = 0
          if (trip) { held = trip.mover.x * trip.size; trip.mover.set(trip.mover.x); return }
          was = current()
          const under = new Page(upPath!, seen.get(upPath!) ?? 0, 'none', true), box = els.get(was.id)!.getBoundingClientRect()
          flushSync(() => { pages = [under, was] })
          begin(was, under, was, was, box, box.top + scrollY, axis === 'x')
        },
        move: d => { if (trip) { const x = held + d; trip.mover.set((x < 0 ? rubber(x, trip.size) / 4 : x) / trip.size) } },
        end: (d, v, lost) => {
          if (!trip) return
          const { over, under, goal, size } = trip, away = lost ? goal === under : held + d + project(v) > size / 2, to = away ? under : over
          if (to !== goal) {
            trip = { ...trip, goal: to }
            if (away) { seen.set(over.path, over.y = scrollY); back(under.path) } else navigate(over.path)
          }
          run(to, { v: v / size, response: 0.28 })
        },
      })
    }
    const off = [gesture('x'), gesture('y')]
    return () => off.forEach(f => f())
  })

  // ---- the bars. The title moves up into the bar when the page's own has gone under it; the tab bar never moves nor changes size
  let stuck = $state(false), title = $state('')
  function onscroll() {
    if (trip) return
    if (main?.querySelector('.editbar')) { stuck = scrollY > 4; title = ''; return } // blocks being arranged: only what passes behind their bar is covered
    const h = els.get(current().id)?.querySelector('h1')
    stuck = !!h && h.getBoundingClientRect().bottom < 34 + (parseFloat(getComputedStyle(bar!).paddingTop) || 0)
    if (stuck) title = h!.textContent ?? ''
  }
  let bar: HTMLElement | undefined = $state()
  $effect(() => { pages; if (trip) stuck = false; requestAnimationFrame(onscroll) })
  /** While the phone's keyboard is up the tab bar stays behind it: on an iPhone it would come up above the keys as the page scrolls. */
  function behind(node: HTMLElement) {
    const v = visualViewport
    if (!v) return
    const set = () => node.classList.toggle('typing', innerHeight - v.height > 120)
    set()
    v.addEventListener('resize', set)
    return { destroy() { v.removeEventListener('resize', set) } }
  }
  /** A tab again: up to its root, then up to its top. */
  function toTab(path: string, e: MouseEvent) {
    e.preventDefault()
    if (route.path === path) scrollTo({ top: 0, behavior: reduce ? 'auto' : 'smooth' })
    else path === '/now' ? openNow() : navigate(path)
  }

  // the PC's state, always in sight in the sidebar
  const pcState = $derived(!live.online ? 'offline' : auth.mode === 'paused' ? 'paused' : 'online')
  // the selection lens: one pane of glass that glides to the current section instead of a highlight that blinks between rows
  let sideNav: HTMLElement | undefined = $state()
  let sideLens = $state(''), lensReady = $state(false)
  function place() {
    const s = [...sideNav?.querySelectorAll<HTMLElement>('a.item[aria-current="page"]') ?? []].find(a => a.offsetParent) // "More" stands for the sections the short rail has no room for
    sideLens = s ? `transform: translate(${s.offsetLeft}px, ${s.offsetTop}px); width: ${s.offsetWidth}px; height: ${s.offsetHeight}px` : 'opacity: 0'
  }
  $effect(() => {
    section
    place()
    requestAnimationFrame(() => (lensReady = true))
    const ro = new ResizeObserver(place)
    if (sideNav) ro.observe(sideNav)
    return () => ro.disconnect()
  })
  const pcLine = $derived(pcState === 'offline' ? t('Unreachable') : pcState === 'paused' ? t('Paused') : live.metrics ? t('On for {time}', { time: fmt.duration(live.metrics.uptime) }) : t('On'))
  let palette: CommandPalette | undefined = $state()
  let paletteOpen = $state(false)
</script>

<!-- F11 also in the PC's own window (WebView2 does not handle it); Ctrl+K opens the quick Command Palette (not inside Remote Desktop or xterm) -->
<svelte:window {onscroll} onkeydown={e => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
    if (section === '/desktop' || (document.activeElement as HTMLElement | null)?.closest?.('.xterm')) return
    e.preventDefault()
    paletteOpen ? (paletteOpen = false) : palette?.show()
    return
  }
  if (e.key === 'F11' && canFullscreen) { e.preventDefault(); toggleFullscreen() }
}} />

<div class="shell" class:immersive={whole(route.path) || section === '/now'} class:called={call.state !== 'off' && section !== '/call' && !whole(route.path)}>
  <nav class="side glass-bar" aria-label={t('Sections')} bind:this={sideNav}>
    <span class="pane" class:ready={lensReady} style={sideLens} aria-hidden="true"></span>
    <div class="brand">
      <span class="pc"><Icon name="desktop" size={18} /><span class="led {pcState === 'offline' ? 'off' : pcState}"></span></span>
      <span class="who"><span class="ellipsis name">{auth.machine}</span><span class="ellipsis small faint">{pcLine}</span></span>
    </div>
    <button type="button" class="item cmd-btn" onclick={() => palette?.show()} aria-label={t('Quick command')}>
      <span class="gl"><Icon name="search" size={17} stroke={2} /></span>
      <span class="label">{t('Quick command')}</span>
      <kbd class="shortcut">Ctrl K</kbd>
    </button>
    {#each [...primary, ...secondary] as item, i}
      {#if i === primary.length}<div class="gap" role="separator"></div>{/if}
      <a href={item.path} class="item" class:secondary={i >= primary.length} aria-current={isActive(item.path) ? 'page' : undefined}
        onclick={e => { e.preventDefault(); item.path === '/now' ? openNow() : navigate(item.path) }}>
        <span class="gl"><Icon name={item.icon} size={19} stroke={1.9} /></span>
        <span class="label">{item.label}</span>
        {#if item.path === '/notifications' && live.unread > 0}<span class="count" role="img" aria-label={t('{n} unread', { n: live.unread })}>{live.unread > 99 ? '99+' : live.unread}</span>{/if}
      </a>
    {/each}
    <a href="/more" class="item more" aria-current={isActive('/more') ? 'page' : undefined}
      onclick={e => { e.preventDefault(); navigate('/more') }}>
      <span class="gl"><Icon name="more" size={19} /></span><span class="label">{t('More')}</span>
      {#if live.unread > 0}<span class="count dot"></span>{/if}
    </a>
    {#if canFullscreen}
      <button class="item full" aria-pressed={screenState.full} onclick={toggleFullscreen}>
        <span class="gl"><Icon name="fullscreen" size={19} stroke={1.9} /></span><span class="label">{screenState.full ? t('Exit full screen') : t('Full screen')}</span>
      </button>
    {/if}
  </nav>

  <main bind:this={main}>
    {#if !live.online}
      {#if powerOn}<Offline />{:else}
        <div class="offline" role="status" transition:slide|global={unfold}><Icon name="info" size={18} /><span class="long">{t('The PC does not respond. It may be off, asleep or offline. Trying again automatically.')}</span><span class="short">{t('The PC does not respond.')}</span>
          <button class="tinted" onclick={() => (powerOn = true)}>{t('Turn on')}</button></div>
      {/if}
    {/if}
    {#if live.online && auth.mode === 'paused' && section !== '/' && section !== '/desktop'}
      <div class="offline paused" role="status" transition:slide|global={unfold}><Icon name="pause" size={18} /><span class="long">{t('PC paused: monitoring and previews are stopped, the data here may be out of date.')}</span><span class="short">{t('PC paused')}</span>
        <button class="tinted" onclick={resume}>{t('Resume')}</button></div>
    {/if}
    <header class="bar" class:stuck class:deep={depth(route.path) > 1} bind:this={bar}>
      {#if up}<a class="back-link glass-bar" aria-label={closing ? t('Back') : t('Back: {page}', { page: up.label })} href={up.path} onclick={e => { e.preventDefault(); closing ? closing() : back(up.path) }} in:leave={{ scale: 0.5, duration: 260 }} out:leave={{ scale: 0.5 }}><Icon name="back" size={22} stroke={2.2} /></a>{/if}
      <span class="title" aria-hidden="true">{title}</span>
    </header>
    {#if !(powerOn && !live.online)}
    {#each pages as p (p.id)}
    {@const at = sectionOf(p.path)}
    <div class="view" class:pinned={p.pinned} class:moving={trip} class:over={trip?.over === p} class:whole={whole(p.path)} class:bare={at === '/now'} class:sub={depth(p.path) > 0} data-enter={p.enter} use:hold={p.id}>
    {#if trip?.over === p && !whole(p.path)}<RoomLight inside />{/if}
    {#if at === '/'}<Dashboard />
    {:else if at === '/monitor'}<Monitor path={p.path} />
    {:else if at === '/desktop'}{#if p.path === '/desktop/webcam'}<Webcam />{:else}<Desktop extra={p.path === '/desktop/extra'} />{/if}
    {:else if at === '/apps'}<Apps />
    {:else if at === '/files'}<Files path={p.path} />
    {:else if at === '/ai'}<Ai />
    {:else if at === '/tools'}<Tools />
    {:else if at === '/power'}<Power />
    {:else if at === '/notifications'}<Notifications />
    {:else if at === '/settings'}<Settings path={p.path} />
    {:else if at === '/now'}<Now />
    {:else if at === '/devices'}<Devices />
    {:else if at === '/call'}<Call />
    {:else if at === '/share'}<Share />
    {:else if at === '/more'}<More items={[primary[1], ...secondary]} onpalette={() => palette?.show()} />
    {:else}<div class="page narrow"><div class="page-head"><h1>{t('Page not found')}</h1></div>
      <div class="card lost"><p>{t('There is nothing at this address: the link may be old or incomplete.')}</p><button class="primary" onclick={() => navigate('/')}>{t('Back to the dashboard')}</button></div></div>
    {/if}
    </div>
    {/each}
    {/if}
  </main>

  <nav class="tabs glass-bar" aria-label={t('Sections')} use:seg use:behind>
    {#each tabs as item (item.path)}
      <a href={item.path} class="tab" draggable="false" aria-current={isActive(item.path) ? 'page' : undefined} onclick={e => toTab(item.path, e)}>
        <Icon name={item.icon} size={24} stroke={1.9} />
        <span>{item.label}</span>
        {#if item.path === '/more' && live.unread > 0}<span class="count dot"></span>{/if}
      </a>
    {/each}
  </nav>
</div>

<CommandPalette bind:this={palette} bind:open={paletteOpen} />
<Jobs />
{#if call.state !== 'off' && section !== '/call'}
  <div class="callbar glass-bar" role={call.state === 'ringing' ? 'alertdialog' : 'status'} aria-label={call.state === 'ringing' ? t('Incoming call') : t('Call')}>
    <Icon name="call" size={20} /><b class="grow num" class:ellipsis={call.state === 'ringing'}>{#if call.state === 'ringing'}{onPc ? t('The phone is calling') : t('The PC is calling')}{:else if call.state === 'live'}<CallTime />{:else}…{/if}</b>
    {#if call.state === 'ringing'}<button class="primary" onclick={() => { answer(); navigate('/call') }}>{t('Answer')}</button>
    {:else}<button onclick={() => navigate('/call')}>{t('Open')}</button>{/if}
    <button class="danger" onclick={() => hangUp()}>{call.state === 'ringing' ? t('Decline') : t('Hang up')}</button>
  </div>
{/if}

<style>
  .callbar { position: fixed; z-index: 70; top: calc(8px + var(--safe-t)); left: calc(50% + var(--rail) / 2); transform: translateX(-50%); width: min(480px, calc(100vw - var(--rail) - 24px)); display: flex; align-items: center; gap: 10px;
    padding: 10px 12px 10px 16px; border-radius: var(--radius-xl); }
  .callbar .grow { flex: 1; min-width: 0; }
  /* the pages go down below it: for them the top of the screen is where it ends */
  .shell.called { --safe-t: calc(env(safe-area-inset-top, 0px) + 76px); }
  .lost { display: grid; gap: 16px; justify-items: start; }
  .shell { display: flex; min-height: 100%; }
  /* the rail or sidebar takes the left inset; the right one (notch when the phone is turned the other way) is main's */
  /* clip, not hidden: a page sliding in must not add a sideways scroll, and sticky children keep working */
  main { flex: 1; min-width: 0; overflow-x: clip; }
  .view { padding: var(--safe-t) var(--safe-r) 0 0; }
  /* these place their own bars inside the safe areas */
  .view.bare, .view.whole { padding: 0; }
  .view.whole { position: fixed; inset: 0; }
  /* on the move: each a layer of its own; the one above brings its share of the room, so that it covers the one below */
  .view.moving { min-height: 100vh; min-height: 100lvh; isolation: isolate; will-change: transform, opacity; }
  .view.pinned { position: fixed; }
  /* beside a rail the pages travel in their own column, not over it (overflow does not clip what is fixed) */
  @media (min-width: 601px), (max-height: 500px) { main:has(> .moving):not(:has(> .whole)) { clip-path: inset(-100vh 0); } }
  .view.over { box-shadow: 0 0 70px -10px rgba(0, 0, 0, 0.55); }

  /* the bar above the page takes no room: a round button to go back, and the title once the page's own has gone up under it */
  .bar { position: sticky; top: 0; z-index: 45; height: 0; padding-top: var(--safe-t); margin-bottom: calc(-1 * var(--safe-t)); pointer-events: none; }
  .bar::before { content: ''; position: absolute; inset: 0 0 auto; height: calc(var(--safe-t) + 66px); opacity: 0; transition: opacity var(--dur-3) var(--ease);
    background: linear-gradient(color-mix(in srgb, var(--bg) 82%, transparent) 40%, transparent); -webkit-backdrop-filter: blur(14px); backdrop-filter: blur(14px); -webkit-mask-image: linear-gradient(#000 55%, transparent); mask-image: linear-gradient(#000 55%, transparent); }
  .bar.stuck::before { opacity: 1; }
  .title { position: absolute; top: calc(var(--safe-t) + 6px); left: 64px; right: 64px; line-height: 44px; text-align: center; font-size: var(--fs-head); font-weight: 650; letter-spacing: var(--track-2, -0.015em); overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
    opacity: 0; transform: translateY(10px); transition: opacity var(--dur-2) var(--ease), transform 380ms var(--settle); }
  .stuck .title { opacity: 1; transform: none; }
  /* blocks being arranged have a bar of their own in that place (BlockBoard): this one only covers the page behind it */
  main:has(:global(.editbar)) > .bar { z-index: 39; }
  main:has(:global(.editbar)) > .bar > * { visibility: hidden; }
  .bar .back-link { position: absolute; top: calc(var(--safe-t) + 6px); left: 12px; width: 44px; height: 44px; margin: 0; padding: 0 2px 0 0; display: none; place-items: center; border-radius: 50%; color: var(--text); pointer-events: auto; }

  /* desktop: a floating pane of glass, inset from the window edges. radius 26, padding 10: rows and lens are 16 */
  .side {
    --w: 248px;
    position: sticky; top: 12px; width: var(--w); flex-shrink: 0; margin: 12px 0 12px calc(12px + var(--safe-l));
    height: calc(100vh - 24px); height: calc(100dvh - 24px); overflow-y: auto; scrollbar-width: none;
    padding: 12px 10px; display: flex; flex-direction: column; gap: 1px; border-radius: 26px; isolation: isolate;
  }
  .pane { position: absolute; left: 0; top: 0; z-index: -1; border-radius: var(--radius-in); background: var(--lens); box-shadow: var(--lens-edge); pointer-events: none; }
  /* it glides from row to row; the first time it is simply there */
  .pane.ready { transition: transform 420ms var(--settle), width 420ms var(--settle), height 420ms var(--settle), opacity var(--dur-2) ease; }
  .brand { display: flex; align-items: center; gap: 11px; padding: 6px 8px 18px; min-width: 0; }
  .pc { position: relative; width: 36px; height: 36px; flex-shrink: 0; border-radius: 11px; display: grid; place-items: center; color: var(--text-2);
    background: var(--surface-2); box-shadow: inset 0 0 0 1px var(--sep); }
  .led { position: absolute; right: -2px; bottom: -2px; width: 11px; height: 11px; border-radius: 50%; background: var(--ok); box-shadow: 0 0 0 2.5px var(--surface-solid);
    transition: background-color var(--dur-3) var(--ease); }
  .led.paused { background: var(--warn); }
  .led.off { background: var(--text-3); }
  .who { display: grid; min-width: 0; line-height: 1.3; }
  .who .name { font-weight: 640; font-size: var(--fs-sub); letter-spacing: 0.02em; }
  .gap { height: 1px; margin: 10px 12px; background: var(--sep); flex: none; }
  .item { display: flex; align-items: center; gap: 12px; padding: 9px 12px; border-radius: var(--radius-in); color: var(--text-2); position: relative; font-size: var(--fs-body); font-weight: 520;
    letter-spacing: -0.005em; transition: color var(--dur-2) var(--ease), transform var(--dur-1) var(--ease); -webkit-touch-callout: none; user-select: none; }
  .gl { display: grid; place-items: center; width: 22px; flex: none; }
  /* last in the bar, away from the sections */
  .item.full { margin-top: auto; justify-content: flex-start; background: none; box-shadow: none; border: 0; font: inherit; font-size: var(--fs-body); font-weight: 520; text-align: left; cursor: pointer; }
  /* a field to search in, not a section that is open */
  .item.cmd-btn { margin-bottom: 6px; color: var(--text-3); background: none; box-shadow: inset 0 0 0 1px var(--sep); border: 0; font: inherit; font-size: var(--fs-sub); font-weight: 520; text-align: left; cursor: pointer; }
  .shortcut { margin-left: auto; padding: 1px 6px; border-radius: 6px; font-size: 11px; font-family: ui-monospace, monospace; color: var(--text-3); background: var(--surface); border: 1px solid var(--sep); }
  .item:active { transform: scale(0.97); }
  .item[aria-current='page'] { color: var(--text); font-weight: 600; }
  .item[aria-current='page'] .gl { color: var(--accent-text); }
  @media (hover: hover) and (pointer: fine) { .item:not([aria-current='page']):hover { color: var(--text); background: var(--surface-hover); } }
  .count { margin-left: auto; min-width: 20px; height: 20px; padding: 0 6px; border-radius: var(--pill); background: var(--bad); color: #fff; font-size: 11.5px; font-weight: 650;
    display: grid; place-items: center; font-variant-numeric: tabular-nums; animation: count-in var(--dur-3) var(--ease-out); }
  /* a new badge grows out of its own dot; never from nothing */
  @keyframes count-in { from { opacity: 0; transform: scale(0.6); } }
  .count.dot { min-width: 9px; width: 9px; height: 9px; padding: 0; }
  .tabs, .item.more { display: none; }

  /* it takes the safe area at the top on itself, and gives back as much below: the bar and the page after it keep their own. All in its margins, which unfold with it */
  .offline { margin: calc(14px + var(--safe-t)) 32px calc(8px - var(--safe-t)); padding: 10px 10px 10px 14px; border-radius: var(--radius-l); font-size: var(--fs-sub);
    background: color-mix(in srgb, var(--warn) 11%, var(--surface)); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--warn) 26%, transparent);
    display: flex; align-items: center; gap: 12px; }
  .offline > :global(svg) { color: var(--warn); flex-shrink: 0; }
  main:not(:has(> .whole)) > .offline { position: relative; z-index: 1; }
  .offline span { flex: 1; }
  .offline .short { display: none; }
  @media (max-width: 1023px) { .offline { margin-inline: 20px; } }
  @media (max-width: 380px) { .offline .long { display: none; } .offline .short { display: inline; } }

  /* tablet and phone landscape: a floating rail of glyphs with their names */
  @media (max-width: 1023px), (max-height: 500px) {
    /* the left inset is added to the width, never taken from it: a notch must not squeeze the items (landscape bug of 04/12) */
    .side { --w: 96px; top: 10px; margin: 10px 0 10px calc(8px + var(--safe-l)); height: calc(100dvh - 20px); padding: 10px 5px; border-radius: 26px; align-items: stretch; }
    .pane { border-radius: 19px; }
    .brand { justify-content: center; padding: 2px 0 10px; }
    .who { display: none; }
    .pc { width: 36px; height: 36px; }
    .item { flex-direction: column; gap: 4px; padding: 9px 0 7px; font-size: 10.5px; font-weight: 560; text-align: center; min-width: 0; border-radius: 19px; letter-spacing: -0.015em; }
    .item.full { justify-content: center; font-size: 10.5px; font-weight: 560; text-align: center; }
    .item .label { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
    .item.cmd-btn { width: 42px; height: 36px; padding: 0; margin: 0 auto 4px; justify-content: center; border-radius: 12px; }
    .item.cmd-btn .label, .shortcut { display: none; }
    .count { position: absolute; top: 4px; right: 12px; min-width: 18px; height: 18px; font-size: 10.5px; padding: 0 5px; }
    .count.dot { top: 6px; right: 20px; }
    .gap { margin: 6px 12px; }
  }
  /* a window of the PC not high enough for all the names with their air: closer, and lower still only the glyphs */
  @media (pointer: fine) and (max-width: 1023px) and (min-height: 501px) and (max-height: 920px) {
    .brand { padding-bottom: 4px; }
    .item { gap: 1px; padding: 4px 0 3px; line-height: 1.25; border-radius: 14px; }
    .item.cmd-btn { height: 32px; }
    .pane { border-radius: 14px; }
    .gap { margin: 4px 12px; }
  }
  @media (pointer: fine) and (max-width: 1023px) and (min-height: 661px) and (max-height: 740px) {
    .brand, .item.cmd-btn { margin-bottom: 0; padding-bottom: 0; }
    .item { padding: 3px 0 2px; line-height: 1.15; }
    .gap { margin: 2px 12px; }
  }
  @media (pointer: fine) and (max-width: 1023px) and (min-height: 501px) and (max-height: 660px) {
    .item .label { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
  }
  @media (max-height: 500px) {
    .side { --w: 84px; }
    .shell.immersive .side { display: none; }
    .brand { display: none; }
    .item.secondary, .gap { display: none; }
    .item.more { display: flex; }
    .side { justify-content: center; gap: 4px; }
  }
  /* very short landscape phones: six sections fit only as glyphs (the names stay for screen readers) */
  @media (max-height: 420px) {
    .item { padding: 8px 2px; }
    .item .label { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
  }

  /* a page with something above it: its title sits beside the button, one row for both */
  .view.sub :global(.page-head) { min-height: 44px; }
  @media (max-width: 600px), (max-height: 500px) {
    .bar .back-link { display: grid; }
    .view.sub > :global(.page) { padding-top: 6px; }
    .view.sub :global(.page-head) { padding-left: 52px; }
    .view.sub :global(.page-head h1) { font-size: 25px; }
  }
  @media (min-width: 601px) and (min-height: 501px) {
    /* button, title and content start from the same margin, that of .page (app.css) */
    .bar { --edge-x: calc(max(0px, (100% - 1280px) / 2) + var(--page-x)); }
    .bar.deep .back-link { display: grid; top: calc(var(--safe-t) + var(--page-y)); left: var(--edge-x); transition: translate 380ms var(--settle); }
    .bar.deep.stuck .back-link { translate: 0 calc(6px - var(--page-y)); }
    .bar.deep ~ .view.sub :global(.page-head) { padding-left: 56px; }
    .title { text-align: left; left: var(--edge-x); }
    .bar.deep .title { left: calc(var(--edge-x) + 56px); }
    /* a bar of its own, or the title looks like one more heading of the page */
    .bar::before { height: calc(var(--safe-t) + 56px); background: color-mix(in srgb, var(--bg) 86%, transparent); border-bottom: 1px solid var(--sep); -webkit-mask-image: none; mask-image: none; }
  }

  /* phone portrait: a floating glass tab bar within thumb reach. radius 30, padding 6: the lens is 24 */
  @media (max-width: 600px) and (min-height: 501px) {
    .side { display: none; }
    .tabs {
      display: grid; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); position: fixed; z-index: 50; isolation: isolate;
      left: calc(16px + var(--safe-l)); right: calc(16px + var(--safe-r)); bottom: calc(8px + var(--safe-b));
      padding: 5px; border-radius: 32px; transition: transform 460ms var(--settle), opacity var(--dur-2) var(--ease), visibility 0s;
    }
    .tabs > :global(.lens) { border-radius: 27px; }
    /* only with a field in use: a height the phone gets wrong must not take the bar away */
    :global(html:has(input:focus, textarea:focus)) .tabs:global(.typing) { visibility: hidden; }
    /* the remote desktop has the whole screen; its own "Exit" leads back */
    .shell.immersive .tabs { transform: translateY(calc(100% + 40px)); opacity: 0; visibility: hidden; transition: transform 460ms var(--settle), opacity 300ms var(--ease), visibility 0s 460ms; }
    .tab { display: flex; flex-direction: column; align-items: center; gap: 1px; font-size: 10.5px; font-weight: 620; color: var(--text-2); position: relative; min-width: 0;
      padding: 7px 0 6px; border-radius: 27px; transition: color var(--dur-2) var(--ease); -webkit-touch-callout: none; user-select: none; -webkit-user-select: none; }
    .tab :global(svg) { transition: scale 520ms var(--bounce); }
    .tab:active :global(svg) { scale: 0.84; transition-duration: 100ms; }
    .tab[aria-current='page'] { color: var(--accent-text); }
    :global(.tabs.carried) .tab { color: var(--text-2); }
    :global(.tabs.carried .tab[data-over]) { color: var(--accent-text); }
    .tab span:not(.count) { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .tab .count { position: absolute; top: 6px; right: calc(50% - 17px); margin: 0; }
    .offline { margin: calc(10px + var(--safe-t)) 14px calc(6px - var(--safe-t)); }
  }
</style>
