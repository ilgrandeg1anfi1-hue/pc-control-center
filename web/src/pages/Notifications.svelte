<script lang="ts">
  import { seg } from '../lib/motion'
  import { fresh, get, post } from '../lib/api'
  import { peekCache, setCache } from '../lib/cache'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { live, on, fmt } from '../lib/state.svelte'
  import { onMount } from 'svelte'
  import Icon from '../lib/Icon.svelte'
  import { push, turnOff, turnOn } from '../lib/push.svelte'
  import { t, say, locale } from '../lib/i18n'

  type Ev = { id: number; ts: number; level: string; kind: string; message: string; parts?: string[] | null; read: boolean }
  let items = $state<Ev[]>(peekCache('/api/events') ?? [])
  let loaded = $state(!!peekCache('/api/events'))
  let failed = $state('')
  let filter = $state<'all' | 'warn'>('all')
  let kindFilter = $state<string>('all')
  let query = $state('')

  async function load() {
    try {
      items = await fresh('event', () => get('/api/events'))
      loaded = true
      failed = ''
      await post('/api/events/read').catch(() => {})
      live.unread = 0
    } catch (e: any) {
      failed = e?.message ?? String(e)
    }
  }
  onMount(() => {
    load()
    // seen here: read on the PC too, or the badge would count it again after a reload
    const offs = [on('event', (e: Ev) => {
      if (!items.some(x => x.id === e.id)) items.unshift(e)
      live.unread = 0
      post('/api/events/read').catch(() => {})
    }), on('reconnect', load)]
    return () => offs.forEach(f => f())
  })

  async function clear() {
    if (!(await confirm(t('Clear notifications'), t('All notifications will be deleted.'), t('Clear'), true))) return
    if (await attempt(() => post('/api/events/clear')) !== undefined) items = setCache('/api/events', [])
  }
  async function toggle(e: Event & { currentTarget: HTMLInputElement }) {
    const el = e.currentTarget
    await (el.checked ? turnOn() : turnOff())
    el.checked = push.on // it may have been refused, here or by the device
  }
  const kinds: Record<string, [string, string, string]> = {
    security: [t('Security'), 'shield', 'var(--ok)'], monitor: [t('Monitoring'), 'signal', 'var(--m-temp)'], power: [t('Power'), 'power', 'var(--c-power)'],
    job: [t('Tasks'), 'check', 'var(--c-tools)'], agent: [t('AI agents'), 'ai', 'var(--c-ai)'], system: [t('System'), 'settings', 'var(--c-gear)'],
    remote: [t('Remote desktop'), 'desktop', 'var(--c-desk)'], apps: [t('Apps'), 'apps', 'var(--c-apps)'], tools: [t('Tools'), 'tools', 'var(--c-tools)'],
    files: [t('Files'), 'folder', 'var(--c-files)'], routine: [t('Routines'), 'refresh', 'var(--c-tools)'], phone: [t('Phone devices'), 'phone', 'var(--c-desk)'],
    webcam: [t('Webcam'), 'webcam', 'var(--c-desk)'],
  }
  const presentKinds = $derived.by(() => {
    const seen = new Set<string>()
    for (const e of items) seen.add(e.kind)
    return [...seen].sort((a, b) => (kinds[a]?.[0] ?? a).localeCompare(kinds[b]?.[0] ?? b))
  })
  // grouped by day, newest first: "Today", "Yesterday", then the date
  const day = (ms: number) => {
    const d = new Date(ms), today = new Date(), y = new Date(); y.setDate(today.getDate() - 1)
    return d.toDateString() === today.toDateString() ? t('Today') : d.toDateString() === y.toDateString() ? t('Yesterday') : d.toLocaleDateString(locale, { weekday: 'long', day: 'numeric', month: 'long' })
  }
  const hasFilters = $derived(filter !== 'all' || kindFilter !== 'all' || query.trim().length > 0)
  const groups = $derived.by(() => {
    const q = query.trim().toLowerCase()
    const out: { day: string; list: Ev[] }[] = []
    for (const e of items) {
      if (filter === 'warn' && e.level !== 'warn' && e.level !== 'error') continue
      if (kindFilter !== 'all' && e.kind !== kindFilter) continue
      if (q) {
        const msg = say(e).toLowerCase()
        const kLabel = (kinds[e.kind]?.[0] ?? e.kind).toLowerCase()
        if (!msg.includes(q) && !e.message.toLowerCase().includes(q) && !kLabel.includes(q)) continue
      }
      const k = day(e.ts)
      let g = out.find(x => x.day === k) // not only the last: with the PC's clock put back a day can come twice
      if (!g) out.push(g = { day: k, list: [] })
      g.list.push(e)
    }
    return out
  })
  function resetFilters() { filter = 'all'; kindFilter = 'all'; query = '' }
</script>

