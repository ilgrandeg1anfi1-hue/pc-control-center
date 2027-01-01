<script lang="ts">
  import { live, recent, fmt, navigate, auth, setMode, lastAnswer } from '../lib/state.svelte'
  import { post, get } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import Spark from '../lib/Spark.svelte'
  import Icon from '../lib/Icon.svelte'
  import DesktopPreview from './DesktopPreview.svelte'
  import { openNow } from './Now.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import { peekCache, setCache } from '../lib/cache'
  import Num from '../lib/Num.svelte'
  import { onMount } from 'svelte'
  import { flip } from 'svelte/animate'
  import { fade } from 'svelte/transition'
  import { reduce, seg } from '../lib/motion'
  import { on } from '../lib/state.svelte'
  import { classify, type Fg } from '../lib/context'
  import { MediaQuery } from 'svelte/reactivity'
  import { Arrangement } from '../lib/arrange.svelte'
  import BlockBoard from '../lib/BlockBoard.svelte'
  import { t, dec, tc } from '../lib/i18n'

  // what the PC is doing now: a doorway to the "Now" side screen
  let fg = $state<Fg | null>(peekCache('/api/u/context') ?? null)
  onMount(() => {
    const load = () => get('/api/u/context').then(d => { if (d) fg = d }).catch(() => {})
    load()
    const offs = [on('context', (d: Fg) => (fg = setCache('/api/u/context', d))), on('reconnect', load)]
    return () => offs.forEach(f => f())
  })
  const nowCtx = $derived(classify(fg))
  const nowLook: Record<string, [string, string]> = {
    game: ['game', t('Playing')], ai: ['ai', t('AI agent in')], video: ['play', t('Watching')],
    chat: ['chat', t('In chat on')], music: ['music', t('Listening on')], general: ['now', t('In the foreground')],
  }

  const m = $derived(live.metrics)
  // re-read the non-reactive ring each time a new snapshot arrives
  const hist = $derived.by(() => { m; return recent.slice(-60) })
  const series = (f: (s: any) => number | null | undefined) => hist.map(s => f(s) ?? 0)
  const short1 = (v: number) => dec(v, +v.toFixed(1) % 1 ? 1 : 0) // one decimal, when there is one
  const gb = (b: number) => short1(b / 1024 ** 3)
  const sourceName: Record<string, string> = { hwinfo: 'HWiNFO', lhm: 'LibreHardwareMonitor', basic: t('only Windows') }
  const phys = $derived((m?.net ?? []).filter((n: any) => n.kind !== 'tailscale'))
  const go = (p: string) => (e: MouseEvent) => { e.preventDefault(); navigate(p) }
  const paused = $derived(auth.mode === 'paused')
  let choosing = $state(false), choseAt = 0
  async function pause(minutes: number | null) {
    if (performance.now() - choseAt < 600) return // the second of two quick taps on "Pause" lands on "Until resumed", which comes up in its place
    choosing = false
    const now = await attempt(() => get('/api/mode'))
    if (now && (now.remote || now.jobs > 0)) {
      const what = [now.remote && t('Remote desktop, webcam and phone devices in use will be closed.'), now.jobs > 0 && t('Running operations will continue.')].filter(Boolean).join(' ')
      if (!(await confirm(t('Operations in progress'), what, t('Pause anyway')))) return
    }
    const r = await attempt(() => post('/api/mode', { mode: 'paused', minutes }))
    if (r) setMode(r)
  }
  async function resume() {
    const r = await attempt(() => post('/api/mode', { mode: 'active' }))
    if (r) setMode(r)
  }
  function level(v: number | null | undefined, warn: number, bad: number) { return v == null ? '' : v >= bad ? 'bad' : v >= warn ? 'warn' : '' }
  const cpuName = (n: string) => n.replace(/\(R\)|\(TM\)|CPU|@.*$/g, '').replace(/\s+Processor$/, '').trim()
  const gpuName = (n: string) => n.replace(/\((R|TM)\)|NVIDIA |AMD |GeForce |Radeon (?=RX|\d)/g, '').replace(/ Graphics$/, '').trim()
  const speed = (b: number) => (b >= 1e9 ? short1(b / 1e9) + ' Gbps' : short1(b / 1e6) + ' Mbps')
  const full = (v: any) => Math.min(Math.round(100 - (100 * v.free) / v.total), v.free > 0 ? 99 : 100) // 100% only when nothing is left
  const sum = (k: string) => phys.reduce((a: number, x: any) => a + x[k], 0)
  const split = (s: string) => s.split(' ') as [string, string]

  // a shutdown or a restart already on its way, with the way to stop it
  let scheduled = $state<{ action: string; at: number } | null>(peekCache<any>('/api/power')?.scheduled ?? null)
  onMount(() => {
    const load = () => get('/api/power').then(p => (scheduled = p.scheduled)).catch(() => {})
    load()
    const offs = [on('event', e => { if (e.kind === 'power') load() }), on('reconnect', load)]
    return () => offs.forEach(f => f())
  })
  let now = $state(Date.now())
  $effect(() => { if (!scheduled) return; now = Date.now(); const t = setInterval(() => (now = Date.now()), 1000); return () => clearInterval(t) }) // not with the metrics: none come while paused
  const left = $derived(scheduled ? Math.ceil(scheduled.at - now / 1000) : 0)
  async function stopPower() {
    if (await attempt(() => post('/api/power', { action: 'cancel' }), t('Cancelled')) !== undefined) scheduled = null
  }

  // the busiest processes, refreshed while the dashboard is visible and the service is not paused
  let procs = $state<{ pid: number; name: string; cpu: number; memory: number }[]>(peekCache('/api/processes') ?? [])
  let more = $state(false)
  onMount(() => {
    let alive = true, t: ReturnType<typeof setTimeout>
    const load = async () => {
      if (!document.hidden && auth.mode !== 'paused') procs = await get('/api/processes').catch(() => procs)
      if (alive) t = setTimeout(load, 4000)
    }
    load()
    return () => { alive = false; clearTimeout(t) }
  })
  const busy = $derived([...procs].sort((a, b) => b.cpu - a.cpu).slice(0, more ? 8 : 3))

  // movable blocks: two columns when the page is wide or the phone is turned, one otherwise
  const arr = new Arrangement('dashboard', {
    1: [['status', 'screen', 'media', 'resources', 'storage', 'activity']],
    2: [['screen', 'resources', 'storage'], ['status', 'media', 'activity']],
  })
  const short = new MediaQuery('max-height: 500px')
  let width = $state(0)
  const cols = $derived(width >= 880 || short.current ? 2 : 1)
