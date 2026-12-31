<script lang="ts" module>
  import { navigate } from '../lib/state.svelte'
  // the tap that opens "Now" is the user gesture browsers require before going full screen
  // full screen that Now turned on itself: leaving Now turns it off, one the user chose for the whole app stays
  export const own = { full: false }
  export function openNow() {
    if (document.fullscreenEnabled && !document.fullscreenElement) { own.full = true; document.documentElement.requestFullscreen({ navigationUI: 'hide' }).catch(() => (own.full = false)) }
    navigate('/now')
  }
</script>

<script lang="ts">
  // "Now": a remote for the PC. What is on its screen, what waits for the user, and the controls of the app in front.
  import { seg } from '../lib/motion'
  import { fill } from '../lib/touch'
  import { confirmRun } from '../lib/routines'
  import { openMenu } from '../lib/popup.svelte'
  import { backFrom } from '../lib/pages'
  import { onMount, untrack } from 'svelte'
  import { live, fmt, auth, on, stored, back, route } from '../lib/state.svelte'
  import { fresh, get, post } from '../lib/api'
  import { peekCache, setCache } from '../lib/cache'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { classify, shortcuts, terminalAgent, type AgentInfo, type Fg, type Kind } from '../lib/context'
  import Icon from '../lib/Icon.svelte'
  import DesktopPreview from './DesktopPreview.svelte'
  import { jobs, loadJobs, openJob, watch } from '../lib/Jobs.svelte'
  import { runAction, type CustomAction } from '../lib/CustomActions.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import { MediaQuery } from 'svelte/reactivity'
  import { Arrangement } from '../lib/arrange.svelte'
  import { t, say, locale, tc } from '../lib/i18n'
  import BlockBoard from '../lib/BlockBoard.svelte'

  // id: unique across both sources (Windows' notification id, or the event's); aumid/icon/site: where a Windows notification came from
  type Note = { id: string; app: string; title: string | null; body: string | null; ts: number; aumid?: string; icon?: boolean; site?: string | null }
  type Agent = { id: string; title: string; pending: number }
  type Routine = { id: number; name: string; icon?: string; hasDanger?: boolean; steps?: { kind: string }[]; runningJobId: number | null }
  type Win = { handle: number; title: string; process: string; app?: string }

  const asNotes = (l: any[]): Note[] => l.slice(0, 20).map(e => ({ id: 'e' + e.id, app: 'PC Control Center', title: say(e), body: null, ts: e.ts }))
  const others = (l: Win[]) => l.filter(w => w.title && w.title !== fg?.title).slice(0, 8)
  // each part starts from its last answer: arriving one after the other, they would push down what the finger is about to touch
  let fg = $state<Fg | null>(peekCache('/api/u/context') ?? null)
  let cli = $state<AgentInfo | null>(null) // agents at work in a terminal: their window gets no shortcuts
  let agents = $state<Agent[]>(peekCache<any>('/api/u/agents')?.sessions ?? [])
  let routines = $state<Routine[]>(peekCache('/api/routines') ?? [])
  let actions = $state<CustomAction[]>(peekCache('/api/u/actions') ?? [])
  let toasts = $state<{ available: boolean; reason: string | null; items: Note[]; for: string } | null>(null)
  let events = $state<Note[]>(asNotes(peekCache('/api/events') ?? []))
  let volume = $state<{ level: number; muted: boolean } | null>(peekCache('/api/u/context/volume') ?? null)
  let scheduled = $state<{ action: string; at: number } | null>(peekCache<any>('/api/power')?.scheduled ?? null)
  let wins = $state<Win[]>(others(peekCache('/api/u/windows') ?? []))
  let now = $state(Date.now())
  let full = $state(!!document.fullscreenElement)
  // iPhone Safari has no full-screen API for pages: only the icon on the Home screen opens without browser bars
  const standalone = matchMedia('(display-mode: standalone), (display-mode: fullscreen)').matches || (navigator as any).standalone === true
  let hint = $state(!document.fullscreenEnabled && !standalone && localStorage.getItem('now.hint') !== '0')

  const m = $derived(live.metrics)
  const paused = $derived(auth.mode === 'paused')
  const ctx = $derived(classify(fg, terminalAgent(cli, now)))
  const look: Record<Kind, [string, string, string]> = {
    game: ['game', tc('now', 'Playing'), 'var(--m-cpu)'], ai: ['ai', t('AI agent at work'), 'var(--c-ai)'], video: ['play', t('Watching'), 'var(--c-desk)'],
    chat: ['chat', t('Chatting'), 'var(--m-net)'], music: ['music', t('Listening'), 'var(--c-apps)'], general: ['now', t('On the PC'), 'var(--c-dash)'],
  }
  const k = $derived(look[ctx.kind])
  const pad = $derived(shortcuts(fg, ctx.kind))

  onMount(() => {
    const load = () => {
      get('/api/u/context').then(d => { if (d) fg = d }).catch(() => {})
      fresh('event', () => get('/api/events')).then((l: any[]) => (events = asNotes(l))).catch(() => {})
    }
    load()
    const loadControls = () => {
      if (paused) return
      loadJobs()
      fresh('agent', () => get<{ sessions: Agent[] }>('/api/u/agents'), d => d.summary).then(a => (agents = a.sessions ?? [])).catch(() => {})
      get<{ scheduled: typeof scheduled }>('/api/power').then(p => (scheduled = p.scheduled ?? null)).catch(() => {})
      get<Routine[]>('/api/routines').then(l => (routines = l)).catch(() => {})
      get<CustomAction[]>('/api/u/actions').then(l => (actions = l)).catch(() => {})
    }
    loadControls()
    // agents' logs and Windows notifications are files on the PC: polled, only while this screen is open and visible
    const loadCli = () => !document.hidden && !paused && get<AgentInfo>('/api/u/context/agents').then(a => (cli = a)).catch(() => {})
    const offs = [
      on('context', (d: Fg) => (fg = setCache('/api/u/context', d))),
      on('event', (e: any) => (events = [{ id: 'e' + e.id, app: 'PC Control Center', title: say(e), body: null, ts: e.ts }, ...events.filter(n => n.id !== 'e' + e.id)].slice(0, 20))),
      on('agent', (d: { id: string; summary?: Agent }) => { if (d.summary) agents = [d.summary, ...agents.filter(a => a.id !== d.id)] }),
      on('reconnect', () => { load(); loadControls(); loadCli(); loadToasts() }),
    ]
    const tick = setInterval(() => { if (!paused && !document.hidden) now = Date.now() }, 1000)
    loadCli()
    const ta = setInterval(loadCli, 5000)
    const tt = setInterval(loadToasts, 10_000)
    keepAwake()
    const vis = () => { if (!document.hidden) { keepAwake(); loadToasts() } } // asked for nothing while hidden: catch up at once
    const fs = () => (full = !!document.fullscreenElement)
    document.addEventListener('visibilitychange', vis)
    document.addEventListener('fullscreenchange', fs)
    return () => {
      offs.forEach(f => f()); clearInterval(tick); clearInterval(ta); clearInterval(tt)
      document.removeEventListener('visibilitychange', vis); document.removeEventListener('fullscreenchange', fs)
      closed = true
      wake?.release().catch(() => {})
      if (own.full && document.fullscreenElement) document.exitFullscreen().catch(() => {})
      own.full = false
    }
  })

  // what each kind needs, fetched when the kind changes (or the chat app, whose messages are listed): the foreground
  // window's title changes far more often (a song, a video, a tab) and must not fetch it all again each time
  const need = $derived(ctx.kind === 'chat' ? `chat ${ctx.app}` : ctx.kind)
  $effect(() => {
    need
    untrack(() => {
      const kind = ctx.kind
      const was = volume?.level
      get('/api/u/context/volume').then(v => { if (volume?.level === was) volume = v }).catch(() => (volume = null)) // moved meanwhile: it stays where the finger put it
      loadToasts()
    })
  })
  // the other open windows, refreshed whenever the app in front changes
  const loadWins = () => get<Win[]>('/api/u/windows').then(l => (wins = others(l))).catch(() => (wins = []))
  $effect(() => { fg?.title; if (!paused) untrack(loadWins) })
  const focusWin = (w: Win) => attempt(() => post('/api/u/windows/focus', { handle: w.handle }))
  async function closeWin(w: Win) {
    if (await attempt(() => post('/api/u/windows/close', { handle: w.handle }), t('Close requested: {process}', { process: w.app || w.process })) !== undefined) setTimeout(loadWins, 1200)
  }
  async function runRoutine(r: Routine) {
    if (!(await confirmRun(r))) return
    const res = await attempt(() => post<{ id: number }>(`/api/routines/${r.id}/run`))
    if (res?.id) watch('system', res.id, r.name)
  }
  // the keys go to the app in front on the PC, the one this screen is showing
  function press(keys: string[]) { navigator.vibrate?.(8); attempt(() => post('/api/d/keys', { codes: keys })) }
  // a list is shown only for the app it was asked for: one asked before the PC switched app (or kept from while this screen was
  // hidden) holds another app's messages, and showing it would put them under this app's name. Late answers are dropped too
  const toastsFor = $derived(ctx.kind === 'chat' ? ctx.app : '')
  const shownToasts = $derived(toasts?.for === toastsFor ? toasts : null)
  let asked = 0
  function loadToasts() {
    if (document.hidden || paused) return
    const key = toastsFor, n = ++asked
    get(`/api/u/context/toasts${key ? `?app=${encodeURIComponent(key)}` : ''}`)
      .then(r => { if (n === asked) toasts = { ...r, for: key, items: r.items.map((i: any) => ({ ...i, id: 'w' + i.id })) } })
      .catch(() => { if (n === asked) toasts = null })
  }

  // the phone stays awake while it is the PC's side screen
  let wake: WakeLockSentinel | null = null
  let closed = false
  async function keepAwake() {
    try { wake = await navigator.wakeLock?.request('screen') ?? null } catch { wake = null }
    if (closed) wake?.release().catch(() => {}) // granted after the screen was closed: it would keep the phone awake elsewhere
  }
  function toggleFull() { if (document.fullscreenElement) document.exitFullscreen().catch(() => {}); else document.documentElement.requestFullscreen?.().catch(() => {}) }

  async function setVolume(patch: { level?: number; muted?: boolean }) {
    const v = await attempt(() => post('/api/u/context/volume', patch))
    if (v) volume = setCache('/api/u/context/volume', v)
  }
  async function sleepTimer(sec: number, label: string) {
    if (!(await confirm(t('Shut down the PC in {time}?', { time: label }), t('Open apps will be closed: unsaved work is lost. You can cancel until the last moment.'), t('Schedule'), true, t('Slide to power off')))) return
    if (await attempt(() => post('/api/power', { action: 'shutdown', delay: sec }), t('Shutdown in {time}', { time: label })) !== undefined)
      scheduled = { action: 'shutdown', at: Math.floor(Date.now() / 1000) + sec }
  }
  async function cancelTimer() {
    if (await attempt(() => post('/api/power', { action: 'cancel' }), t('Cancelled')) !== undefined) scheduled = null
  }

  const links = stored<{ name: string; url: string }[]>('discord.links', [])
  const openLink = (url: string) => attempt(() => post('/api/u/discord/open', { url }), t('Opened in Discord on the PC'))

  const time = $derived(new Date(now).toLocaleTimeString(locale, { hour: '2-digit', minute: '2-digit' }))
  const date = $derived(new Date(now).toLocaleDateString(locale, { weekday: 'long', day: 'numeric', month: 'long' }))
  const since = $derived(fg ? fmt.duration(Math.max(0, Math.floor((now - fg.since) / 1000))) : '')
  const notes = $derived([...(shownToasts?.items ?? []), ...(ctx.kind === 'chat' ? [] : events)].sort((a, b) => b.ts - a.ts).slice(0, ctx.kind === 'chat' ? 12 : 6))
  // what waits for the user, the most urgent first
  const waiting = $derived(agents.filter(a => a.pending > 0))
  const running = $derived(jobs.list.filter(j => j.status === 'running'))
  const hot = $derived([['CPU', m?.cpu.temp, 80, 90], ['GPU', m?.gpus?.[0]?.temp, 78, 85]].filter(([, v, warn]) => v != null && v >= warn) as [string, number, number, number][])
  const left = $derived(scheduled ? Math.max(0, scheduled.at * 1000 - now) : 0)
  const mmss = (ms: number) => { const s = Math.ceil(ms / 1000); return s >= 3600 ? `${Math.floor(s / 3600)} h ${Math.floor((s % 3600) / 60)} min` : `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` }


  // movable blocks: one arrangement, whatever the app in front
  const narrow = new MediaQuery('(max-width: 480px)')
  const wide = new MediaQuery('(orientation: landscape) and (min-width: 700px)')
  const cols = $derived(wide.current ? 2 : 1)
  const arr = new Arrangement('now', { 1: [['alerts', 'screen', 'keypad', 'media', 'volume', 'wins', 'run', 'links', 'timer', 'notes']], 2: [['alerts', 'screen', 'media', 'volume', 'timer'], ['keypad', 'wins', 'run', 'links', 'notes']] })