<div class="page narrow">
  <div class="page-head">
    <h1>{t('Notifications')}</h1>
    {#if items.length}<button class="plain" onclick={clear}>{t('Clear all')}</button>{/if}
  </div>
  {#if push.can || push.install}
    <div class="group" style="margin-bottom: var(--sp-4)">
      <label class="row"><span class="ib" style="--ib: var(--c-bell)"><Icon name="bell" size={16} stroke={2} /></span>
        <span class="grow">{t('Also with the app closed')}<br /><span class="faint small">{push.install ? t('On an iPhone or iPad, first add the app to the Home Screen: Share, then “Add to Home Screen”.')
          : !push.remembered ? t('To turn them on, sign in again with “Remember this device” on.')
          : t('Agents, programs you follow, heat, full disks, routines, sign-ins. Apple or Google carry them without being able to read them.')}</span></span>
        {#if push.can && push.remembered}<input type="checkbox" role="switch" checked={push.on} onchange={toggle} />{/if}</label>
    </div>
  {/if}
  {#if failed}
    <div class="card err" role="alert"><span>{t(failed)}</span> <button class="tinted" onclick={load}>{t('Retry')}</button></div>
  {:else if loaded && !items.length}
    <div class="empty-state">
      <span class="ib big" style="--ib: var(--c-bell)"><Icon name="bell" size={30} stroke={1.8} /></span>
      <h2>{t('No notifications')}</h2>
      <p class="muted">{t('Sign-ins, temperature and resource alerts and finished tasks show up here.')}</p>
    </div>
  {:else if items.length}
    <div class="controls">
      <div class="seg filter" use:seg role="group" aria-label={t('Show')}>
        <button aria-pressed={filter === 'all'} onclick={() => (filter = 'all')}>{t('All')}</button>
        <button aria-pressed={filter === 'warn'} onclick={() => (filter = 'warn')}>{t('Warnings and errors')}</button>
      </div>
      <div class="search-wrap">
        <input class="search" type="search" bind:value={query} placeholder={t('Search notifications…')} aria-label={t('Search notifications…')} />
      </div>
    </div>
    {#if presentKinds.length > 1}
      <div class="chips" role="group" aria-label={t('Filter by category')}>
        <button class="chip" aria-pressed={kindFilter === 'all'} onclick={() => (kindFilter = 'all')}>{t('All categories')}</button>
        {#each presentKinds as k (k)}
          <button class="chip" aria-pressed={kindFilter === k} onclick={() => (kindFilter = kindFilter === k ? 'all' : k)}>{kinds[k]?.[0] ?? k}</button>
        {/each}
      </div>
    {/if}
    {#each groups as g (g.day)}
      <h3 class="section-title day">{g.day}</h3>
      <div class="group">
        {#each g.list as e (e.id)}
          {@const k = kinds[e.kind] ?? [e.kind, 'info', 'var(--c-gear)']}
          <div class="row ev {e.level}">
            <span class="ib" style="--ib:{e.level === 'error' ? 'var(--bad)' : e.level === 'warn' ? 'var(--warn)' : k[2]}"><Icon name={k[1]} size={16} stroke={2} /></span>
            <div class="grow">
              <div class="msg">{say(e)}</div>
              <div class="small faint">{k[0]} · <time datetime={new Date(e.ts).toISOString()} title={fmt.time(e.ts)}>{fmt.ago(e.ts)}</time></div>
            </div>
          </div>
        {/each}
      </div>
    {:else}
      <div class="empty-filtered">
        <p class="muted">{hasFilters ? t('No matching notifications.') : t('No warnings or errors.')}</p>
        {#if hasFilters}<button class="tinted" onclick={resetFilters}>{t('Reset filters')}</button>{/if}
      </div>
    {/each}
  {/if}
</div>

<style>
  .narrow { max-width: 760px; }
  .controls { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin-bottom: 10px; }
  .filter { margin-bottom: 0; }
  .search-wrap { flex: 1 1 200px; min-width: 0; }
  .search { width: 100%; min-width: 0; }
  .chips { display: flex; gap: 8px; margin: 0 -16px 8px; padding: 2px 16px; overflow-x: auto; scrollbar-width: none; }
  .chips::-webkit-scrollbar { display: none; }
  .chip { flex: none; min-height: 36px; padding: 6px 14px; font-size: var(--fs-foot); background: var(--surface); color: var(--text-2); }
  .chip[aria-pressed="true"] { background: var(--accent); color: #fff; }
  .day { text-transform: capitalize; }
  .ev { align-items: flex-start; padding-top: 12px; padding-bottom: 12px; }
  .ev .ib { width: 28px; height: 28px; border-radius: 8px; margin-top: 1px; }
  .msg { line-height: 1.4; overflow-wrap: anywhere; }
  .ev.error .msg { color: var(--bad); }
  .empty-state { display: grid; justify-items: center; text-align: center; gap: 10px; padding: 56px 16px; max-width: 420px; margin: 0 auto; }
  .empty-filtered { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; padding: 14px 4px; }
  .ib.big { width: 64px; height: 64px; border-radius: 18px; margin-bottom: 6px; }
</style>
