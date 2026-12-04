<script lang="ts">
  import { onMount } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'

  type Caps = { sleep: boolean; modernStandby: boolean; hibernate: boolean; scheduled: { action: string; at: number } | null }
  type Wake = { nics: { name: string; description: string; mac: string; ip: string | null }[]; fastStartup: boolean;
    adapters: { adapter: string; name: string; value: string; keyword: string }[] | null; wakeArmed: string[] | null }

  let caps = $state<Caps | null>(null)
  let wake = $state<Wake | null>(null)
  let delay = $state(0)
  let now = $state(Date.now())

  const delays = [[0, 'Subito'], [60, '1 min'], [300, '5 min'], [900, '15 min'], [1800, '30 min'], [3600, '1 h'], [7200, '2 h']] as const
  const labels: Record<string, string> = { shutdown: 'Spegnimento', restart: 'Riavvio' }

  async function load() { caps = await get<Caps>('/api/power').catch(() => null) }
  onMount(() => {
    load()
    get<Wake>('/api/power/wake').then(w => (wake = w)).catch(() => {})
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
  const magic = $derived(wake?.adapters?.filter(a => a.keyword === '*WakeOnMagicPacket') ?? [])
  const copy = (t: string) => attempt(() => navigator.clipboard.writeText(t), 'Copiato')
</script>

<div class="page">
  <div class="page-head"><h1>Alimentazione</h1></div>

  {#if caps?.scheduled}
    <div class="card banner" role="status">
      <Icon name="power" size={22} />
      <div class="grow"><b>{labels[caps.scheduled.action] ?? 'Azione'} programmato</b><div class="muted small">{left > 0 ? `tra ${mmss(left)}` : 'in corso'}</div></div>
      <button class="primary" onclick={cancel}>Annulla</button>
    </div>
  {/if}

  <div class="grid">
    <button class="tile" onclick={() => act('shutdown', 'Spegnimento', 'Le app aperte vengono chiuse: il lavoro non salvato va perso. Per riaccendere il PC serve il Wake on LAN dal router.')}>
      <Icon name="power" size={26} /><span>Spegni</span>
    </button>
    <button class="tile" onclick={() => act('restart', 'Riavvio', 'Le app aperte vengono chiuse: il lavoro non salvato va perso. PC Control Center torna disponibile dopo il riavvio.')}>
      <Icon name="refresh" size={26} /><span>Riavvia</span>
    </button>
    {#if caps?.sleep}
      <button class="tile" onclick={() => act('sleep', 'Sospensione', 'Il PC non risponderà finché non viene risvegliato (Wake on LAN dal router o di persona).')}>
        <Icon name="moon" size={26} /><span>Sospendi</span>
      </button>
    {/if}
    {#if caps?.hibernate}
      <button class="tile" onclick={() => act('hibernate', 'Ibernazione', 'Il PC salva la sessione su disco e si spegne.')}>
        <Icon name="snow" size={26} /><span>Iberna</span>
      </button>
    {/if}
    <button class="tile" onclick={lock}><Icon name="lock" size={26} /><span>Blocca</span></button>
  </div>

  <div class="when">
    <span class="muted small">Spegnimento e riavvio:</span>
    <div class="seg" role="group" aria-label="Ritardo">
      {#each delays as [v, l]}<button aria-pressed={delay === v} onclick={() => (delay = v)}>{l}</button>{/each}
    </div>
  </div>
  {#if delay > 0}<p class="faint small">Con un ritardo Windows avvisa sul PC e puoi annullare fino all'ultimo.</p>{/if}

  <h2>Riaccensione da remoto</h2>
  <p class="muted small">A PC spento o sospeso questo sito non risponde: il PC non può svegliarsi da solo. Lo accende il router, con il Wake on LAN, inviando un "magic packet" all'indirizzo MAC della scheda di rete.</p>
  {#if wake}
    <div class="group">
      {#each wake.nics as n}
        <div class="row">
          <div class="grow"><div>{n.description}</div><div class="faint small">{n.name}{n.ip ? `, ${n.ip}` : ''}</div></div>
          <button class="plain mono" onclick={() => copy(n.mac)} aria-label="Copia indirizzo MAC">{n.mac}</button>
        </div>
      {/each}
      {#each magic as a}
        <div class="row"><span class="grow">Risveglio con magic packet ({a.adapter})</span><span class="badge {/disattiv/i.test(a.value) ? 'bad' : 'ok'}">{a.value}</span></div>
      {/each}
      <div class="row">
        <span class="grow">Avvio rapido di Windows</span>
        <span class="badge {wake.fastStartup ? 'warn' : 'ok'}">{wake.fastStartup ? 'Attivo' : 'Disattivato'}</span>
      </div>
      {#if wake.wakeArmed}
        <div class="row"><span class="grow">Dispositivi che possono risvegliare il PC</span><span class="end small">{wake.wakeArmed.length}</span></div>
      {/if}
    </div>
    <ol class="steps muted small">
      <li>Nel router (sezione Wake on LAN) aggiungi il PC con l'indirizzo MAC <b class="mono">{wake.nics[0]?.mac ?? '–'}</b>.</li>
      {#if wake.fastStartup}<li>L'avvio rapido è attivo: da spento il risveglio può non funzionare. Disattivalo in Pannello di controllo › Opzioni risparmio energia › Specifica comportamento pulsanti di alimentazione. Dalla sospensione funziona comunque.</li>{/if}
      <li>Nel BIOS abilita l'accensione dalla rete (su schede ASUS "Power On By PCI-E", con "ErP Ready" disattivato).</li>
      <li>Fai una prova: sospendi il PC da qui, poi risveglialo dal router.</li>
    </ol>
  {/if}
</div>

<style>
  .banner { display: flex; align-items: center; gap: 14px; margin-bottom: 16px; border: 1px solid var(--warn); }
  .banner .grow { flex: 1; }
  .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(130px, 1fr)); gap: 12px; }
  .tile { flex-direction: column; gap: 10px; min-height: 110px; background: var(--surface); border-radius: var(--radius-l); font-weight: 560; box-shadow: var(--hairline); }
  /* the icon sits in a tinted glass disc */
  .tile :global(svg) { box-sizing: content-box; padding: 11px; border-radius: 50%; color: var(--accent); transition: transform var(--dur-2) var(--ease);
    background: linear-gradient(180deg, color-mix(in srgb, var(--accent) 20%, transparent), color-mix(in srgb, var(--accent) 9%, transparent));
    box-shadow: inset 0 0.5px 0 rgba(255, 255, 255, 0.22), inset 0 0 0 0.5px color-mix(in srgb, var(--accent) 28%, transparent); }
  @media (hover: hover) { .tile:hover :global(svg) { transform: translateY(-1px) scale(1.04); } }
  .when { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; margin-top: 18px; }
  .seg { flex-wrap: wrap; }
  h2 { margin: 32px 0 6px; font-size: 20px; }
  p { margin: 0 0 14px; max-width: 70ch; }
  .steps { margin: 14px 0 0; padding-left: 20px; display: grid; gap: 8px; max-width: 70ch; }
</style>
