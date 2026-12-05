<script lang="ts">
  import { seg } from '../lib/motion'
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { live, on, fmt } from '../lib/state.svelte'
  import { onMount } from 'svelte'
  import Icon from '../lib/Icon.svelte'

  type Ev = { id: number; ts: number; level: string; kind: string; message: string; read: boolean }
  let items = $state<Ev[]>([])
  let loaded = $state(false)
  let filter = $state<'all' | 'warn'>('all')

  const load = () => attempt(async () => {
    items = await get('/api/events')
    loaded = true
    await post('/api/events/read')
    live.unread = 0
  })
  onMount(() => {
    load()
    // seen here: read on the PC too, or the badge would count it again after a reload
    const offs = [on('event', (e: Ev) => { items.unshift(e); live.unread = 0; post('/api/events/read').catch(() => {}) }), on('reconnect', load)]
    return () => offs.forEach(f => f())
  })

  async function clear() {
    if (!(await confirm('Cancella notifiche', 'Tutte le notifiche verranno eliminate.', 'Cancella', true))) return
    if (await attempt(() => post('/api/events/clear')) !== undefined) items = []
  }
  const kinds: Record<string, [string, string, string]> = {
    security: ['Sicurezza', 'shield', 'var(--ok)'], monitor: ['Monitoraggio', 'signal', 'var(--m-temp)'], power: ['Alimentazione', 'power', 'var(--c-power)'],
    job: ['Attività', 'check', 'var(--c-tools)'], agent: ['Agenti AI', 'ai', 'var(--c-ai)'], system: ['Sistema', 'settings', 'var(--c-gear)'], remote: ['Desktop remoto', 'desktop', 'var(--c-desk)'],
  }
  // grouped by day, newest first: "Oggi", "Ieri", then the date
  const day = (ms: number) => {
    const d = new Date(ms), t = new Date(), y = new Date(); y.setDate(t.getDate() - 1)
    return d.toDateString() === t.toDateString() ? 'Oggi' : d.toDateString() === y.toDateString() ? 'Ieri' : d.toLocaleDateString('it-IT', { weekday: 'long', day: 'numeric', month: 'long' })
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
    <h1>Notifiche</h1>
    {#if items.length}<button class="plain" onclick={clear}>Cancella tutto</button>{/if}
  </div>
  {#if loaded && !items.length}
    <div class="empty-state">
      <span class="ib big" style="--ib: var(--c-bell)"><Icon name="bell" size={30} stroke={1.8} /></span>
      <h2>Nessuna notifica</h2>
      <p class="muted">Qui compaiono gli accessi, gli avvisi su temperature e risorse e la fine delle attività avviate. Restano in questo sito: nessuna notifica push.</p>
    </div>
  {:else if items.length}
    <div class="seg filter" use:seg role="group" aria-label="Mostra">
      <button aria-pressed={filter === 'all'} onclick={() => (filter = 'all')}>Tutte</button>
      <button aria-pressed={filter === 'warn'} onclick={() => (filter = 'warn')}>Avvisi ed errori</button>
    </div>
    {#each groups as g (g.day)}
      <h3 class="section-title day">{g.day}</h3>
      <div class="group">
        {#each g.list as e (e.id)}
          {@const k = kinds[e.kind] ?? [e.kind, 'info', 'var(--c-gear)']}
          <div class="row ev {e.level}">
            <span class="ib" style="--ib:{e.level === 'error' ? 'var(--bad)' : e.level === 'warn' ? 'var(--warn)' : k[2]}"><Icon name={k[1]} size={16} stroke={2} /></span>
            <div class="grow">
              <div class="msg">{e.message}</div>
              <div class="small faint">{k[0]} · <time datetime={new Date(e.ts).toISOString()} title={fmt.time(e.ts)}>{fmt.ago(e.ts)}</time></div>
            </div>
          </div>
        {/each}
      </div>
    {:else}<p class="muted empty">Nessun avviso o errore.</p>{/each}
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
