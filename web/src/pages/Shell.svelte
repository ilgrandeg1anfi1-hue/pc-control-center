<script lang="ts">
  import { onMount, untrack } from 'svelte'
  import { route, navigate, live, auth, fmt, setMode, on } from '../lib/state.svelte'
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
  import More from './More.svelte'
  import Now, { openNow } from './Now.svelte'
  import Offline from '../lib/Offline.svelte'
  import CommandPalette from '../lib/CommandPalette.svelte'
  import Jobs from '../lib/Jobs.svelte'
  import { post } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { camOn, handheld, phone } from '../lib/phone.svelte'
  import { answer, call, hangUp, listen, onPc } from '../lib/call.svelte'
  import { slide } from 'svelte/transition'
  import { cubicOut } from 'svelte/easing'
  import { reduce } from '../lib/motion'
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
  const secondary = [
    { path: '/call', icon: 'phone', label: t('Call'), c: 'var(--ok)' },
    { path: '/devices', icon: 'mic', label: t('Devices'), c: 'var(--c-desk)' },
    { path: '/ai', icon: 'ai', label: t('AI agents'), c: 'var(--c-ai)' },
    { path: '/tools', icon: 'tools', label: t('Tools'), c: 'var(--c-tools)' },
    { path: '/power', icon: 'power', label: t('Power'), c: 'var(--c-power)' },
    { path: '/notifications', icon: 'bell', label: t('Notifications'), c: 'var(--c-bell)' },
    { path: '/settings', icon: 'settings', label: t('Settings'), c: 'var(--c-gear)' },
  ]
  const section = $derived('/' + (route.path.split('/')[1] ?? ''))
  const isActive = (p: string) => section === p || (p === '/more' && secondary.some(s => s.path === section))
  async function resume() {
    const r = await attempt(() => post('/api/mode', { mode: 'active' }))
    if (r) setMode(r)
  }
  // the PC asks for this phone's camera: it starts only if the person here says so
  onMount(() => on('ask-camera', async () => {
    if (document.hidden || !handheld || (phone.cam.state !== 'off' && phone.cam.state !== 'error')) return
    if (await confirm(t('Use the camera?'), t('The PC asks to use this device as a webcam.'), t('Start'))) { camOn(); navigate('/devices') }
  }))
  onMount(listen)
  onMount(() => { loadPush().catch(() => {}) })
  // what rings a phone with the app closed (Core/Push.cs) shows up here while it is open, unless its own page is in front already
  onMount(() => on('event', e => { if (e.notify && section !== (e.kind === 'agent' ? '/ai' : '/notifications')) toast(say(e), e.level === 'warn' ? 'warn' : 'ok') }))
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
  // where "back" leads on phones and the landscape rail, where these pages have no entry of their own on screen
  const parent = $derived(secondary.some(s => s.path === section) ? { path: '/more', label: t('More') } : section === '/monitor' ? { path: '/', label: t('Dashboard') } : null)
  // the PC's state, always in sight in the sidebar
  const pcState = $derived(!live.online ? 'offline' : auth.mode === 'paused' ? 'paused' : 'online')
  // the selection lens: one pane of glass that glides to the current section instead of a highlight that blinks between rows
  let sideNav: HTMLElement | undefined = $state()
  let tabNav: HTMLElement | undefined = $state()
  let sideLens = $state(''), tabLens = $state(''), lensReady = $state(false)
  function place() {
    const s = sideNav?.querySelector<HTMLElement>('a.item[aria-current="page"]')
    sideLens = s && s.offsetParent ? `transform: translate(${s.offsetLeft}px, ${s.offsetTop}px); width: ${s.offsetWidth}px; height: ${s.offsetHeight}px` : 'opacity: 0'
    const t = tabNav?.querySelector<HTMLElement>('a.tab[aria-current="page"]')
    tabLens = t && t.offsetParent ? `transform: translateX(${t.offsetLeft}px); width: ${t.offsetWidth}px; height: ${t.offsetHeight}px; top: ${t.offsetTop}px` : 'opacity: 0'
  }
  $effect(() => {
    section
    place()
    requestAnimationFrame(() => (lensReady = true))
    const ro = new ResizeObserver(place)
    if (sideNav) ro.observe(sideNav)
    if (tabNav) ro.observe(tabNav)
    return () => ro.disconnect()
  })
  // drill-down direction, for a page that arrives from the side it will leave by: deeper pages (the ones with a back link) push in, going back pops
  const depth = (s: string) => (s === '/monitor' || secondary.some(x => x.path === s) ? 1 : 0)
  let prevSection = $state(untrack(() => section))
  let dir = $state<'push' | 'pop' | undefined>(undefined)
  $effect(() => {
    const s = section
    const prev = untrack(() => prevSection)
    if (s !== prev) {
      const d = depth(s) - depth(prev)
      dir = d > 0 ? 'push' : d < 0 ? 'pop' : undefined
      prevSection = s
    }
  })
  const pcLine = $derived(pcState === 'offline' ? t('Unreachable') : pcState === 'paused' ? t('Paused') : live.metrics ? t('On for {time}', { time: fmt.duration(live.metrics.uptime) }) : t('On'))
  let palette: CommandPalette | undefined = $state()
  let paletteOpen = $state(false)
