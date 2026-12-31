<script lang="ts">
  import { seg } from '../lib/motion'
  import { onMount, untrack } from 'svelte'
  import { call, get, getCached, post } from '../lib/api'
  import { invalidateCache } from '../lib/cache'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import Failed from '../lib/Failed.svelte'
  import Icon from '../lib/Icon.svelte'
  import MediaCard from '../lib/MediaCard.svelte'
  import WindowCards from '../lib/WindowCards.svelte'
  import { swipe } from '../lib/touch'
  import { loadWatched } from '../lib/push.svelte'
  import { auth, navigate, stored, fmt } from '../lib/state.svelte'
  import { t, tc, dec } from '../lib/i18n'

  type Win = { handle: number; title: string; pid: number; process: string; app?: string }
  type StartApp = { id: string; name: string }
  type Inst = { id: string; name: string; publisher: string | null; version: string | null; sizeKb: number | null; installDate: string | null; kind: string; canUninstall: boolean }
  type Upd = { name: string; id: string; version: string; available: string }
  type Sched = { enabled: boolean; dayOfWeek: number; hour: number; allowlist: string[]; skipRunning: boolean; lastRunAt: number | null }
  type Boot = { name: string; command: string; source: string; enabled: boolean }

  const tabs = [['open', t('Open windows')], ['start', t('Start')], ['installed', t('Installed')], ['updates', t('Updates')], ['boot', t('Startup')]] as const
  let tab = $state<string>(sessionStorage.getItem('apps.tab') ?? 'open')
  $effect(() => sessionStorage.setItem('apps.tab', tab))

  let wins = $state<Win[] | null>(null)
  let start = $state<StartApp[] | null>(null)
  let installed = $state<Inst[] | null>(null)
  let updates = $state<Upd[] | null>(null)
  let sched = $state<Sched | null>(null)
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
    try {
      if (t === 'open') await getCached('/api/u/windows', d => (wins = d), 2_000)
      if (t === 'start') await getCached('/api/u/apps/start', d => (start = d), 60_000)
      if (t === 'installed') await getCached('/api/u/apps', d => (installed = d), 60_000)
      if (t === 'updates') sched = await get('/api/u/apps/updates/schedule')
      if (t === 'boot') await getCached('/api/u/apps/startup', d => (boot = d), 60_000)
      if (t === tab) error = null // only now: cleared before asking, the page would jump at every attempt while the PC does not answer
    } catch (e) { if (t === tab) fail(e) } // a tab already left must not show its error on the new one
  }
  $effect(() => { const t = tab; untrack(() => { error = null; load(t); filter = '' }) })

  onMount(() => {
    loadWatched()
    get('/api/u/discord').then(d => (discord = d)).catch(() => {})
    const t = setInterval(() => tab === 'open' && !document.hidden && auth.mode !== 'paused' && load('open'), 5000)
    return () => clearInterval(t)
  })

  const match = (s: string) => s.toLowerCase().includes(filter.trim().toLowerCase())
  const shownStart = $derived(start?.filter(a => match(a.name)) ?? [])
  const shownInst = $derived(installed?.filter(a => match(a.name) || match(a.publisher ?? '')) ?? [])

  async function closeWin(w: Win) {
    if (await attempt(() => post('/api/u/windows/close', { handle: w.handle })) !== undefined) {
      toast(t('Close requested: {process}', { process: w.app || w.process }), 'ok')
      setTimeout(() => { invalidateCache('/api/u/windows'); load('open') }, 1200) // the list read just before still has it
    }
  }
  const focusWin = (w: Win) => attempt(() => post('/api/u/windows/focus', { handle: w.handle }), t('Brought to front on the PC'))
  const launch = (a: StartApp) => attempt(() => post('/api/u/apps/launch', { id: a.id }), t('{name} started', { name: a.name }))

  async function uninstall(a: Inst) {
    const how = a.kind === 'store' ? t('The app is removed right away.') : t('The uninstaller opens on the PC: if it asks for confirmations or administrator permissions, complete them from the remote desktop.')
    if (!(await confirm(t('Uninstall {name}?', { name: a.name }), how, t('Uninstall'), true))) return
    if (await attempt(() => post('/api/u/apps/uninstall', { id: a.id }), a.kind === 'store' ? t('Uninstalled') : t('Uninstall started on the PC')) !== undefined)
      setTimeout(() => { invalidateCache('/api/u/apps'); load('installed') }, 3000)
  }

  async function check() {
    checking = true; error = null
    try { updates = await get('/api/u/apps/updates', { signal: AbortSignal.timeout(200_000) }) } catch (e) { fail(e) }
    checking = false
  }

  const days = [t('Sunday'), t('Monday'), t('Tuesday'), t('Wednesday'), t('Thursday'), t('Friday'), t('Saturday')]
  /** What the PC has now: a control that was refused goes back to it. */
  async function saveSched(patch: Partial<Sched>) {
    sched = await attempt(() => call<Sched>('PUT', '/api/u/apps/updates/schedule', { ...sched, ...patch }), t('Saved')) ?? sched
    return sched!
  }
  /** winget calls them "VideoLAN.VLC": the app is what comes after its maker, and a list read before has the real name. */
  const named = (id: string) => [...(updates ?? []), ...(installed ?? [])].find(x => x.id.toLowerCase() === id.toLowerCase())?.name ?? (id.split('.').slice(1).join(' ') || id)
  const auto = (id: string) => !!sched?.allowlist.some(x => x.toLowerCase() === id.toLowerCase())
  const toggleAuto = (id: string) => saveSched({ allowlist: auto(id) ? sched!.allowlist.filter(x => x.toLowerCase() !== id.toLowerCase()) : [...sched!.allowlist, id] })

  async function upgrade(u: Upd) {
    upgrading = new Set([...upgrading, u.id])
    toast(t('Update of {name} started', { name: u.name }))
    const ok = await attempt(() => post('/api/u/apps/updates', { id: u.id }), t('{name} updated', { name: u.name }))
    upgrading.delete(u.id); upgrading = new Set(upgrading)
    if (ok !== undefined) updates = updates?.filter(x => x.id !== u.id) ?? null
  }

  function addLink() {
    const url = newLink.trim()
    if (!/discord(app)?\.com\/channels\/|^discord:\/\//.test(url)) return toast(t('Paste the link of a Discord channel'), 'error')
    links = [...links, { name: t('Channel {n}', { n: links.length + 1 }), url }]
    localStorage.setItem('discord.links', JSON.stringify(links))
    newLink = ''
  }
  function renameLink(i: number, name: string) { links[i].name = name; localStorage.setItem('discord.links', JSON.stringify(links)) }
  function removeLink(i: number) { links = links.filter((_, j) => j !== i); localStorage.setItem('discord.links', JSON.stringify(links)) }
  const openLink = (url: string) => attempt(() => post('/api/u/discord/open', { url }), t('Opened in Discord on the PC'))

  const size = (kb: number | null) => kb == null ? '' : kb > 1048576 ? `${dec(kb / 1048576, 1)} GB` : kb > 1024 ? `${Math.round(kb / 1024)} MB` : `${kb} KB`
  const date = (d: string | null) => d && /^\d{8}$/.test(d) ? `${d.slice(6)}/${d.slice(4, 6)}/${d.slice(0, 4)}` : ''
  const icon = (id: string) => `/api/u/apps/icon?id=${encodeURIComponent(id)}`
</script>

<div class="page">
  <div class="page-head"><h1>{t('Apps')}</h1></div>

  <MediaCard />

  <div class="seg tabs" use:seg role="group" aria-label={t('App sections')}>
    {#each tabs as [id, label]}<button aria-pressed={tab === id} onclick={() => (tab = id)}>{label}</button>{/each}
  </div>

  {#if error}<Failed text={error} onretry={() => load()} />{/if}

  {#if tab === 'open'}
    {#if wins}
      <WindowCards {wins} onfocus={focusWin} onclose={closeWin} />
      <p class="faint small">{t('Close is the same as clicking the X: the app may ask to save. To force it to close, use')} <a href="/monitor/processes" onclick={e => { e.preventDefault(); navigate('/monitor/processes') }}>Monitor › {t('Processes')}</a>.</p>
    {:else if !error}<p class="muted">{t('Loading…')}</p>{/if}

    {#if discord}
      <h2>Discord</h2>
      <div class="group">
        <div class="row"><span class="ib" style="--ib: #5865f2"><Icon name="send" size={16} stroke={2} /></span><span class="grow">{t('Discord on the PC')}</span><span class="badge {discord.running ? 'ok' : ''}">{discord.running ? t('Running') : t('Not started')}</span></div>
        {#each links as l, i}
          <div class="row" use:swipe={() => [{ label: t('Remove'), icon: 'trash', color: 'var(--bad)', run: () => removeLink(i) }]}>
            <input class="inline" value={l.name} aria-label={t('Shortcut name')} onchange={e => renameLink(i, e.currentTarget.value)} />
            <button class="plain" onclick={() => openLink(l.url)}>{t('Open')}</button>
            <button class="icon" aria-label={t('Remove {name}', { name: l.name })} onclick={() => removeLink(i)}><Icon name="trash" size={18} /></button>
          </div>
        {/each}
        <form class="row" onsubmit={e => { e.preventDefault(); addLink() }}>
          <input class="inline" placeholder={t('Channel link')} bind:value={newLink} aria-label={t('Discord channel link')} />
          <button class="plain" type="submit" disabled={!newLink.trim()}>{t('Add')}</button>
        </form>
      </div>
      <p class="faint small">{t('To get the link of a channel: right-click it in Discord › Copy link.')} {t("Discord does not let other apps read voice status or calls: from here you can open servers and channels, and joining a voice channel may need a click from the remote desktop.")}</p>
    {/if}
  {/if}

  {#if tab === 'start'}
    <input type="search" class="search" placeholder={t("Search for an app")} bind:value={filter} aria-label={t('Search apps')} />
    {#if start}
      <div class="launch">
        {#each shownStart as a (a.id)}
          <button class="app" onclick={() => launch(a)} title={a.name}>
            <img src={icon(a.id)} alt="" loading="lazy" width="40" height="40" onerror={e => ((e.currentTarget as HTMLImageElement).style.visibility = 'hidden')} />
            <span>{a.name}</span>
          </button>
        {:else}<p class="muted none">{t('No apps found.')}</p>{/each}
      </div>
    {:else if !error}<p class="muted">{t('Loading…')}</p>{/if}
  {/if}

  {#if tab === 'installed'}
    <input type="search" class="search" placeholder={t('Search by name or publisher')} bind:value={filter} aria-label={t('Search installed apps')} />
    {#if installed}
      <p class="faint small">{shownInst.length === 1 ? t('1 app') : t('{n} apps', { n: shownInst.length })}</p>
      <div class="group">
        {#each shownInst as a (a.id)}
          <div class="row" use:swipe={() => a.canUninstall ? [{ label: t('Uninstall'), icon: 'trash', color: 'var(--bad)', run: () => uninstall(a) }] : []}>
            <div class="grow">
              <div class="name">{a.name}</div>
              <div class="faint small">{[a.publisher, a.version, size(a.sizeKb), date(a.installDate), a.kind === 'store' ? 'Microsoft Store' : ''].filter(Boolean).join(', ')}</div>
            </div>
            {#if a.canUninstall}<button class="icon danger" aria-label={t('Uninstall {name}', { name: a.name })} onclick={() => uninstall(a)}><Icon name="trash" size={19} /></button>{/if}
          </div>
        {/each}
      </div>
    {:else if !error}<p class="muted">{t('Loading…')}</p>{/if}
  {/if}

  {#if tab === 'updates'}
    <div class="bar">
      <button class="primary" onclick={check} disabled={checking}><Icon name="refresh" size={18} />{checking ? t('Checking…') : updates ? t('Check again') : t('Check for updates')}</button>
    </div>
    {#if updates}
      <div class="group">
        {#each updates as u}<!-- no key: winget lists a program once for each version installed -->
          <div class="row">
            <div class="grow"><div class="name">{u.name}</div><div class="faint small ver">{u.version}<Icon name="chevron" size={12} stroke={2.4} />{u.available}</div>
              {#if sched}<button class="auto" aria-pressed={auto(u.id)} aria-label={t('Update {name} automatically', { name: u.name })} onclick={() => toggleAuto(u.id)}><Icon name={auto(u.id) ? 'check' : 'clock'} size={15} stroke={2.2} />{t('Automatic')}</button>{/if}</div>
            <button class="plain" disabled={upgrading.has(u.id)} onclick={() => upgrade(u)}>{upgrading.has(u.id) ? t('Updating…') : t('Update')}</button>
          </div>
        {:else}<div class="row muted">{t('The apps Windows can update are all up to date.')}</div>{/each}
      </div>
    {/if}
    {#if sched}
      <h2>{t('Automatic updates')}</h2>
      <div class="group">
        <label class="row">
          <span class="grow">{t('Update the chosen apps every week')}{#if sched.lastRunAt}<span class="faint small block">{t('Last run {when}', { when: fmt.ago(sched.lastRunAt) })}</span>{/if}</span>
          <input type="checkbox" role="switch" checked={sched.enabled} onchange={async e => { const el = e.currentTarget; el.checked = (await saveSched({ enabled: el.checked })).enabled }} />
        </label>
        {#if sched.enabled}
          <div class="row when">
            <span>{tc('schedule', 'Every')}</span>
            <select aria-label={t('Day')} value={sched.dayOfWeek} onchange={async e => { const el = e.currentTarget; el.value = String((await saveSched({ dayOfWeek: Number(el.value) })).dayOfWeek) }}>{#each days as d, i}<option value={i}>{d}</option>{/each}</select>
            <span>{tc('schedule', 'at')}</span>
            <select aria-label={t('Time')} value={sched.hour} onchange={async e => { const el = e.currentTarget; el.value = String((await saveSched({ hour: Number(el.value) })).hour) }}>{#each Array(24) as _, h}<option value={h}>{String(h).padStart(2, '0')}:00</option>{/each}</select>
          </div>
          <label class="row">
            <span class="grow">{t('Skip apps that are open')}</span>
            <input type="checkbox" role="switch" checked={sched.skipRunning} onchange={async e => { const el = e.currentTarget; el.checked = (await saveSched({ skipRunning: el.checked })).skipRunning }} />
          </label>
        {/if}
        {#each sched.allowlist as id (id)}
          <div class="row"><span class="grow">{named(id)}</span><button class="icon" aria-label={t('Remove {name}', { name: named(id) })} onclick={() => toggleAuto(id)}><Icon name="trash" size={18} /></button></div>
        {:else}<div class="row muted">{t('No apps chosen: check for updates and tap “Automatic” under an app.')}</div>{/each}
      </div>
    {/if}
    <p class="faint small">{t('Only the apps Windows can update by itself are listed. If a program asks for administrator permissions, the request appears on the PC: approve it from the remote desktop.')}</p>
  {/if}

  {#if tab === 'boot'}
    {#if boot}
      <div class="group">
        {#each boot as b}
          <div class="row">
            <div class="grow"><div class="name">{b.name}</div><div class="faint small line" title={b.command}>{t(b.source)}</div></div>
            <span class="badge {b.enabled ? 'ok' : ''}">{b.enabled ? t('Enabled') : t('Disabled')}</span>
          </div>
        {/each}
      </div>
      <p class="faint small">{t('Read-only. To enable or disable a program, use Task Manager › Startup apps, also from the remote desktop.')}</p>
    {:else if !error}<p class="muted">{t('Loading…')}</p>{/if}
  {/if}
</div>

<style>
  .block { display: block; }
  .tabs { margin: 18px 0 14px; display: flex; width: fit-content; max-width: 100%; overflow-x: auto; scrollbar-width: none; }
  .tabs button { flex: none; }

  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .line { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .row .grow { min-width: 0; }
  .search { margin-bottom: 12px; }
  /* a launcher grid like Launchpad: the app's own icon on a soft tile */
  .launch { display: grid; grid-template-columns: repeat(auto-fill, minmax(84px, 1fr)); gap: 10px 4px; }
  .app { flex-direction: column; justify-content: flex-start; gap: 7px; background: none; padding: 8px 4px; min-height: 104px; font-weight: 500; font-size: 12px; border-radius: var(--radius-l); }
  .app img { width: 62px; height: 62px; padding: 10px; border-radius: 17px; background: var(--gloss), var(--surface-2); box-shadow: var(--key-edge); }
  .app span { display: -webkit-box; -webkit-line-clamp: 2; line-clamp: 2; -webkit-box-orient: vertical; overflow: hidden; text-align: center; line-height: 1.25; }
  @media (hover: hover) and (pointer: fine) { .app:hover { background: var(--surface-hover); } }
  .none { grid-column: 1 / -1; text-align: center; padding: 28px 0; }
  .auto { margin-top: 8px; padding: 4px 13px 4px 10px; min-height: max(32px, var(--tap)); gap: 6px; border-radius: var(--pill); font-size: var(--fs-foot); color: var(--text-2); background: var(--surface-2); }
  .auto[aria-pressed='true'] { color: var(--accent-text); background: color-mix(in srgb, var(--accent) 18%, transparent); }
  .when { justify-content: flex-start; gap: 6px; }
  .ver { display: flex; align-items: center; gap: 4px; }
  .ver :global(svg) { flex: none; }
  .bar { margin-bottom: 14px; }
  h2 { margin: 28px 0 8px 4px; font-size: var(--fs-head); }
  p.small { margin: 10px 4px 0; max-width: 70ch; }
  input.inline { background: none; border: 0; padding: 0; min-height: 30px; flex: 1; }
  form.row { margin: 0; }
  button.icon.danger { color: var(--bad); }
</style>
