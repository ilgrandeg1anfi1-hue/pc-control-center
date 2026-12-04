<script lang="ts">
  import { live, recent, fmt, navigate, auth } from '../lib/state.svelte'
  import { post, get } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import StatusCapsule from '../lib/StatusCapsule.svelte'
  import Spark from '../lib/Spark.svelte'
  import Icon from '../lib/Icon.svelte'
  import DesktopPreview from './DesktopPreview.svelte'
  import { openNow } from './Now.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import Num from '../lib/Num.svelte'
  import { onMount } from 'svelte'
  import { on } from '../lib/state.svelte'
  import { classify, type Fg } from '../lib/context'

  // what the PC is doing now: a doorway to the "Adesso" side screen
  let fg = $state<Fg | null>(null)
  onMount(() => {
    get('/api/u/context').then(d => { if (d) fg = d }).catch(() => {})
    return on('context', (d: Fg) => (fg = d))
  })
  const nowCtx = $derived(classify(fg))
  const nowLook: Record<string, [string, string, string]> = {
    game: ['game', 'Stai giocando a', 'var(--m-cpu)'], ai: ['ai', 'Agente AI in', 'var(--c-ai)'], video: ['play', 'Stai guardando', 'var(--c-desk)'],
    chat: ['chat', 'In chat su', 'var(--m-net)'], music: ['music', 'In ascolto su', 'var(--c-apps)'], general: ['now', 'In primo piano:', 'var(--c-dash)'],
  }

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
  const cpuName = (n: string) => n.replace(/\(R\)|\(TM\)|CPU|@.*$/g, '').replace(/\s+Processor$/, '').trim()
  const gpuName = (n: string) => n.replace(/NVIDIA |AMD |GeForce |Radeon /g, '').trim()
  const speed = (b: number) => (b >= 1e9 ? b / 1e9 + ' Gbps' : b / 1e6 + ' Mbps')
</script>