</script>

{#snippet screenBlock()}<DesktopPreview />{/snippet}

{#snippet statusBlock()}
  <section class="state" class:paused>
    <p class="host"><span class="led" class:paused class:offline={!live.online}></span>{auth.machine}</p>
    <h1 aria-live="polite">{!live.online ? t('Unreachable') : paused ? t('Paused') : t('On')}</h1>
    {#if paused}
      <p class="detail">{live.modeUntil ? t('Resumes by itself at {time}.', { time: fmt.hour(live.modeUntil) }) + ' ' : ''}{t('Monitoring, previews and links are stopped; the remote desktop, files and apps come back on if you open them.')}</p>
    {:else}
      <p class="detail num">{!live.online ? lastAnswer() : m ? t('for {time}', { time: fmt.duration(m.uptime) }) : t('Connecting…')}</p>
    {/if}
    {#if left > 0 && live.online}
      {@const time = left < 60 ? `${left} s` : fmt.duration(left)}
      <div class="soon num" role="status"><Icon name="power" size={18} stroke={2.2} /><span>{scheduled?.action === 'restart' ? t('Restarts in {time}', { time }) : t('Shuts down in {time}', { time })}</span><button class="tinted" onclick={stopPower}>{t('Cancel')}</button></div>
    {/if}

    {#if !fg || paused}
      <a class="now" href="/now" onclick={e => { e.preventDefault(); openNow() }}><Icon name="now" size={16} stroke={2} />{t('Now')}<Icon name="chevron" size={14} stroke={2.2} /></a>
    {:else}
      {@const l = nowLook[nowCtx.kind]}
      <a class="now" href="/now" onclick={e => { e.preventDefault(); openNow() }}>
        <Icon name={l[0]} size={16} stroke={2} />
        <span class="ellipsis"><span class="faint">{l[1]}</span> {t(nowCtx.app) || fg.process}</span>
        <Icon name="chevron" size={14} stroke={2.2} />
      </a>
    {/if}

    <div class="actions">
      {#if paused}
        <button class="primary" onclick={resume}><Icon name="play" size={16} stroke={2.2} />{t('Resume')}</button>
      {:else if choosing}
        <div class="seg durations" use:seg role="group" aria-label={t('Pause length')}>
          {#each [[15, '15 min'], [60, t('1 hour')], [120, t('2 hours')], [null, t('Until resumed')]] as [min, label]}
            <button onclick={() => pause(min as number | null)}>{label}</button>
          {/each}
        </div>
        <button class="plain" onclick={() => (choosing = false)}>{t('Cancel')}</button>
      {:else}
        <button class="primary" disabled={!live.online} onclick={() => navigate('/desktop')}><Icon name="desktop" size={17} />{t('Open desktop')}</button>
        <button disabled={!live.online} onclick={() => { choosing = true; choseAt = performance.now() }}><Icon name="pause" size={15} stroke={2.2} />{tc('mode', 'Pause')}</button>
      {/if}
    </div>

  </section>
{/snippet}

{#snippet mediaBlock()}<MediaCard compact />{/snippet}

<!-- metrics are not collected while paused: stale numbers would read as live, so these blocks stay empty (and hidden) -->
{#snippet resourcesBlock()}
  {#if paused}{:else if !m}
    <div class="strip skeleton" aria-busy="true" aria-label={t('Waiting for data from the PC')} style="height: 168px"></div>
  {:else}
    <section class="strip" class:stale={!live.online} aria-label={t('Real-time resources')} in:fade={{ duration: reduce ? 0 : 240 }}>
      <a class="tile" data-zoom="/monitor/cpu" href="/monitor/cpu" onclick={go('/monitor/cpu')} style="--c: var(--m-cpu)">
        <div class="t-head"><span class="dot"></span><h3>CPU</h3><span class="model ellipsis">{cpuName(m.cpu.name)}</span></div>
        <div class="fig {level(m.cpu.load, 85, 97)}"><Num value={m.cpu.load} unit="%" /></div>
        <Spark values={series(s => s.cpu.load)} color="var(--m-cpu)" />
        <div class="facts num">
          <span class={level(m.cpu.temp, 80, 90)}>{fmt.temp(m.cpu.temp)}</span>
          {#if m.cpu.clock}<span>{dec(m.cpu.clock / 1000, 2)} GHz</span>{/if}
          {#if m.cpu.power}<span>{Math.round(m.cpu.power)} W</span>{/if}
        </div>
      </a>

      {#each m.gpus as g, i}
        <a class="tile" data-zoom="/monitor/gpu{i}" href="/monitor/gpu{i}" onclick={go('/monitor/gpu' + i)} style="--c: var(--m-gpu)">
          <div class="t-head"><span class="dot"></span><h3 class="ellipsis">{m.gpus.length > 1 ? gpuName(g.name) : 'GPU'}</h3><span class="model ellipsis">{m.gpus.length > 1 ? 'GPU' : gpuName(g.name)}</span></div>
          <div class="fig {level(g.load, 90, 98)}"><Num value={g.load} unit="%" /></div>
          <Spark values={series(s => s.gpus[i]?.load)} color="var(--m-gpu)" />
          <div class="facts num">
            <span class={level(g.temp, 78, 85)}>{fmt.temp(g.temp)}</span>
            {#if g.memTotal}<span>{gb(g.memUsed ?? 0)}/{gb(g.memTotal)} GB</span>{/if}
            {#if g.power != null}<span>{Math.round(g.power)} W</span>{/if}
          </div>
        </a>
      {/each}

      <a class="tile" data-zoom="/monitor/ram" href="/monitor/ram" onclick={go('/monitor/ram')} style="--c: var(--m-ram)">
        <div class="t-head"><span class="dot"></span><h3>{t('Memory')}</h3><span class="model">{gb(m.ram.total)} GB</span></div>
        <div class="fig {level((100 * m.ram.used) / m.ram.total, 85, 95)}"><Num value={(100 * m.ram.used) / m.ram.total} unit="%" /></div>
        <Spark values={series(s => (100 * s.ram.used) / s.ram.total)} color="var(--m-ram)" />
        <div class="facts num"><span>{t('{n} GB in use', { n: gb(m.ram.used) })}</span></div>
      </a>

      <a class="tile" data-zoom="/monitor/net" href="/monitor/net" onclick={go('/monitor/net')} style="--c: var(--m-net)">
        <div class="t-head"><span class="dot"></span><h3>{t('Network')}</h3><span class="model ellipsis">{phys.map((n: any) => n.name).join(', ')}</span></div>
        <div class="net num">
          {#each [['down', 'rx', t('Receiving')], ['up', 'tx', t('Sending')]] as [icon, k, label]}
            {@const [n, u] = split(fmt.bits(sum(k)))}
            <div aria-label="{label} {n} {u}"><Icon name={icon} size={14} stroke={2.6} /><b>{n}</b><span class="unit">{u}</span></div>
          {/each}
        </div>
        <Spark values={series(s => s.net.filter((n: any) => n.kind !== 'tailscale').reduce((a: number, n: any) => a + n.rx + n.tx, 0))} color="var(--m-net)" max={1} />
        <div class="facts num">{#each phys as n}<span>{speed(n.speed)}</span>{/each}</div>
      </a>
    </section>

  {/if}
{/snippet}

{#snippet storageBlock()}
  {#if m && !paused}
      <section class="module disks" class:stale={!live.online} data-zoom="/monitor/disk" aria-labelledby="disks-h">
        <a class="m-head" href="/monitor/disk" onclick={go('/monitor/disk')}>
          <h2 id="disks-h">{t('Storage')}</h2>
          <span class="io num"><Icon name="down" size={12} stroke={2.6} />{fmt.rate(m.disks.reduce((a: number, d: any) => a + d.read, 0))}<Icon name="up" size={12} stroke={2.6} />{fmt.rate(m.disks.reduce((a: number, d: any) => a + d.write, 0))}</span>
          <Icon name="chevron" size={16} />
        </a>
        <div class="vols">
          {#each m.volumes as v}
            {@const used = 100 - (100 * v.free) / v.total}
            {@const disk = m.disks.find((d: any) => d.letters.split(' ').includes(v.letter))}
            <div class="vol">
              <div class="vol-head">
                <strong>{v.letter.replace(':', '')}</strong>
                <span class="vname ellipsis">{v.label || disk?.name || tc('volume', 'Local disk')}</span>
                <span class="free num {level(used, 90, 95)}">{t('{size} free', { size: fmt.bytes(v.free) })}</span>
              </div>
              <div class="cap {level(used, 90, 95)}" role="meter" aria-label={t('Space used on {drive}', { drive: v.letter })} aria-valuenow={full(v)} aria-valuemin="0" aria-valuemax="100" aria-valuetext={t('{pct}% used, {free} free of {total}', { pct: full(v), free: fmt.bytes(v.free), total: fmt.bytes(v.total) })}>
                <span style="transform: scaleX({used / 100})"></span>
              </div>
              <div class="vol-foot num">
                <span>{t('{pct}% of {total}', { pct: full(v), total: fmt.bytes(v.total) })}</span>
                {#if disk?.temp != null}<span>{fmt.temp(disk.temp)}</span>{/if}
                {#if disk?.life != null}<span class={disk.life < 20 ? 'bad' : disk.life < 50 ? 'warn' : ''}>{t('health {life}%', { life: disk.life })}</span>{/if}
              </div>
            </div>
          {/each}
        </div>
      </section>

  {/if}
{/snippet}

{#snippet activityBlock()}
  {#if m && !paused}
      <section class="module activity" class:stale={!live.online} data-zoom="/monitor/processes" aria-labelledby="act-h">
        <a class="m-head" href="/monitor/processes" onclick={go('/monitor/processes')}>
          <h2 id="act-h">{t('Activity')}</h2><span class="io">{t('processes by CPU')}</span><Icon name="chevron" size={16} />
        </a>
        {#if busy.length}
          <ol class="procs">
            {#each busy as p (p.pid)}
              <li animate:flip={{ duration: reduce ? 0 : 420, easing: t => 1 - Math.pow(1 - t, 3) }}>
                <span class="pname ellipsis">{p.name}</span>
                <span class="pmem num">{fmt.bytes(p.memory)}</span>
                <span class="pcpu num {level(p.cpu, 40, 80)}">{dec(p.cpu, 1)}%</span>
              </li>
            {/each}
          </ol>
          <button class="plain more" aria-expanded={more} onclick={() => (more = !more)}>{more ? t('Show less') : t('Show more')}<Icon name="down" size={14} stroke={2.4} /></button>
        {:else}
          <p class="faint small loading">{t('Reading processes…')}</p>
        {/if}
        <div class="sensors">
          {#if m.fans.length}
            <div class="fans num">{#each m.fans as f}<span><Icon name="refresh" size={13} stroke={2.2} />{f.name} <b>{Math.round(f.rpm)}</b> {t('rpm')}</span>{/each}</div>
          {/if}
          <a class="row-link" data-zoom="/monitor/sensors" href="/monitor/sensors" onclick={go('/monitor/sensors')}>
            <Icon name="signal" size={16} stroke={2} /><span>{t('All sensors')}</span><span class="src faint">{sourceName[m.sensors.source] ?? m.sensors.source}</span><Icon name="chevron" size={15} />
          </a>
        </div>
      </section>
  {/if}
{/snippet}

<div class="page dash" bind:clientWidth={width}>
  <BlockBoard {arr} {cols} template={short.current ? 'minmax(0, 1.15fr) minmax(250px, 1fr)' : 'minmax(0, 1.62fr) minmax(300px, 1fr)'} blocks={{
    screen: { label: t('Screen'), body: screenBlock }, status: { label: t('Status'), body: statusBlock }, media: { label: t('Now playing'), body: mediaBlock },
    resources: { label: t('Resources'), body: resourcesBlock }, storage: { label: t('Storage'), body: storageBlock }, activity: { label: t('Activity'), body: activityBlock },
  }} />
  {#if !arr.editing}
    <button class="plain arrange" onclick={() => { arr.editing = true; scrollTo({ top: 0, behavior: reduce ? 'auto' : 'smooth' }) }}><Icon name="edit" size={16} />{t('Edit layout')}</button>
  {/if}
</div>

<style>
  /* each block sizes itself by the column it sits in (container queries on the block), whichever column the user puts it in */
  .dash { display: grid; grid-template-columns: minmax(0, 1fr); gap: var(--sp-4); align-content: start; }
  .arrange { justify-self: center; gap: 8px; margin-top: var(--sp-2); font-size: var(--fs-sub); color: var(--text-2); }

  /* ---- the PC's state: big word, the facts under it, the two actions */
  .state { display: grid; grid-template-columns: minmax(0, 1fr); gap: 0; min-width: 0; padding: 6px 2px 2px; }
  .host { display: flex; align-items: center; gap: 8px; font-size: var(--fs-foot); font-weight: 600; letter-spacing: 0.04em; color: var(--text-2); text-transform: uppercase; }
  .led { width: 8px; height: 8px; border-radius: 50%; background: var(--ok); box-shadow: 0 0 0 3px color-mix(in srgb, var(--ok) 22%, transparent); }
  .led.offline { background: var(--text-3); box-shadow: none; }
  .led.paused { background: var(--warn); box-shadow: 0 0 0 3px color-mix(in srgb, var(--warn) 22%, transparent); }
  h1 { font-size: clamp(36px, 12cqi, var(--fs-hero)); font-weight: 680; letter-spacing: -0.045em; line-height: 1; margin: 10px 0 8px; }
  .detail { color: var(--text-2); font-size: var(--fs-head); letter-spacing: -0.01em; max-width: 44ch; }
  .paused .detail { font-size: var(--fs-body); }
  .now { display: inline-flex; align-items: center; gap: 8px; justify-self: start; max-width: 100%; margin-top: 14px; padding: 7px 12px 7px 11px; border-radius: var(--pill);
    background: var(--surface-2); color: var(--text); font-size: var(--fs-sub); font-weight: 520; transition: background-color var(--dur-2) var(--ease), transform var(--dur-1) var(--ease); }
  .now > :global(svg:first-child) { color: var(--text-2); flex: none; }
  .now > :global(svg:last-child) { color: var(--text-3); flex: none; }
  .now:active { transform: scale(0.97); }
  @media (hover: hover) and (pointer: fine) { .now:hover { background: var(--surface-3); } }
  .soon { display: flex; align-items: center; gap: 10px; margin-top: 14px; padding: 6px 6px 6px 14px; border-radius: var(--radius-l); font-weight: 600; background: color-mix(in srgb, var(--warn) 12%, var(--surface)); }
  .soon > :global(svg) { color: var(--warn); flex: none; }
  .soon span { flex: 1; min-width: 0; }
  /* figures of a PC that no longer answers: still there, but plainly not of now */
  .stale { opacity: 0.5; transition: opacity var(--dur-3) var(--ease); }
  .actions { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 20px; }
  .actions > button { flex: 1 1 auto; min-height: 44px; padding: 10px 20px; white-space: nowrap; }
  @container (max-width: 360px) { .actions > button { padding: 10px 12px; font-size: var(--fs-sub); } }
  .durations { flex: 1 1 100%; }
  .durations button { font-size: var(--fs-sub); }
  /* phone landscape: little height, the type tightens */
  @media (max-height: 500px) {
    h1 { font-size: 36px; margin: 4px 0 2px; }
    .detail { font-size: var(--fs-body); }
    .now { margin-top: 10px; }
    .actions { margin-top: 12px; }
    .actions > button { min-height: max(40px, var(--tap)); padding: 8px 16px; }
  }

  /* ---- the four resources, one instrument: hairlines between, no card per number */
  .strip { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); border-radius: var(--radius-xl); overflow: hidden;
    background: var(--surface); box-shadow: var(--edge); }
  /* all on one line, or two by two: none is left alone on a line half empty */
  .strip > :last-child:nth-child(odd) { grid-column: 1 / -1; }
  @container (min-width: 620px) {
    .strip:not(:has(> :nth-child(5))) { grid-template-columns: none; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); }
    .strip:not(:has(> :nth-child(5))) > :last-child { grid-column: auto; }
  }
  .tile { position: relative; display: flex; flex-direction: column; gap: 6px; padding: 16px 18px 14px; color: var(--text); min-width: 0;
    box-shadow: -1px 0 0 var(--sep), 0 -1px 0 var(--sep); transition: background-color var(--dur-2) var(--ease); }
  .tile:active { background: var(--surface-press); transition-duration: 0s; }
  @media (hover: hover) and (pointer: fine) { .tile:hover { background: var(--surface-hover); } }
  .t-head { display: flex; align-items: center; gap: 7px; min-width: 0; }
  .t-head h3 { font-size: var(--fs-foot); color: var(--text-2); font-weight: 600; flex-shrink: 0; letter-spacing: 0; }
  .t-head h3.ellipsis { flex: 0 1 auto; }
  .model { margin-left: auto; flex: 0 1 auto; min-width: 0; font-size: var(--fs-cap); color: var(--text-3); }
  .dot { width: 7px; height: 7px; border-radius: 50%; background: var(--c); flex-shrink: 0; }
  .fig { font-size: var(--fs-fig); font-weight: 600; line-height: 1.04; letter-spacing: -0.045em; font-variant-numeric: tabular-nums; margin: 2px 0 4px; transition: color 600ms ease; }
  .fig :global(.unit) { color: var(--text-3); font-size: 0.42em; font-weight: 560; letter-spacing: 0; margin-left: 0.12em; }
  .tile :global(.spark) { margin: auto 0 4px; } /* lines and last rows level, whatever the height of the figures */
  .facts { display: flex; gap: 4px 10px; flex-wrap: wrap; font-size: var(--fs-foot); color: var(--text-2); }
  /* a resource under strain keeps its color until it calms down: the change stays lit */
  .warn { color: var(--warn) !important; }
  .bad { color: var(--bad) !important; }
  .net { display: grid; gap: 0; font-size: 21px; font-weight: 600; letter-spacing: -0.03em; line-height: 1.25; margin: 4px 0 1px; min-height: 52px; }
  .net div { display: flex; align-items: baseline; gap: 5px; white-space: nowrap; }
  .net :global(svg) { align-self: center; color: var(--c); }
  .net .unit { font-size: 12px; font-weight: 560; color: var(--text-3); letter-spacing: 0; }
  @container (max-width: 520px) { .fig { font-size: 36px; } .tile { padding: 14px 14px 12px; } .model { display: none; } }

  /* ---- below the fold: matte modules of different weight */
  .module { background: var(--surface); border-radius: var(--radius-xl); box-shadow: var(--edge); padding: 8px; min-width: 0; }
  .m-head { display: flex; align-items: center; gap: 10px; padding: 10px 12px; border-radius: var(--radius-in); color: var(--text); transition: background-color var(--dur-2) var(--ease); }
  .m-head h2 { font-size: var(--fs-head); font-weight: 620; letter-spacing: -0.015em; }
  .m-head .io { min-width: 0; overflow: hidden; margin-left: auto; display: flex; align-items: center; gap: 4px; color: var(--text-3); font-size: var(--fs-cap); white-space: nowrap; }
  .m-head .io :global(svg:nth-child(2)) { margin-left: 6px; }
  @container (max-width: 300px) { .disks .m-head { flex-wrap: wrap; row-gap: 4px; } .disks .m-head h2 { flex: 1; } .disks .io { order: 3; flex-basis: 100%; margin-left: 0; } }
  .m-head :global(svg) { flex: none; }
  .m-head > :global(svg:last-child) { color: var(--text-3); }
  @media (hover: hover) and (pointer: fine) { .m-head:hover, .row-link:hover { background: var(--surface-hover); } }
  .m-head:active, .row-link:active { background: var(--surface-press); transition-duration: 0s; }

  .vols { display: grid; grid-template-columns: repeat(auto-fill, minmax(240px, 1fr)); gap: 18px 26px; padding: 8px 12px 14px; }
  .vol { display: grid; gap: 7px; min-width: 0; }
  .vol-head { display: flex; gap: 10px; align-items: baseline; min-width: 0; }
  .vol-head strong { font-size: var(--fs-t3); font-weight: 650; letter-spacing: -0.02em; line-height: 1; }
  .vname { color: var(--text-3); font-size: var(--fs-foot); }
  .free { margin-left: auto; white-space: nowrap; font-size: var(--fs-foot); font-weight: 560; }
  .cap { position: relative; height: 10px; border-radius: 5px; background: color-mix(in srgb, var(--text) 9%, transparent); overflow: hidden; }
  .cap span { position: absolute; inset: 0; transform-origin: left; background: var(--m-disk); transition: transform 900ms var(--ease-out); }
  .cap.warn span { background: var(--warn); }
  .cap.bad span { background: var(--bad); }
  .vol-foot { display: flex; gap: 12px; font-size: var(--fs-cap); color: var(--text-3); }
  .vol-foot .warn, .vol-foot .bad { font-weight: 600; }

  .procs { list-style: none; margin: 0; padding: 0 4px; display: grid; }
  .procs li { display: grid; grid-template-columns: minmax(0, 1fr) auto 64px; gap: 14px; align-items: baseline; padding: 9px 8px; font-size: var(--fs-sub); }
  .procs li + li { box-shadow: 0 -1px 0 var(--sep); }
  .pname { font-weight: 520; }
  .pmem { color: var(--text-3); font-size: var(--fs-foot); }
  .pcpu { text-align: right; font-weight: 600; }
  .more { margin: 2px 4px 4px; gap: 4px; font-size: var(--fs-sub); }
  .more :global(svg) { transition: transform var(--dur-3) var(--ease); }
  .more[aria-expanded='true'] :global(svg) { transform: rotate(180deg); }
  .loading { padding: 8px 12px 12px; }
  .sensors { border-top: 1px solid var(--sep); margin: 4px 4px 0; padding-top: 4px; }
  .fans { display: flex; flex-wrap: wrap; gap: 4px 16px; padding: 10px 8px 4px; font-size: var(--fs-foot); color: var(--text-2); }
  .fans span { display: inline-flex; align-items: center; gap: 5px; }
  .fans b { color: var(--text); font-weight: 600; }
  .row-link { display: flex; align-items: center; gap: 10px; padding: 10px 8px; min-height: 44px; border-radius: 12px; color: var(--text); font-weight: 520; font-size: var(--fs-sub); transition: background-color var(--dur-2) var(--ease); }
  .row-link > :global(svg:first-child) { color: var(--m-temp); }
  .row-link > span:not(.src) { flex: 1; }
  .row-link .src { font-size: var(--fs-cap); font-weight: 450; }
  .row-link > :global(svg:last-child) { color: var(--text-3); }

</style>