</script>

<!-- F11 also in the PC's own window (WebView2 does not handle it); Ctrl+K opens the quick Command Palette (not inside Remote Desktop or xterm) -->
<svelte:window onkeydown={e => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
    if (section === '/desktop' || (document.activeElement as HTMLElement | null)?.closest?.('.xterm')) return
    e.preventDefault()
    paletteOpen ? (paletteOpen = false) : palette?.show()
    return
  }
  if (e.key === 'F11' && canFullscreen) { e.preventDefault(); toggleFullscreen() }
}} />

<div class="shell" class:immersive={section === '/desktop' || section === '/now'}>
  <nav class="side glass-bar" aria-label={t('Sections')} bind:this={sideNav}>
    <span class="lens" class:ready={lensReady} style={sideLens} aria-hidden="true"></span>
    <div class="brand">
      <span class="pc"><Icon name="desktop" size={18} /><span class="led {pcState}"></span></span>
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

  <main>
    {#if !live.online}
      {#if powerOn}<Offline />{:else}
        <div class="offline" role="status" transition:slide|global={unfold}><Icon name="info" size={18} /><span>{t('The PC does not respond. It may be off, asleep or offline. Trying again automatically.')}</span>
          <button class="tinted" onclick={() => (powerOn = true)}>{t('Turn on')}</button></div>
      {/if}
    {/if}
    {#if live.online && auth.mode === 'paused' && section !== '/' && section !== '/desktop'}
      <div class="offline paused" role="status" transition:slide|global={unfold}><Icon name="pause" size={18} /><span>{t('PC paused: monitoring and previews are stopped, the data here may be out of date.')}</span>
        <button class="tinted" onclick={resume}>{t('Resume')}</button></div>
    {/if}
    {#if parent}
      <div class="backbar"><a class="back-link" aria-label={t('Back: {page}', { page: parent.label })} href={parent.path} onclick={e => { e.preventDefault(); navigate(parent.path) }}><Icon name="back" size={22} />{parent.label}</a></div>
    {/if}
    {#if !(powerOn && !live.online)}
    {#key section}<div class="view" data-dir={dir}>
    {#if section === '/'}<Dashboard />
    {:else if section === '/monitor'}<Monitor />
    {:else if section === '/desktop'}{#if route.path === '/desktop/webcam'}<Webcam />{:else}<Desktop extra={route.path === '/desktop/extra'} />{/if}
    {:else if section === '/apps'}<Apps />
    {:else if section === '/files'}<Files />
    {:else if section === '/ai'}<Ai />
    {:else if section === '/tools'}<Tools />
    {:else if section === '/power'}<Power />
    {:else if section === '/notifications'}<Notifications />
    {:else if section === '/settings'}<Settings />
    {:else if section === '/now'}<Now />
    {:else if section === '/devices'}<Devices />
    {:else if section === '/call'}<Call />
    {:else if section === '/more'}<More items={secondary} onpalette={() => palette?.show()} />
    {:else}<div class="page empty">{t('Page not found.')} <a href="/" onclick={e => { e.preventDefault(); navigate('/') }}>{t('Back to the dashboard')}</a></div>
    {/if}
    </div>{/key}
    {/if}
  </main>

  <nav class="tabs glass-bar" aria-label={t('Sections')} bind:this={tabNav}>
    <span class="lens" class:ready={lensReady} style={tabLens} aria-hidden="true"></span>
    {#each [...primary, { path: '/more', icon: 'more', label: t('More') }] as item}
      <a href={item.path} class="tab" aria-current={isActive(item.path) ? 'page' : undefined}
        onclick={e => { e.preventDefault(); item.path === '/now' ? openNow() : navigate(item.path) }}>
        <Icon name={item.icon} size={23} stroke={1.9} />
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
    <Icon name="phone" size={20} /><b class="grow ellipsis">{call.state === 'ringing' ? (onPc ? t('The phone is calling') : t('The PC is calling')) : t('Call in progress')}</b>
    {#if call.state === 'ringing'}<button class="primary" onclick={() => { answer(); navigate('/call') }}>{t('Answer')}</button>
    {:else}<button onclick={() => navigate('/call')}>{t('Open')}</button>{/if}
    <button class="danger" onclick={() => hangUp()}>{call.state === 'ringing' ? t('Decline') : t('Hang up')}</button>
  </div>
{/if}

<style>
  .callbar { position: fixed; z-index: 70; top: calc(12px + var(--safe-t)); left: 50%; transform: translateX(-50%); width: min(480px, calc(100vw - 24px)); display: flex; align-items: center; gap: 10px;
    padding: 10px 12px 10px 16px; border-radius: var(--radius-xl); }
  .callbar .grow { flex: 1; min-width: 0; }
  .shell { display: flex; min-height: 100%; }
  /* the rail or sidebar takes the left inset; the right one (notch when the phone is turned the other way) is main's */
  /* clip, not hidden: a page sliding in must not add a sideways scroll, and sticky children keep working */
  main { flex: 1; min-width: 0; padding-top: var(--safe-t); padding-right: var(--safe-r); overflow-x: clip; }
  /* the remote desktop places its own bars inside the safe areas */
  .shell.immersive main { padding: 0; }

  /* desktop: a floating pane of glass, inset from the window edges. radius 26, padding 10: rows and lens are 16 */
  .side {
    --w: 248px;
    position: sticky; top: 12px; width: var(--w); flex-shrink: 0; margin: 12px 0 12px calc(12px + var(--safe-l));
    height: calc(100vh - 24px); height: calc(100dvh - 24px); overflow-y: auto; scrollbar-width: none;
    padding: 12px 10px; display: flex; flex-direction: column; gap: 1px; border-radius: 26px; isolation: isolate;
  }
  .lens { position: absolute; left: 0; top: 0; z-index: -1; border-radius: var(--radius-in); background: var(--lens); box-shadow: var(--lens-edge); pointer-events: none; }
  /* the lens glides from row to row with a critically damped settle; it appears without motion the first time */
  .lens.ready { transition: transform 420ms var(--settle), width 420ms var(--settle), height 420ms var(--settle), opacity var(--dur-2) ease; }
  .brand { display: flex; align-items: center; gap: 11px; padding: 6px 8px 18px; min-width: 0; }
  .pc { position: relative; width: 36px; height: 36px; flex-shrink: 0; border-radius: 11px; display: grid; place-items: center; color: var(--text-2);
    background: var(--surface-2); box-shadow: inset 0 0 0 1px var(--sep); }
  .led { position: absolute; right: -2px; bottom: -2px; width: 11px; height: 11px; border-radius: 50%; background: var(--ok); box-shadow: 0 0 0 2.5px var(--surface-solid);
    transition: background-color var(--dur-3) var(--ease); }
  .led.paused { background: var(--warn); }
  .led.offline { background: var(--text-3); }
  .who { display: grid; min-width: 0; line-height: 1.3; }
  .who .name { font-weight: 640; font-size: var(--fs-sub); letter-spacing: 0.02em; }
  .gap { height: 1px; margin: 10px 12px; background: var(--sep); flex: none; }
  .item { display: flex; align-items: center; gap: 12px; padding: 9px 12px; border-radius: var(--radius-in); color: var(--text-2); position: relative; font-size: var(--fs-body); font-weight: 520;
    letter-spacing: -0.005em; transition: color var(--dur-2) var(--ease), transform var(--dur-1) var(--ease); -webkit-touch-callout: none; user-select: none; }
  .gl { display: grid; place-items: center; width: 22px; flex: none; }
  /* last in the bar, away from the sections */
  .item.full { margin-top: auto; justify-content: flex-start; background: none; box-shadow: none; border: 0; font: inherit; font-size: var(--fs-body); font-weight: 520; text-align: left; cursor: pointer; }
  .item.cmd-btn { margin-bottom: 6px; background: var(--surface-2); box-shadow: inset 0 0 0 1px var(--sep); border: 0; font: inherit; font-size: var(--fs-sub); font-weight: 520; text-align: left; cursor: pointer; }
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

  .offline { margin: 14px 24px 0; padding: 10px 10px 10px 14px; border-radius: var(--radius-l); font-size: var(--fs-sub);
    background: color-mix(in srgb, var(--warn) 11%, var(--surface)); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--warn) 26%, transparent);
    display: flex; align-items: center; gap: 12px; }
  .offline > :global(svg) { color: var(--warn); flex-shrink: 0; }
  .offline span { flex: 1; }

  /* tablet and phone landscape: a floating rail of glyphs with their names */
  @media (max-width: 1023px), (max-height: 500px) {
    /* the left inset is added to the width, never taken from it: a notch must not squeeze the items (landscape bug of 04/12) */
    .side { --w: 80px; margin: 10px 0 10px calc(8px + var(--safe-l)); height: calc(100dvh - 20px); padding: 10px 7px; border-radius: 26px; align-items: stretch; }
    .lens { border-radius: 19px; }
    .brand { justify-content: center; padding: 2px 0 10px; }
    .who { display: none; }
    .pc { width: 36px; height: 36px; }
    .item { flex-direction: column; gap: 4px; padding: 9px 2px 7px; font-size: 10.5px; font-weight: 560; text-align: center; min-width: 0; border-radius: 19px; letter-spacing: 0; }
    .item .label { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
    .item.cmd-btn { width: 42px; height: 36px; padding: 0; margin: 0 auto 4px; justify-content: center; border-radius: 12px; }
    .item.cmd-btn .label, .shortcut { display: none; }
    .count { position: absolute; top: 4px; right: 12px; min-width: 18px; height: 18px; font-size: 10.5px; padding: 0 5px; }
    .count.dot { top: 6px; right: 20px; }
    .gap { margin: 6px 12px; }
  }
  @media (max-height: 500px) {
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

  .backbar { display: none; }
  /* the back link sits where the page's top margin was: keep the title close to it */
  @media (max-height: 500px), (max-width: 600px) { .backbar + .view :global(.page) { padding-top: 6px; } }
  @media (max-height: 500px) { .backbar { display: block; padding: 8px 20px 0; } }

  /* phone portrait: a floating glass tab bar within thumb reach. radius 30, padding 6: the lens is 24 */
  @media (max-width: 600px) and (min-height: 501px) {
    .side { display: none; }
    .backbar { display: block; padding: 6px 16px 0; }
    .tabs {
      display: grid; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); position: fixed; z-index: 50; isolation: isolate;
      left: calc(12px + var(--safe-l)); right: calc(12px + var(--safe-r)); bottom: calc(8px + var(--safe-b));
      padding: 6px; border-radius: 30px;
    }
    .tabs .lens { border-radius: 24px; }
    /* the remote desktop has the whole screen; its own "Exit" leads back */
    .shell.immersive .tabs { display: none; }
    .tab { display: flex; flex-direction: column; align-items: center; gap: 2px; font-size: 10.5px; font-weight: 600; color: var(--text-2); position: relative;
      padding: 7px 0 6px; border-radius: 24px; transition: color var(--dur-2) var(--ease); -webkit-touch-callout: none; user-select: none; }
    .tab :global(svg) { transition: transform var(--dur-1) var(--ease); }
    .tab:active :global(svg) { transform: scale(0.86); }
    .tab[aria-current='page'] { color: var(--accent-text); }
    .tab span:not(.count) { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .tab .count { position: absolute; top: 6px; right: calc(50% - 17px); margin: 0; }
    .offline { margin: 10px 14px 0; }
  }
</style>
