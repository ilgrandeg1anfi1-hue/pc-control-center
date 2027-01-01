<script lang="ts">
  import { onMount, onDestroy } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { fmt, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { jobs, loadJobs, openJob, watch, clearJobs } from '../lib/Jobs.svelte'
  import Routines from '../lib/Routines.svelte'
  import CustomActions, { type CustomAction } from '../lib/CustomActions.svelte'
  import { t, tc } from '../lib/i18n'
  import { peekCache } from '../lib/cache'

  type Target = { id: string; title: string; description: string; scope: 'system' | 'user'; preview?: { files: number; bytes: number } | null }
  type Sys = { antivirus: { name: string; active: boolean; upToDate: boolean }[]; defender: boolean; gpus: { name: string; driver: string | null; date: string | null }[] }

  type Update = { id: string; title: string; bytes: number; downloaded: boolean; reboot: boolean; severity: string | null }
  type Updates = { checkedAt: number | null; updates: Update[] | null; checking: number | null; installing: number | null; rebootPending: boolean }
  let targets = $state<Target[]>([]), listed = $state(false)
  let targetsFailed = $state(false)
  // undefined: not asked yet; null: the PC did not answer
  let wu = $state<Updates | null>()
  let sys = $state<Sys | null>()
  let vendorApps = $state<{ id: string; name: string }[]>([])
  let nvidia = $state<'' | 'missing' | 'drivers' | 'app'>('')
  // opens NVIDIA App on its Drivers page; downloading and installing stays the user's choice, in NVIDIA's app
  async function nvidiaDrivers() {
    const r = await attempt(() => post<{ installed: boolean; opened: 'drivers' | 'app' | null }>('/api/u/tools/nvidia-drivers'))
    if (r) nvidia = !r.installed ? 'missing' : r.opened ?? 'missing'
  }
  let actions = $state<CustomAction[]>(peekCache('/api/u/actions') ?? [])

  const cleanupUrl = (t: Target) => (t.scope === 'system' ? '/api/tools/cleanup/' : '/api/u/tools/cleanup/') + t.id

  onMount(async () => {
    loadJobs()
    get<Sys>('/api/tools').then(s => (sys = s), () => (sys = null))
    loadUpdates()
    get('/api/u/tools').then(u => (vendorApps = u.vendorApps)).catch(() => {})
    loadActions()
    const [s0, u0] = await Promise.all([get<Target[]>('/api/tools/cleanup').catch(() => null), get<Target[]>('/api/u/tools/cleanup').catch(() => null)])
    targetsFailed = !s0 && !u0 // shown, not an empty list
    const s = s0 ?? [], u = u0 ?? []
    targets = [...u.map(t => ({ ...t, scope: 'user' as const })), ...s.filter(t => !u.some(x => x.id === t.id)).map(t => ({ ...t, scope: 'system' as const }))]
    listed = true
    for (const t of targets) measure(t)
  })

  async function measure(tg: Target) {
    tg.preview = undefined
    tg.preview = await get(cleanupUrl(tg)).catch(() => null)
  }

  async function clean(tg: Target) {
    const p = tg.preview, ask = tc('clean', tg.title) // a language with articles has the whole question of its own
    const ok = await confirm(ask !== t(tg.title) ? ask : t('Clean {name}?', { name: ask }), t(tg.description) + (p ? '. ' + t('{files} files ({size}) will be deleted. Files in use are left where they are.', { files: p.files, size: fmt.bytes(p.bytes) }) : ''), t('Clean'), true)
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
    wu = await get<Updates>('/api/tools/updates').catch(() => wu ?? null) // off the network for a moment: go on following them
    clearTimeout(wuTimer)
    if ((wu?.checking ?? wu?.installing) != null && !gone) wuTimer = setTimeout(loadUpdates, 3000) // both run for a while: follow them
  }
  async function checkUpdates() {
    const r = await attempt(() => post('/api/tools/updates/check'))
    if (r) { watch('system', r.id, t('Windows Update check')); clearTimeout(wuTimer); wuTimer = setTimeout(loadUpdates, 500) }
  }
  async function installUpdates() {
    const n = wu?.updates?.length ?? 0
    if (!(await confirm(n === 1 ? t('Install 1 update?') : t('Install {n} updates?', { n }), t('Windows downloads and installs them now. Some require a restart, which does not start on its own.'), t('Install')))) return
    const r = await attempt(() => post('/api/tools/updates/install'))
    if (r) { watch('system', r.id, t('Installing Windows updates')); clearTimeout(wuTimer); wuTimer = setTimeout(loadUpdates, 500) }
  }
  async function components() {
    if (!(await confirm(t('Clean Windows components?'), t('Removes the replaced versions of installed updates. It takes a few minutes; afterwards, replaced updates cannot be uninstalled.'), t('Clean')))) return
    const r = await attempt(() => post('/api/tools/components'))
    if (r) watch('system', r.id, t('Cleaning up Windows components'))
  }

  async function loadActions() { actions = await get<CustomAction[]>('/api/u/actions').catch(() => []) }

  const reclaim = $derived(targets.reduce((a, t) => a + (t.preview?.bytes ?? 0), 0))
  const launch = (a: { id: string; name: string }) => attempt(() => post('/api/u/apps/launch', { id: a.id }), t('{name} opened on the PC', { name: a.name }))
  const statusLabel: Record<string, [string, string]> = { running: [t('In progress'), 'warn'], done: [t('Completed'), 'ok'], failed: [t('Failed'), 'bad'], stopped: [t('Interrupted'), ''], interrupted: [t('Interrupted'), ''] }
</script>

{#snippet scans()}
  <button onclick={() => scan('quick')}>{t('Quick scan')}</button>
  <button onclick={() => scan('full')}>{t('Full scan')}</button>
{/snippet}

<div class="page">
  <div class="page-head"><h1>{t('Tools')}</h1></div>

  <h2><span class="ib" style="--ib: var(--c-tools)"><Icon name="refresh" size={15} stroke={2.2} /></span>{t('Routines')}</h2>
  <Routines {targets} {actions} />

  <h2><span class="ib" style="--ib: var(--accent)"><Icon name="download" size={15} stroke={2.2} /></span>{t('Updates')}</h2>
  <div class="group">
    <div class="row" class:under={wu?.updates?.length}>
      <div class="grow">
        <div>Windows Update</div>
        <div class="faint small">
          {#if !wu}{wu === null ? t('Not available') : t('Loading…')}
          {:else if wu.checking != null}{t('Searching…')}
          {:else if !wu.updates}{t('Not checked from here yet')}
          {:else if !wu.updates.length}{t('Up to date · checked {when}', { when: fmt.ago(wu.checkedAt!) })}
          {:else}{t('{n} available · {size}', { n: wu.updates.length, size: fmt.bytes(wu.updates.reduce((a, u) => a + u.bytes, 0)) })}{/if}
        </div>
        {#if wu?.rebootPending}<div class="tags"><span class="badge warn">{t('Restart required')}</span></div>{/if}
      </div>
      <button disabled={wu?.checking != null} onclick={checkUpdates}>{t('Check')}</button>
      {#if wu?.updates?.length}<button class="primary" disabled={wu.installing != null} onclick={installUpdates}>{t('Install')}</button>{/if}
    </div>
    {#each wu?.updates ?? [] as u}
      <div class="row sub"><span class="grow two small">{u.title}</span>{#if u.severity}<span class="badge warn">{t(u.severity)}</span>{/if}<span class="faint small num">{fmt.bytes(u.bytes)}</span></div>
    {/each}
    <button class="row" onclick={() => { sessionStorage.setItem('apps.tab', 'updates'); navigate('/apps') }}><span class="grow">{t('App updates')}</span><Icon name="chevron" size={16} /></button>
    <div class="row">
      <div class="grow"><div>{t('Windows components')}</div><div class="faint small">{t('Old versions of installed updates')}</div></div>
      <button class="tinted" onclick={components}>{t('Clean')}</button>
    </div>
  </div>

  <div class="hrow">
    <h2><span class="ib" style="--ib: var(--m-disk)"><Icon name="trash" size={15} stroke={2.2} /></span>{t('Cleanup')}</h2>
    {#if reclaim > 0}<span class="muted small num">{t('up to')} <b>{fmt.bytes(reclaim)}</b> {t('recoverable')}</span>{/if}
  </div>
  <div class="group">
    {#if targetsFailed}<div class="row muted">{t('Cleanup list not available: the PC did not respond.')}</div>{/if}
    {#if !listed}<div class="row muted wait">{t('Loading…')}</div>{/if}
    {#each targets as tg (tg.scope + tg.id)}
      <div class="row">
        <div class="grow">
          <div>{t(tg.title)}</div>
          <div class="faint small num">{tg.preview === undefined ? t('Calculating…') : !tg.preview ? t('Not available') : !tg.preview.files ? t('Already clean') : `${fmt.bytes(tg.preview.bytes)} · ${tg.preview.files === 1 ? t('1 file') : t('{n} files', { n: tg.preview.files })}`}</div>
        </div>
        {#if tg.preview?.files}<button class="tinted" aria-label={t('Clean {name}', { name: t(tg.title) })} onclick={() => clean(tg)}>{t('Clean')}</button>{/if}
      </div>
    {/each}
  </div>

  <h2><span class="ib" style="--ib: var(--ok)"><Icon name="shield" size={15} stroke={2.2} /></span>{t('Security')}</h2>
  <div class="group">
    {#each sys?.antivirus ?? [] as av}
      {@const own = sys?.defender && /defender/i.test(av.name)}
      <div class="row" class:under={own}>
        <div class="grow av"><Icon name="shield" size={20} /><div>{av.name}<div class="tags"><span class="badge {av.active ? 'ok' : ''}">{av.active ? t('Active') : t('Not active')}</span>{#if !av.upToDate}<span class="badge warn">{t('Needs update')}</span>{/if}</div></div></div>
        {#if own}{@render scans()}{/if}
      </div>
    {:else}<div class="row muted">{sys ? t('No antivirus registered in Windows Security.') : sys === null ? t('Not available') : t('Loading…')}</div>{/each}
    {#if sys?.defender && !sys.antivirus.some(a => /defender/i.test(a.name))}<div class="row under"><span class="grow">Microsoft Defender</span>{@render scans()}</div>{/if}
  </div>
  {#if sys && sys.antivirus.some(a => a.active && !/defender/i.test(a.name))}
    <p class="faint small">{t('Antivirus from other vendors are only detected: start their scans from their own app, also from the remote desktop.')}</p>
  {/if}

  <h2><span class="ib" style="--ib: var(--m-gpu)"><Icon name="cpu" size={15} stroke={2.2} /></span>{t('Graphics card')}</h2>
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

  <h2><span class="ib" style="--ib: var(--c-gear)"><Icon name="bolt" size={15} stroke={2.2} /></span>{t('Custom actions')}</h2>
  <CustomActions {actions} onchanged={loadActions} />

  <div class="hrow">
    <h2><span class="ib" style="--ib: var(--c-ai)"><Icon name="check" size={15} stroke={2.4} /></span>{t('Tasks')}</h2>
    {#if jobs.list.some(j => j.status !== 'running')}<button class="plain" onclick={() => attempt(clearJobs)}>{t('Clear history')}</button>{/if}
  </div>
  <div class="group">
    {#each jobs.list.slice(0, 30) as j (j.scope + j.id)}
      <button class="row" onclick={() => openJob(j)}>
        <div class="grow"><div class="two">{j.title}</div><div class="faint small">{fmt.time(j.started)}</div></div>
        <span class="badge {statusLabel[j.status]?.[1] ?? ''}">{statusLabel[j.status]?.[0] ?? j.status}</span>
      </button>
    {:else}<div class="row muted">{t('No recent tasks.')}</div>{/each}
  </div>
</div>

<style>
  .note { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; padding: 12px 14px; margin-top: 10px; border-radius: var(--radius-m); background: var(--surface); box-shadow: var(--edge); font-size: 14px; }
  .note span { flex: 1; min-width: 200px; }
  .note .link { color: var(--accent); font-weight: 560; }
  h2 { display: flex; align-items: center; gap: 10px; margin: 30px 0 10px 2px; font-size: var(--fs-head); }
  h2 .ib { width: 26px; height: 26px; border-radius: 8px; }
  .hrow { display: flex; align-items: center; justify-content: space-between; gap: 4px 12px; flex-wrap: wrap; margin: 30px 0 10px 2px; }
  .hrow h2 { margin: 0; }
  .hrow button { margin: -8px 0; } /* the title gives the line its height */
  .hrow b { color: var(--text); }
  .two { display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; overflow-wrap: anywhere; }
  .tags { display: flex; flex-wrap: wrap; gap: 6px; margin-top: 5px; }
  .av { display: flex; align-items: center; gap: 14px; }
  .av > div { min-width: 0; }
  .av > :global(svg) { flex: none; }
  .wait { min-height: 360px; align-items: flex-start; } /* about as tall as the list that comes */
  button.row > :global(svg:last-child) { color: var(--text-3); }
  .row .grow { min-width: 0; }
  .row.sub { padding-left: 28px; }
  @media (max-width: 600px) { .row.under { flex-wrap: wrap; } .row.under .grow { flex-basis: 100%; } .row.under > button { flex: 1; align-self: stretch; } } /* the two buttons under the name */
  p.small { margin: 8px 4px 0; max-width: 70ch; }
</style>
