<script lang="ts">
  // Who is signed in to this PC, and a way to sign any of them out (password confirmation is asked by the API).
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import { attempt, confirm } from './confirm.svelte'
  import { fmt } from './state.svelte'

  type Session = { id: string; current: boolean; device: string | null; ip: string; created: number; lastSeen: number; remote: boolean }
  let list = $state<Session[] | null>(null)
  let failed = $state(false)
  const load = () => get<Session[]>('/api/auth/sessions').then(l => { list = l.sort((a, b) => Number(b.current) - Number(a.current) || b.lastSeen - a.lastSeen); failed = false }, () => (failed = true))
  onMount(load)

  async function revoke(s: Session) {
    if (!(await confirm(`Disconnettere ${s.device || 'questo dispositivo'}?`, s.remote ? 'Il desktop remoto aperto su quel dispositivo si chiude. Per rientrare servirà di nuovo la password.' : 'Per rientrare servirà di nuovo la password.', 'Disconnetti', true))) return
    if (await attempt(() => post('/api/auth/sessions/revoke', { id: s.id }), 'Dispositivo disconnesso') !== undefined) load()
  }
  async function revokeOthers() {
    if (!(await confirm('Disconnettere gli altri dispositivi?', 'Resta collegato solo questo. Sugli altri servirà di nuovo la password.', 'Disconnetti tutti', true))) return
    if (await attempt(() => post('/api/auth/sessions/revoke', { all: true }), 'Altri dispositivi disconnessi') !== undefined) load()
  }
</script>

<div class="group">
  {#if failed}
    <div class="row muted small">Elenco non disponibile. <button class="plain" onclick={load}>Riprova</button></div>
  {:else if !list}
    <div class="row muted small">Caricamento…</div>
  {:else}
    {#each list as s (s.id)}
      <div class="row">
        <div class="grow">
          <div>{s.device || 'Dispositivo sconosciuto'}{#if s.current}<span class="badge ok">Questo dispositivo</span>{/if}{#if s.remote}<span class="badge">Desktop remoto in uso</span>{/if}</div>
          <div class="faint small num">{s.ip}, ultima attività {fmt.ago(s.lastSeen)}</div>
        </div>
        {#if !s.current}<button class="plain danger" aria-label="Disconnetti {s.device || 'dispositivo sconosciuto'}" onclick={() => revoke(s)}>Disconnetti</button>{/if}
      </div>
    {/each}
    {#if list.some(s => !s.current)}
      <button class="row danger" onclick={revokeOthers}>Disconnetti tutti gli altri</button>
    {/if}
  {/if}
</div>

<style>
  .badge { margin-left: 8px; vertical-align: 1px; }
</style>
