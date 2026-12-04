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
    const p = dialog.password // resolve this prompt, not one opened while the request ran
    try {
      await post('/api/auth/confirm', { password })
      password = ''
      p?.resolve(true)
      if (dialog.password === p) dialog.password = null
    } catch (e: any) {
      error = e.message
    } finally {
      busy = false
    }
  }
  function cancelPassword() { password = ''; error = ''; dialog.password?.resolve(false); dialog.password = null }
  function closeConfirm(ok: boolean) { dialog.confirm?.resolve(ok); dialog.confirm = null }
  function focus(node: HTMLElement, on = true) { if (on) node.focus() }
  // keeps Tab inside the open dialog: behind the scrim nothing must be reachable (keyboard and screen readers)
  function trap(node: HTMLElement) {
    const back = document.activeElement as HTMLElement | null
    // on the document, not the dialog: a click on the scrim moves focus out of it
    function onkey(e: KeyboardEvent) {
      if (e.key !== 'Tab') return
      const f = [...node.querySelectorAll<HTMLElement>('button:not(:disabled), input, [tabindex]:not([tabindex="-1"])')]
      if (!f.length) return
      const [first, last] = [f[0], f[f.length - 1]]
      if (!node.contains(document.activeElement)) { e.preventDefault(); first.focus() }
      else if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus() }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus() }
    }
    document.addEventListener('keydown', onkey)
    return { destroy() { document.removeEventListener('keydown', onkey); back?.focus?.() } }
  }
</script>

<svelte:window onkeydown={e => { if (e.key === 'Escape') { if (dialog.password) cancelPassword(); else if (dialog.confirm) closeConfirm(false) } }} />

{#if dialog.password}
  <div class="scrim">
    <div class="dlg" role="dialog" aria-modal="true" aria-labelledby="pw-title" use:trap><form class="sheet glass-sheet" onsubmit={submitPassword}>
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
    <div class="sheet glass-sheet" role="alertdialog" aria-modal="true" aria-labelledby="c-title" use:trap>
      <h2 id="c-title">{dialog.confirm.title}</h2>
      <p class="muted">{dialog.confirm.message}</p>
      <div class="actions">
        <!-- a destructive action never gets the initial focus: Enter must not trigger it -->
        <button onclick={() => closeConfirm(false)} use:focus={dialog.confirm.danger}>Annulla</button>
        <button class={dialog.confirm.danger ? 'danger solid' : 'primary'} onclick={() => closeConfirm(true)} use:focus={!dialog.confirm.danger}>{dialog.confirm.action}</button>
      </div>
    </div>
  </div>
{/if}

<div class="toasts" aria-live="polite">
  {#each toasts as t (t.id)}
    <div class="toast glass-sheet {t.level}" animate:flip={{ duration: 280, easing: cubicOut }} in:fly={{ y: -12, duration: 320, easing: cubicOut }} out:fly={{ y: -8, duration: 180 }}><span class="tdot"></span>{t.text}</div>
  {/each}
</div>

<style>
  /* the page dims and steps back: a modal question needs the whole attention */
  .scrim { position: fixed; inset: 0; background: var(--scrim); display: grid; place-items: center; z-index: 100;
    padding: calc(20px + var(--safe-t)) calc(20px + var(--safe-r)) calc(20px + var(--safe-b)) calc(20px + var(--safe-l)); animation: fade var(--dur-2) var(--ease); }
  .dlg { width: min(400px, 100%); }
  .dlg .sheet { width: 100%; }
  .sheet { border-radius: var(--radius-xl); padding: 24px 22px 20px; width: min(400px, 100%); display: grid; gap: 10px; animation: pop var(--dur-3) var(--spring); }
  .sheet h2 { font-size: var(--fs-head); font-weight: 680; }
  .actions { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; margin-top: 10px; }
  .actions :global(button) { min-height: 46px; }
  .err { color: var(--bad); }
  .toasts { position: fixed; z-index: 120; left: 50%; transform: translateX(-50%); top: calc(12px + var(--safe-t)); display: grid; gap: 8px; width: min(420px, calc(100% - 24px)); pointer-events: none; }
  .toast { color: var(--text); padding: 12px 18px; border-radius: var(--pill); font-size: var(--fs-sub); font-weight: 500; display: flex; align-items: center; gap: 10px; --t: var(--accent); }
  .tdot { width: 8px; height: 8px; border-radius: 50%; background: var(--t); flex-shrink: 0; box-shadow: 0 0 8px var(--t); }
  .toast.ok { --t: var(--ok); }
  .toast.warn { --t: var(--warn); }
  .toast.error { --t: var(--bad); }
  @keyframes fade { from { opacity: 0; } }
  @keyframes pop { from { opacity: 0; transform: scale(0.95) translateY(6px); } }
</style>
