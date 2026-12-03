<script lang="ts">
  import { post } from './api'
  import { dialog, toasts } from './confirm.svelte'
  import { fly } from 'svelte/transition'
  import { flip } from 'svelte/animate'
  import { cubicOut } from 'svelte/easing'

  let password = $state('')
  let error = $state('')
  let busy = $state(false)

  async function submitPassword(e: SubmitEvent) {
    e.preventDefault()
    busy = true
    error = ''
    try {
      await post('/api/auth/confirm', { password })
      password = ''
      dialog.password?.resolve(true)
      dialog.password = null
    } catch (e: any) {
      error = e.message
    } finally {
      busy = false
    }
  }
  function cancelPassword() { password = ''; error = ''; dialog.password?.resolve(false); dialog.password = null }
  function closeConfirm(ok: boolean) { dialog.confirm?.resolve(ok); dialog.confirm = null }
  function focus(node: HTMLElement) { node.focus() }
</script>

<svelte:window onkeydown={e => { if (e.key === 'Escape') { if (dialog.password) cancelPassword(); else if (dialog.confirm) closeConfirm(false) } }} />

{#if dialog.password}
  <div class="scrim">
    <div class="dlg" role="dialog" aria-modal="true" aria-labelledby="pw-title"><form class="sheet" onsubmit={submitPassword}>
      <h2 id="pw-title">Conferma con la password</h2>
      <p class="muted small">Serve per le operazioni delicate. Vale 5 minuti.</p>
      <input type="password" bind:value={password} autocomplete="current-password" aria-label="Password" use:focus />
      {#if error}<p class="err small" role="alert">{error}</p>{/if}
      <div class="actions">
        <button type="button" onclick={cancelPassword}>Annulla</button>
        <button class="primary" disabled={busy || !password}>Conferma</button>
      </div>
    </form></div>
  </div>
{/if}

{#if dialog.confirm}
  <div class="scrim">
    <div class="sheet" role="alertdialog" aria-modal="true" aria-labelledby="c-title">
      <h2 id="c-title">{dialog.confirm.title}</h2>
      <p class="muted">{dialog.confirm.message}</p>
      <div class="actions">
        <button onclick={() => closeConfirm(false)}>Annulla</button>
        <button class={dialog.confirm.danger ? 'danger solid' : 'primary'} onclick={() => closeConfirm(true)} use:focus>{dialog.confirm.action}</button>
      </div>
    </div>
  </div>
{/if}

<div class="toasts" aria-live="polite">
  {#each toasts as t (t.id)}
    <div class="toast {t.level}" animate:flip={{ duration: 280, easing: cubicOut }} in:fly={{ y: -12, duration: 320, easing: cubicOut }} out:fly={{ y: -8, duration: 180 }}><span class="tdot"></span>{t.text}</div>
  {/each}
</div>

<style>
  .scrim { position: fixed; inset: 0; background: rgba(0, 0, 0, 0.42); backdrop-filter: blur(6px); -webkit-backdrop-filter: blur(6px); display: grid; place-items: center; z-index: 100; padding: 20px; animation: fade var(--dur-2) var(--ease); }
  .dlg { width: min(380px, 100%); }
  .dlg .sheet { width: 100%; }
  .sheet { background: var(--surface); border-radius: 18px; padding: 22px; width: min(380px, 100%); display: grid; gap: 12px; box-shadow: var(--hairline), var(--float); animation: pop var(--dur-3) var(--ease); }
  .actions { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; margin-top: 6px; }
  .err { color: var(--bad); }
  .toasts { position: fixed; z-index: 120; left: 50%; transform: translateX(-50%); top: calc(12px + var(--safe-t)); display: grid; gap: 8px; width: min(420px, calc(100% - 24px)); pointer-events: none; }
  .toast { background: var(--material); backdrop-filter: blur(24px) saturate(1.8); -webkit-backdrop-filter: blur(24px) saturate(1.8); color: var(--text);
    padding: 12px 18px; border-radius: 16px; box-shadow: var(--hairline), var(--float); font-size: 14px; display: flex; align-items: center; gap: 10px; --t: var(--accent); }
  .tdot { width: 8px; height: 8px; border-radius: 50%; background: var(--t); flex-shrink: 0; }
  .toast.ok { --t: var(--ok); }
  .toast.warn { --t: var(--warn); }
  .toast.error { --t: var(--bad); }
  @keyframes fade { from { opacity: 0; } }
  @keyframes pop { from { opacity: 0; transform: scale(0.94) translateY(8px); } }
</style>
