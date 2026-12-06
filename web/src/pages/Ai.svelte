<script lang="ts">
  import { seg } from '../lib/motion'
  import { onMount, tick } from 'svelte'
  import { get, post, del } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { on, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import Term from '../lib/Term.svelte'

  type Summary = { id: string; cwd: string; profile: string; title: string; started: number; status: string; sessionId: string | null; model: string | null; cost: number; pending: number }
  type Ev = { k: string; ts: number; text?: string; name?: string; input?: string; id?: string; error?: boolean; requestId?: string; tool?: string; description?: string; allow?: boolean; auto?: boolean; cost?: number; ms?: number; subtype?: string; code?: number }
  type Project = { id: number; name: string; dir: string; profile: string }
  type Past = { sessionId: string; cwd: string; profile: string; title: string; started: number }
  type Launchers = { clis: { id: string; name: string; custom: boolean }[]; apps: { id: string; name: string }[] }
  type TermInfo = { id: number; title: string; cwd: string; started: number; exited: number | null; exitCode: number | null }

  let tab = $state<'agents' | 'term'>((sessionStorage.getItem('ai.tab') as any) ?? 'agents')
  $effect(() => sessionStorage.setItem('ai.tab', tab))

  // ---- any agent: CLIs open in a terminal, windowed apps start on the PC and are used from the remote desktop
  let launchers = $state<Launchers>({ clis: [], apps: [] })
  let addingAgent = $state(false)
  let aform = $state({ name: '', command: '' })
  async function loadLaunchers() { const r = await get<Launchers>('/api/u/agents/launchers').catch(() => null); if (r) launchers = r }
  async function runCli(id: string) {
    const r = await attempt(() => post('/api/u/term', { shell: id, cols: 100, rows: 30 }))
    if (r) { tab = 'term'; await loadTerms(); activeTerm = r.id }
  }
  async function runApp(a: { id: string; name: string }) {
    if (await attempt(() => post('/api/u/apps/launch', { id: a.id }), `${a.name} avviato sul PC`) !== undefined) navigate('/desktop')
  }
  async function addAgent(e: SubmitEvent) {
    e.preventDefault()
    if (await attempt(() => post('/api/u/agents/custom', aform), 'Agente aggiunto') !== undefined) { addingAgent = false; aform = { name: '', command: '' }; loadLaunchers() }
  }
  async function removeAgent(c: { id: string; name: string }) {
    if (!(await confirm(`Rimuovere ${c.name}?`, "Viene tolto solo dall'elenco: il programma resta installato.", 'Rimuovi', true))) return
    if (await attempt(() => del(`/api/u/agents/custom/${c.id}`)) !== undefined) loadLaunchers()
  }
  const appIcon = (id: string) => `/api/u/apps/icon?id=${encodeURIComponent(id)}`

  // ---- Claude Code sessions
  let available = $state<boolean | null>(null)
  let sessions = $state<Summary[]>([])
  let history = $state<Past[]>([])
  let projects = $state<Project[]>([])
  let current = $state<string | null>(null)
  let events = $state<Ev[]>([])
  let composing = $state(false)
  let draft = $state('')
  let start = $state({ project: '' as string, cwd: '', prompt: '', model: '', resume: '' as string })
  let addingProject = $state(false)
  let pform = $state({ name: '', dir: '', profile: 'read' })
  let feed = $state<HTMLDivElement>()
  let error = $state<string | null>(null)

  const sel = $derived(sessions.find(s => s.id === current) ?? null)
  const pending = $derived.by(() => {
    const done = new Set(events.filter(e => e.k === 'decision').map(e => e.requestId))
    return sel?.status === 'exited' ? [] : events.filter(e => e.k === 'permission' && !done.has(e.requestId))
  })

  async function loadAgents() {
    try {
      const r = await get('/api/u/agents')
      available = r.claude; sessions = r.sessions; history = r.history; projects = r.projects; error = null
    } catch (e: any) { error = e.message }
  }
  async function openSession(id: string) {
    current = id; composing = false; events = [] // never show (and answer) the previous session's events under this one
    const r = await get(`/api/u/agents/${id}`).catch(() => null)
    if (r && current === id) { events = r.events; scroll(true) }
  }
  async function scroll(force = false) {
    await tick()
    if (feed && (force || feed.scrollHeight - feed.scrollTop - feed.clientHeight < 160)) feed.scrollTop = feed.scrollHeight
  }

  onMount(() => {
    loadAgents()
    loadLaunchers()
    const off = on('agent', (d: { id: string; ev?: Ev; summary?: Summary }) => {
      if (d.summary) {
        const i = sessions.findIndex(s => s.id === d.id)
        if (i >= 0) sessions[i] = d.summary; else sessions = [d.summary, ...sessions]
      }
      if (d.ev && d.id === current) { events = [...events, d.ev]; scroll() }
    })
    const offT = on('term', () => loadTerms())
    // pushes missed while the socket was down: a permission request among them would otherwise never show up here
    const offR = on('reconnect', async () => {
      loadAgents()
      if (tab === 'term') loadTerms()
      const id = current
      const r = id ? await get(`/api/u/agents/${id}`).catch(() => null) : null
      if (r && current === id) { events = r.events; scroll() }
    })
    return () => { off(); offT(); offR() }
  })

  async function begin(e: SubmitEvent) {
    e.preventDefault()
    const body: any = { prompt: start.prompt, model: start.model || undefined, resume: start.resume || undefined }
    if (start.project) body.projectId = Number(start.project); else body.cwd = start.cwd || undefined
    const r = await attempt(() => post('/api/u/agents', body))
    if (r) { start.prompt = ''; start.resume = ''; await loadAgents(); openSession(r.id) }
  }
  function resume(p: Past) {
    const proj = projects.find(x => x.dir.toLowerCase() === p.cwd.toLowerCase())
    start = { ...start, project: proj ? String(proj.id) : '', cwd: proj ? '' : p.cwd, resume: p.sessionId, prompt: '' }
    composing = true; current = null
  }
  async function sendMsg(e: SubmitEvent) {
    e.preventDefault()
    if (!draft.trim() || !sel) return
    const text = draft
    draft = ''
    if (await attempt(() => post(`/api/u/agents/${sel.id}/message`, { text })) === undefined) draft = text
  }
  const answer = (ev: Ev, allow: boolean) => attempt(() => post(`/api/u/agents/${current}/permission`, { requestId: ev.requestId, allow }))
  const stop = () => sel && attempt(() => post(`/api/u/agents/${sel.id}/stop`), 'Interruzione inviata')
  async function closeSession() {
    if (!sel) return
    const id = sel.id // sel follows current, which is cleared below
    if (sel.status !== 'exited' && !(await confirm('Chiudere la sessione?', 'Claude si ferma. Potrai riprenderla dalla cronologia.', 'Chiudi', true))) return
    if (await attempt(() => del(`/api/u/agents/${id}`)) === undefined) return
    current = null; setTimeout(loadAgents, 3500); sessions = sessions.filter(s => s.id !== id)
  }
  async function addProject(e: SubmitEvent) {
    e.preventDefault()
    if (await attempt(() => post('/api/u/agents/projects', pform), 'Progetto aggiunto') !== undefined) { addingProject = false; pform = { name: '', dir: '', profile: 'read' }; loadAgents() }
  }
  async function removeProject(p: Project) {
    if (!(await confirm(`Rimuovere ${p.name}?`, 'Viene tolto solo dall\'elenco: la cartella non viene toccata.', 'Rimuovi', true))) return
    if (await attempt(() => del(`/api/u/agents/projects/${p.id}`)) !== undefined) loadAgents()
  }

  const statusLabel: Record<string, [string, string]> = { starting: ['Avvio', ''], working: ['Al lavoro', 'warn'], waiting: ['In attesa di te', 'bad'], idle: ['Pronto', 'ok'], exited: ['Chiusa', ''] }
  const profileLabel: Record<string, string> = { ask: 'Chiede sempre', read: 'Legge da solo', edit: 'Legge e modifica da solo', full: 'Fa tutto da solo' }
  const short = (dir: string) => dir.split('\\').filter(Boolean).slice(-2).join('\\')
  const when = (ms: number) => new Date(ms).toLocaleString('it-IT', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit' })
  function pretty(json?: string) { try { const o = JSON.parse(json ?? ''); return o.command ?? o.file_path ?? o.pattern ?? o.url ?? JSON.stringify(o, null, 1) } catch { return json ?? '' } }

  // ---- terminals
  let shells = $state<{ id: string; name: string }[]>([])
  let terms = $state<TermInfo[]>([])
  let activeTerm = $state<number | null>(null)
  let newShell = $state('')
  async function loadTerms() {
    const r = await get('/api/u/term').catch(() => null)
    if (!r) return
    shells = r.shells; terms = r.sessions
    if (!newShell && shells.length) newShell = shells[0].id
    if (activeTerm && !terms.some(t => t.id === activeTerm)) activeTerm = null
    if (!activeTerm && terms.length) activeTerm = terms[terms.length - 1].id
  }
  $effect(() => { if (tab === 'term') loadTerms() })
  async function openTerm() {
    const r = await attempt(() => post('/api/u/term', { shell: newShell, cols: 100, rows: 30 }))
    if (r) { await loadTerms(); activeTerm = r.id }
  }
  async function closeTerm(t: TermInfo) {
    if (!t.exited && !(await confirm('Chiudere il terminale?', 'Il programma in esecuzione viene terminato. L\'output resta nella cronologia di Strumenti.', 'Chiudi', true))) return
    await attempt(() => del(`/api/u/term/${t.id}`))
    activeTerm = null; loadTerms()
  }
</script>

<div class="page ai">
  <div class="page-head">
    <h1>Agenti AI</h1>
    <div class="seg" use:seg role="group" aria-label="Modalità">
      <button aria-pressed={tab === 'agents'} onclick={() => (tab = 'agents')}>Agenti</button>
      <button aria-pressed={tab === 'term'} onclick={() => (tab = 'term')}>Terminale</button>
    </div>
  </div>

  {#if tab === 'agents'}
    {#if error}<div class="card err" role="alert">{error}</div>{/if}
    <section class="launch" aria-labelledby="launch-h">
      <h3 id="launch-h">Avvia un agente</h3>
      <div class="chips">
        {#each launchers.clis as c (c.id)}
          <span class="chip">
            <button onclick={() => runCli(c.id)}><Icon name="terminal" size={16} />{c.name}</button>
            {#if c.custom}<button class="icon" aria-label="Rimuovi {c.name}" onclick={() => removeAgent(c)}><Icon name="trash" size={16} /></button>{/if}
          </span>
        {/each}
        {#each launchers.apps as a (a.id)}
          <span class="chip"><button onclick={() => runApp(a)}><img src={appIcon(a.id)} alt="" width="16" height="16" />{a.name}</button></span>
        {/each}
        <button class="plain" onclick={() => (addingAgent = !addingAgent)} aria-expanded={addingAgent}><Icon name="plus" size={16} />Agente personalizzato</button>
      </div>
      <p class="faint small">Le CLI si aprono nel Terminale; le app con finestra partono sul PC e le usi dal Desktop remoto.{launchers.clis.length + launchers.apps.length === 0 ? ' Nessun agente trovato: aggiungine uno con il suo comando.' : ''}</p>
      {#if addingAgent}
        <form class="card stack" onsubmit={addAgent}>
          <div><label for="a-name">Nome</label><input id="a-name" bind:value={aform.name} required maxlength="40" /></div>
          <div><label for="a-cmd">Comando</label><input id="a-cmd" bind:value={aform.command} required maxlength="300" placeholder="ollama run llama3" /></div>
          <p class="faint small">Parte nel Terminale, nella cartella utente, come se lo scrivessi nel Prompt dei comandi.</p>
          <div class="actions"><button type="button" onclick={() => (addingAgent = false)}>Annulla</button><button class="primary">Aggiungi</button></div>
        </form>
      {/if}
    </section>

    <h3 class="claude-h">Sessioni Claude Code</h3>
    {#if available === false}<div class="card muted">Claude Code non è installato: le sessioni con permessi e costi sono solo per Claude. Gli altri agenti li avvii qui sopra.</div>{/if}
    {#if available}
    <div class="split" class:detail={current || composing}>
      <aside>
        <button class="primary wide" onclick={() => { composing = true; current = null; start.resume = '' }} disabled={!available}><Icon name="plus" size={18} />Nuova sessione</button>
        {#if sessions.length}
          <h3>Sessioni</h3>
          <div class="group">
            {#each sessions as s (s.id)}
              <button class="row" class:cur={s.id === current} aria-current={s.id === current ? 'true' : undefined} onclick={() => openSession(s.id)}>
                <div class="grow"><div class="line">{s.title}</div><div class="faint small">{short(s.cwd)}</div></div>
                <span class="badge {statusLabel[s.status]?.[1]}">{statusLabel[s.status]?.[0] ?? s.status}</span>
              </button>
            {/each}
          </div>
        {/if}
        <h3>Progetti</h3>
        <div class="group">
          {#each projects as p (p.id)}
            <div class="row">
              <div class="grow"><div class="line">{p.name}</div><div class="faint small line">{p.dir}, {profileLabel[p.profile]}</div></div>
              <button class="icon" aria-label="Rimuovi {p.name}" onclick={() => removeProject(p)}><Icon name="trash" size={18} /></button>
            </div>
          {/each}
          {#if !addingProject}<button class="row" onclick={() => (addingProject = true)}><Icon name="plus" size={18} /><span class="grow">Aggiungi un progetto</span></button>{/if}
        </div>
        {#if addingProject}
          <form class="card stack" onsubmit={addProject}>
            <div><label for="p-name">Nome</label><input id="p-name" bind:value={pform.name} required /></div>
            <div><label for="p-dir">Cartella</label><input id="p-dir" bind:value={pform.dir} required placeholder="C:\Users\…\progetto" /></div>
            <div><label for="p-prof">Cosa può fare senza chiedere</label>
              <select id="p-prof" bind:value={pform.profile}>
                <option value="ask">Niente: chiede ogni volta</option>
                <option value="read">Leggere file e cercare sul web</option>
                <option value="edit">Leggere e modificare i file del progetto</option>
                <option value="full">Tutto, anche eseguire comandi (sconsigliato)</option>
              </select>
            </div>
            <p class="faint small">{pform.profile === 'full' ? 'Claude potrà eseguire qualsiasi comando sul PC senza chiedere: scegli questo profilo solo per cartelle di cui hai un backup.' : 'Comandi del terminale e tutto il resto chiedono sempre il permesso dal telefono.'}</p>
            <div class="actions"><button type="button" onclick={() => (addingProject = false)}>Annulla</button><button class="primary">Aggiungi</button></div>
          </form>
        {/if}
        {#if history.length}
          <h3>Cronologia</h3>
          <div class="group">
            {#each history.slice(0, 10) as h (h.sessionId)}
              <button class="row" onclick={() => resume(h)}>
                <div class="grow"><div class="line">{h.title}</div><div class="faint small">{when(h.started)}, {short(h.cwd)}</div></div>
                <span class="plain small">Riprendi</span>
              </button>
            {/each}
          </div>
        {/if}
      </aside>

      <section class="main">
        {#if composing}
          <form class="card stack" onsubmit={begin}>
            <div class="mhead"><button type="button" class="icon back" aria-label="Indietro" onclick={() => (composing = false)}><Icon name="back" size={20} /></button><b>{start.resume ? 'Riprendi la sessione' : 'Nuova sessione di Claude Code'}</b></div>
            <div><label for="s-proj">Progetto</label>
              <select id="s-proj" bind:value={start.project}>
                <option value="">Nessuno: scegli la cartella, ogni azione chiede il permesso</option>
                {#each projects as p}<option value={String(p.id)}>{p.name} ({profileLabel[p.profile]})</option>{/each}
              </select>
            </div>
            {#if !start.project}<div><label for="s-cwd">Cartella di lavoro</label><input id="s-cwd" bind:value={start.cwd} placeholder="Cartella utente se vuota" /></div>{/if}
            <div><label for="s-prompt">Richiesta</label><textarea id="s-prompt" rows="5" bind:value={start.prompt} required placeholder={start.resume ? 'Continua da dove eri rimasto…' : 'Cosa deve fare Claude?'}></textarea></div>
            <div><label for="s-model">Modello</label>
              <select id="s-model" bind:value={start.model}><option value="">Predefinito</option><option value="opus">Opus</option><option value="sonnet">Sonnet</option><option value="haiku">Haiku (economico)</option></select>
            </div>
            <div class="actions"><button class="primary" disabled={!start.prompt.trim()}>Avvia</button></div>
          </form>
        {:else if sel}
          <div class="mhead">
            <button class="icon back" aria-label="Indietro" onclick={() => (current = null)}><Icon name="back" size={20} /></button>
            <div class="grow"><b class="line">{sel.title}</b><div class="faint small line">{sel.cwd}, {profileLabel[sel.profile]}{sel.model ? `, ${sel.model}` : ''}{sel.cost ? `, ${sel.cost.toFixed(3)} $` : ''}</div></div>
            {#if sel.status === 'working' || sel.status === 'waiting'}<button class="danger" onclick={stop}><Icon name="stop" size={18} />Ferma</button>{/if}
            <button class="icon" aria-label="Chiudi la sessione" onclick={closeSession}><Icon name="close" size={20} /></button>
          </div>
          <div class="feed" bind:this={feed}>
            {#each events as e, i (i)}
              {#if e.k === 'user'}<div class="bubble me">{e.text}</div>
              {:else if e.k === 'text'}<div class="bubble">{e.text}</div>
              {:else if e.k === 'tool'}<details class="tool"><summary><Icon name="terminal" size={14} /> {e.name} <span class="faint">{pretty(e.input).slice(0, 90)}</span></summary><pre>{e.input}</pre></details>
              {:else if e.k === 'toolResult' && e.error}<div class="faint small errline">Errore dello strumento: {e.text?.slice(0, 300)}</div>
              {:else if e.k === 'decision' && !e.auto}<div class="faint small">{e.allow ? 'Consentito' : 'Negato'}: {e.tool}</div>
              {:else if e.k === 'result'}<div class="faint small sep">{e.error || e.subtype !== 'success' ? 'Interrotto' : 'Fatto'}{e.ms ? ` in ${Math.round(e.ms / 1000)} s` : ''}{e.cost ? `, ${e.cost.toFixed(3)} $` : ''}</div>
              {:else if e.k === 'stderr' || e.k === 'raw'}<div class="faint small mono">{e.text}</div>
              {:else if e.k === 'exit'}<div class="faint small sep">Sessione chiusa</div>{/if}
            {/each}
            {#if sel.status === 'working'}<div class="faint small typing">Claude sta lavorando…</div>{/if}
          </div>
          <!-- announced: the state of the session, not every streamed line of the feed -->
          <div class="sr" role="status">{statusLabel[sel.status]?.[0] ?? ''}</div>
          {#each pending as p (p.requestId)}
            <div class="card perm" role="alertdialog" aria-label="Richiesta di permesso">
              <div><b>Claude vuole usare {p.tool}</b>{#if p.description}<div class="muted small">{p.description}</div>{/if}</div>
              <pre>{pretty(p.input)}</pre>
              <div class="actions"><button onclick={() => answer(p, false)}>Nega</button><button class="primary" onclick={() => answer(p, true)}>Consenti</button></div>
            </div>
          {/each}
          {#if sel.status !== 'exited'}
            <form class="composer" onsubmit={sendMsg}>
              <textarea rows="2" bind:value={draft} placeholder="Scrivi a Claude…" aria-label="Messaggio"
                onkeydown={e => { if (e.key === 'Enter' && !e.shiftKey && matchMedia('(pointer: fine)').matches) { e.preventDefault(); e.currentTarget.form?.requestSubmit() } }}></textarea>
              <button class="primary" aria-label="Invia" disabled={!draft.trim()}><Icon name="send" size={18} /></button>
            </form>
          {/if}
        {:else}
          <div class="empty"><span class="ib big" style="--ib: var(--c-ai)"><Icon name="ai" size={28} stroke={1.8} /></span><span>Scegli una sessione o avviane una nuova. Le richieste di permesso arrivano qui e tra le notifiche.</span></div>
        {/if}
      </section>
    </div>
    {/if}
  {:else}
    <div class="tbar">
      <div class="ttabs" role="group" aria-label="Terminali">
        {#each terms as t (t.id)}
          <button aria-pressed={t.id === activeTerm} onclick={() => (activeTerm = t.id)}>{t.title}{t.exited ? ' (chiuso)' : ''}</button>
        {/each}
      </div>
      <select bind:value={newShell} aria-label="Shell">{#each shells as s}<option value={s.id}>{s.name}</option>{/each}</select>
      <button class="primary" onclick={openTerm} disabled={!newShell}><Icon name="plus" size={18} />Apri</button>
    </div>
    {#if activeTerm}
      {@const t = terms.find(x => x.id === activeTerm)}
      <div class="tarea">
        {#key activeTerm}<Term id={activeTerm} />{/key}
      </div>
      {#if t}<div class="tfoot"><span class="faint small">{t.cwd}{t.exited ? `, terminato (codice ${t.exitCode})` : ''}</span><button class="plain" onclick={() => closeTerm(t)}>Chiudi terminale</button></div>{/if}
    {:else}
      <div class="empty">Apri un terminale: PowerShell, Prompt dei comandi o un agente come Claude Code, Codex o Gemini. Resta attivo anche se chiudi la pagina.</div>
    {/if}
  {/if}
</div>

<style>
  .page-head .seg { margin-left: auto; }
  .err { color: var(--bad); margin-bottom: 12px; }
  .launch { display: grid; gap: 8px; margin-bottom: 8px; }
  .launch h3, .claude-h { margin: 4px 4px 0; font-size: 15px; color: var(--text-2); }
  .claude-h { margin: 14px 4px 8px; }
  .launch p { margin: 0 4px; }
  .chips { display: flex; flex-wrap: wrap; gap: 8px; }
  .chip { display: inline-flex; align-items: center; background: var(--surface); box-shadow: var(--edge); border-radius: 999px; }
  .chip button { gap: 6px; border-radius: 999px; }
  .chip img { border-radius: 4px; }
  .split { display: grid; grid-template-columns: 320px 1fr; gap: 16px; align-items: start; }
  aside { display: grid; gap: 8px; }
  aside h3 { margin: 14px 4px 2px; font-size: 15px; color: var(--text-2); }
  .wide { width: 100%; }
  .row .grow { min-width: 0; }
  .row.cur { background: color-mix(in srgb, var(--accent) 14%, transparent); }
  .line { display: block; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .main { min-width: 0; display: grid; gap: 10px; }
  .mhead { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .mhead .grow { flex: 1; min-width: 0; }
  .back { display: none; }
  .feed { background: var(--surface); box-shadow: var(--edge); border-radius: var(--radius-xl); padding: 14px; display: grid; gap: 10px; align-content: start; height: calc(100dvh - 330px); min-height: 260px; overflow-y: auto; }
  .bubble { white-space: pre-wrap; word-break: break-word; line-height: 1.5; }
  .bubble.me { justify-self: end; background: var(--accent); color: #fff; padding: 8px 12px; border-radius: 16px 16px 4px 16px; max-width: 85%; }
  .tool { font-size: 13px; color: var(--text-2); }
  .tool summary { cursor: pointer; display: flex; gap: 6px; align-items: center; overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
  .tool pre, .perm pre { margin: 6px 0 0; padding: 8px 10px; background: var(--bg); border-radius: 8px; font: 12px/1.45 var(--mono); white-space: pre-wrap; word-break: break-word; max-height: 220px; overflow: auto; }
  .errline { color: var(--bad); }
  .sep { border-top: 0.5px solid var(--sep); padding-top: 6px; }
  .typing { animation: pulse 1.4s ease-in-out infinite; }
  @keyframes pulse { 50% { opacity: 0.4; } }
  .perm { border: 1px solid var(--warn); display: grid; gap: 8px; }
  .composer { display: flex; gap: 8px; align-items: flex-end; }
  .composer textarea { flex: 1; resize: none; }
  .composer button { min-height: 42px; }
  .stack { display: grid; gap: 12px; }
  .stack p { margin: 0; }
  .actions { display: flex; gap: 8px; justify-content: flex-end; }
  textarea { font: inherit; }
  .empty { display: grid; justify-items: center; gap: 14px; text-align: center; color: var(--text-2); padding: 64px 24px; max-width: 420px; margin: 0 auto; }
  .ib.big { width: 60px; height: 60px; border-radius: 18px; }
  .tbar { display: flex; gap: 8px; align-items: center; margin-bottom: 10px; }
  .ttabs { display: flex; gap: 4px; overflow-x: auto; flex: 1; min-width: 0; scrollbar-width: none; }
  .ttabs button { flex: none; min-height: max(34px, var(--tap)); padding: 4px 12px; font-weight: 500; }
  .ttabs button[aria-pressed='true'] { background: var(--surface-3); color: var(--text); }
  .tbar select { width: auto; max-width: 180px; }
  .tarea { height: calc(100dvh - 230px); min-height: 300px; }
  .tfoot { display: flex; justify-content: space-between; align-items: center; margin-top: 6px; gap: 8px; }
  @media (max-width: 900px) {
    .split { grid-template-columns: 1fr; }
    .split.detail aside { display: none; }
    .split:not(.detail) .main { display: none; }
    .back { display: inline-flex; }
    .feed { height: calc(100dvh - 340px); }
  }
  @media (max-width: 600px) {
    .tarea { height: calc(100dvh - 250px); }
    .tbar { flex-wrap: wrap; }
    .ttabs { flex-basis: 100%; order: 3; }
  }
</style>
