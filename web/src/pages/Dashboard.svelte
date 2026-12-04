<script lang="ts">
  import { live, recent, fmt, navigate, auth } from '../lib/state.svelte'
  import { post, get } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import StatusCapsule from '../lib/StatusCapsule.svelte'
  import Spark from '../lib/Spark.svelte'
  import Icon from '../lib/Icon.svelte'
  import DesktopPreview from './DesktopPreview.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import Num from '../lib/Num.svelte'

  const m = $derived(live.metrics)
  // re-read the non-reactive ring each time a new snapshot arrives
  const hist = $derived.by(() => { m; return recent.slice(-60) })
  const series = (f: (s: any) => number | null | undefined) => hist.map(s => f(s) ?? 0)
  const gb = (b: number) => (b / 1024 ** 3).toFixed(1).replace('.', ',')
  const sourceName: Record<string, string> = { hwinfo: 'HWiNFO', lhm: 'LibreHardwareMonitor', basic: 'solo Windows' }
  const phys = $derived((m?.net ?? []).filter((n: any) => n.kind !== 'tailscale'))
  const go = (p: string) => (e: MouseEvent) => { e.preventDefault(); navigate(p) }
  const paused = $derived(auth.mode === 'paused')
  const clock = (ms: number) => new Date(ms).toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' })
  let choosing = $state(false)
  async function pause(minutes: number | null) {
    choosing = false
    const now = await attempt(() => get('/api/mode'))
    if (now && (now.remote || now.jobs > 0)) {
      const what = [now.remote && 'una sessione del desktop remoto', now.jobs > 0 && `${now.jobs} operazioni`].filter(Boolean).join(' e ')
      if (!(await confirm('Operazioni in corso', `C'è ${what} in corso. Non verrà interrotta: la pausa ferma solo monitoraggio, anteprime e aggiornamenti periodici.`, 'Metti in pausa comunque'))) return
    }
    const r = await attempt(() => post('/api/mode', { mode: 'paused', minutes }))
    if (r) { auth.mode = r.mode; live.modeUntil = r.until ?? null }
  }
  async function resume() {
    const r = await attempt(() => post('/api/mode', { mode: 'active' }))
    if (r) { auth.mode = r.mode; live.modeUntil = r.until ?? null }
  }
  function level(v: number | null | undefined, warn: number, bad: number) { return v == null ? '' : v >= bad ? 'bad' : v >= warn ? 'warn' : '' }
</script>

