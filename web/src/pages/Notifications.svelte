<script lang="ts">
  import { seg } from '../lib/motion'
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { live, on, fmt } from '../lib/state.svelte'
  import { onMount } from 'svelte'
  import Icon from '../lib/Icon.svelte'
  import { t, locale } from '../lib/i18n'

  type Ev = { id: number; ts: number; level: string; kind: string; message: string; read: boolean }
  let items = $state<Ev[]>([])
  let loaded = $state(false)
  let failed = $state('')
  let filter = $state<'all' | 'warn'>('all')

  async function load() {
    try {
      items = await get('/api/events')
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
    if (await attempt(() => post('/api/events/clear')) !== undefined) items = []
  }
  const kinds: Record<string, [string, string, string]> = {
    security: [t('Security'), 'shield', 'var(--ok)'], monitor: [t('Monitoring'), 'signal', 'var(--m-temp)'], power: [t('Power'), 'power', 'var(--c-power)'],
    job: [t('Tasks'), 'check', 'var(--c-tools)'], agent: [t('AI agents'), 'ai', 'var(--c-ai)'], system: [t('System'), 'settings', 'var(--c-gear)'],
    remote: [t('Remote desktop'), 'desktop', 'var(--c-desk)'], apps: [t('Apps'), 'apps', 'var(--c-apps)'], tools: [t('Tools'), 'tools', 'var(--c-tools)'],
    files: [t('Files'), 'folder', 'var(--c-files)'], routine: [t('Routines'), 'refresh', 'var(--c-tools)'], phone: [t('Phone devices'), 'phone', 'var(--c-dev)'],
    webcam: [t('Webcam'), 'webcam', 'var(--c-desk)'],
  }
  // grouped by day, newest first: "Today", "Yesterday", then the date
  const day = (ms: number) => {
    const d = new Date(ms), today = new Date(), y = new Date(); y.setDate(today.getDate() - 1)
    return d.toDateString() === today.toDateString() ? t('Today') : d.toDateString() === y.toDateString() ? t('Yesterday') : d.toLocaleDateString(locale, { weekday: 'long', day: 'numeric', month: 'long' })
  }
  const groups = $derived.by(() => {
    const out: { day: string; list: Ev[] }[] = []
    for (const e of items) {
      if (filter === 'warn' && e.level !== 'warn' && e.level !== 'error') continue
      const k = day(e.ts)
      if (out.at(-1)?.day !== k) out.push({ day: k, list: [] })
      out.at(-1)!.list.push(e)
    }
    return out
  })
</script>

<div class="page narrow">
  <div class="page-head">
    <h1>{t('Notifications')}</h1>
    {#if items.length}<button class="plain" onclick={clear}>{t('Clear all')}</button>{/if}
  </div>
  {#if failed}
    <div class="card err" role="alert"><span>{t(failed)}</span> <button class="tinted" onclick={load}>{t('Retry')}</button></div>
  {:else if loaded && !items.length}
    <div class="empty-state">
      <span class="ib big" style="--ib: var(--c-bell)"><Icon name="bell" size={30} stroke={1.8} /></span>
      <h2>{t('No notifications')}</h2>
      <p class="muted">{t("Sign-ins, temperature and resource alerts and finished tasks show up here. They stay on this site: no push notifications.")}</p>
    </div>
  {:else if items.length}
    <div class="seg filter" use:seg role="group" aria-label={t('Show')}>
      <button aria-pressed={filter === 'all'} onclick={() => (filter = 'all')}>{t('All')}</button>
      <button aria-pressed={filter === 'warn'} onclick={() => (filter = 'warn')}>{t('Warnings and errors')}</button>
    </div>
    {#each groups as g (g.day)}
      <h3 class="section-title day">{g.day}</h3>
      <div class="group">
        {#each g.list as e (e.id)}
          {@const k = kinds[e.kind] ?? [e.kind, 'info', 'var(--c-gear)']}
          <div class="row ev {e.level}">
            <span class="ib" style="--ib:{e.level === 'error' ? 'var(--bad)' : e.level === 'warn' ? 'var(--warn)' : k[2]}"><Icon name={k[1]} size={16} stroke={2} /></span>
            <div class="grow">
              <div class="msg">{t(e.message)}</div>
              <div class="small faint">{k[0]} · <time datetime={new Date(e.ts).toISOString()} title={fmt.time(e.ts)}>{fmt.ago(e.ts)}</time></div>
            </div>
          </div>
        {/each}
      </div>
    {:else}<p class="muted empty">{t('No warnings or errors.')}</p>{/each}
  {/if}
</div>

<style>
  .narrow { max-width: 760px; }
  .filter { margin-bottom: 4px; }
  .day { text-transform: capitalize; }
  .ev { align-items: flex-start; padding-top: 12px; padding-bottom: 12px; }
  .ev .ib { width: 28px; height: 28px; border-radius: 8px; margin-top: 1px; }
  .msg { line-height: 1.4; }
  .ev.error .msg { color: var(--bad); }
  .empty-state { display: grid; justify-items: center; text-align: center; gap: 10px; padding: 56px 16px; max-width: 420px; margin: 0 auto; }
  .ib.big { width: 64px; height: 64px; border-radius: 18px; margin-bottom: 6px; }
</style>
