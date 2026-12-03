<script lang="ts">
  import { onMount } from 'svelte'
  import { get, post, del } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { fmt } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import Jobs, { jobs, loadJobs, openJob, watch, clearJobs } from '../lib/Jobs.svelte'

  type Target = { id: string; title: string; description: string; scope: 'system' | 'user'; preview?: { files: number; bytes: number } | null }
  type Sys = { antivirus: { name: string; active: boolean; upToDate: boolean }[]; defender: boolean; gpus: { name: string; driver: string | null; date: string | null }[] }
  type Action = { id: number; name: string; file: string; args: string }

  let targets = $state<Target[]>([])
  let sys = $state<Sys | null>(null)
  let vendorApps = $state<{ id: string; name: string }[]>([])
  let actions = $state<Action[]>([])
  let adding = $state(false)
  let form = $state({ name: '', file: '', args: '' })

  const cleanupUrl = (t: Target) => (t.scope === 'system' ? '/api/tools/cleanup/' : '/api/u/tools/cleanup/') + t.id

  onMount(async () => {
    loadJobs()
    get<Sys>('/api/tools').then(s => (sys = s)).catch(() => {})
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

  const launch = (a: { id: string; name: string }) => attempt(() => post('/api/u/apps/launch', { id: a.id }), `${a.name} aperta sul PC`)
  const when = (ms: number) => new Date(ms).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
  const statusLabel: Record<string, [string, string]> = { running: ['In corso', 'warn'], done: ['Completata', 'ok'], failed: ['Non riuscita', 'bad'], stopped: ['Interrotta', ''], interrupted: ['Interrotta', ''] }
</script>

<div class="page">
  <div class="page-head"><h1>Strumenti</h1></div>

  <h2>Pulizia</h2>
  <div class="cards">
    {#each targets as t (t.scope + t.id)}
      <div class="card tile">
        <b>{t.title}</b>
        <span class="muted small">{t.description}</span>
        <span class="size num">{t.preview === undefined ? 'Calcolo…' : t.preview ? fmt.bytes(t.preview.bytes) : 'Non disponibile'}</span>
        {#if t.preview}<span class="faint small">{t.preview.files} file</span>{/if}
        <button class="primary" disabled={!t.preview?.files} onclick={() => clean(t)}>Pulisci</button>
      </div>
    {/each}
  </div>

  <h2>Sicurezza</h2>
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

  <h2>Scheda video</h2>
  <div class="group">
    {#each sys?.gpus ?? [] as g}
      <div class="row"><div class="grow"><div>{g.name}</div><div class="faint small">Driver {g.driver ?? '–'}{g.date ? `, del ${g.date}` : ''}</div></div></div>
    {/each}
    {#each vendorApps as a}
      <button class="row" onclick={() => launch(a)}><Icon name="play" size={18} /><span class="grow">Apri {a.name}</span><Icon name="chevron" size={16} /></button>
    {/each}
  </div>
  <p class="faint small">Gli aggiornamenti dei driver si installano dall'app del produttore: aprila e completa dal desktop remoto.</p>

  <h2>Azioni personalizzate</h2>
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
    <h2>Attività</h2>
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
  h2 { margin: 26px 0 8px; font-size: 20px; }
  .hrow { display: flex; align-items: baseline; justify-content: space-between; }
  .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(230px, 1fr)); gap: 12px; }
  .tile { display: grid; gap: 4px; align-content: start; }
  .tile .size { font: 650 26px/1.2 var(--font-display); margin-top: 6px; }
  .tile button { margin-top: 10px; justify-self: start; }
  .line { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .row .grow { min-width: 0; }
  p.small { margin: 8px 4px 0; max-width: 70ch; }
  .stack { display: grid; gap: 12px; margin-top: 12px; }
  .stack p { margin: 0; }
  .actions { display: flex; gap: 8px; justify-content: flex-end; }
</style>