<div class="page dash">
  <div class="page-head"><h1 class="ellipsis">{auth.machine}</h1></div>

  <div class="deck">
    <div class="col col-a">
      <div class="o-preview"><DesktopPreview /></div>

      {#if m && !paused}
        <section class="panel o-disks" aria-labelledby="disks-h">
          <a class="p-head" href="/monitor/disk" onclick={go('/monitor/disk')} style="--c: var(--m-disk)">
            <span class="dot"></span><h3 id="disks-h">Dischi</h3>
            <span class="faint small num io">lettura {fmt.rate(m.disks.reduce((a: number, d: any) => a + d.read, 0))} · scrittura {fmt.rate(m.disks.reduce((a: number, d: any) => a + d.write, 0))}</span>
            <Icon name="chevron" size={16} />
          </a>
          <div class="vols">
            {#each m.volumes as v}
              {@const used = 100 - (100 * v.free) / v.total}
              {@const disk = m.disks.find((d: any) => d.letters.split(' ').includes(v.letter))}
              <div class="vol">
                <div class="vol-head"><strong>{v.letter}</strong><span class="faint small ellipsis">{v.label || disk?.name || ''}</span>
                  <span class="end small num {level(used, 90, 95)}">{gb(v.free)} GB liberi</span></div>
                <div class="bar" role="meter" aria-label="Spazio usato su {v.letter}" aria-valuenow={Math.round(used)} aria-valuemin="0" aria-valuemax="100"><span style="width:{used}%" class={level(used, 90, 95)}></span></div>
                {#if disk?.temp != null || disk?.life != null}
                  <div class="faint small num">{disk.temp != null ? fmt.temp(disk.temp) : ''}{disk.life != null ? `${disk.temp != null ? ' · ' : ''}salute ${disk.life}%` : ''}</div>
                {/if}
              </div>
            {/each}
          </div>
        </section>
      {/if}
    </div>

    <div class="col col-b">
      {#if fg && !paused}
        {@const l = nowLook[nowCtx.kind]}
        <a class="now-link o-now" href="/now" onclick={e => { e.preventDefault(); openNow() }}>
          <span class="ib" style="--ib: {l[2]}"><Icon name={l[0]} size={18} stroke={2} /></span>
          <span class="grow"><span class="faint small">{l[1]}</span><b class="ellipsis">{nowCtx.app || fg.process}</b></span>
          <span class="go small">Apri Adesso</span><Icon name="chevron" size={16} />
        </a>
      {/if}
      <div class="o-status">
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
              <button onclick={() => (choosing = true)}><Icon name="pause" size={16} stroke={2.2} />Metti in pausa</button>
              <button class="primary" onclick={() => navigate('/desktop')}><Icon name="desktop" size={18} />Apri desktop</button>
            {/if}
          </StatusCapsule>
        {/if}
      </div>

      {#if paused}
        <!-- metrics are not collected while paused: stale numbers would read as live -->
      {:else if !m}
        <div class="metrics skeleton o-metrics" aria-busy="true" aria-label="In attesa dei dati dal PC" style="height: 300px"></div>
      {:else}
        {#if m.sensors.note}
          <div class="note small o-metrics" role="status"><Icon name="info" size={18} /><span>{m.sensors.note}</span></div>
        {/if}
        <section class="panel metrics o-metrics" aria-label="Risorse in tempo reale">
          <a class="tile" href="/monitor/cpu" onclick={go('/monitor/cpu')} style="--c: var(--m-cpu)">
            <div class="t-head"><span class="dot"></span><h3>CPU</h3><span class="model faint ellipsis">{cpuName(m.cpu.name)}</span></div>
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
              <div class="t-head"><span class="dot"></span><h3>GPU</h3><span class="model faint ellipsis">{gpuName(g.name)}</span></div>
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
            <div class="t-head"><span class="dot"></span><h3>Rete</h3><span class="model faint ellipsis">{phys.map((n: any) => n.name).join(', ')}</span></div>
            <div class="net num">
              {#each [['down', 'rx', 'Ricezione'], ['up', 'tx', 'Invio']] as [icon, k, label]}
                {@const [n, u] = fmt.bits(phys.reduce((a: number, x: any) => a + x[k], 0)).split(' ')}
                <div aria-label="{label} {n} {u}"><Icon name={icon} size={16} stroke={2.4} />{n}<span class="unit">{u}</span></div>
              {/each}
            </div>
            <Spark values={series(s => s.net.filter((n: any) => n.kind !== 'tailscale').reduce((a: number, n: any) => a + n.rx + n.tx, 0))} color="var(--m-net)" max={1} />
            <div class="facts num">{#each phys as n}<span>{speed(n.speed)}</span>{/each}</div>
          </a>
        </section>
      {/if}

      <div class="o-media"><MediaCard compact /></div>

      {#if m && !paused}
        <section class="panel sys o-sys" aria-label="Sistema">
          <a class="row-link" href="/monitor/processes" onclick={go('/monitor/processes')}><span class="ib" style="--ib: var(--c-tools)"><Icon name="cpu" size={17} stroke={2} /></span><span>Processi</span><Icon name="chevron" size={16} /></a>
          <a class="row-link" href="/monitor/sensors" onclick={go('/monitor/sensors')}><span class="ib" style="--ib: var(--m-temp)"><Icon name="signal" size={17} stroke={2} /></span><span>Tutti i sensori</span><Icon name="chevron" size={16} /></a>
          {#if m.fans.length}
            <div class="fans small muted num">{#each m.fans as f}<span>Ventola {f.name} <b>{Math.round(f.rpm)}</b> giri/min</span>{/each}</div>
          {/if}
          <div class="faint small src">Sensori letti da {sourceName[m.sensors.source] ?? m.sensors.source}</div>
        </section>
      {/if}
    </div>
  </div>
</div>

<style>
  .page-head { margin-bottom: var(--sp-4); }
  .page-head h1 { letter-spacing: -0.02em; }
  /* the layout follows the room the page really has (sidebar, rail or none), not the device */
  .dash { container-type: inline-size; }
  .deck { display: grid; gap: var(--sp-4); }
  .col { display: contents; }
  .o-now { order: 0; } .o-status { order: 1; } .o-metrics { order: 2; } .o-preview { order: 3; } .o-media { order: 4; } .o-disks { order: 5; } .o-sys { order: 6; }
  .o-media:empty { display: none; }
  @container (min-width: 860px) {
    .deck { grid-template-columns: minmax(0, 1.3fr) minmax(320px, 1fr); align-items: start; }
    .col { display: grid; gap: var(--sp-4); min-width: 0; }
  }
  .durations button { font-size: var(--fs-sub); }
  .now-link { display: flex; align-items: center; gap: 12px; padding: 10px 14px 10px 10px; border-radius: var(--radius-xl); background: var(--surface); box-shadow: var(--edge); color: var(--text); min-width: 0;
    transition: background-color var(--dur-2) var(--ease), transform var(--dur-1) var(--ease); }
  .now-link:active { transform: scale(0.98); }
  .now-link .grow { flex: 1; min-width: 0; display: grid; }
  .now-link .go { color: var(--accent); font-weight: 600; white-space: nowrap; }
  .now-link > :global(svg) { color: var(--text-3); flex-shrink: 0; }
  @media (hover: hover) and (pointer: fine) { .now-link:hover { background: var(--surface-hover); } }

  .panel { background: var(--surface); border-radius: var(--radius-xl); box-shadow: var(--edge); padding: var(--sp-4); min-width: 0; }
  .p-head { display: flex; align-items: center; gap: 8px; color: var(--text); margin: -4px -6px 10px; padding: 4px 6px; border-radius: 12px; min-width: 0; }
  .p-head h3 { font-size: var(--fs-sub); color: var(--text-2); }
  .p-head .io { margin-left: auto; }
  .p-head :global(svg) { color: var(--text-3); flex-shrink: 0; }

  /* the four meters share one module, like Control Center: no card per number */
  .metrics { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 4px; padding: 6px; }
  @container (min-width: 620px) and (max-width: 859px) { .metrics { grid-template-columns: repeat(4, minmax(0, 1fr)); } }
  .tile { display: flex; flex-direction: column; gap: 6px; padding: 12px 12px 10px; border-radius: 22px; color: var(--text); min-width: 0;
    transition: background-color var(--dur-2) var(--ease), transform var(--dur-1) var(--ease); }
  .tile:active { transform: scale(0.97); }
  @media (hover: hover) and (pointer: fine) { .tile:hover { background: var(--surface-hover); } }
  .t-head { display: flex; align-items: center; gap: 7px; min-width: 0; }
  .t-head h3 { font-size: var(--fs-foot); color: var(--text-2); font-weight: 600; flex-shrink: 0; }
  .model { margin-left: auto; font-size: var(--fs-cap); }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: var(--c); flex-shrink: 0; box-shadow: 0 0 8px color-mix(in srgb, var(--c) 70%, transparent); }
  .big { font: 650 var(--fs-fig)/1 var(--font-display); letter-spacing: -0.04em; color: var(--c); font-variant-numeric: tabular-nums; margin-top: 2px; }
  .facts { display: flex; gap: 4px 12px; flex-wrap: wrap; font-size: var(--fs-foot); color: var(--text-2); }
  .warn { color: var(--warn) !important; }
  .bad { color: var(--bad) !important; }
  .net { display: grid; gap: 1px; font: 650 19px/1.3 var(--font-display); color: var(--c); letter-spacing: -0.02em; min-height: 40px; }
  .net div { display: flex; align-items: baseline; gap: 5px; white-space: nowrap; }
  .net :global(svg) { align-self: center; opacity: 0.85; }
  .net .unit { font-size: 12px; font-weight: 600; opacity: 0.7; letter-spacing: 0; }

  .vols { display: grid; grid-template-columns: repeat(auto-fill, minmax(210px, 1fr)); gap: 14px 22px; }
  .vol { display: grid; gap: 6px; min-width: 0; }
  .vol-head { display: flex; gap: 8px; align-items: baseline; min-width: 0; }
  .vol-head strong { font-size: var(--fs-head); }
  .vol-head .end { margin-left: auto; white-space: nowrap; }
  .bar { height: 8px; border-radius: var(--pill); background: var(--surface-2); overflow: hidden; box-shadow: inset 0 0 0 1px var(--sep); }
  .bar span { display: block; height: 100%; border-radius: var(--pill); background: linear-gradient(90deg, color-mix(in srgb, var(--m-disk) 70%, transparent), var(--m-disk));
    transition: width 600ms var(--ease-out); }
  .bar span.warn { background: var(--warn); }
  .bar span.bad { background: var(--bad); }

  .sys { display: grid; gap: 2px; padding: 8px; }
  .row-link { display: flex; align-items: center; gap: 12px; padding: 8px; min-height: 48px; border-radius: 16px; color: var(--text); font-weight: 500;
    transition: background-color var(--dur-2) var(--ease); }
  .row-link .ib { width: 28px; height: 28px; border-radius: 8px; }
  .row-link span:not(.ib) { flex: 1; }
  .row-link > :global(svg:last-child) { color: var(--text-3); }
  @media (hover: hover) and (pointer: fine) { .row-link:hover, .p-head:hover { background: var(--surface-hover); } }
  .fans { display: flex; flex-wrap: wrap; gap: 2px 16px; padding: 6px 10px 0; }
  .fans b { color: var(--text); font-weight: 600; }
  .src { padding: 2px 10px 6px; }
  .note { display: flex; gap: 10px; align-items: flex-start; padding: 10px 14px; border-radius: var(--radius-l); background: color-mix(in srgb, var(--warn) 12%, var(--surface)); }
  .note :global(svg) { flex-shrink: 0; color: var(--warn); margin-top: 1px; }
  @media (max-width: 380px) { .big { font-size: 34px; } .tile { padding: 10px 10px 8px; } }
</style>
