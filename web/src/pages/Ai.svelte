<script lang="ts">
  import { fades, seg } from '../lib/motion'
  import { onMount, tick } from 'svelte'
  import { fresh, get, post, del } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { on, navigate, fmt, inner } from '../lib/state.svelte'
  import { openMenu } from '../lib/popup.svelte'
  import Failed from '../lib/Failed.svelte'
  import Icon from '../lib/Icon.svelte'
  import Panel from '../lib/Panel.svelte'
  import { hold, swipe } from '../lib/touch'
  import Term from '../lib/Term.svelte'
  import { t, dec } from '../lib/i18n'

  type Summary = { id: string; cwd: string; profile: string; title: string; started: number; status: string; sessionId: string | null; model: string | null; cost: number; pending: number }
  type Ev = { k: string; ts: number; text?: string; name?: string; input?: string; id?: string; error?: boolean; requestId?: string; tool?: string; description?: string; allow?: boolean; auto?: boolean; cost?: number; ms?: number; subtype?: string; code?: number }
  type Project = { id: number; name: string; dir: string; profile: string }
  type Past = { sessionId: string; cwd: string; profile: string; title: string; started: number }
  type Launchers = { clis: { id: string; name: string; custom: boolean }[]; apps: { id: string; name: string }[] }
  type TermInfo = { id: number; title: string; cwd: string; started: number; exited: number | null; exitCode: number | null; mine: boolean }

  let tab = $state<'agents' | 'term'>((sessionStorage.getItem('ai.tab') as any) ?? 'agents')
  $effect(() => sessionStorage.setItem('ai.tab', tab))

  // ---- any agent: CLIs open in a terminal, windowed apps start on the PC and are used from the remote desktop
  let launchers = $state<Launchers>({ clis: [], apps: [] })
  let asked = $state(false) // the PC has answered: only then an empty list is empty
  let addingAgent = $state(false)
  let aform = $state({ name: '', command: '' })
  async function loadLaunchers() { const r = await get<Launchers>('/api/u/agents/launchers').catch(() => null); if (r) { launchers = r; asked = true } }
  async function runCli(id: string) {
    const r = await attempt(() => post('/api/u/term', { shell: id, cols: 100, rows: 30 }))
    if (r) { tab = 'term'; await loadTerms(); activeTerm = r.id }
  }
  async function runApp(a: { id: string; name: string }) {
    if (await attempt(() => post('/api/u/apps/launch', { id: a.id }), t('{name} started on the PC', { name: a.name })) !== undefined) navigate('/desktop')
  }
  async function addAgent(e: SubmitEvent) {
    e.preventDefault()
    if (await attempt(() => post('/api/u/agents/custom', aform), t('Agent added')) !== undefined) { addingAgent = false; aform = { name: '', command: '' }; loadLaunchers() }
  }
  async function removeAgent(c: { id: string; name: string }) {
    if (!(await confirm(t('Remove {name}?', { name: c.name }), t("It is only removed from the list: the program stays installed."), t('Remove'), true))) return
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

  $effect(() => {
    inner.path = '/ai'; inner.close = current && tab === 'agents' ? () => (current = null) : null
    return () => (inner.close = null)
  })
  const sel = $derived(sessions.find(s => s.id === current) ?? null)
  const pending = $derived.by(() => {
    const done = new Set(events.filter(e => e.k === 'decision').map(e => e.requestId))
    return sel?.status === 'exited' ? [] : events.filter(e => e.k === 'permission' && !done.has(e.requestId))
  })

  async function loadAgents() {
    try {
      const r = await fresh('agent', () => get('/api/u/agents'), d => d.summary)
      available = r.claude; sessions = r.sessions; history = r.history; projects = r.projects; error = null
    } catch (e: any) { error = e.message }
  }
  /** The PC's list, then what it said while the list was on its way: there may be a question that waits for an answer. */
  function fill(list: Ev[], from: number) {
    const had = new Set(list.map(e => JSON.stringify(e)))
    events = [...list, ...events.slice(from).filter(e => !had.has(JSON.stringify(e)))]
  }
  async function openSession(id: string) {
    current = id; composing = false; events = [] // never show (and answer) the previous session's events under this one
    const r = await attempt(() => get(`/api/u/agents/${id}`)) // not an empty session: the PC did not answer
    if (r && current === id) { fill(r.events, 0); scroll(true) }
  }
  async function scroll(force = false) {
    await tick()
    if (feed && (force || feed.scrollHeight - feed.scrollTop - feed.clientHeight < 160)) feed.scrollTop = feed.scrollHeight
  }

  let closedIds = new Set<string>()
  let busyStart = $state(false)
  let busySend = $state(false)

  onMount(() => {
    loadAgents()
    loadLaunchers()
    const off = on('agent', (d: { id: string; ev?: Ev; summary?: Summary }) => {
      if (d.summary) {
        const i = sessions.findIndex(s => s.id === d.id)
        if (i >= 0) sessions[i] = d.summary
        else if (!closedIds.has(d.id) && d.summary.status !== 'exited') sessions = [d.summary, ...sessions]
      }
      if (d.ev && d.id === current) { events = [...events, d.ev]; scroll() }
    })
    const offT = on('term', () => loadTerms())
    // pushes missed while the socket was down: a permission request among them would otherwise never show up here
    const offR = on('reconnect', async () => {
      if (tab === 'term') loadTerms()
      await loadAgents()
      const id = sel?.status === 'exited' ? null : current // ended: reading it again asks for the password, not something to do unasked
      const from = events.length
      const r = id ? await get(`/api/u/agents/${id}`).catch(() => null) : null
      if (r && current === id) { fill(r.events, from); scroll() }
    })
    return () => { off(); offT(); offR() }
  })

  async function begin(e: SubmitEvent) {
    e.preventDefault()
    if (busyStart) return
    busyStart = true
    try {
      const body: any = { prompt: start.prompt, model: start.model || undefined, resume: start.resume || undefined }
      if (start.project) body.projectId = Number(start.project); else body.cwd = start.cwd || undefined
      const r = await attempt(() => post('/api/u/agents', body))
      if (r) { start.prompt = ''; start.resume = ''; await loadAgents(); openSession(r.id) }
    } finally { busyStart = false }
  }
  function resume(p: Past) {
    const proj = projects.find(x => x.dir.toLowerCase() === p.cwd.toLowerCase())
    start = { ...start, project: proj ? String(proj.id) : '', cwd: proj ? '' : p.cwd, resume: p.sessionId, prompt: '' }
    composing = true
  }
  async function sendMsg(e: SubmitEvent) {
    e.preventDefault()
    if (busySend || !draft.trim() || !sel) return
    busySend = true
    const text = draft
    draft = ''
    try {
      if (await attempt(() => post(`/api/u/agents/${sel.id}/message`, { text })) === undefined) draft = draft ? `${text}\n${draft}` : text // the next one may have been started meanwhile
    } finally { busySend = false }
  }
  const answer = (ev: Ev, allow: boolean) => attempt(() => post(`/api/u/agents/${current}/permission`, { requestId: ev.requestId, allow }))
  const stop = () => sel && attempt(() => post(`/api/u/agents/${sel.id}/stop`), t('Interrupt sent'))
  async function closeSession() {
    if (!sel) return
    const id = sel.id // sel follows current, which is cleared below
    if (sel.status !== 'exited' && !(await confirm(t('Close session?'), t('Claude stops. You can resume it from the history.'), t('Close'), true))) return
    if (await attempt(() => del(`/api/u/agents/${id}`)) === undefined) return
    closedIds.add(id)
    current = null; setTimeout(loadAgents, 3500); sessions = sessions.filter(s => s.id !== id)
  }
  async function addProject(e: SubmitEvent) {
    e.preventDefault()
    if (await attempt(() => post('/api/u/agents/projects', pform), t('Project added')) !== undefined) { addingProject = false; pform = { name: '', dir: '', profile: 'read' }; loadAgents() }
  }
  async function removeProject(p: Project) {
    if (!(await confirm(t('Remove {name}?', { name: p.name }), t("It is only removed from the list: the folder is not touched."), t('Remove'), true))) return
    if (await attempt(() => del(`/api/u/agents/projects/${p.id}`)) !== undefined) loadAgents()
  }

  const statusLabel: Record<string, [string, string]> = { starting: [t('Starting'), ''], working: [t('Working'), 'warn'], waiting: [t('Waiting for you'), 'bad'], idle: [t('Ready'), 'ok'], exited: [t('Closed'), ''] }
  const profileLabel: Record<string, string> = { ask: t('Always asks'), read: t('Reads without asking'), edit: t('Reads and edits without asking'), full: t('Does everything without asking') }
  const short = (dir: string) => dir.split('\\').filter(Boolean).slice(-2).join('\\')
  function pretty(json?: string) { try { const o = JSON.parse(json ?? ''); return o.command ?? o.file_path ?? o.pattern ?? o.url ?? JSON.stringify(o, null, 1) } catch { return json ?? '' } }

  /** In a line: of a file its end, which says which one it is; of anything else the beginning. */
  function brief(json?: string) { try { const f = JSON.parse(json ?? '').file_path; if (f) return (f.split('\\').length > 3 ? '…\\' : '') + short(f) } catch {} return pretty(json).slice(0, 90) }

  // ---- terminals
  let shells = $state<{ id: string; name: string }[]>([])
  let terms = $state<TermInfo[]>([])
  let activeTerm = $state<number | null>(null)
  async function loadTerms() {
    const r = await get('/api/u/term').catch(() => null)
    if (!r) return
    shells = r.shells; terms = r.sessions
    if (activeTerm && !terms.some(t => t.id === activeTerm)) activeTerm = null
    if (!activeTerm && terms.length) activeTerm = terms[terms.length - 1].id
  }
  $effect(() => { if (tab === 'term') loadTerms() })
  async function openTerm(shell: string) {
    const r = await attempt(() => post('/api/u/term', { shell, cols: 100, rows: 30 }))
    if (r) { await loadTerms(); activeTerm = r.id }
  }
  // another session's terminal (another device, or before this sign-in): the password again, then this session owns it
  async function claimTerm(tm: TermInfo) {
    if (await attempt(() => post(`/api/u/term/${tm.id}/claim`))) await loadTerms()
  }
  async function closeTerm(tm: TermInfo) {
    if (!tm.exited && !(await confirm(t('Close terminal?'), t('The running program is terminated. The output stays in the Tools history.'), t('Close'), true))) return
    if (await attempt(() => del(`/api/u/term/${tm.id}`)) === undefined) return
    activeTerm = null; loadTerms()
  }
</script>

<div class="page ai">
  <div class="page-head">
    <h1>{t('AI agents')}</h1>
    <div class="seg" use:seg role="group" aria-label={t('Mode')}>
      <button aria-pressed={tab === 'agents'} onclick={() => (tab = 'agents')}>{t('Agents')}</button>
      <button aria-pressed={tab === 'term'} onclick={() => (tab = 'term')}>{t('Terminal')}</button>
    </div>
  </div>

  {#if tab === 'agents'}
    {#if error}<Failed text={error} onretry={loadAgents} />{/if}
    <section class="launch" aria-labelledby="launch-h">
      <h3 id="launch-h">{t('Start an agent')}</h3>
      <div class="keys">
        {#each launchers.clis as c (c.id)}
          <div class="key" use:hold={at => openMenu(at, [{ label: t('Start'), icon: 'terminal', run: () => runCli(c.id) }, c.custom && { label: t('Remove'), icon: 'trash', danger: true, run: () => removeAgent(c) }], c.name)}>
            <button onclick={() => runCli(c.id)}><span class="pic"><Icon name="terminal" size={27} stroke={1.8} /></span><span class="label">{c.name}</span></button>
          </div>
        {/each}
        {#each launchers.apps as a (a.id)}
          <div class="key"><button onclick={() => runApp(a)}><span class="pic"><img src={appIcon(a.id)} alt="" width="38" height="38" onerror={e => ((e.currentTarget as HTMLImageElement).style.display = 'none')} /></span><span class="label">{a.name}</span></button></div>
        {/each}
        <div class="key"><button onclick={() => (addingAgent = true)}><span class="pic add"><Icon name="plus" size={27} stroke={2} /></span><span class="label">{t('Add')}</span></button></div>
      </div>
      <p class="faint small">{t('Agents without a window open in the Terminal; the others start on the PC and you use them from the remote desktop.')}{#if launchers.clis.some(c => c.custom)}{' ' + t('To remove one you added, press and hold it.')}{/if}{#if asked && launchers.clis.length + launchers.apps.length === 0}{' ' + t('No agents found: add one with its command.')}{/if}</p>
    </section>

    <h3 class="claude-h">{t('Claude Code sessions')}</h3>
    {#if available === false}<div class="card muted">{t('Claude Code is not installed: sessions with permissions and costs are for Claude only. Start the other agents above.')}</div>{/if}
    {#if available}
    <div class="split" class:detail={!!current}>
      <aside>
        <button class="primary wide" onclick={() => { composing = true; start.resume = '' }} disabled={!available}><Icon name="plus" size={18} />{t('New session')}</button>
        {#if sessions.length}
          <h3>{t('Sessions')}</h3>
          <div class="group">
            {#each sessions as s (s.id)}
              <button class="row" class:cur={s.id === current} aria-current={s.id === current ? 'true' : undefined} onclick={() => openSession(s.id)}>
                <div class="grow"><div class="line">{s.title}</div><div class="faint small">{short(s.cwd)}</div></div>
                <span class="badge {statusLabel[s.status]?.[1]}">{statusLabel[s.status]?.[0] ?? s.status}</span>
              </button>
            {/each}
          </div>
        {/if}
        <h3>{t('Projects')}</h3>
        <div class="group">
          {#each projects as p (p.id)}
            <div class="row" use:swipe={() => [{ label: t('Remove'), icon: 'trash', color: 'var(--bad)', run: () => removeProject(p) }]}>
              <span class="ib" style="--ib: var(--c-files)"><Icon name="folder" size={17} stroke={2} /></span>
              <div class="grow"><div class="line">{p.name}</div><div class="faint small line">{p.dir}, {profileLabel[p.profile]}</div></div>
              <button class="icon" aria-label={t('Remove {name}', { name: p.name })} onclick={() => removeProject(p)}><Icon name="trash" size={18} /></button>
            </div>
          {/each}
          <button class="row" onclick={() => (addingProject = true)}><span class="ib"><Icon name="plus" size={17} stroke={2.2} /></span><span class="grow">{t('Add a project')}</span></button>
        </div>
        {#if history.length}
          <h3>{t('History')}</h3>
          <div class="group">
            {#each history.slice(0, 10) as h (h.sessionId)}
              <button class="row" onclick={() => resume(h)}>
                <div class="grow"><div class="line">{h.title}</div><div class="faint small">{fmt.time(h.started)} · {short(h.cwd)}</div></div>
                <span class="go small">{t('Resume')}</span>
              </button>
            {/each}
          </div>
        {/if}
      </aside>

      <section class="main">
        {#if sel}
          <div class="mhead">
            <button class="icon back" aria-label={t('Back')} onclick={() => (current = null)}><Icon name="back" size={20} /></button>
            <div class="grow"><b class="two">{sel.title}</b><div class="faint small">{short(sel.cwd)}</div><div class="faint small">{[sel.cost ? `${dec(sel.cost, 3)} $` : '', sel.model, profileLabel[sel.profile]].filter(Boolean).join(' · ')}</div></div>
            {#if sel.status === 'working' || sel.status === 'waiting'}<button class="danger" onclick={stop}><Icon name="stop" size={18} />{t('Stop')}</button>{/if}
            <button class="icon" aria-label={t('Close session')} onclick={closeSession}><Icon name="close" size={20} /></button>
          </div>
          <div class="feed" bind:this={feed}>
            {#each events as e, i (i)}
              {#if e.k === 'user'}<div class="bubble me">{e.text}</div>
              {:else if e.k === 'text'}<div class="bubble">{e.text}</div>
              {:else if e.k === 'tool'}<details class="tool"><summary><Icon name="terminal" size={14} /> {e.name} <span class="faint line">{brief(e.input)}</span></summary><pre>{e.input}</pre></details>
              {:else if e.k === 'toolResult' && e.error}<div class="faint small errline">{t('Tool error: {text}', { text: e.text?.slice(0, 300) ?? '' })}</div>
              {:else if e.k === 'decision' && !e.auto}<div class="faint small">{e.allow ? t('Allowed: {tool}', { tool: e.tool ?? '' }) : t('Denied: {tool}', { tool: e.tool ?? '' })}</div>
              {:else if e.k === 'result'}<div class="faint small sep">{e.error || e.subtype !== 'success' ? t('Stopped') : t('Done')}{e.ms ? t(' in {s} s', { s: Math.round(e.ms / 1000) }) : ''}{e.cost ? t(', {cost} $', { cost: dec(e.cost, 3) }) : ''}</div>
              {:else if e.k === 'stderr' || e.k === 'raw'}<div class="faint small mono">{e.text}</div>
              {:else if e.k === 'exit'}<div class="faint small sep">{t('Session closed')}</div>{/if}
            {/each}
            {#if sel.status === 'working'}<div class="faint small typing">{t('Claude is working…')}</div>{/if}
          </div>
          <!-- announced: the state of the session, not every streamed line of the feed -->
          <div class="sr" role="status">{statusLabel[sel.status]?.[0] ?? ''}</div>
          {#if pending.length}<div class="asks">
          {#each pending as p (p.requestId)}
            <div class="card perm" role="alertdialog" aria-label={t('Permission request')}>
              <div><b>{t('Claude wants to use {tool}', { tool: p.tool ?? '' })}</b>{#if p.description}<div class="muted small">{p.description}</div>{/if}</div>
              <pre>{pretty(p.input)}</pre>
              <div class="actions"><button onclick={() => answer(p, false)}>{t('Deny')}</button><button class="primary" onclick={() => answer(p, true)}>{t('Allow')}</button></div>
            </div>
          {/each}
          </div>{/if}
          {#if sel.status !== 'exited'}
            <form class="composer" onsubmit={sendMsg}>
              <textarea rows="2" bind:value={draft} placeholder={t('Write to Claude…')} aria-label={t('Message')}
                onkeydown={e => { if (e.key === 'Enter' && !e.shiftKey && matchMedia('(pointer: fine)').matches) { e.preventDefault(); e.currentTarget.form?.requestSubmit() } }}></textarea>
              <button class="primary" aria-label={t('Send')} disabled={busySend || !draft.trim()}><Icon name="send" size={18} /></button>
            </form>
          {/if}
        {:else}
          <div class="empty"><span class="ib big" style="--ib: var(--c-ai)"><Icon name="ai" size={28} stroke={1.8} /></span><span>{t('Choose a session or start a new one. Permission requests arrive here and in notifications.')}</span></div>
        {/if}
      </section>
    </div>
    {/if}
  {:else}
    <div class="tbar">
      <div class="ttabs" use:fades role="group" aria-label={t('Terminals')}>
        {#each terms as tm (tm.id)}
          <button aria-pressed={tm.id === activeTerm} onclick={() => (activeTerm = tm.id)}>{tm.title}{#if tm.exited}{' ' + t('(closed)')}{/if}</button>
        {/each}
      </div>
      <button class="icon round" aria-label={t('Open a terminal')} aria-haspopup="menu" disabled={!shells.length} onclick={e => openMenu(e, shells.map(s => ({ label: s.name, icon: 'terminal', run: () => openTerm(s.id) })), t('Open a terminal'))}><Icon name="plus" size={20} stroke={2.2} /></button>
    </div>
    {#if activeTerm}
      {@const tm = terms.find(x => x.id === activeTerm)}
      {#if tm}<div class="thead"><span class="faint small line">{tm.cwd}{tm.exited ? t(', ended (code {code})', { code: tm.exitCode ?? '' }) : ''}</span><button class="plain" onclick={() => closeTerm(tm)}>{t('Close terminal')}</button></div>{/if}
      <div class="tarea">
        {#if tm && !tm.mine}
          <div class="empty"><p>{t('This terminal was opened by another session. Enter the password to use it here.')}</p><button class="primary" onclick={() => claimTerm(tm)}>{t('Use here')}</button></div>
        {:else}
          {#key activeTerm}<Term id={activeTerm} onexit={() => loadTerms()} />{/key}
        {/if}
      </div>
    {:else}
      <div class="empty">{t('Open a terminal: PowerShell, Command Prompt or an agent such as Claude Code, Codex or Gemini. It keeps running if you close the page; signing out closes it.')}</div>
    {/if}
  {/if}
</div>

{#if addingAgent}
  <Panel title={t('Custom agent')} done={t('Cancel')} onClose={() => (addingAgent = false)}>
    <form class="stack" onsubmit={addAgent}>
          <div><label for="a-name">{t('Name')}</label><input id="a-name" bind:value={aform.name} required maxlength="40" /></div>
          <div><label for="a-cmd">{t('Command')}</label><input id="a-cmd" bind:value={aform.command} required maxlength="300" placeholder="ollama run llama3" /></div>
          <p class="faint small">{t('Starts in the Terminal, in the user folder, as if you typed it in Command Prompt.')}</p>
      <button class="primary wide">{t('Add')}</button>
    </form>
  </Panel>
{/if}
{#if addingProject}
  <Panel title={t('Add a project')} done={t('Cancel')} onClose={() => (addingProject = false)}>
    <form class="stack" onsubmit={addProject}>
            <div><label for="p-name">{t('Name')}</label><input id="p-name" bind:value={pform.name} required /></div>
            <div><label for="p-dir">{t('Folder')}</label><input id="p-dir" bind:value={pform.dir} required placeholder={t('C:\\Users\\…\\project')} /></div>
            <div><label for="p-prof">{t('What it can do without asking')}</label>
              <select id="p-prof" bind:value={pform.profile}>
                <option value="ask">{t('None: asks every time')}</option>
                <option value="read">{t('Read files and search the web')}</option>
                <option value="edit">{t("Read and edit the project's files")}</option>
                <option value="full">{t('Everything, including running commands (not recommended)')}</option>
              </select>
            </div>
            <p class="faint small">{pform.profile === 'full' ? t('Claude can run any command on the PC without asking: choose this profile only for folders you have a backup of.') : t('Terminal commands and everything else always ask for permission from the phone.')}</p>
      <button class="primary wide">{t('Add')}</button>
    </form>
  </Panel>
{/if}
{#if composing}
  <Panel title={start.resume ? t('Resume session') : t('New session')} done={t('Cancel')} onClose={() => (composing = false)}>
    <form class="stack" onsubmit={begin}>
            <div><label for="s-proj">{t('Project')}</label>
              <select id="s-proj" bind:value={start.project}>
                <option value="">{t('None: choose the folder, every action asks for permission')}</option>
                {#each projects as p}<option value={String(p.id)}>{p.name} ({profileLabel[p.profile]})</option>{/each}
              </select>
            </div>
            {#if !start.project}<div><label for="s-cwd">{t('Working folder')}</label><input id="s-cwd" bind:value={start.cwd} placeholder={t('User folder if empty')} /></div>{/if}
            <div><label for="s-prompt">{t('Request')}</label><textarea id="s-prompt" rows="5" bind:value={start.prompt} required placeholder={start.resume ? t('Continue where you left off…') : t('What should Claude do?')}></textarea></div>
            <div><label for="s-model">{t('Model')}</label>
              <select id="s-model" bind:value={start.model}><option value="">{t('Default')}</option><option value="opus">Opus</option><option value="sonnet">Sonnet</option><option value="haiku">{t('Haiku (cheap)')}</option></select>
            </div>
      <button class="primary wide" disabled={busyStart || !start.prompt.trim()}>{t('Start')}</button>
    </form>
  </Panel>
{/if}

<style>
  .page-head { flex-wrap: wrap; column-gap: 0; } /* on a very narrow screen the switch goes under the title, not over it */
  .page-head h1 { flex-basis: auto; flex-shrink: 0; }
  .page-head .seg { margin-left: auto; }
  @media (max-width: 380px) { .page-head { row-gap: 10px; } .page-head h1 { line-height: 44px; } .page-head .seg { width: calc(100% + 52px); max-width: none; margin-left: -52px; } .page-head .seg button { flex: 1; } }
  .launch { display: grid; gap: 8px; margin-bottom: 8px; }
  .launch h3, .claude-h { margin: 4px 4px 0; font-size: var(--fs-sub); color: var(--text-2); }
  .claude-h { margin: 26px 4px 10px; }
  .launch p { margin: 0 4px; }
  /* the agents as the apps of a phone */
  .keys { display: grid; grid-template-columns: repeat(auto-fill, minmax(84px, 1fr)); gap: 10px 4px; }
  .key { position: relative; min-width: 0; }
  .key > button:first-child { flex-direction: column; gap: 7px; width: 100%; padding: 8px 4px; background: none; box-shadow: none; font-size: 12px; font-weight: 500; }
  .key .label { display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; max-width: 100%; line-height: 1.25; }
  .pic { display: grid; place-items: center; width: 62px; height: 62px; border-radius: 17px; color: var(--c-ai); background: var(--gloss), var(--surface-2); box-shadow: var(--key-edge); }
  .pic.add { color: var(--text-2); }
  .go { color: var(--accent-text); font-weight: 560; }
  .split { display: grid; grid-template-columns: 320px 1fr; gap: 16px; align-items: start; }
  aside { display: grid; gap: 8px; }
  aside h3 { margin: 18px 4px 2px; font-size: var(--fs-sub); color: var(--text-2); }
  .wide { width: 100%; }
  .row .grow { min-width: 0; }
  .row.cur { background: color-mix(in srgb, var(--accent) 14%, transparent); }
  .line { display: block; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .main { min-width: 0; display: grid; gap: 10px; }
  .mhead { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .mhead .grow { flex: 1; min-width: 0; }
  .two { display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; overflow-wrap: anywhere; }
  .back { display: none; }
  .feed { background: var(--surface); box-shadow: var(--edge); border-radius: var(--radius-xl); padding: 14px; display: grid; grid-template-columns: minmax(0, 1fr); gap: 10px; align-content: start; height: calc(100dvh - 330px); min-height: 260px; overflow-y: auto; }
  .bubble { white-space: pre-wrap; word-break: break-word; line-height: 1.5; }
  .bubble.me { justify-self: end; background: var(--accent); color: #fff; padding: 9px 14px; border-radius: 20px 20px 6px 20px; max-width: 85%; }
  .tool { font-size: 13px; color: var(--text-2); }
  .tool summary { cursor: pointer; display: flex; gap: 6px; align-items: center; overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
  .tool pre, .perm pre { margin: 6px 0 0; padding: 8px 10px; background: var(--bg); border-radius: 8px; font: 12px/1.45 var(--mono); white-space: pre-wrap; word-break: break-word; max-height: 220px; overflow: auto; }
  .errline { color: var(--bad); }
  .sep { border-top: 0.5px solid var(--sep); padding-top: 6px; }
  .typing { animation: pulse 1.4s ease-in-out infinite; }
  @keyframes pulse { 50% { opacity: 0.4; } }
  .perm { border: 1px solid var(--warn); display: grid; gap: 8px; background: var(--surface-solid); }
  .perm pre { max-height: min(220px, 24vh); }
  /* what waits for an answer is always in sight, above the bar at the bottom */
  .asks { position: sticky; bottom: calc(16px + var(--safe-b)); z-index: 5; display: grid; gap: 10px; }
  @media (max-width: 600px) and (min-height: 501px) { .asks { bottom: calc(92px + var(--safe-b)); } }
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
  .tarea { height: calc(100dvh - 236px); min-height: 180px; }
  .thead button { white-space: nowrap; }
  .thead { display: flex; justify-content: space-between; align-items: center; margin-bottom: 6px; gap: 8px; }
  @media (max-width: 900px) {
    .split { grid-template-columns: 1fr; }
    .split.detail aside, .ai:has(.split.detail) :is(.launch, .claude-h) { display: none; } /* a session is the whole page */
    .split:not(.detail) .main { display: none; }
    .back { display: inline-flex; }
    .split.detail .main { animation: in 420ms var(--ease-out); }
    @keyframes in { from { opacity: 0; transform: translateX(60px); } }
    .feed { height: calc(100dvh - 340px); }
  }
  @media (max-width: 600px) {
    .back { display: none; } /* the one of every page closes the session (inner) */
    .tarea { height: calc(100dvh - 290px - var(--safe-t) - var(--safe-b)); }
  }
  @media (max-height: 500px) { .back { display: none; } .tarea { height: calc(100dvh - 206px); } }
</style>
