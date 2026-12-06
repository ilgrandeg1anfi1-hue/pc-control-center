<script lang="ts">
  import { seg } from '../lib/motion'
  import { onMount } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import WakeSetup from '../lib/WakeSetup.svelte'

  type Caps = { sleep: boolean; modernStandby: boolean; hibernate: boolean; scheduled: { action: string; at: number } | null }

  let caps = $state<Caps | null>(null)
  let delay = $state(0)
  let now = $state(Date.now())

  const delays = [[0, 'Subito'], [60, '1 min'], [300, '5 min'], [900, '15 min'], [1800, '30 min'], [3600, '1 h'], [7200, '2 h']] as const
  const labels: Record<string, string> = { shutdown: 'Spegnimento', restart: 'Riavvio' }

  async function load() { caps = await get<Caps>('/api/power').catch(() => null) }
  onMount(() => {
    load()
    const t = setInterval(() => (now = Date.now()), 1000)
    return () => clearInterval(t)
  })

  async function act(action: string, title: string, message: string) {
    const d = action === 'shutdown' || action === 'restart' ? delay : 0
    const when = d ? ` tra ${delays.find(x => x[0] === d)?.[1]}` : ''
    if (!(await confirm(title + when + '?', message, title, true))) return
    await attempt(() => post('/api/power', { action, delay: d }), d ? `${title} programmato` : `${title} in corso`)
    load()
  }

  async function lock() {
    if (!(await confirm('Bloccare il PC?', 'Lo schermo del PC va alla schermata di blocco. Potrai sbloccarlo dal desktop remoto.', 'Blocca'))) return
    attempt(() => post('/api/u/lock'), 'PC bloccato')
  }

  async function cancel() {
    await attempt(() => post('/api/power', { action: 'cancel' }), 'Annullato')
    load()
  }

  const left = $derived(caps?.scheduled ? Math.max(0, caps.scheduled.at * 1000 - now) : 0)
  const mmss = (ms: number) => { const s = Math.ceil(ms / 1000); return s >= 3600 ? `${Math.floor(s / 3600)} h ${Math.floor((s % 3600) / 60)} min` : `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` }
</script>

<div class="page">
  <div class="page-head"><h1>Alimentazione</h1></div>

  {#if caps?.scheduled}
    <div class="banner">
      <span class="ib" style="--ib: var(--warn)"><Icon name="power" size={18} stroke={2.2} /></span>
      <div class="grow"><b role="status">{labels[caps.scheduled.action] ?? 'Azione'} programmato</b><div class="muted small num">{left > 0 ? `tra ${mmss(left)}` : 'in corso'}</div></div>
      <button class="primary" onclick={cancel}>Annulla</button>
    </div>
  {/if}

  <div class="grid">
    <button class="tile" style="--t: var(--bad)" onclick={() => act('shutdown', 'Spegnimento', 'Le app aperte vengono chiuse: il lavoro non salvato va perso. Per riaccendere il PC serve il Wake on LAN dal router.')}>
      <span class="disc"><Icon name="power" size={26} stroke={2} /></span><span class="t">Spegni</span><span class="d">Chiude tutto</span>
    </button>
    <button class="tile" style="--t: var(--accent)" onclick={() => act('restart', 'Riavvio', 'Le app aperte vengono chiuse: il lavoro non salvato va perso. PC Control Center torna disponibile dopo il riavvio.')}>
      <span class="disc"><Icon name="refresh" size={26} stroke={2} /></span><span class="t">Riavvia</span><span class="d">Torna online da solo</span>
    </button>
    {#if caps?.sleep}
      <button class="tile" style="--t: var(--c-desk)" onclick={() => act('sleep', 'Sospensione', 'Il PC non risponderà finché non viene risvegliato (Wake on LAN dal router o di persona).')}>
        <span class="disc"><Icon name="moon" size={26} stroke={2} /></span><span class="t">Sospendi</span><span class="d">Consumo minimo</span>
      </button>
    {/if}
    {#if caps?.hibernate}
      <button class="tile" style="--t: var(--c-files)" onclick={() => act('hibernate', 'Ibernazione', 'Il PC salva la sessione su disco e si spegne.')}>
        <span class="disc"><Icon name="snow" size={26} stroke={2} /></span><span class="t">Iberna</span><span class="d">Salva la sessione</span>
      </button>
    {/if}
    <button class="tile" style="--t: var(--c-gear)" onclick={lock}><span class="disc"><Icon name="lock" size={26} stroke={2} /></span><span class="t">Blocca</span><span class="d">Schermata di blocco</span></button>
  </div>

  <div class="when">
    <span class="muted small">Ritardo per spegnimento e riavvio</span>
    <div class="seg" use:seg role="group" aria-label="Ritardo">
      {#each delays as [v, l]}<button aria-pressed={delay === v} onclick={() => (delay = v)}>{l}</button>{/each}
    </div>
  </div>
  {#if delay > 0}<p class="faint small">Con un ritardo Windows avvisa sul PC e puoi annullare fino all'ultimo.</p>{/if}
  <p class="faint small">Ogni azione chiede conferma prima di partire.</p>

  <h2 id="wake">Accensione da remoto</h2>
  <p class="muted small">A PC spento questo sito non risponde e non può accenderlo: lo accende il FRITZ!Box, inviando alla scheda di rete un «magic packet». Qui controlli i requisiti e fai una prova.</p>
  <WakeSetup />
</div>

<style>
  .banner { display: flex; align-items: center; gap: 14px; margin-bottom: 18px; padding: 12px 12px 12px 14px; border-radius: var(--radius-l);
    background: color-mix(in srgb, var(--warn) 12%, var(--surface)); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--warn) 32%, transparent); }
  .banner .grow { flex: 1; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(150px, 1fr)); gap: 12px; }
  .tile { flex-direction: column; align-items: flex-start; justify-content: flex-start; gap: 2px; min-height: 140px; padding: 16px; text-align: left;
    background: var(--surface); border-radius: var(--radius-xl); box-shadow: var(--edge); }
  .disc { width: 50px; height: 50px; border-radius: 50%; display: grid; place-items: center; color: var(--t); margin-bottom: auto;
    background: color-mix(in srgb, var(--t) 15%, transparent); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.18), inset 0 0 0 1px color-mix(in srgb, var(--t) 30%, transparent);
    transition: transform var(--dur-2) var(--spring); }
  .t { font-size: var(--fs-head); font-weight: 650; margin-top: 14px; }
  .d { font-size: var(--fs-foot); font-weight: 400; color: var(--text-2); }
  @media (hover: hover) and (pointer: fine) { .tile:hover:not(:disabled) { background: var(--surface-hover); } .tile:hover .disc { transform: scale(1.06); } }
  .when { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; margin-top: 22px; }
  /* seven delays on one line: it scrolls sideways on narrow phones instead of breaking into a ragged second row */
  .seg { max-width: 100%; overflow-x: auto; scrollbar-width: none; }
  .seg button { flex: none; }
  h2 { margin: 36px 0 6px; }
  p { margin: 8px 4px 0; max-width: 70ch; }
  h2 + p { margin-bottom: 14px; }
  @media (max-width: 420px) { .grid { grid-template-columns: 1fr 1fr; } .tile { min-height: 124px; } }
</style>