</script>

{#snippet keypad()}
  {#if pad.length}
    <section class="panel"><h3>{t('Shortcuts for {app}', { app: t(ctx.app) })}</h3>
      <div class="pad keys">{#each pad as s}<button class="tinted" onclick={() => press(s.keys)}><Icon name={s.icon} size={18} /><span>{tc('key', s.label)}</span></button>{/each}</div>
    </section>
  {/if}
{/snippet}

{#snippet noteList(empty: string)}
  <section class="panel notes" aria-label={t('Notifications')}>
    <h3>{ctx.kind === 'chat' ? t('Latest messages from {app}', { app: ctx.app }) : t('Notifications')}</h3>
    {#each notes as n (n.id)}
      <div class="note">
        <div class="n-head"><b class="ellipsis">{n.title}</b><time class="faint small num">{fmt.ago(n.ts)}</time></div>
        {#if n.body}<p class="muted small">{n.body}</p>{/if}
        {#if ctx.kind !== 'chat'}<span class="faint small n-app">{#if n.icon && n.aumid}<img src={`/api/u/apps/icon?id=${encodeURIComponent(n.aumid)}`} alt="" width="14" height="14" loading="lazy" />{/if}{n.app}{n.site && n.site !== n.app ? ` · ${n.site}` : ''}</span>{/if}
      </div>
    {:else}<p class="muted small">{empty}</p>{/each}
    {#if shownToasts && !shownToasts.available && shownToasts.reason !== 'off'}<p class="faint small">{t('Windows notifications cannot be read on this PC.')}</p>{/if}
  </section>
{/snippet}

{#snippet alertsB()}
  {#if waiting.length || running.length || hot.length || (scheduled && left > 0)}
    <section class="panel alerts" aria-label={t('Needs attention')}>
      {#each waiting as a (a.id)}
        <button class="alert" style="--c: var(--c-ai)" onclick={() => navigate('/ai')}><Icon name="ai" size={18} /><span class="grow"><b>{t('An agent is waiting for your answer')}</b><span class="faint small ellipsis">{a.title}</span></span><Icon name="chevron" size={16} /></button>
      {/each}
      {#each hot as [name, v, , bad] (name)}
        <button class="alert" style="--c: var({v >= bad ? '--bad' : '--warn'})" onclick={() => navigate('/monitor')}><Icon name="cpu" size={18} /><span class="grow"><b>{t('{name} is hot: {temp}', { name, temp: fmt.temp(v) })}</b></span><Icon name="chevron" size={16} /></button>
      {/each}
      {#if scheduled && left > 0}
        <div class="alert" style="--c: var(--warn)"><Icon name="power" size={18} /><span class="grow">{scheduled.action === 'restart' ? t('Restart in') : t('Shutdown in')} <b class="num">{mmss(left)}</b></span><button onclick={cancelTimer}>{t('Cancel')}</button></div>
      {/if}
      {#each running as j (j.scope + j.id)}
        <button class="alert" style="--c: var(--accent)" onclick={() => openJob(j)}><Icon name="refresh" size={18} /><span class="grow"><b class="ellipsis">{j.title}</b><span class="faint small">{t('In progress')}</span></span><Icon name="chevron" size={16} /></button>
      {/each}
    </section>
  {/if}
{/snippet}

{#snippet screenB()}<DesktopPreview />{/snippet}
{#snippet mediaB()}<MediaCard compact />{/snippet}

{#snippet runB()}
  {#if routines.length || actions.length}
    <section class="panel"><h3>{t('Routines and actions')}</h3>
      <div class="pad">
        {#each routines as r (r.id)}<button onclick={() => runRoutine(r)}><Icon name={r.icon || 'bolt'} size={18} /><span>{r.name}</span></button>{/each}
        {#each actions as a (a.id)}<button onclick={() => runAction(a)}><Icon name={a.icon || 'terminal'} size={18} /><span>{a.name}</span></button>{/each}
      </div>
    </section>
  {/if}
{/snippet}

{#snippet notesB()}
  {@render noteList(ctx.kind !== 'chat' ? t('No recent notifications.') : shownToasts?.reason === 'off' ? t('Windows notifications are turned off in Settings.')
    : t('No messages from {app} in the Windows notification center: apps remove them once you read them.', { app: ctx.app }))}
{/snippet}
{#snippet linksB()}
  {#if ctx.app === 'Discord' && links.length}
    <section class="panel"><h3>{t('Saved channels')}</h3>
      <div class="chips">{#each links as l}<button class="tinted" onclick={() => openLink(l.url)}>{l.name}</button>{/each}</div>
    </section>
  {/if}
{/snippet}
{#snippet volumeB()}
  {#if volume}
    <section class="panel vol">
      <button class="icon" aria-label={volume.muted ? tc('volume', 'Unmute') : tc('volume', 'Mute')} onclick={() => setVolume({ muted: !volume!.muted })}><Icon name={volume.muted ? 'mute' : 'volume'} size={20} /></button>
      <input type="range" min="0" max="100" value={volume.level} use:fill={volume.level} aria-label={t('PC volume')} oninput={e => { if (volume) volume.level = Number(e.currentTarget.value) }} onchange={e => setVolume({ level: Number(e.currentTarget.value) })} />
      <span class="num small muted">{volume.level}%</span>
    </section>
  {/if}
{/snippet}
{#snippet timerB()}
  {#if ctx.kind === 'video' && !(scheduled && left > 0)}
    <section class="panel timer">
      <span class="grow muted small">{t('Shut down the PC in')}</span>
      <div class="seg" use:seg role="group" aria-label={t('Shut down the PC in')}>
        {#each [[1800, '30 min'], [3600, t('1 hour')], [7200, t('2 hours')]] as [sec, label]}<button onclick={() => sleepTimer(sec as number, label as string)}>{label}</button>{/each}
      </div>
    </section>
  {/if}
{/snippet}
{#snippet winsB()}
  {#if wins.length}
    <section class="panel"><h3>{t('Windows open on the PC')}</h3>
      <div class="wins">{#each wins as w (w.handle)}<div class="winrow"><button class="win" onclick={() => focusWin(w)}><b class="ellipsis">{w.title}</b><span class="faint small">{w.app || w.process}</span></button>
        <button class="icon" aria-label={t('Close {name}', { name: w.title })} onclick={() => closeWin(w)}><Icon name="close" size={16} /></button></div>{/each}</div>
    </section>
  {/if}
{/snippet}

<div class="now k-{ctx.kind}" style="--k: {k[2]}">
  <header>
    <span class="ib" style="--ib: {k[2]}"><Icon name={k[0]} size={20} stroke={2} /></span>
    <div class="who">
      <span class="faint small ellipsis">{#if paused}{t('PC paused')}{:else}{@const long = fg && ctx.kind !== 'general' ? t('for {time}', { time: since }) : ''}<!-- on a phone its icon already says what it is --><span class:wideonly={long}>{k[1]}{long && ' · '}</span>{long}<span class="tclock num">&nbsp;· {time}</span>{/if}</span>
      <h1 class="ellipsis">{paused ? auth.machine : t(ctx.app) || auth.machine}</h1>
    </div>
    {#if !paused}<span class="hclock num">{time}</span>{/if}
    {#if narrow.current && !paused && document.fullscreenEnabled && !arr.editing}
      <button class="icon" aria-label={t('More')} aria-haspopup="menu" onclick={e => openMenu(e, [{ label: t('Arrange blocks'), icon: 'edit', run: () => (arr.editing = true) }, { label: full ? t('Exit full screen') : t('Full screen'), icon: 'fullscreen', run: toggleFull }])}><Icon name="more" size={20} /></button>
    {:else}
    {#if !paused}
      <button class="icon" aria-label={t('Arrange blocks')} aria-pressed={arr.editing} onclick={() => (arr.editing = !arr.editing)}><Icon name="edit" size={19} /></button>
    {/if}
    {#if document.fullscreenEnabled}
      <button class="icon" aria-label={full ? t('Exit full screen') : t('Full screen')} onclick={toggleFull}><Icon name="fullscreen" size={20} /></button>
    {/if}
    {/if}
    <button class="icon" aria-label={t('Close Now')} onclick={() => back(backFrom('/now', route.from)!)}><Icon name="close" size={20} /></button>
  </header>

  {#if hint}
    <div class="hint" role="note"><Icon name="fullscreen" size={18} /><span class="grow small">{t('For full screen on iPhone open the site from its Home Screen icon: Share → Add to Home Screen.')}</span>
      <button class="icon" aria-label={t('Close the tip')} onclick={() => { hint = false; localStorage.setItem('now.hint', '0') }}><Icon name="close" size={16} /></button></div>
  {/if}

  {#if paused}
    <div class="clock-hero"><span class="big-time num">{time}</span><span class="day">{date}</span>
      <p class="muted">{t('Monitoring is paused: resume it from the Dashboard to see what is happening on the PC again.')}</p></div>

  {:else}
    <div class="blocks"><BlockBoard {arr} {cols} template="minmax(0, 1.1fr) minmax(0, 1fr)" blocks={{
      alerts: { label: t('Needs attention'), body: alertsB }, screen: { label: t('Screen'), body: screenB }, keypad: { label: t('Shortcuts'), body: keypad },
      media: { label: t('Now playing'), body: mediaB }, volume: { label: t('Volume'), body: volumeB }, wins: { label: t('Windows open on the PC'), body: winsB },
      run: { label: t('Routines and actions'), body: runB }, links: { label: t('Saved channels'), body: linksB }, timer: { label: t('Shutdown'), body: timerB },
      notes: { label: t('Notifications'), body: notesB },
    }} /></div>
  {/if}
</div>

<style>
  .now { min-height: 100vh; min-height: 100dvh; display: grid; grid-template-columns: minmax(0, 1fr); grid-template-rows: auto auto 1fr; gap: var(--sp-4);
    padding: calc(14px + var(--safe-t)) calc(16px + var(--safe-r)) calc(16px + var(--safe-b)) calc(16px + var(--safe-l));
    background: radial-gradient(70% 50% at 15% 0%, color-mix(in srgb, var(--k) 20%, transparent), transparent 70%); transition: background 600ms var(--ease); }
  header { display: flex; align-items: center; gap: 12px; min-width: 0; }
  header .ib { width: 40px; height: 40px; border-radius: 12px; flex-shrink: 0; }
  .who { flex: 1; min-width: 0; display: grid; }
  h1 { font-size: var(--fs-t2, 26px); letter-spacing: -0.02em; line-height: 1.15; }
  .hclock { font: 600 22px/1 var(--font-display); letter-spacing: -0.02em; margin-right: 4px; }
  .tclock { display: none; }
  .hint { display: flex; align-items: center; gap: 10px; padding: 8px 6px 8px 14px; border-radius: var(--radius-l); background: var(--surface); box-shadow: var(--edge); color: var(--text-2); }
  .hint .grow { flex: 1; }
  /* narrow phones: the name of the game or app gets the room, the time moves into the line above it */
  @media (max-width: 480px) { .hclock, .wideonly { display: none; } .tclock { display: inline; } h1 { font-size: 22px; } header { gap: 10px; } }
  .blocks { min-width: 0; align-self: start; }
  .panel { background: var(--surface); border-radius: var(--radius-xl); box-shadow: var(--edge); padding: var(--sp-4); min-width: 0; }
  h3 { font-size: var(--fs-sub); color: var(--text-2); margin-bottom: 10px; overflow-wrap: anywhere; }

  .chips { display: flex; flex-wrap: wrap; gap: 6px; }

  /* paused: a clock you can read from the sofa */
  .clock-hero { display: grid; align-content: center; justify-items: start; padding: 8px 4px; min-width: 0; container-type: inline-size; }
  /* sized by its own column, not the screen: in landscape it shares the width with the player (overlap of 04/12) */
  .big-time { font: 700 clamp(48px, 34cqi, 168px)/0.95 var(--font-display); letter-spacing: -0.05em; white-space: nowrap; }
  .pad { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: 8px; }
  .pad button { min-height: 48px; justify-content: center; font-weight: 600; min-width: 0; }
  .pad button span { min-width: 0; overflow-wrap: anywhere; line-height: 1.2; }
  .pad button > :global(svg) { flex: none; }
  /* two by two, the odd one takes the whole line: alone it looks like a mistake */
  @container (max-width: 437px) { .pad.keys button:last-child:nth-child(odd) { grid-column: 1 / -1; } }
  .wins { display: grid; gap: 2px; margin: 0 -8px 0 -12px; } /* the names on the title's own margin */
  .winrow { display: flex; align-items: center; min-width: 0; }
  .winrow .win { flex: 1; }
  .alerts { display: grid; gap: 8px; padding: 0; background: none; box-shadow: none; }
  .alert { display: flex; align-items: center; gap: 12px; width: 100%; min-width: 0; min-height: 48px; padding: 10px 14px; border-radius: var(--radius-l); text-align: left; color: var(--text);
    background: color-mix(in srgb, var(--c) 14%, transparent); }
  .alert > :global(svg:first-child) { color: var(--c); flex-shrink: 0; }
  .alert .grow { flex: 1; min-width: 0; display: grid; }
  .win { display: flex; flex-direction: column; align-items: flex-start; justify-content: center; gap: 0; min-width: 0; width: 100%; text-align: left; padding: 8px 12px; border-radius: 12px; background: transparent; box-shadow: none; }
  .win { transition: background-color var(--dur-1) var(--ease); }
  .win:active:not(:disabled) { transform: none; background: var(--surface-press); }
  @media (hover: hover) and (pointer: fine) { .win:hover { background: var(--surface-2); } }
  .win b { max-width: 100%; font-weight: 600; }
  .day { font-size: clamp(17px, 4vw, 24px); color: var(--text-2); margin-top: 6px; }
  .day::first-letter { text-transform: uppercase; }
  .clock-hero p { margin-top: 16px; max-width: 40ch; }
  .vol { display: flex; align-items: center; gap: 12px; padding: 10px 16px 10px 8px; }
  .vol input { flex: 1; min-width: 0; }
  .timer { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; padding: 10px 10px 10px 16px; }
  .timer .grow { flex: 1; }
  .notes { display: grid; gap: 4px; align-content: start; }
  .note { display: grid; gap: 2px; padding: 10px 0; border-top: 0.5px solid var(--sep); }
  .note:first-of-type { border-top: 0; padding-top: 0; }
  .n-head { display: flex; gap: 10px; align-items: baseline; min-width: 0; }
  .n-head b { flex: 1; font-weight: 600; }
  .n-app { display: flex; align-items: center; gap: 6px; min-width: 0; }
  .n-app img { flex-shrink: 0; border-radius: 3px; }
  .note p { white-space: pre-line; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
</style>
