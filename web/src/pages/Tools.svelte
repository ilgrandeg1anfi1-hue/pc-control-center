<script lang="ts">
  import { onMount, onDestroy } from 'svelte'
  import { get, post, del } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { fmt, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import Jobs, { jobs, loadJobs, openJob, watch, clearJobs } from '../lib/Jobs.svelte'
  import Routines from '../lib/Routines.svelte'

  type Target = { id: string; title: string; description: string; scope: 'system' | 'user'; preview?: { files: number; bytes: number } | null }
  type Sys = { antivirus: { name: string; active: boolean; upToDate: boolean }[]; defender: boolean; gpus: { name: string; driver: string | null; date: string | null }[] }
  type Action = { id: number; name: string; file: string; args: string }

  type Update = { id: string; title: string; bytes: number; downloaded: boolean; reboot: boolean; severity: string | null }
  type Updates = { checkedAt: number | null; updates: Update[] | null; checking: number | null; rebootPending: boolean }
  let targets = $state<Target[]>([])
  let wu = $state<Updates | null>(null)
  let sys = $state<Sys | null>(null)
  let vendorApps = $state<{ id: string; name: string }[]>([])
  let nvidia = $state<'' | 'missing' | 'drivers' | 'app'>('')
  // opens NVIDIA App on its Drivers page; downloading and installing stays the user's choice, in NVIDIA's app
  async function nvidiaDrivers() {
    const r = await attempt(() => post<{ installed: boolean; opened: 'drivers' | 'app' | null }>('/api/u/tools/nvidia-drivers'))
    if (r) nvidia = !r.installed ? 'missing' : r.opened ?? 'missing'
  }
  let actions = $state<Action[]>([])
  let adding = $state(false)
  let form = $state({ name: '', file: '', args: '' })

  const cleanupUrl = (t: Target) => (t.scope === 'system' ? '/api/tools/cleanup/' : '/api/u/tools/cleanup/') + t.id

  onMount(async () => {
    loadJobs()
    get<Sys>('/api/tools').then(s => (sys = s)).catch(() => {})
    loadUpdates()
    get('/api/u/tools').then(u => (vendorApps = u.vendorApps)).catch(() => {})
    loadActions()
    const [s, u] = await Promise.all([get<Target[]>('/api/tools/cleanup').catch(() => []), get<Target[]>('/api/u/tools/cleanup').catch(() => [])])
    targets = [...u.map(t => ({ ...t, scope: 'user' as const })), ...s.filter(t => !u.some(x => x.id === t.id)).map(t => ({ ...t, scope: 'system' as const }))]
    for (const t of targets) measure(t)
  })

  async function measure(t: Target) {
    t.preview = undefined
    t.preview = await get(cleanupUrl(t)).catch(() => null)
  }

  async function clean(t: Target) {
    const p = t.preview
    const ok = await confirm(`Pulire ${t.title.toLowerCase()}?`, p ? `Verranno eliminati ${p.files} file (${fmt.bytes(p.bytes)}). I file in uso vengono lasciati al loro posto.` : t.description, 'Pulisci', true)
    if (!ok) return
    const r = await attempt(() => post(cleanupUrl(t)))
    if (r) { watch(t.scope, r.id, 'Pulizia: ' + t.title); setTimeout(() => measure(t), 4000) }
  }

  async function scan(type: 'quick' | 'full') {
    const r = await attempt(() => post('/api/tools/defender', { type }))
    if (r) watch('system', r.id, type === 'full' ? 'Analisi completa di Microsoft Defender' : 'Analisi rapida di Microsoft Defender')
  }

  // one follow-up timer at most, gone with the page: a search runs for minutes, and a second "Controlla" or a return to
  // this page must not start another polling chain next to it
  let wuTimer: ReturnType<typeof setTimeout> | undefined, gone = false
  onDestroy(() => { gone = true; clearTimeout(wuTimer) })
  async function loadUpdates() {
    wu = await get<Updates>('/api/tools/updates').catch(() => null)
    clearTimeout(wuTimer)
    if (wu?.checking != null && !gone) wuTimer = setTimeout(loadUpdates, 3000) // a search runs for a while: follow it
  }
  async function checkUpdates() {
    const r = await attempt(() => post('/api/tools/updates/check'))
    if (r) { watch('system', r.id, 'Ricerca aggiornamenti di Windows'); clearTimeout(wuTimer); wuTimer = setTimeout(loadUpdates, 500) }
  }
  async function installUpdates() {
    const n = wu?.updates?.length ?? 0
    if (!(await confirm(`Installare ${n} aggiornamenti?`, 'Windows li scarica e li installa adesso. Alcuni richiedono un riavvio, che non parte da solo.', 'Installa'))) return
    const r = await attempt(() => post('/api/tools/updates/install'))
    if (r) watch('system', r.id, 'Installazione aggiornamenti di Windows')
  }
  async function components() {
    if (!(await confirm('Pulire i componenti di Windows?', 'Rimuove le versioni sostituite degli aggiornamenti già installati. Richiede alcuni minuti; dopo non si possono disinstallare gli aggiornamenti già sostituiti.', 'Pulisci'))) return
    const r = await attempt(() => post('/api/tools/components'))
    if (r) watch('system', r.id, 'Pulizia dei componenti di Windows')
  }
  const ago = (ms: number) => { const m = Math.round((Date.now() - ms) / 60000); return m < 1 ? 'adesso' : m < 60 ? `${m} min fa` : m < 1440 ? `${Math.round(m / 60)} h fa` : when(ms) }

  async function loadActions() { actions = await get<Action[]>('/api/u/actions').catch(() => []) }
  async function addAction(e: SubmitEvent) {
    e.preventDefault()
    if (await attempt(() => post('/api/u/actions', form), 'Azione aggiunta') !== undefined) { form = { name: '', file: '', args: '' }; adding = false; loadActions() }
  }
  async function removeAction(a: Action) {
    if (!(await confirm(`Rimuovere "${a.name}"?`, 'L\'azione viene tolta dall\'elenco. Il programma non viene toccato.', 'Rimuovi', true))) return
    if (await attempt(() => del('/api/u/actions/' + a.id)) !== undefined) loadActions()
  }
  async function runAction(a: Action) {
    let input: string | undefined
    if (a.args.includes('{input}')) {
      const v = prompt(`Testo per "${a.name}"`)
      if (v === null) return
      input = v
    }
    const r = await attempt(() => post(`/api/u/actions/${a.id}/run`, { input }))
    if (r) watch('user', r.id, a.name)
  }

  const reclaim = $derived(targets.reduce((a, t) => a + (t.preview?.bytes ?? 0), 0))
  const launch = (a: { id: string; name: string }) => attempt(() => post('/api/u/apps/launch', { id: a.id }), `${a.name} aperta sul PC`)
  const when = (ms: number) => new Date(ms).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
  const statusLabel: Record<string, [string, string]> = { running: ['In corso', 'warn'], done: ['Completata', 'ok'], failed: ['Non riuscita', 'bad'], stopped: ['Interrotta', ''], interrupted: ['Interrotta', ''] }
</script>

<div class="page">
  <div class="page-head"><h1>Strumenti</h1></div>

  <h2><span class="ib" style="--ib: var(--c-tools)"><Icon name="refresh" size={15} stroke={2.2} /></span>Routine</h2>
  <Routines {targets} {actions} />

  <h2><span class="ib" style="--ib: var(--accent)"><Icon name="download" size={15} stroke={2.2} /></span>Aggiornamenti</h2>
  <div class="group">
    <div class="row">
      <div class="grow">
        <div>Windows Update</div>
        <div class="faint small">
          {#if !wu}Caricamento…
          {:else if wu.checking != null}Ricerca in corso…
          {:else if !wu.updates}Mai controllato da qui
          {:else if !wu.updates.length}Aggiornato · controllato {ago(wu.checkedAt!)}
          {:else}{wu.updates.length} disponibili · {fmt.bytes(wu.updates.reduce((a, u) => a + u.bytes, 0))}{/if}
        </div>
      </div>
      {#if wu?.rebootPending}<span class="badge warn">Riavvio richiesto</span>{/if}
      <button disabled={wu?.checking != null} onclick={checkUpdates}>Controlla</button>
      {#if wu?.updates?.length}<button class="primary" onclick={installUpdates}>Installa</button>{/if}
    </div>
    {#each wu?.updates ?? [] as u (u.id)}
      <div class="row sub"><span class="grow line small">{u.title}</span>{#if u.severity}<span class="badge warn">{u.severity}</span>{/if}<span class="faint small num">{fmt.bytes(u.bytes)}</span></div>
    {/each}
    <button class="row" onclick={() => navigate('/apps')}><span class="grow">Aggiornamenti delle app (winget)</span><Icon name="chevron" size={16} /></button>
    <div class="row">
      <div class="grow"><div>Componenti di Windows</div><div class="faint small">Versioni vecchie degli aggiornamenti già installati</div></div>
      <button onclick={components}>Pulisci</button>
    </div>
  </div>

  <div class="hrow">
    <h2><span class="ib" style="--ib: var(--m-disk)"><Icon name="trash" size={15} stroke={2.2} /></span>Pulizia</h2>
    {#if reclaim > 0}<span class="muted small num">fino a <b>{fmt.bytes(reclaim)}</b> recuperabili</span>{/if}
  </div>
  <!-- one ruled list, sizes aligned on the right: the eye compares them down a column instead of across a grid of cards -->
  <div class="group">
    {#each targets as t (t.scope + t.id)}
      <div class="row clean">
        <div class="grow">
          <div>{t.title}</div>
          <div class="muted small">{t.description}</div>
        </div>
        <div class="amount num">
          <b>{t.preview === undefined ? 'Calcolo…' : t.preview ? fmt.bytes(t.preview.bytes) : 'Non disponibile'}</b>
          {#if t.preview}<span class="faint small">{t.preview.files} file</span>{/if}
        </div>
        <button class="tinted" disabled={!t.preview?.files} onclick={() => clean(t)}>Pulisci</button>
      </div>
    {/each}
  </div>

  <h2><span class="ib" style="--ib: var(--ok)"><Icon name="shield" size={15} stroke={2.2} /></span>Sicurezza</h2>
  <div class="group">
    {#each sys?.antivirus ?? [] as av}
      <div class="row">
        <Icon name="shield" size={20} />
        <span class="grow">{av.name}</span>
        <span class="badge {av.active ? 'ok' : ''}">{av.active ? 'Attivo' : 'Non attivo'}</span>
        {#if !av.upToDate}<span class="badge warn">Da aggiornare</span>{/if}
      </div>
    {:else}<div class="row muted">{sys ? 'Nessun antivirus registrato in Sicurezza di Windows.' : 'Caricamento…'}</div>{/each}
    {#if sys?.defender}
      <div class="row">
        <span class="grow">Microsoft Defender</span>
        <button onclick={() => scan('quick')}>Analisi rapida</button>
        <button onclick={() => scan('full')}>Completa</button>
      </div>
    {/if}
  </div>
  {#if sys && sys.antivirus.some(a => a.active && !/defender/i.test(a.name))}
    <p class="faint small">Gli antivirus di altri produttori vengono solo rilevati: avvia le loro analisi dalla loro app, anche dal desktop remoto.</p>
  {/if}

  <h2><span class="ib" style="--ib: var(--m-gpu)"><Icon name="cpu" size={15} stroke={2.2} /></span>Scheda video</h2>
  <div class="group">
    {#each sys?.gpus ?? [] as g}
      <div class="row"><div class="grow"><div>{g.name}</div><div class="faint small">Driver {g.driver ?? '–'}{g.date ? `, del ${g.date}` : ''}</div></div></div>
    {/each}
    {#if sys?.gpus.some(g => /nvidia/i.test(g.name))}
      <button class="row" onclick={nvidiaDrivers}><Icon name="download" size={18} /><span class="grow">Apri Driver in NVIDIA App</span><Icon name="chevron" size={16} /></button>
    {/if}
    {#each vendorApps as a}
      <button class="row" onclick={() => launch(a)}><Icon name="play" size={18} /><span class="grow">Apri {a.name}</span><Icon name="chevron" size={16} /></button>
    {/each}
  </div>
  {#if nvidia === 'drivers' || nvidia === 'app'}
    <div class="note" role="status">
      <span>{nvidia === 'drivers' ? 'NVIDIA App è aperta sul PC nella sezione Driver.' : "NVIDIA App è aperta sul PC, ma non è stato possibile andare alla sezione Driver: aprila dal menu dell'app."} Scarica e installa da lì, dal desktop remoto.</span>
      <button class="tinted" onclick={() => navigate('/desktop')}>Apri desktop remoto</button>
    </div>
  {:else if nvidia === 'missing'}
    <div class="note" role="status">
      <span>NVIDIA App non è installata su questo PC. Si scarica dal sito di NVIDIA.</span>
      <a class="btn link" href="https://www.nvidia.com/it-it/software/nvidia-app/" target="_blank" rel="noopener noreferrer">Sito di NVIDIA App</a>
    </div>
  {/if}
  <p class="faint small">Gli aggiornamenti dei driver si installano dall'app del produttore: aprila e completa dal desktop remoto.</p>

  <h2><span class="ib" style="--ib: var(--c-gear)"><Icon name="terminal" size={15} stroke={2.2} /></span>Azioni personalizzate</h2>
  <div class="group">
    {#each actions as a (a.id)}
      <div class="row">
        <div class="grow"><div>{a.name}</div><div class="faint small mono line">{a.file} {a.args}</div></div>
        <button class="plain" onclick={() => runAction(a)}>Esegui</button>
        <button class="icon" aria-label="Rimuovi {a.name}" onclick={() => removeAction(a)}><Icon name="trash" size={18} /></button>
      </div>
    {/each}
    {#if !adding}<button class="row" onclick={() => (adding = true)}><Icon name="plus" size={18} /><span class="grow">Aggiungi un'azione</span></button>{/if}
  </div>
  {#if adding}
    <form class="card stack" onsubmit={addAction}>
      <div><label for="a-name">Nome</label><input id="a-name" bind:value={form.name} required placeholder="Backup progetti" /></div>
      <div><label for="a-file">Programma</label><input id="a-file" bind:value={form.file} required placeholder="robocopy.exe oppure C:\percorso\script.bat" /></div>
      <div><label for="a-args">Argomenti</label><input id="a-args" bind:value={form.args} placeholder={'"%USERPROFILE%\\Progetti" "D:\\Backup" /MIR'} /></div>
      <p class="faint small">Gira con il tuo utente Windows. Scrivi {'{input}'} negli argomenti per inserire un testo ogni volta che la esegui (ad esempio per una CLI di un agente AI).</p>
      <div class="actions"><button type="button" onclick={() => (adding = false)}>Annulla</button><button class="primary">Aggiungi</button></div>
    </form>
  {/if}

  <div class="hrow">
    <h2><span class="ib" style="--ib: var(--c-ai)"><Icon name="check" size={15} stroke={2.4} /></span>Attività</h2>
    {#if jobs.list.some(j => j.status !== 'running')}<button class="plain" onclick={() => attempt(clearJobs)}>Svuota cronologia</button>{/if}
  </div>
  <div class="group">
    {#each jobs.list.slice(0, 30) as j (j.scope + j.id)}
      <button class="row" onclick={() => openJob(j)}>
        <div class="grow"><div class="line">{j.title}</div><div class="faint small">{when(j.started)}</div></div>
        <span class="badge {statusLabel[j.status]?.[1] ?? ''}">{statusLabel[j.status]?.[0] ?? j.status}</span>
      </button>
    {:else}<div class="row muted">Nessuna attività recente.</div>{/each}
  </div>
</div>

<Jobs />

<style>
  .note { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; padding: 12px 14px; margin-top: 10px; border-radius: var(--radius-m); background: var(--surface); box-shadow: var(--edge); font-size: 14px; }
  .note span { flex: 1; min-width: 200px; }
  .note .link { color: var(--accent); font-weight: 560; }
  h2 { display: flex; align-items: center; gap: 10px; margin: 30px 0 10px 2px; font-size: var(--fs-head); }
  h2 .ib { width: 26px; height: 26px; border-radius: 8px; }
  .hrow { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
  .hrow b { color: var(--text); }
  .clean { gap: 16px; }
  .amount { display: grid; justify-items: end; flex: none; min-width: 84px; }
  .amount b { font-size: var(--fs-head); font-weight: 620; letter-spacing: -0.02em; }
  @media (max-width: 600px) { .clean { flex-wrap: wrap; } .clean .grow { flex-basis: 100%; } .amount { justify-items: start; margin-right: auto; } }
  .line { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .row .grow { min-width: 0; }
  .row.sub { padding-left: 28px; }
  p.small { margin: 8px 4px 0; max-width: 70ch; }
  .stack { display: grid; gap: 12px; margin-top: 12px; }
  .stack p { margin: 0; }
  .actions { display: flex; gap: 8px; justify-content: flex-end; }
</style>
