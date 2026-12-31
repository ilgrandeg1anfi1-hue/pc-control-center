<script lang="ts">
  import { seg, reduce } from '../lib/motion'
  import { slide } from 'svelte/transition'
  import { cubicOut } from 'svelte/easing'
  import { live, auth, navigate, fmt, on } from '../lib/state.svelte'
  import { get, post } from '../lib/api'
  import { confirm, attempt } from '../lib/confirm.svelte'
  import Chart from '../lib/Chart.svelte'
  import Icon from '../lib/Icon.svelte'
  import Failed from '../lib/Failed.svelte'
  import WatchBell from '../lib/WatchBell.svelte'
  import { loadWatched } from '../lib/push.svelte'
  import { t, dec, tc } from '../lib/i18n'

  const m = $derived(live.metrics)
  let { path }: { path: string } = $props()
  const tab = $derived(path.split('/')[2] || 'cpu')
  const tabs = $derived([
    ['cpu', 'CPU'],
    ...(m?.gpus ?? []).map((_: any, i: number) => [`gpu${i}`, (m?.gpus.length ?? 0) > 1 ? `GPU ${i + 1}` : 'GPU']),
    ['ram', t('Memory')], ['disk', t('Disks')], ['net', t('Network')], ['processes', t('Processes')], ['sensors', t('Sensors')],
  ])
  const ranges = [['1h', t('1 hour')], ['6h', t('6 hours')], ['24h', t('24 hours')], ['7d', t('7 days')], ['30d', t('30 days')]]
  let range = $state('1h')

  const pct = (v: number) => `${Math.round(v)}%`
  const deg = (v: number) => `${Math.round(v)}°`
  type Def = { key: string; label: string; color: string; scale?: 'y' | 'r'; format: (v: number) => string; steps?: number[] }
  // round numbers once written: bytes go by 1024, bits by 1000 and are eight for every byte measured
  const by1024 = Array.from({ length: 40 }, (_, i) => 2 ** i), byBits = Array.from({ length: 12 }, (_, i) => [1, 2, 5].map(n => (n * 10 ** i) / 8)).flat()
  const charts: Record<string, () => { yMax?: number; series: Def[] }> = {
    cpu: () => ({ yMax: 100, series: [{ key: 'cpu.load', label: t('Usage'), color: '--m-cpu', format: pct }, { key: 'cpu.temp', label: t('Temperature'), color: '--m-temp', scale: 'r', format: deg }] }),
    ram: () => ({ yMax: 100, series: [{ key: 'ram.load', label: t('In use'), color: '--m-ram', format: pct }] }),
    disk: () => ({ series: [{ key: 'disk.read', label: t('Read'), color: '--m-disk', format: v => fmt.bytes(v, v % 2 ** 20 % 2 ** 19 ? 2 : 1) + '/s', steps: by1024 }, { key: 'disk.write', label: t('Write'), color: '--m-ram', format: v => fmt.rate(v) }] }),
    net: () => ({ series: [{ key: 'net.rx', label: 'Download', color: '--m-net', format: v => fmt.bits(v), steps: byBits }, { key: 'net.tx', label: 'Upload', color: '--m-ram', format: v => fmt.bits(v) }] }),
  }
  const chartDef = $derived(tab.startsWith('gpu')
    ? { yMax: 100, series: [{ key: `${tab}.load`, label: t('Usage'), color: '--m-gpu', format: pct }, { key: `${tab}.temp`, label: t('Temperature'), color: '--m-temp', scale: 'r' as const, format: deg }] }
    : charts[tab]?.())

  // a live sample as the server's history stores it (Map.Flat in Monitoring/Monitor.cs), for the keys charted here
  function sample(key: string, s: any): number | null | undefined {
    const [a, b] = key.split('.')
    if (a === 'ram') return (100 * s.ram.used) / Math.max(1, s.ram.total)
    if (a === 'disk') return s.disks.reduce((t: number, d: any) => t + d[b], 0)
    if (a === 'net') return s.net.filter((n: any) => n.kind !== 'tailscale').reduce((t: number, n: any) => t + n[b], 0)
    return a.startsWith('gpu') ? s.gpus[+a.slice(3)]?.[b] : s.cpu[b]
  }

  let points = $state<number[][][]>([])
  let charted = ''
  $effect(() => {
    const def = chartDef, r = range
    if (!def) return
    if (charted !== tab) { charted = tab; points = [] } // until its own arrive, the curve of the section before would go by this one's name
    let alive = true, loaded = false
    const load = async () => {
      if (document.hidden) return // nobody is looking: the next tick after the page shows again catches up
      const res = await Promise.all(def.series.map(s => get<number[][]>(`/api/metrics/history?key=${encodeURIComponent(s.key)}&range=${r}`).catch(() => [])))
      if (alive) { points = res; loaded = true }
    }
    load()
    if (r !== '1h') {
      const t = setInterval(() => auth.mode !== 'paused' && load(), 60000)
      return () => { alive = false; clearInterval(t) }
    }
    // the last hour: read once, then extended with the samples the live socket brings every second, instead of
    // downloading the whole hour (up to 3600 points per series) again every 3 s
    const add = (s: any) => {
      if (!loaded || document.hidden) return
      const ts = Math.floor(s.ts / 1000)
      points = def.series.map((d, i) => {
        const v = sample(d.key, s), all = points[i] ?? []
        let k = 0
        while (k < all.length && all[k][0] <= ts - 3600) k++ // points are in time order: only the oldest few leave the window
        const l = k ? all.slice(k) : all
        return v == null || l.at(-1)?.[0] === ts ? l : [...l, [ts, v]]
      })
    }
    const vis = () => { if (!document.hidden) load() } // samples skipped while hidden: read the hour again
    document.addEventListener('visibilitychange', vis)
    const offs = [on('metrics', add), on('reconnect', load)]
    return () => { alive = false; offs.forEach(f => f()); document.removeEventListener('visibilitychange', vis) }
  })
  // a temperature that this PC does not give has no scale of its own
  const series = $derived(chartDef ? chartDef.series.map((s, i) => ({ ...s, points: points[i] ?? [] })).filter(s => s.scale !== 'r' || s.points.length) : [])

  // ---- processes
  let procs = $state<any[]>([])
  let failed = $state(''), again = $state(0)
  let filter = $state('')
  let sortBy = $state<'cpu' | 'memory'>('cpu')
  $effect(() => {
    if (tab !== 'processes') return
    again; failed = ''
    let alive = true
    loadWatched()
    const load = () => !document.hidden && auth.mode !== 'paused' && get('/api/processes').then(p => { if (alive) { procs = p; failed = '' } }).catch(e => { if (alive) failed = e.message })
    load()
    const t = setInterval(load, 3000)
    return () => { alive = false; clearInterval(t) }
  })
  const shown = $derived(procs
    .filter(p => !filter || p.name.toLowerCase().includes(filter.toLowerCase()) || String(p.pid) === filter)
    .sort((a, b) => b[sortBy] - a[sortBy]).slice(0, 200))
  async function kill(p: any) {
    if (!(await confirm(t('End {name}?', { name: p.name }), t('The program will be closed immediately and unsaved work will be lost.'), tc('process', 'End'), true))) return
    if (await attempt(() => post(`/api/processes/${p.pid}/kill`), t('{name} ended', { name: p.name })) !== undefined) procs = procs.filter(x => x.pid !== p.pid)
  }

  // ---- sensors
  let sensors = $state<any>(null)
  let sfilter = $state('')
  let open = $state<Record<string, boolean>>({})
  $effect(() => {
    if (tab !== 'sensors') return
    again; failed = ''
    let alive = true
    const load = () => !document.hidden && auth.mode !== 'paused' && get('/api/sensors').then(s => { if (alive) { sensors = s; failed = '' } }).catch(e => { if (alive) failed = e.message })
    load()
    const t = setInterval(load, 2000)
    return () => { alive = false; clearInterval(t) }
  })
  const groups = $derived((sensors?.groups ?? []).map((g: any) => ({
    ...g, readings: sfilter ? g.readings.filter((r: any) => (g.name + ' ' + r.label).toLowerCase().includes(sfilter.toLowerCase())) : g.readings,
  })).filter((g: any) => g.readings.length))
  const num = (v: number) => (Math.abs(v) >= 100 || Number.isInteger(v) ? String(Math.round(v)) : dec(v, Math.abs(v) < 10 ? 2 : 1))

  /** "CPU [#0]: AMD Ryzen 7 5800X: Enhanced" is what HWiNFO calls it: the kind and the number say nothing here. */
  const device = (n: string) => n.replace(/^[^:[]*\[#\d+\]: /, '')
  const gb = (b: number) => fmt.bytes(b)
  const gpu = $derived(tab.startsWith('gpu') ? m?.gpus[+tab.slice(3)] : null)
</script>

<div class="page">
  <div class="page-head"><h1>Monitor</h1></div>

  <div class="seg tabs" use:seg role="group" aria-label={t('Sections')}>
    {#each tabs as [id, label]}
      <button aria-pressed={tab === id} onclick={() => navigate('/monitor/' + id, true)}>{label}</button>
    {/each}
  </div>

  {#if chartDef}
    <div class="card chart-card">
      <div class="chart-head">
        <div class="legend">
          {#each series as s}<span><i style="background:var({s.color})"></i>{s.label}</span>{/each}
        </div>
        <div class="seg" use:seg role="group" aria-label={t('Period')}>
          {#each ranges as [v, l]}<button aria-pressed={range === v} onclick={() => (range = v)}>{l}</button>{/each}
        </div>
      </div>
      {#key tab}<Chart {series} yMax={chartDef.yMax} />{/key}<!-- a new chart per tab: colors, scales and axes differ even with the same number of series -->
    </div>

    {#if m}
      <div class="group details num">
        {#if tab === 'cpu'}
          <div class="row"><span class="grow">{t('Processor')}</span><span class="end">{m.cpu.name}</span></div>
          <div class="row"><span class="grow">{t('Usage')}</span><span class="end">{fmt.pct(m.cpu.load)}</span></div>
          <div class="row"><span class="grow">{t('Temperature')}</span><span class="end">{fmt.temp(m.cpu.temp)}</span></div>
          <div class="row"><span class="grow">{t('Average frequency')}</span><span class="end">{m.cpu.clock ? dec(m.cpu.clock / 1000, 2) + ' GHz' : '–'}</span></div>
          <div class="row"><span class="grow">{t('Consumption')}</span><span class="end">{m.cpu.power ? Math.round(m.cpu.power) + ' W' : '–'}</span></div>
          <div class="row"><span class="grow">{t('Threads')}</span><span class="end">{m.cpu.threads}</span></div>
          {#each m.fans as f}<div class="row"><span class="grow">{t('Fan {name}', { name: f.name })}</span><span class="end">{t('{rpm} rpm', { rpm: Math.round(f.rpm) })}</span></div>{/each}
        {:else if gpu}
          <div class="row"><span class="grow">{t('Graphics card')}</span><span class="end">{gpu.name}</span></div>
          <div class="row"><span class="grow">{t('Usage')}</span><span class="end">{fmt.pct(gpu.load)}</span></div>
          <div class="row"><span class="grow">{t('Temperature')}</span><span class="end">{fmt.temp(gpu.temp)}{gpu.hotSpot != null ? t(', hot spot {temp}', { temp: fmt.temp(gpu.hotSpot) }) : ''}</span></div>
          <div class="row"><span class="grow">{t('Video memory')}</span><span class="end">{gpu.memTotal ? t('{used} of {total}', { used: gb(gpu.memUsed ?? 0), total: gb(gpu.memTotal) }) : gb(gpu.memUsed)}</span></div>
          <div class="row"><span class="grow">{t('Frequency')}</span><span class="end">{gpu.clock != null ? Math.round(gpu.clock) + ' MHz' : '–'}</span></div>
          <div class="row"><span class="grow">{t('Consumption')}</span><span class="end">{gpu.power != null ? Math.round(gpu.power) + ' W' : '–'}</span></div>
          <div class="row"><span class="grow">{t('Fan')}</span><span class="end">{gpu.fan == null ? '–' : gpu.fan > 100 ? t('{rpm} rpm', { rpm: Math.round(gpu.fan) }) : gpu.fan > 0 ? Math.round(gpu.fan) + '%' : tc('fan', 'Stopped')}</span></div>
        {:else if tab === 'ram'}
          <div class="row"><span class="grow">{t('In use')}</span><span class="end">{gb(m.ram.used)} ({fmt.pct((100 * m.ram.used) / Math.max(1, m.ram.total))})</span></div>
          <div class="row"><span class="grow">{t('Available')}</span><span class="end">{gb(m.ram.total - m.ram.used)}</span></div>
          <div class="row"><span class="grow">{t('Total')}</span><span class="end">{gb(m.ram.total)}</span></div>
        {:else if tab === 'disk'}
          {#each m.disks as d}
            <div class="row"><span class="grow stack">{d.name} {d.letters}
              <span class="muted small">{t('Reads {read}, writes {write}', { read: fmt.rate(d.read), write: fmt.rate(d.write) })}</span>
              <span class="faint small">{t('In use {active} of the time', { active: fmt.pct(d.active) })}{d.temp != null ? `, ${fmt.temp(d.temp)}` : ''}{d.life != null ? `, ${t('health {life}%', { life: d.life })}` : ''}</span></span></div>
          {/each}
          {#each m.volumes as v}
            <div class="row"><span class="grow">{v.letter} {v.label}</span><span class="end">{t('{free} free of {total}', { free: gb(v.free), total: gb(v.total) })}</span></div>
          {/each}
        {:else if tab === 'net'}
          {#each m.net as n}
            <div class="row"><span class="grow stack">{n.name}{#if n.description}<span class="faint small">{n.description}</span>{/if}</span>
              <span class="end rates"><span>↓ {fmt.bits(n.rx)}</span><span>↑ {fmt.bits(n.tx)}</span></span></div>
          {/each}
        {/if}
      </div>
    {/if}
  {:else if tab === 'processes'}
    <div class="toolbar">
      <input type="search" placeholder={t('Search')} bind:value={filter} aria-label={t('Search processes')} />
      <div class="seg" use:seg role="group" aria-label={t('Sort by')}>
        <button aria-pressed={sortBy === 'cpu'} onclick={() => (sortBy = 'cpu')}>CPU</button>
        <button aria-pressed={sortBy === 'memory'} onclick={() => (sortBy = 'memory')}>{t('Memory')}</button>
      </div>
    </div>
    <div class="group">
      {#each shown as p (p.pid)}
        <div class="row proc num">
          <span class="grow ellipsis">{p.name} <span class="pid faint small">{p.pid}</span></span>
          <span class="cpu">{dec(p.cpu, 1)}%</span>
          <span class="mem">{fmt.bytes(p.memory, p.memory < 2 ** 30 ? 0 : 1)}</span>
          {#if p.critical}
            <span class="kill"></span><span class="kill" title={t('System process')}><Icon name="lock" size={16} /></span>
          {:else}
            <WatchBell pid={p.pid} name={p.name} size={16} />
            <button class="kill icon" aria-label={t('End {name}', { name: p.name })} onclick={() => kill(p)}><Icon name="close" size={16} /></button>
          {/if}
        </div>
      {:else}
        <div class="empty">{#if procs.length}{t('No process matches the search.')}{:else if failed}<Failed text={failed} onretry={() => again++} />{:else}{t('Loading…')}{/if}</div>
      {/each}
    </div>
  {:else if tab === 'sensors'}
    {#if sensors?.status?.note}<p class="muted small">{t(sensors.status.note)}</p>{/if}
    <div class="toolbar"><input type="search" placeholder={t('Search for a sensor')} bind:value={sfilter} aria-label={t('Search sensors')} /></div>
    {#each groups as g (g.name)}
      {@const expanded = open[g.name] || !!sfilter}
      <div class="group sgroup">
        <button class="row" aria-expanded={expanded} onclick={() => (open[g.name] = !open[g.name])}>
          <span class="grow"><strong>{device(g.name)}</strong></span><span class="end small">{g.readings.length}</span>
          <span class="chev" class:open={expanded}><Icon name="chevron" size={14} /></span>
        </button>
        {#if expanded}
          <div class="readings" transition:slide={{ duration: reduce ? 0 : 260, easing: cubicOut }}>
          {#each g.readings as r}
            <div class="row small num"><span class="grow ellipsis">{r.label}</span><span class="end">{num(r.value)} {r.unit}</span></div>
          {/each}
          </div>
        {/if}
      </div>
    {:else}
      <div class="empty">{#if failed && !sensors}<Failed text={failed} onretry={() => again++} />{:else}{!sensors ? t('Loading…') : sfilter ? t('No sensor matches the search.') : t('No sensors available.')}{/if}</div>
    {/each}
  {/if}
</div>

<style>
  .tabs { display: flex; width: fit-content; margin: 0 0 14px; }
  .chart-card { margin-bottom: 14px; }
  .chart-head { display: flex; flex-wrap: wrap; gap: 10px; justify-content: space-between; align-items: center; margin-bottom: 10px; }
  .legend { display: flex; gap: 14px; font-size: 13px; color: var(--text-2); }
  .legend span { display: flex; align-items: center; gap: 6px; }
  .legend i { width: 10px; height: 3px; border-radius: 2px; }
  .seg { overflow-x: auto; max-width: 100%; }
  .details .end { text-align: right; }
  .details .grow { flex: 1 0 auto; } /* the label keeps its width: a long value (CPU name) wraps instead of covering it */
  .details .grow.stack { flex: 1 1 0; min-width: 0; }
  .stack, .rates { display: grid; gap: 2px; overflow-wrap: anywhere; }
  .rates { white-space: nowrap; flex: none; }
  .toolbar { display: flex; gap: 10px; align-items: center; margin-bottom: 12px; flex-wrap: wrap; }
  .toolbar input { flex: 1; min-width: 140px; }
  .proc { padding-top: 4px; padding-bottom: 4px; } /* the keys fill the row, with a lock in their place it is as tall */
  .proc .cpu { width: 60px; text-align: right; color: var(--text-2); }
  .proc .mem { width: 82px; text-align: right; color: var(--text-2); }
  .proc .kill { width: max(32px, var(--tap)); display: flex; justify-content: center; color: var(--text-2); flex: none; }
  @media (max-width: 600px) {
    /* the name on its own line, the numbers under it, the keys beside both */
    .proc { display: grid; grid-template-columns: auto minmax(0, 1fr) auto auto; gap: 0 12px; min-height: 60px; font-size: var(--fs-body); }
    .proc .pid { display: none; }
    .proc > .grow { grid-column: 1 / 3; align-self: end; }
    .proc .cpu, .proc .mem { width: auto; grid-row: 2; text-align: left; align-self: start; font-size: var(--fs-foot); }
    .proc > :global(:nth-child(n + 4)) { grid-row: 1 / 3; }
  }
  .sgroup { margin-bottom: 8px; }
  /* the readings unfold in their own box (it is what slides): same rows and separators as the grouped list */
  .readings > .row { display: flex; align-items: center; gap: var(--sp-3); padding: 11px 16px; min-height: 52px; position: relative; }
  .readings > .row::before { content: ''; position: absolute; top: 0; left: 16px; right: 0; border-top: 1px solid var(--sep); }
  .chev { display: flex; transition: transform var(--dur-3) var(--ease); color: var(--text-2); }
  .chev.open { transform: rotate(90deg); }
</style>
