<script lang="ts">
  import { onMount, onDestroy } from 'svelte'
  import { get, post, del } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { fmt, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import Jobs, { jobs, loadJobs, openJob, watch, clearJobs } from '../lib/Jobs.svelte'
  import Routines from '../lib/Routines.svelte'
  import { t } from '../lib/i18n'

  type Target = { id: string; title: string; description: string; scope: 'system' | 'user'; preview?: { files: number; bytes: number } | null }
  type Sys = { antivirus: { name: string; active: boolean; upToDate: boolean }[]; defender: boolean; gpus: { name: string; driver: string | null; date: string | null }[] }
  type Action = { id: number; name: string; file: string; args: string }

  type Update = { id: string; title: string; bytes: number; downloaded: boolean; reboot: boolean; severity: string | null }
  type Updates = { checkedAt: number | null; updates: Update[] | null; checking: number | null; rebootPending: boolean }
  let targets = $state<Target[]>([])
  let targetsFailed = $state(false)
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
    const [s0, u0] = await Promise.all([get<Target[]>('/api/tools/cleanup').catch(() => null), get<Target[]>('/api/u/tools/cleanup').catch(() => null)])
    targetsFailed = !s0 && !u0 // shown, not an empty list
    const s = s0 ?? [], u = u0 ?? []
    targets = [...u.map(t => ({ ...t, scope: 'user' as const })), ...s.filter(t => !u.some(x => x.id === t.id)).map(t => ({ ...t, scope: 'system' as const }))]
    for (const t of targets) measure(t)
  })

  async function measure(tg: Target) {
    tg.preview = undefined
    tg.preview = await get(cleanupUrl(tg)).catch(() => null)
  }

  async function clean(tg: Target) {
    const p = tg.preview
    const ok = await confirm(t('Clean {name}?', { name: t(tg.title).toLowerCase() }), p ? t('{files} files ({size}) will be deleted. Files in use are left where they are.', { files: p.files, size: fmt.bytes(p.bytes) }) : t(tg.description), t('Clean'), true)
    if (!ok) return
    const r = await attempt(() => post(cleanupUrl(tg)))
    if (r) { watch(tg.scope, r.id, t('Cleanup: {name}', { name: t(tg.title) })); setTimeout(() => measure(tg), 4000) }
  }

  async function scan(type: 'quick' | 'full') {
    const r = await attempt(() => post('/api/tools/defender', { type }))
    if (r) watch('system', r.id, type === 'full' ? t('Full Microsoft Defender scan') : t('Quick Microsoft Defender scan'))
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
    if (r) { watch('system', r.id, t('Windows Update check')); clearTimeout(wuTimer); wuTimer = setTimeout(loadUpdates, 500) }
  }
  async function installUpdates() {
    const n = wu?.updates?.length ?? 0
    if (!(await confirm(n === 1 ? t('Install 1 update?') : t('Install {n} updates?', { n }), t('Windows downloads and installs them now. Some require a restart, which does not start on its own.'), t('Install')))) return
    const r = await attempt(() => post('/api/tools/updates/install'))
    if (r) watch('system', r.id, t('Installing Windows updates'))
  }
  async function components() {
    if (!(await confirm(t('Clean Windows components?'), t('Removes the replaced versions of installed updates. It takes a few minutes; afterwards, replaced updates cannot be uninstalled.'), t('Clean')))) return
    const r = await attempt(() => post('/api/tools/components'))
    if (r) watch('system', r.id, t('Cleaning up Windows components'))
  }

  async function loadActions() { actions = await get<Action[]>('/api/u/actions').catch(() => []) }
  async function addAction(e: SubmitEvent) {
    e.preventDefault()
    if (await attempt(() => post('/api/u/actions', form), t('Action added')) !== undefined) { form = { name: '', file: '', args: '' }; adding = false; loadActions() }
  }
  async function removeAction(a: Action) {
    if (!(await confirm(t('Remove "{name}"?', { name: a.name }), t("The action is only removed from the list. The program is not touched."), t('Remove'), true))) return
    if (await attempt(() => del('/api/u/actions/' + a.id)) !== undefined) loadActions()
  }
  async function runAction(a: Action) {
    let input: string | undefined
    if (a.args.includes('{input}')) {
      const v = prompt(t('Text for "{name}"', { name: a.name }))
      if (v === null) return
      input = v
    }
    const r = await attempt(() => post(`/api/u/actions/${a.id}/run`, { input }))
    if (r) watch('user', r.id, a.name)
  }

  const reclaim = $derived(targets.reduce((a, t) => a + (t.preview?.bytes ?? 0), 0))
  const launch = (a: { id: string; name: string }) => attempt(() => post('/api/u/apps/launch', { id: a.id }), t('{name} opened on the PC', { name: a.name }))
  const statusLabel: Record<string, [string, string]> = { running: [t('In progress'), 'warn'], done: [t('Completed'), 'ok'], failed: [t('Failed'), 'bad'], stopped: [t('Interrupted'), ''], interrupted: [t('Interrupted'), ''] }
