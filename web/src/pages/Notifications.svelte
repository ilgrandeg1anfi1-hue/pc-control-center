<script lang="ts">
  import { get, post } from '../lib/api'
  import { attempt, confirm } from '../lib/confirm.svelte'
  import { live, on, fmt } from '../lib/state.svelte'
  import { onMount } from 'svelte'

  type Ev = { id: number; ts: number; level: string; kind: string; message: string; read: boolean }
  let items = $state<Ev[]>([])
  let loaded = $state(false)

  onMount(() => {
    attempt(async () => {
      items = await get('/api/events')
      loaded = true
      await post('/api/events/read')
      live.unread = 0
    })
    return on('event', (e: Ev) => { items.unshift(e); live.unread = 0 })
  })

  async function clear() {
    if (!(await confirm('Cancella notifiche', 'Tutte le notifiche verranno eliminate.', 'Cancella', true))) return
    await attempt(() => post('/api/events/clear'))
    items = []
  }
  const kinds: Record<string, string> = { security: 'Sicurezza', monitor: 'Monitoraggio', power: 'Alimentazione', job: 'Attività', agent: 'Agenti AI', system: 'Sistema', remote: 'Desktop remoto' }
</script>

<div class="page">
  <div class="page-head">
    <h1>Notifiche</h1>
    {#if items.length}<button class="plain" onclick={clear}>Cancella tutto</button>{/if}
  </div>
  {#if loaded && !items.length}
    <div class="empty">Nessuna notifica. Qui compaiono accessi, avvisi su temperature e risorse, e la fine delle attività avviate.</div>
  {:else}
    <div class="group">
      {#each items as e (e.id)}
        <div class="row">
          <span class="lvl {e.level}" aria-hidden="true"></span>
          <div class="grow">
            <div>{e.message}</div>
            <div class="small muted">{kinds[e.kind] ?? e.kind} · <time datetime={new Date(e.ts).toISOString()} title={fmt.time(e.ts)}>{fmt.ago(e.ts)}</time></div>
          </div>
        </div>
      {/each}
    </div>
  {/if}
</div>

<style>
  .lvl { width: 8px; height: 8px; border-radius: 50%; background: var(--accent); flex-shrink: 0; align-self: flex-start; margin-top: 8px; }
  .lvl.warn { background: var(--warn); }
  .lvl.error { background: var(--bad); }
</style>