<div class="page">
  <div class="page-head"><h1>{auth.machine}</h1></div>

  {#if paused}
    <StatusCapsule state="paused" title="In pausa" detail="{live.modeUntil ? `Riprende da solo alle ${clock(live.modeUntil)}. ` : ''}Monitoraggio e anteprime sono fermi; desktop remoto, file e app restano disponibili.">
      <button class="primary" onclick={resume}>Riprendi</button>
    </StatusCapsule>
  {:else}
    <StatusCapsule state="online" title="Acceso" detail={m ? `da ${fmt.duration(m.uptime)}` : ''}>
      {#if choosing}
        <div class="seg durations" role="group" aria-label="Durata della pausa">
          {#each [[15, '15 min'], [60, '1 ora'], [120, '2 ore'], [null, 'Fino alla ripresa']] as [min, label]}
            <button onclick={() => pause(min as number | null)}>{label}</button>
          {/each}
        </div>
        <button class="plain" onclick={() => (choosing = false)}>Annulla</button>
      {:else}
        <button class="tinted" onclick={() => (choosing = true)}><Icon name="pause" size={16} stroke={2.2} />Metti in pausa</button>
        <button class="primary" onclick={() => navigate('/desktop')}><Icon name="desktop" size={18} />Apri desktop</button>
      {/if}
    </StatusCapsule>
  {/if}

  {#if paused}
    <!-- metrics are not collected while paused: stale numbers would read as live -->
  {:else if !m}
    <div class="grid" aria-busy="true" aria-label="In attesa dei dati dal PC">
      {#each [0, 1, 2, 3] as _}<div class="tile skeleton" style="height: 186px"></div>{/each}
      <div class="tile skeleton wide" style="height: 186px"></div>
    </div>
  {:else}
    {#if m.sensors.note}
      <div class="note small" role="status"><Icon name="info" size={18} /><span>{m.sensors.note}</span></div>
    {/if}

    <div class="grid">
      <a class="tile" href="/monitor/cpu" onclick={go('/monitor/cpu')} style="--c: var(--m-cpu)">
        <div class="t-head"><span class="dot"></span><h3>CPU</h3><span class="faint small ellipsis">{m.cpu.name.replace(/\(R\)|\(TM\)|CPU|@.*$/g, '').trim()}</span></div>
        <div class="big"><Num value={m.cpu.load} unit="%" /></div>
        <Spark values={series(s => s.cpu.load)} color="var(--m-cpu)" />
        <div class="facts num">
          <span class={level(m.cpu.temp, 80, 90)}>{fmt.temp(m.cpu.temp)}</span>
          {#if m.cpu.clock}<span>{(m.cpu.clock / 1000).toFixed(2).replace('.', ',')} GHz</span>{/if}
          {#if m.cpu.power}<span>{Math.round(m.cpu.power)} W</span>{/if}
        </div>
      </a>

      {#each m.gpus as g, i}
        <a class="tile" href="/monitor/gpu{i}" onclick={go('/monitor/gpu' + i)} style="--c: var(--m-gpu)">
          <div class="t-head"><span class="dot"></span><h3>GPU</h3><span class="faint small ellipsis">{g.name.replace(/NVIDIA |AMD |GeForce /g, '')}</span></div>
          <div class="big"><Num value={g.load} unit="%" /></div>
          <Spark values={series(s => s.gpus[i]?.load)} color="var(--m-gpu)" />
          <div class="facts num">
            <span class={level(g.temp, 78, 85)}>{fmt.temp(g.temp)}</span>
            {#if g.memTotal}<span>{gb(g.memUsed ?? 0)}/{gb(g.memTotal)} GB</span>{/if}
            {#if g.power != null}<span>{Math.round(g.power)} W</span>{/if}
          </div>
        </a>
      {/each}

      <a class="tile" href="/monitor/ram" onclick={go('/monitor/ram')} style="--c: var(--m-ram)">
        <div class="t-head"><span class="dot"></span><h3>Memoria</h3></div>
        <div class="big"><Num value={(100 * m.ram.used) / m.ram.total} unit="%" /></div>
        <Spark values={series(s => (100 * s.ram.used) / s.ram.total)} color="var(--m-ram)" />
        <div class="facts num"><span>{gb(m.ram.used)} di {gb(m.ram.total)} GB</span></div>
      </a>

      <a class="tile" href="/monitor/net" onclick={go('/monitor/net')} style="--c: var(--m-net)">
        <div class="t-head"><span class="dot"></span><h3>Rete</h3><span class="faint small ellipsis">{phys.map((n: any) => n.name).join(', ')}</span></div>
        <div class="net num">
          {#each [['down', 'rx'], ['up', 'tx']] as [icon, k]}
            {@const [n, u] = fmt.bits(phys.reduce((a: number, x: any) => a + x[k], 0)).split(' ')}
            <div><Icon name={icon} size={18} />{n}<span class="unit">{u}</span></div>
          {/each}
        </div>
        <Spark values={series(s => s.net.filter((n: any) => n.kind !== 'tailscale').reduce((a: number, n: any) => a + n.rx + n.tx, 0))} color="var(--m-net)" max={1} />
        <div class="facts num">{#each phys as n}<span>{n.speed >= 1e9 ? n.speed / 1e9 + ' Gbps' : n.speed / 1e6 + ' Mbps'}</span>{/each}</div>
      </a>

      <a class="tile wide" href="/monitor/disk" onclick={go('/monitor/disk')} style="--c: var(--m-disk)">
        <div class="t-head"><span class="dot"></span><h3>Dischi</h3>
          <span class="faint small num">lettura {fmt.rate(m.disks.reduce((a: number, d: any) => a + d.read, 0))}, scrittura {fmt.rate(m.disks.reduce((a: number, d: any) => a + d.write, 0))}</span></div>
        <div class="vols">
          {#each m.volumes as v}
            {@const used = 100 - (100 * v.free) / v.total}
            {@const disk = m.disks.find((d: any) => d.letters.split(' ').includes(v.letter))}
            <div class="vol">
              <div class="vol-head"><strong>{v.letter}</strong><span class="faint small ellipsis">{v.label || disk?.name || ''}</span>
                <span class="end small num {level(used, 90, 95)}">{gb(v.free)} GB liberi</span></div>
              <div class="bar"><span style="width:{used}%" class={level(used, 90, 95)}></span></div>
              {#if disk?.temp != null || disk?.life != null}
                <div class="faint small num">{disk.temp != null ? fmt.temp(disk.temp) : ''}{disk.life != null ? `, salute ${disk.life}%` : ''}</div>
              {/if}
            </div>
          {/each}
        </div>
      </a>

      <DesktopPreview />

      <MediaCard compact />

      <div class="tile links">
        <a class="row-link" href="/monitor/processes" onclick={go('/monitor/processes')}><Icon name="cpu" size={20} /><span>Processi</span><Icon name="chevron" size={16} /></a>
        <a class="row-link" href="/monitor/sensors" onclick={go('/monitor/sensors')}><Icon name="signal" size={20} /><span>Tutti i sensori</span><Icon name="chevron" size={16} /></a>
        {#if m.fans.length}
          <div class="fans small muted num">{#each m.fans as f}<span>Ventola {f.name}: {Math.round(f.rpm)} giri/min</span>{/each}</div>
        {/if}
        <div class="faint small">Sensori letti da {sourceName[m.sensors.source] ?? m.sensors.source}</div>
      </div>
    </div>
  {/if}
</div>

<style>
  .page-head { margin-bottom: 12px; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 14px; margin-top: 14px; }
  .durations button { font-size: 14px; min-height: 34px; }
  .tile { background: var(--surface); border-radius: var(--radius-l); padding: 16px 18px; color: var(--text); display: flex; flex-direction: column; gap: 10px; min-width: 0; box-shadow: var(--hairline); }
  a.tile { transition: transform var(--dur-2) var(--ease), box-shadow var(--dur-2) var(--ease); }
  a.tile:active { transform: scale(0.98); transition-duration: 80ms; }
  @media (hover: hover) { a.tile:hover { transform: translateY(-2px); box-shadow: var(--hairline), var(--lift); } }
  .t-head h3 { font-size: 14px; color: var(--text-2); font-weight: 600; }
  .wide { grid-column: span 2; }
  @media (max-width: 600px) { .wide { grid-column: auto; } .grid { grid-template-columns: 1fr; } }
  .t-head { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .t-head h3 { flex-shrink: 0; }
  .t-head .ellipsis, .t-head .num { margin-left: auto; }
  .dot { width: 9px; height: 9px; border-radius: 50%; background: var(--c); flex-shrink: 0; }
  .big { font: 650 46px/1 var(--font-display); letter-spacing: -0.035em; color: var(--c); font-variant-numeric: tabular-nums; }
  .facts { display: flex; gap: 14px; flex-wrap: wrap; font-size: 14px; color: var(--text-2); }
  .warn { color: var(--warn) !important; }
  .bad { color: var(--bad) !important; }
  .net { display: grid; gap: 2px; font: 600 20px/1.3 var(--font-display); color: var(--c); }
  .net div { display: flex; align-items: baseline; gap: 6px; }
  .net :global(svg) { align-self: center; }
  .net .unit { font-size: 13px; font-weight: 600; opacity: 0.75; margin-left: -2px; }
  .vols { display: grid; grid-template-columns: repeat(auto-fill, minmax(200px, 1fr)); gap: 12px 18px; }
  .vol { display: grid; gap: 5px; min-width: 0; }
  .vol-head { display: flex; gap: 8px; align-items: baseline; min-width: 0; }
  .vol-head .end { margin-left: auto; white-space: nowrap; }
  .bar { height: 6px; border-radius: 3px; background: var(--surface-2); overflow: hidden; }
  .bar span { display: block; height: 100%; background: var(--c); border-radius: 3px; transition: width var(--dur-3) var(--ease); }
  .bar span.warn { background: var(--warn); }
  .bar span.bad { background: var(--bad); }
  .links { gap: 4px; }
  .row-link { display: flex; align-items: center; gap: 10px; padding: 8px 0; color: var(--text); }
  .row-link span { flex: 1; }
  .row-link :global(svg:first-child) { color: var(--accent); }
  .fans { display: flex; flex-direction: column; gap: 2px; margin-top: 4px; }
  .note { display: flex; gap: 10px; align-items: flex-start; padding: 10px 14px; border-radius: 12px; margin-bottom: 12px; background: color-mix(in srgb, var(--warn) 14%, var(--surface)); }
  .note :global(svg) { flex-shrink: 0; color: var(--warn); margin-top: 1px; }
</style>
