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
  // "Now": a side screen for the phone on the desk. It follows the PC's foreground app and shows the tools that fit it.
  import { seg } from '../lib/motion'
  import { onMount, untrack } from 'svelte'
  import { live, recent, fmt, auth, on, stored } from '../lib/state.svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { classify, shortcuts, terminalAgent, type Fg, type Kind } from '../lib/context'
  import Icon from '../lib/Icon.svelte'
  import Spark from '../lib/Spark.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import { MediaQuery } from 'svelte/reactivity'
  import { Arrangement } from '../lib/arrange.svelte'
  import { t, locale, dec, tc } from '../lib/i18n'
  import BlockBoard from '../lib/BlockBoard.svelte'

  type Session = { id: string; agent: string; model: string | null; context: number; window: number | null; input: number; output: number; turns: number; cwd: string | null; updated: number }
  type Agents = { sessions: Session[]; running: string[]; cli: string[]; ollama: { name: string; vram: number; size: number }[] }
  // id: unique across both sources (Windows' notification id, or the event's); aumid/icon/site: where a Windows notification came from
  type Note = { id: string; app: string; title: string | null; body: string | null; ts: number; aumid?: string; icon?: boolean; site?: string | null }
  type Win = { handle: number; title: string; process: string }

  let fg = $state<Fg | null>(null)
  let agents = $state<Agents | null>(null)
  let agentsFailed = $state(false)
  let toasts = $state<{ available: boolean; reason: string | null; items: Note[]; for: string } | null>(null)
  let events = $state<Note[]>([])
  let volume = $state<{ level: number; muted: boolean } | null>(null)
  let scheduled = $state<{ action: string; at: number } | null>(null)
  let wins = $state<Win[]>([])
  let now = $state(Date.now())
  let full = $state(!!document.fullscreenElement)
  // iPhone Safari has no full-screen API for pages: only the icon on the Home screen opens without browser bars
  const standalone = matchMedia('(display-mode: standalone), (display-mode: fullscreen)').matches || (navigator as any).standalone === true
  let hint = $state(!document.fullscreenEnabled && !standalone && localStorage.getItem('now.hint') !== '0')

  const m = $derived(live.metrics)
  const paused = $derived(auth.mode === 'paused')
  const ctx = $derived(classify(fg, terminalAgent(agents, now)))
  const hist = $derived.by(() => { m; return recent.slice(-60) })
  const series = (f: (s: any) => number | null | undefined) => hist.map(s => f(s) ?? 0)

  const look: Record<Kind, [string, string, string]> = {
    game: ['game', tc('now', 'Playing'), 'var(--m-cpu)'], ai: ['ai', t('AI agent at work'), 'var(--c-ai)'], video: ['play', t('Watching'), 'var(--c-desk)'],
    chat: ['chat', t('Chatting'), 'var(--m-net)'], music: ['music', t('Listening'), 'var(--c-apps)'], general: ['now', t('On the PC'), 'var(--c-dash)'],
  }
  const k = $derived(look[ctx.kind])
  const pad = $derived(shortcuts(fg, ctx.kind))

  onMount(() => {
    const load = () => {
      get('/api/u/context').then(d => { if (d) fg = d }).catch(() => {})
      get('/api/events').then((l: any[]) => (events = l.slice(0, 20).map(e => ({ id: 'e' + e.id, app: 'PC Control Center', title: t(e.message), body: null, ts: e.ts })))).catch(() => {})
    }
    load()
    // agents' logs and Windows notifications are files on the PC: polled, only while this screen is open and visible
    const loadAgents = () => !document.hidden && !paused && get<Agents>('/api/u/context/agents').then(a => { agents = a; agentsFailed = false }).catch(() => { agentsFailed = true })
    const offs = [
      on('context', (d: Fg) => (fg = d)),
      on('event', (e: any) => (events = [{ id: 'e' + e.id, app: 'PC Control Center', title: t(e.message), body: null, ts: e.ts }, ...events].slice(0, 20))),
      on('reconnect', () => { load(); loadAgents(); loadToasts() }),
    ]
    const tick = setInterval(() => { if (!paused && !document.hidden) now = Date.now() }, 1000)
    loadAgents()
    const ta = setInterval(loadAgents, 5000)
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
      if (kind === 'video' || kind === 'music') get('/api/u/context/volume').then(v => (volume = v)).catch(() => (volume = null))
      if (kind === 'video') get('/api/power').then(p => (scheduled = p.scheduled ?? null)).catch(() => {})
      if (kind !== 'game' && kind !== 'ai') loadToasts()
    })
  })
  // "Passa a": the other open windows, refreshed whenever the app in front changes
  $effect(() => {
    if (ctx.kind !== 'general' || paused) return
    const cur = fg?.title
    get<Win[]>('/api/u/windows').then(l => (wins = l.filter(w => w.title && w.title !== cur).slice(0, 6))).catch(() => (wins = []))
  })
  const focusWin = (w: Win) => attempt(() => post('/api/u/windows/focus', { handle: w.handle }))
  // the keys go to the app in front on the PC, the one this screen is showing
  function press(keys: string[]) { navigator.vibrate?.(8); attempt(() => post('/api/d/keys', { codes: keys })) }
  // a list is shown only for the app it was asked for: one asked before the PC switched app (or kept from while this screen was
  // hidden) holds another app's messages, and showing it would put them under this app's name. Late answers are dropped too
  const toastsFor = $derived(ctx.kind === 'chat' ? ctx.app : '')
  const shownToasts = $derived(toasts?.for === toastsFor ? toasts : null)
  let asked = 0
  function loadToasts() {
    if (document.hidden || paused || ctx.kind === 'game' || ctx.kind === 'ai') return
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
    if (v) volume = v
  }
  async function sleepTimer(sec: number, label: string) {
    if (!(await confirm(t('Shut down the PC in {time}?', { time: label }), t('Open apps will be closed: unsaved work is lost. You can cancel until the last moment.'), t('Schedule'), true))) return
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
  const tok = (n: number) => n >= 1e6 ? dec(n / 1e6, 2) + ' M' : n >= 1e3 ? Math.round(n / 1e3) + ' k' : String(n)
  const level = (v: number | null | undefined, warn: number, bad: number) => v == null ? '' : v >= bad ? 'bad' : v >= warn ? 'warn' : ''
  const left = $derived(scheduled ? Math.max(0, scheduled.at * 1000 - now) : 0)
  const mmss = (ms: number) => { const s = Math.ceil(ms / 1000); return s >= 3600 ? `${Math.floor(s / 3600)} h ${Math.floor((s % 3600) / 60)} min` : `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` }
  const gb = (b: number) => dec(b / 1024 ** 3, 1)
  const gpu = $derived(m?.gpus?.[0])

  // movable blocks, arranged separately for each kind of screen (a game and a chat need different things first)
  const wide = new MediaQuery('(orientation: landscape) and (min-width: 700px)')
  const cols = $derived(wide.current ? 2 : 1)
  const one = (l: string[][]) => ({ 1: [l.flat()], 2: l })
  const arrs = {
    game: new Arrangement('now.game', one([['gauges', 'sparks'], ['facts']])),
    ai: new Arrangement('now.ai', one([['sessions'], ['ollama', 'tools']])),
    chat: new Arrangement('now.chat', one([['notes'], ['reply', 'links', 'media', 'mini']])),
    relax: new Arrangement('now.relax', one([['clock', 'keypad'], ['media', 'volume', 'timer', 'mini', 'wins', 'notes']])),
  }
  const arr = $derived(ctx.kind === 'game' || ctx.kind === 'ai' || ctx.kind === 'chat' ? arrs[ctx.kind] : arrs.relax)
  // leaving a screen kind while arranging it closes the editing of that one
  $effect(() => { const a = arr; return () => { a.editing = false } })
</script>

{#snippet keypad()}
  {#if pad.length}
    <section class="panel"><h3>{t('Shortcuts for {app}', { app: t(ctx.app) })}</h3>
      <div class="pad">{#each pad as s}<button class="tinted" onclick={() => press(s.keys)}>{tc('key', s.label)}</button>{/each}</div>
    </section>
  {/if}
{/snippet}

{#snippet gauge(label: string, v: number | null | undefined, color: string, temp: number | null | undefined, warn: number, bad: number)}
  <div class="gauge" style="--c:{color}">
    <svg viewBox="0 0 120 120" aria-hidden="true">
      <circle cx="60" cy="60" r="52" class="track" />
      <circle cx="60" cy="60" r="52" class="val" style="stroke-dasharray: {((v ?? 0) / 100) * 326.7} 326.7" />
    </svg>
    <div class="g-in">
      <span class="g-v num">{v == null ? '–' : Math.round(v)}<small>%</small></span>
      <span class="g-l">{label}</span>
      <span class="g-t num {level(temp, warn, bad)}">{fmt.temp(temp)}</span>
    </div>
  </div>
{/snippet}

{#snippet mini()}
  {#if m}
    <div class="mini num" aria-label={t('Resources')}>
      <span style="--c: var(--m-cpu)"><i></i>CPU <b>{fmt.pct(m.cpu.load)}</b></span>
      {#if gpu}<span style="--c: var(--m-gpu)"><i></i>GPU <b>{fmt.pct(gpu.load)}</b></span>{/if}
      <span style="--c: var(--m-ram)"><i></i>RAM <b>{fmt.pct((100 * m.ram.used) / m.ram.total)}</b></span>
    </div>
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

{#snippet gaugesB()}
  <section class="panel gauges">
    {@render gauge('CPU', m?.cpu.load, 'var(--m-cpu)', m?.cpu.temp, 80, 90)}
    {@render gauge('GPU', gpu?.load, 'var(--m-gpu)', gpu?.temp, 78, 85)}
  </section>
{/snippet}

{#snippet factsB()}
  {#if m}
    <section class="panel facts">
      <div class="fact" style="--c: var(--m-gpu)"><span>GPU</span><b class="num">{gpu?.clock ? Math.round(gpu.clock) + ' MHz' : '–'}</b><small class="num">{gpu?.power != null ? Math.round(gpu.power) + ' W' : ''}{gpu?.hotSpot != null ? ` · ${t('hot spot {temp}', { temp: fmt.temp(gpu.hotSpot) })}` : ''}</small></div>
      <div class="fact" style="--c: var(--m-gpu)"><span>VRAM</span><b class="num">{gpu?.memTotal ? `${gb(gpu.memUsed ?? 0)} / ${gb(gpu.memTotal)} GB` : '–'}</b>
        {#if gpu?.memTotal}<span class="bar"><i style="transform: translateX({(100 * (gpu.memUsed ?? 0)) / gpu.memTotal - 100}%)"></i></span>{/if}</div>
      <div class="fact" style="--c: var(--m-cpu)"><span>CPU</span><b class="num">{m.cpu.clock ? dec(m.cpu.clock / 1000, 2) + ' GHz' : '–'}</b><small class="num">{m.cpu.power ? Math.round(m.cpu.power) + ' W' : ''}</small></div>
      <div class="fact" style="--c: var(--m-ram)"><span>{t('Memory')}</span><b class="num">{gb(m.ram.used)} / {gb(m.ram.total)} GB</b><span class="bar"><i style="transform: translateX({(100 * m.ram.used) / m.ram.total - 100}%)"></i></span></div>
      {#each m.fans as f}<div class="fact" style="--c: var(--text-2)"><span>{t('Fan {name}', { name: f.name })}</span><b class="num">{Math.round(f.rpm)} {t('rpm')}</b></div>{/each}
      {#if gpu?.fan != null}<div class="fact" style="--c: var(--text-2)"><span>{t('Fan {name}', { name: 'GPU' })}</span><b class="num">{Math.round(gpu.fan)}{gpu.fan > 100 ? ' ' + t('rpm') : '%'}</b></div>{/if}
    </section>
  {/if}
{/snippet}

{#snippet sparksB()}
  {#if m}
    <section class="panel sparks">
      <div style="--c: var(--m-cpu)"><span class="faint small">{t('CPU, last minute')}</span><Spark values={series(s => s.cpu.load)} color="var(--m-cpu)" height={44} /></div>
      <div style="--c: var(--m-gpu)"><span class="faint small">{t('GPU, last minute')}</span><Spark values={series(s => s.gpus[0]?.load)} color="var(--m-gpu)" height={44} /></div>
    </section>
  {/if}
{/snippet}

{#snippet sessionsB()}
  <div class="sessions">
    {#each agents?.sessions ?? [] as s (s.id)}
      <section class="panel agent">
        <div class="a-head"><b>{s.agent}</b><span class="badge">{s.model ?? t('unknown model')}</span><span class="faint small num a-ago">{fmt.ago(s.updated)}</span></div>
        <div class="ctx"><span class="faint small">{t('Context in use')}</span>
          <span class="ctx-v num">{tok(s.context)}{#if s.window}<small> / {tok(s.window)}</small>{/if}</span>
          {#if s.window}<span class="bar big" role="meter" aria-label={t('Context used')} aria-valuenow={Math.round((100 * s.context) / s.window)} aria-valuemin="0" aria-valuemax="100"><i class={level((100 * s.context) / s.window, 70, 90)} style="transform: translateX({Math.min(100, (100 * s.context) / s.window) - 100}%)"></i></span>{/if}
        </div>
        <div class="a-facts num">
          <div><span class="faint small">{t('New input')}</span><b>{tok(s.input)}</b></div>
          <div><span class="faint small">Output</span><b>{tok(s.output)}</b></div>
          <div><span class="faint small">{s.agent === 'Codex' ? t('Turns') : t('Replies')}</span><b>{s.turns}</b></div>
        </div>
        {#if s.cwd}<div class="faint small ellipsis mono">{s.cwd}</div>{/if}
      </section>
    {:else}
      <section class="panel"><p class="muted">{agents ? t('No recent Claude Code or Codex session: tokens show up as soon as an agent works.') : agentsFailed ? t('Sessions unavailable: trying again shortly.') : t('Reading sessions…')}</p></section>
    {/each}
  </div>
{/snippet}

{#snippet ollamaB()}
  {#if agents?.ollama.length}
    <section class="panel agent"><div class="a-head"><b>Ollama</b><span class="faint small">{t('loaded models')}</span></div>
      {#each agents.ollama as o}<div class="o-row num"><span class="ellipsis">{o.name}</span><span class="faint">{fmt.bytes(o.vram)} in VRAM</span></div>{/each}
    </section>
  {/if}
{/snippet}

{#snippet toolsB()}
  <section class="panel tools-row">
    {#if agents?.running.length}<div class="chips">{#each agents.running as r}<span class="badge ok">{r}</span>{/each}</div>{/if}
    <button onclick={() => navigate('/ai')}><Icon name="terminal" size={18} />{t('Terminal and sessions')}</button>
    {@render mini()}
  </section>
{/snippet}

{#snippet chatNotesB()}{@render noteList(shownToasts?.reason === 'off' ? t('Windows notifications are turned off in Settings.') : t('No messages from {app} in the Windows notification center: apps remove them once you read them.', { app: ctx.app }))}{/snippet}
{#snippet replyB()}<button class="primary wide" onclick={() => navigate('/desktop')}><Icon name="desktop" size={18} />{t('Reply from the remote desktop')}</button>{/snippet}
{#snippet linksB()}
  {#if ctx.app === 'Discord' && links.length}
    <section class="panel"><h3>{t('Saved channels')}</h3>
      <div class="chips">{#each links as l}<button class="tinted" onclick={() => openLink(l.url)}>{l.name}</button>{/each}</div>
    </section>
  {/if}
{/snippet}
{#snippet chatMediaB()}<MediaCard compact />{/snippet}

<!-- video, music and anything else: the time first, then what plays and what arrived -->
{#snippet clockB()}<div class="clock-hero" class:small={ctx.kind === 'general'}><span class="big-time num">{time}</span><span class="day">{date}</span></div>{/snippet}
{#snippet relaxMediaB()}<MediaCard compact={ctx.kind === 'general'} />{/snippet}
{#snippet volumeB()}
  {#if volume && ctx.kind !== 'general'}
    <section class="panel vol">
      <button class="icon" aria-label={volume.muted ? tc('volume', 'Unmute') : tc('volume', 'Mute')} onclick={() => setVolume({ muted: !volume!.muted })}><Icon name={volume.muted ? 'mute' : 'volume'} size={20} /></button>
      <input type="range" min="0" max="100" value={volume.level} aria-label={t('PC volume')} oninput={e => { if (volume) volume.level = Number(e.currentTarget.value) }} onchange={e => setVolume({ level: Number(e.currentTarget.value) })} />
      <span class="num small muted">{volume.level}%</span>
    </section>
  {/if}
{/snippet}
{#snippet timerB()}
  {#if ctx.kind === 'video'}
    <section class="panel timer">
      {#if scheduled && left > 0}
        <span class="grow">{t('Shutdown in')} <b class="num">{mmss(left)}</b></span><button onclick={cancelTimer}>{t('Cancel')}</button>
      {:else}
        <span class="grow muted small">{t('Shut down the PC in')}</span>
        <div class="seg" use:seg role="group" aria-label={t('Shut down the PC in')}>
          {#each [[1800, '30 min'], [3600, t('1 hour')], [7200, t('2 hours')]] as [sec, label]}<button onclick={() => sleepTimer(sec as number, label as string)}>{label}</button>{/each}
        </div>
      {/if}
    </section>
  {/if}
{/snippet}
{#snippet relaxMiniB()}{#if ctx.kind === 'general'}{@render mini()}{/if}{/snippet}
{#snippet winsB()}
  {#if ctx.kind === 'general' && wins.length}
    <section class="panel"><h3>{t('Switch to')}</h3>
      <div class="wins">{#each wins as w}<button class="win" onclick={() => focusWin(w)}><b class="ellipsis">{w.title}</b><span class="faint small">{w.process}</span></button>{/each}</div>
    </section>
  {/if}
{/snippet}
{#snippet relaxNotesB()}{@render noteList(t('No recent notifications.'))}{/snippet}

<div class="now k-{ctx.kind}" style="--k: {k[2]}">
  <header>
    <span class="ib" style="--ib: {k[2]}"><Icon name={k[0]} size={20} stroke={2} /></span>
    <div class="who">
      <span class="faint small ellipsis">{paused ? t('PC paused') : k[1]}{!paused && fg && ctx.kind !== 'general' ? ` · ${t('for {time}', { time: since })}` : ''}{#if ctx.kind === 'game' || ctx.kind === 'ai' || ctx.kind === 'chat'}<span class="tclock num">&nbsp;· {time}</span>{/if}</span>
      <h1 class="ellipsis">{paused ? auth.machine : t(ctx.app) || auth.machine}</h1>
    </div>
    {#if ctx.kind === 'game' || ctx.kind === 'ai' || ctx.kind === 'chat'}<span class="hclock num">{time}</span>{/if}
    {#if !paused}
      <button class="icon" aria-label={t('Arrange blocks')} aria-pressed={arr.editing} onclick={() => (arr.editing = !arr.editing)}><Icon name="edit" size={19} /></button>
    {/if}
    {#if document.fullscreenEnabled}
      <button class="icon" aria-label={full ? t('Exit full screen') : t('Full screen')} onclick={toggleFull}><Icon name="fullscreen" size={20} /></button>
    {/if}
    <button class="icon" aria-label={t('Close Now')} onclick={() => navigate('/')}><Icon name="close" size={20} /></button>
  </header>

  {#if hint}
    <div class="hint" role="note"><Icon name="fullscreen" size={18} /><span class="grow small">{t('For full screen on iPhone open the site from its Home Screen icon: Share → Add to Home Screen.')}</span>
      <button class="icon" aria-label={t('Close the tip')} onclick={() => { hint = false; localStorage.setItem('now.hint', '0') }}><Icon name="close" size={16} /></button></div>
  {/if}

  {#if paused}
    <div class="clock-hero"><span class="big-time num">{time}</span><span class="day">{date}</span>
      <p class="muted">{t('Monitoring is paused: resume it from the Dashboard to see what is happening on the PC again.')}</p></div>

  {:else}
    <div class="blocks"><BlockBoard {arr} {cols} template="minmax(0, 1.1fr) minmax(0, 1fr)" blocks={
      ctx.kind === 'game' ? { gauges: { label: t('Gauges'), body: gaugesB }, facts: { label: t('Details'), body: factsB }, sparks: { label: t('Last minute'), body: sparksB } }
      : ctx.kind === 'ai' ? { sessions: { label: t('Sessions'), body: sessionsB }, ollama: { label: 'Ollama', body: ollamaB }, tools: { label: t('Tools'), body: toolsB } }
      : ctx.kind === 'chat' ? { notes: { label: t('Messages'), body: chatNotesB }, reply: { label: t('Reply'), body: replyB }, links: { label: t('Saved channels'), body: linksB }, media: { label: t('Now playing'), body: chatMediaB }, mini: { label: t('Resources'), body: mini } }
      : { clock: { label: t('Time'), body: clockB }, keypad: { label: t('Shortcuts'), body: keypad }, media: { label: t('Now playing'), body: relaxMediaB }, volume: { label: t('Volume'), body: volumeB },
          timer: { label: t('Shutdown'), body: timerB }, mini: { label: t('Resources'), body: relaxMiniB }, wins: { label: t('Switch to'), body: winsB }, notes: { label: t('Notifications'), body: relaxNotesB } }
    } /></div>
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
  @media (max-width: 480px) { .hclock { display: none; } .tclock { display: inline; } h1 { font-size: 22px; } header { gap: 10px; } }
  .blocks { min-width: 0; align-self: start; }
  .sessions { display: grid; grid-template-columns: repeat(auto-fit, minmax(280px, 1fr)); gap: var(--sp-4); }
  .panel { background: var(--surface); border-radius: var(--radius-xl); box-shadow: var(--edge); padding: var(--sp-4); min-width: 0; }
  h3 { font-size: var(--fs-sub); color: var(--text-2); margin-bottom: 10px; }

  /* game: two big dials, then the numbers a player glances at */
  .gauges { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; }
  .gauge { position: relative; aspect-ratio: 1; max-width: 260px; width: 100%; justify-self: center; }
  .gauge svg { width: 100%; height: 100%; rotate: -90deg; }
  .gauge circle { fill: none; stroke-width: 9; stroke-linecap: round; }
  .track { stroke: var(--surface-2); }
  .val { stroke: var(--c); transition: stroke-dasharray 700ms var(--ease-out); filter: drop-shadow(0 0 6px color-mix(in srgb, var(--c) 60%, transparent)); }
  .g-in { position: absolute; inset: 0; display: grid; place-content: center; justify-items: center; gap: 2px; }
  .g-v { font: 650 clamp(34px, 9vw, 56px)/1 var(--font-display); letter-spacing: -0.04em; color: var(--c); }
  .g-v small { font-size: 0.4em; opacity: 0.7; }
  .g-l { font-weight: 600; color: var(--text-2); }
  .g-t { font: 600 18px/1 var(--font-display); }
  .facts { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 14px 18px; }
  .fact { display: grid; gap: 3px; min-width: 0; }
  .fact > span:first-child { font-size: var(--fs-foot); color: var(--c); font-weight: 600; }
  .fact b { font: 650 20px/1.15 var(--font-display); letter-spacing: -0.02em; }
  .fact small { color: var(--text-2); }
  .sparks { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; }
  .bar { display: block; height: 6px; border-radius: var(--pill); background: var(--surface-2); overflow: hidden; margin-top: 4px; }
  /* the fill slides in from the left (transform: no layout per update); the track clips it, its rounded end stays round */
  .bar i { display: block; width: 100%; height: 100%; border-radius: inherit; background: var(--c, var(--accent)); transform: translateX(-100%); transition: transform 600ms var(--ease-out); }
  .bar.big { height: 10px; margin-top: 8px; }
  .bar i.warn { background: var(--warn); } .bar i.bad { background: var(--bad); }
  .warn { color: var(--warn); } .bad { color: var(--bad); }

  /* AI: per agent, the context first (it is what runs out), then the session's totals */
  .agent { display: grid; gap: 14px; --c: var(--c-ai); }
  .a-head { display: flex; align-items: center; gap: 8px; min-width: 0; flex-wrap: wrap; }
  .a-head b { font-size: var(--fs-head); }
  .a-ago { margin-left: auto; }
  .ctx { display: grid; }
  .ctx-v { font: 650 clamp(34px, 8vw, 48px)/1.1 var(--font-display); letter-spacing: -0.03em; color: var(--c-ai); }
  .ctx-v small { font-size: 0.42em; color: var(--text-2); letter-spacing: 0; }
  .a-facts { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 10px; }
  .a-facts div { display: grid; }
  .a-facts b { font: 650 20px/1.2 var(--font-display); }
  .o-row { display: flex; justify-content: space-between; gap: 10px; }
  .tools-row { display: grid; gap: 12px; align-content: start; }
  .tools-row > button { justify-self: start; }
  .chips { display: flex; flex-wrap: wrap; gap: 6px; }

  /* video, music, everything else: a clock you can read from the sofa */
  .clock-hero { display: grid; align-content: center; justify-items: start; padding: 8px 4px; min-width: 0; container-type: inline-size; }
  /* sized by its own column, not the screen: in landscape it shares the width with the player (overlap of 04/12) */
  .big-time { font: 700 clamp(48px, 34cqi, 168px)/0.95 var(--font-display); letter-spacing: -0.05em; white-space: nowrap; }
  .clock-hero.small .big-time { font-size: clamp(48px, 24cqi, 112px); }
  .pad { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: 8px; }
  .pad button { min-height: 48px; justify-content: center; font-weight: 600; }
  .wins { display: grid; gap: 2px; }
  .win { display: flex; flex-direction: column; align-items: flex-start; justify-content: center; gap: 0; min-width: 0; width: 100%; text-align: left; padding: 8px 12px; border-radius: 12px; background: transparent; box-shadow: none; }
  .win { transition: background-color var(--dur-1) var(--ease); }
  .win:active:not(:disabled) { transform: none; background: var(--surface-press); }
  @media (hover: hover) and (pointer: fine) { .win:hover { background: var(--surface-2); } }
  .win b { max-width: 100%; font-weight: 600; }
  .day { font-size: clamp(17px, 4vw, 24px); color: var(--text-2); text-transform: capitalize; margin-top: 6px; }
  .clock-hero p { margin-top: 16px; max-width: 40ch; }
  .vol { display: flex; align-items: center; gap: 12px; padding: 10px 16px 10px 8px; }
  .vol input { flex: 1; padding: 0; accent-color: var(--accent); min-height: 0; }
  .timer { display: flex; align-items: center; gap: 10px; flex-wrap: wrap; padding: 10px 10px 10px 16px; }
  .timer .grow { flex: 1; }
  .wide { width: 100%; }
  .notes { display: grid; gap: 4px; align-content: start; }
  .note { display: grid; gap: 2px; padding: 10px 0; border-top: 0.5px solid var(--sep); }
  .note:first-of-type { border-top: 0; padding-top: 0; }
  .n-head { display: flex; gap: 10px; align-items: baseline; min-width: 0; }
  .n-head b { flex: 1; font-weight: 600; }
  .n-app { display: flex; align-items: center; gap: 6px; min-width: 0; }
  .n-app img { flex-shrink: 0; border-radius: 3px; }
  .note p { white-space: pre-line; display: -webkit-box; -webkit-line-clamp: 3; line-clamp: 3; -webkit-box-orient: vertical; overflow: hidden; }
  .mini { display: flex; gap: 6px 16px; flex-wrap: wrap; font-size: var(--fs-sub); color: var(--text-2); }
  .mini span { display: flex; align-items: center; gap: 6px; }
  .mini i { width: 8px; height: 8px; border-radius: 50%; background: var(--c); }
  .mini b { color: var(--text); }
  @media (max-width: 380px) { .gauges { gap: 6px; } .facts { grid-template-columns: 1fr 1fr; } }
</style>
