<script lang="ts">
  import { seg } from '../lib/motion'
  import { onMount, untrack } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import { auth, stored } from '../lib/state.svelte'

  type Win = { handle: number; title: string; pid: number; process: string }
  type StartApp = { id: string; name: string }
  type Inst = { id: string; name: string; publisher: string | null; version: string | null; sizeKb: number | null; installDate: string | null; kind: string; canUninstall: boolean }
  type Upd = { name: string; id: string; version: string; available: string }
  type Boot = { name: string; command: string; source: string; enabled: boolean }

  const tabs = [['open', 'Aperte'], ['start', 'Avvia'], ['installed', 'Installate'], ['updates', 'Aggiornamenti'], ['boot', 'All\'avvio']] as const
  let tab = $state<string>(sessionStorage.getItem('apps.tab') ?? 'open')
  $effect(() => sessionStorage.setItem('apps.tab', tab))

  let wins = $state<Win[] | null>(null)
  let start = $state<StartApp[] | null>(null)
  let installed = $state<Inst[] | null>(null)
  let updates = $state<Upd[] | null>(null)
  let boot = $state<Boot[] | null>(null)
  let error = $state<string | null>(null)
  let filter = $state('')
  let checking = $state(false)
  let upgrading = $state<Set<string>>(new Set())
  let discord = $state<{ running: boolean } | null>(null)
  let links = $state<{ name: string; url: string }[]>(stored<{ name: string; url: string }[]>('discord.links', []))
  let newLink = $state('')

  const fail = (e: any) => { error = e?.message ?? String(e) }

  async function load(t = tab) {
    error = null
    try {
      if (t === 'open') wins = await get('/api/u/windows')
      if (t === 'start' && !start) start = await get('/api/u/apps/start')
      if (t === 'installed') installed = await get('/api/u/apps')
      if (t === 'boot' && !boot) boot = await get('/api/u/apps/startup')
    } catch (e) { if (t === tab) fail(e) } // a tab already left must not show its error on the new one
  }
  $effect(() => { const t = tab; untrack(() => { load(t); filter = '' }) })

  onMount(() => {
    get('/api/u/discord').then(d => (discord = d)).catch(() => {})
    const t = setInterval(() => tab === 'open' && !document.hidden && auth.mode !== 'paused' && load('open'), 5000)
    return () => clearInterval(t)
  })

  const match = (s: string) => s.toLowerCase().includes(filter.trim().toLowerCase())
  const shownStart = $derived(start?.filter(a => match(a.name)) ?? [])
  const shownInst = $derived(installed?.filter(a => match(a.name) || match(a.publisher ?? '')) ?? [])

  async function closeWin(w: Win) {
    if (await attempt(() => post('/api/u/windows/close', { handle: w.handle })) !== undefined) {
      toast(`Chiusura richiesta: ${w.process}`, 'ok')
      setTimeout(() => load('open'), 1200)
    }
  }
  const focusWin = (w: Win) => attempt(() => post('/api/u/windows/focus', { handle: w.handle }), 'In primo piano sul PC')
  const launch = (a: StartApp) => attempt(() => post('/api/u/apps/launch', { id: a.id }), `${a.name} avviata`)

  async function uninstall(a: Inst) {
    const how = a.kind === 'store' ? 'L\'app viene rimossa subito.' : 'Si apre il programma di disinstallazione sul PC: se chiede conferme o permessi di amministratore, completale dal desktop remoto.'
    if (!(await confirm(`Disinstallare ${a.name}?`, how, 'Disinstalla', true))) return
    if (await attempt(() => post('/api/u/apps/uninstall', { id: a.id }), a.kind === 'store' ? 'Disinstallata' : 'Disinstallazione avviata sul PC') !== undefined)
      setTimeout(() => load('installed'), 3000)
  }

  async function check() {
    checking = true; error = null
    try { updates = await get('/api/u/apps/updates') } catch (e) { fail(e) }
    checking = false
  }

  async function upgrade(u: Upd) {
    upgrading = new Set([...upgrading, u.id])
    toast(`Aggiornamento di ${u.name} avviato`)
    const ok = await attempt(() => post('/api/u/apps/updates', { id: u.id }), `${u.name} aggiornata`)
    upgrading.delete(u.id); upgrading = new Set(upgrading)
    if (ok !== undefined) updates = updates?.filter(x => x.id !== u.id) ?? null
  }

  function addLink() {
    const url = newLink.trim()
    if (!/discord(app)?\.com\/channels\/|^discord:\/\//.test(url)) return toast('Incolla il link di un canale Discord', 'error')
    links = [...links, { name: `Canale ${links.length + 1}`, url }]
    localStorage.setItem('discord.links', JSON.stringify(links))
    newLink = ''
  }
  function renameLink(i: number, name: string) { links[i].name = name; localStorage.setItem('discord.links', JSON.stringify(links)) }
  function removeLink(i: number) { links = links.filter((_, j) => j !== i); localStorage.setItem('discord.links', JSON.stringify(links)) }
  const openLink = (url: string) => attempt(() => post('/api/u/discord/open', { url }), 'Aperto in Discord sul PC')

  const size = (kb: number | null) => kb == null ? '' : kb > 1048576 ? `${(kb / 1048576).toFixed(1).replace('.', ',')} GB` : kb > 1024 ? `${Math.round(kb / 1024)} MB` : `${kb} KB`
  const date = (d: string | null) => d && /^\d{8}$/.test(d) ? `${d.slice(6)}/${d.slice(4, 6)}/${d.slice(0, 4)}` : ''
  const icon = (id: string) => `/api/u/apps/icon?id=${encodeURIComponent(id)}`
</script>

<div class="page">
  <div class="page-head"><h1>App</h1></div>

  <MediaCard />

  <div class="seg tabs" use:seg role="group" aria-label="Sezioni app">
    {#each tabs as [id, label]}<button aria-pressed={tab === id} onclick={() => (tab = id)}>{label}</button>{/each}
  </div>

  {#if error}<div class="card err" role="alert">{error}</div>{/if}

  {#if tab === 'open'}
    {#if wins}
      <div class="group">
        {#each wins as w (w.handle)}
          <div class="row">
            <div class="grow"><div class="name">{w.title}</div><div class="faint small">{w.process}</div></div>
            <button class="icon" aria-label="Porta in primo piano {w.title}" onclick={() => focusWin(w)}><Icon name="eye" size={20} /></button>
            <button class="icon" aria-label="Chiudi {w.title}" onclick={() => closeWin(w)}><Icon name="close" size={20} /></button>
          </div>
        {:else}<div class="row muted">Nessuna finestra aperta.</div>{/each}
      </div>
      <p class="faint small">Chiudi equivale a premere la X: l'app può chiedere di salvare. Per forzare la chiusura usa Processi nel Monitoraggio.</p>
    {:else if !error}<p class="muted">Caricamento…</p>{/if}

    {#if discord}
      <h2>Discord</h2>
      <div class="group">
        <div class="row"><span class="ib" style="--ib: #5865f2"><Icon name="send" size={16} stroke={2} /></span><span class="grow">Discord sul PC</span><span class="badge {discord.running ? 'ok' : ''}">{discord.running ? 'In esecuzione' : 'Non avviato'}</span></div>
        {#each links as l, i}
          <div class="row">
            <input class="inline" value={l.name} aria-label="Nome del collegamento" onchange={e => renameLink(i, e.currentTarget.value)} />
            <button class="plain" onclick={() => openLink(l.url)}>Apri</button>
            <button class="icon" aria-label="Rimuovi {l.name}" onclick={() => removeLink(i)}><Icon name="trash" size={18} /></button>
          </div>
        {/each}
        <form class="row" onsubmit={e => { e.preventDefault(); addLink() }}>
          <input class="inline" placeholder="Link di un canale (tasto destro sul canale › Copia link)" bind:value={newLink} aria-label="Link canale Discord" />
          <button class="plain" type="submit" disabled={!newLink.trim()}>Aggiungi</button>
        </form>
      </div>
      <p class="faint small">Discord non permette ad altre app di leggere lo stato vocale o le chiamate: da qui puoi aprire server e canali, l'ingresso in un canale vocale può richiedere un clic dal desktop remoto.</p>
    {/if}
  {/if}

  {#if tab === 'start'}
    <input type="search" class="search" placeholder="Cerca un'app" bind:value={filter} aria-label="Cerca app" />
    {#if start}
      <div class="launch">
        {#each shownStart as a (a.id)}
          <button class="app" onclick={() => launch(a)} title={a.name}>
            <img src={icon(a.id)} alt="" loading="lazy" width="40" height="40" onerror={e => ((e.currentTarget as HTMLImageElement).style.visibility = 'hidden')} />
            <span>{a.name}</span>
          </button>
        {:else}<p class="muted">Nessuna app trovata.</p>{/each}
      </div>
    {:else if !error}<p class="muted">Caricamento…</p>{/if}
  {/if}

  {#if tab === 'installed'}
    <input type="search" class="search" placeholder="Cerca per nome o produttore" bind:value={filter} aria-label="Cerca app installate" />
    {#if installed}
      <p class="faint small">{shownInst.length} app</p>
      <div class="group">
        {#each shownInst as a (a.id)}
          <div class="row">
            <div class="grow">
              <div class="name">{a.name}</div>
              <div class="faint small">{[a.publisher, a.version, size(a.sizeKb), date(a.installDate), a.kind === 'store' ? 'Microsoft Store' : ''].filter(Boolean).join(', ')}</div>
            </div>
            {#if a.canUninstall}<button class="icon danger" aria-label="Disinstalla {a.name}" onclick={() => uninstall(a)}><Icon name="trash" size={19} /></button>{/if}
          </div>
        {/each}
      </div>
    {:else if !error}<p class="muted">Caricamento…</p>{/if}
  {/if}

  {#if tab === 'updates'}
    <div class="bar">
      <button class="primary" onclick={check} disabled={checking}><Icon name="refresh" size={18} />{checking ? 'Controllo in corso…' : updates ? 'Controlla di nuovo' : 'Controlla aggiornamenti'}</button>
    </div>
    {#if updates}
      <div class="group">
        {#each updates as u (u.id)}
          <div class="row">
            <div class="grow"><div class="name">{u.name}</div><div class="faint small ver">{u.version}<Icon name="chevron" size={12} stroke={2.4} />{u.available}</div></div>
            <button class="plain" disabled={upgrading.has(u.id)} onclick={() => upgrade(u)}>{upgrading.has(u.id) ? 'In corso…' : 'Aggiorna'}</button>
          </div>
        {:else}<div class="row muted">Tutte le app note a winget sono aggiornate.</div>{/each}
      </div>
    {/if}
    <p class="faint small">Gli aggiornamenti passano da winget e coprono solo le app che conosce. Se un programma chiede i permessi di amministratore, la richiesta compare sul PC: approvala dal desktop remoto.</p>
  {/if}

  {#if tab === 'boot'}
    {#if boot}
      <div class="group">
        {#each boot as b}
          <div class="row">
            <div class="grow"><div class="name">{b.name}</div><div class="faint small line" title={b.command}>{b.source}</div></div>
            <span class="badge {b.enabled ? 'ok' : ''}">{b.enabled ? 'Attivo' : 'Disattivato'}</span>
          </div>
        {/each}
      </div>
      <p class="faint small">Sola lettura. Per attivare o disattivare un programma usa Gestione attività › App di avvio, anche dal desktop remoto.</p>
    {:else if !error}<p class="muted">Caricamento…</p>{/if}
  {/if}
</div>

<style>
  .tabs { margin: 18px 0 14px; display: flex; max-width: 100%; overflow-x: auto; scrollbar-width: none; }
  .tabs button { flex: none; }

  .err { color: var(--bad); margin-bottom: 12px; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .line { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .row .grow { min-width: 0; }
  .search { margin-bottom: 12px; }
  /* a launcher grid like Launchpad: the app's own icon on a soft tile */
  .launch { display: grid; grid-template-columns: repeat(auto-fill, minmax(100px, 1fr)); gap: 6px; }
  .app { flex-direction: column; gap: 9px; background: none; box-shadow: none; padding: 14px 6px 10px; min-height: 104px; font-weight: 500; font-size: 12px; border-radius: var(--radius-l); }
  .app img { width: 44px; height: 44px; padding: 6px; border-radius: 13px; background: var(--surface); box-shadow: var(--edge); }
  .app span { display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; text-align: center; line-height: 1.25; }
  @media (hover: hover) and (pointer: fine) { .app:hover { background: var(--surface-hover); } }
  .ver { display: flex; align-items: center; gap: 4px; }
  .bar { margin-bottom: 14px; }
  h2 { margin: 28px 0 8px 4px; font-size: var(--fs-head); }
  p.small { margin: 10px 4px 0; max-width: 70ch; }
  input.inline { background: none; border: 0; padding: 0; min-height: 30px; flex: 1; }
  form.row { margin: 0; }
  button.icon.danger { color: var(--bad); }
</style>