</script>

<div class="page">
  <div class="page-head"><h1>{t('Tools')}</h1></div>

  <h2><span class="ib" style="--ib: var(--c-tools)"><Icon name="refresh" size={15} stroke={2.2} /></span>{t('Routines')}</h2>
  <Routines {targets} {actions} />

  <h2><span class="ib" style="--ib: var(--accent)"><Icon name="download" size={15} stroke={2.2} /></span>{t('Updates')}</h2>
  <div class="group">
    <div class="row">
      <div class="grow">
        <div>Windows Update</div>
        <div class="faint small">
          {#if !wu}{t('Loading…')}
          {:else if wu.checking != null}{t('Searching…')}
          {:else if !wu.updates}{t('Not checked from here yet')}
          {:else if !wu.updates.length}{t('Up to date · checked {when}', { when: fmt.ago(wu.checkedAt!) })}
          {:else}{t('{n} available · {size}', { n: wu.updates.length, size: fmt.bytes(wu.updates.reduce((a, u) => a + u.bytes, 0)) })}{/if}
        </div>
      </div>
      {#if wu?.rebootPending}<span class="badge warn">{t('Restart required')}</span>{/if}
      <button disabled={wu?.checking != null} onclick={checkUpdates}>{t('Check')}</button>
      {#if wu?.updates?.length}<button class="primary" onclick={installUpdates}>{t('Install')}</button>{/if}
    </div>
    {#each wu?.updates ?? [] as u (u.id)}
      <div class="row sub"><span class="grow line small">{u.title}</span>{#if u.severity}<span class="badge warn">{t(u.severity)}</span>{/if}<span class="faint small num">{fmt.bytes(u.bytes)}</span></div>
    {/each}
    <button class="row" onclick={() => navigate('/apps')}><span class="grow">{t('App updates (winget)')}</span><Icon name="chevron" size={16} /></button>
    <div class="row">
      <div class="grow"><div>{t('Windows components')}</div><div class="faint small">{t('Old versions of installed updates')}</div></div>
      <button onclick={components}>{t('Clean')}</button>
    </div>
  </div>

  <div class="hrow">
    <h2><span class="ib" style="--ib: var(--m-disk)"><Icon name="trash" size={15} stroke={2.2} /></span>{t('Cleanup')}</h2>
    {#if reclaim > 0}<span class="muted small num">{t('up to')} <b>{fmt.bytes(reclaim)}</b> {t('recoverable')}</span>{/if}
  </div>
  <!-- one ruled list, sizes aligned on the right: the eye compares them down a column instead of across a grid of cards -->
  <div class="group">
    {#if targetsFailed}<div class="row muted">{t('Cleanup list not available: the PC did not respond.')}</div>{/if}
    {#each targets as tg (tg.scope + tg.id)}
      <div class="row clean">
        <div class="grow">
          <div>{t(tg.title)}</div>
          <div class="muted small">{t(tg.description)}</div>
        </div>
        <div class="amount num">
          <b>{tg.preview === undefined ? t('Calculating…') : !tg.preview ? t('Not available') : tg.preview.files ? fmt.bytes(tg.preview.bytes) : t('Already clean')}</b>
          {#if tg.preview}<span class="faint small">{tg.preview.files === 1 ? t('1 file') : t('{n} files', { n: tg.preview.files })}</span>{/if}
        </div>
        <button class="tinted" disabled={!tg.preview?.files} onclick={() => clean(tg)}>{t('Clean')}</button>
      </div>
    {/each}
  </div>

  <h2><span class="ib" style="--ib: var(--ok)"><Icon name="shield" size={15} stroke={2.2} /></span>{t('Security')}</h2>
  <div class="group">
    {#each sys?.antivirus ?? [] as av}
      <div class="row">
        <Icon name="shield" size={20} />
        <span class="grow">{av.name}</span>
        <span class="badge {av.active ? 'ok' : ''}">{av.active ? t('Active') : t('Not active')}</span>
        {#if !av.upToDate}<span class="badge warn">{t('Needs update')}</span>{/if}
      </div>
    {:else}<div class="row muted">{sys ? t('No antivirus registered in Windows Security.') : t('Loading…')}</div>{/each}
    {#if sys?.defender}
      <div class="row">
        <span class="grow">Microsoft Defender</span>
        <button onclick={() => scan('quick')}>{t('Quick scan')}</button>
        <button onclick={() => scan('full')}>{t('Full')}</button>
      </div>
    {/if}
  </div>
  {#if sys && sys.antivirus.some(a => a.active && !/defender/i.test(a.name))}
    <p class="faint small">{t('Antivirus from other vendors are only detected: start their scans from their own app, also from the remote desktop.')}</p>
  {/if}

  <h2><span class="ib" style="--ib: var(--m-gpu)"><Icon name="cpu" size={15} stroke={2.2} /></span>Scheda video</h2>
  <div class="group">
    {#each sys?.gpus ?? [] as g}
      <div class="row"><div class="grow"><div>{g.name}</div><div class="faint small">{g.date ? t('Driver {version}, from {date}', { version: g.driver ?? '–', date: g.date }) : t('Driver {version}', { version: g.driver ?? '–' })}</div></div></div>
    {/each}
    {#if sys?.gpus.some(g => /nvidia/i.test(g.name))}
      <button class="row" onclick={nvidiaDrivers}><Icon name="download" size={18} /><span class="grow">{t('Open Drivers in NVIDIA App')}</span><Icon name="chevron" size={16} /></button>
    {/if}
    {#each vendorApps as a}
      <button class="row" onclick={() => launch(a)}><Icon name="play" size={18} /><span class="grow">{t('Open {name}', { name: a.name })}</span><Icon name="chevron" size={16} /></button>
    {/each}
  </div>
  {#if nvidia === 'drivers' || nvidia === 'app'}
    <div class="note" role="status">
      <span>{nvidia === 'drivers' ? t('NVIDIA App is open on the PC, on the Drivers page.') : t("NVIDIA App is open on the PC, but it was not possible to go to the Drivers page: open it from the app's menu.")} {t('Download and install from there, from the remote desktop.')}</span>
      <button class="tinted" onclick={() => navigate('/desktop')}>{t('Open remote desktop')}</button>
    </div>
  {:else if nvidia === 'missing'}
    <div class="note" role="status">
      <span>{t('NVIDIA App is not installed on this PC. It is downloaded from the NVIDIA website.')}</span>
      <a class="btn link" href="https://www.nvidia.com/software/nvidia-app/" target="_blank" rel="noopener noreferrer">{t('NVIDIA App website')}</a>
    </div>
  {/if}
  <p class="faint small">{t("Driver updates are installed from the vendor's app: open it and complete the update from the remote desktop.")}</p>

  <h2><span class="ib" style="--ib: var(--c-gear)"><Icon name="terminal" size={15} stroke={2.2} /></span>{t('Custom actions')}</h2>
  <div class="group">
    {#each actions as a (a.id)}
      <div class="row">
        <div class="grow"><div>{a.name}</div><div class="faint small mono line">{a.file} {a.args}</div></div>
        <button class="plain" onclick={() => runAction(a)}>{t('Run')}</button>
        <button class="icon" aria-label={t('Remove {name}', { name: a.name })} onclick={() => removeAction(a)}><Icon name="trash" size={18} /></button>
      </div>
    {/each}
    {#if !adding}<button class="row" onclick={() => (adding = true)}><Icon name="plus" size={18} /><span class="grow">{t("Add an action")}</span></button>{/if}
  </div>
  {#if adding}
    <form class="card stack" onsubmit={addAction}>
      <div><label for="a-name">{t('Name')}</label><input id="a-name" bind:value={form.name} required placeholder={t('Back up projects')} /></div>
      <div><label for="a-file">{t('Program')}</label><input id="a-file" bind:value={form.file} required placeholder={t('robocopy.exe or C:\\path\\script.bat')} /></div>
      <div><label for="a-args">{t('Arguments')}</label><input id="a-args" bind:value={form.args} placeholder={t('"%USERPROFILE%\\Projects" "D:\\Backup" /MIR')} /></div>
      <p class="faint small">{t('Runs as your Windows user. Type {input} in the arguments to enter text each time you run it (for example, for an AI agent CLI).')}</p>
      <div class="actions"><button type="button" onclick={() => (adding = false)}>{t('Cancel')}</button><button class="primary">{t('Add')}</button></div>
    </form>
  {/if}

  <div class="hrow">
    <h2><span class="ib" style="--ib: var(--c-ai)"><Icon name="check" size={15} stroke={2.4} /></span>{t('Tasks')}</h2>
    {#if jobs.list.some(j => j.status !== 'running')}<button class="plain" onclick={() => attempt(clearJobs)}>{t('Clear history')}</button>{/if}
  </div>
  <div class="group">
    {#each jobs.list.slice(0, 30) as j (j.scope + j.id)}
      <button class="row" onclick={() => openJob(j)}>
        <div class="grow"><div class="line">{j.title}</div><div class="faint small">{fmt.time(j.started)}</div></div>
        <span class="badge {statusLabel[j.status]?.[1] ?? ''}">{statusLabel[j.status]?.[0] ?? j.status}</span>
      </button>
    {:else}<div class="row muted">{t('No recent tasks.')}</div>{/each}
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
