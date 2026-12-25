<script lang="ts">
  import { untrack } from 'svelte'
  import { post, ApiError } from './api'
  import { dialog, toasts, dismiss, type Toast } from './confirm.svelte'
  import { canPasskey, passkeyName, passkeyIcon, passkeyError, hasPasskey, prefersPassword, preferPassword, confirmWithPasskey, offerPasskey, addPasskey } from './passkey.svelte'
  import Icon from './Icon.svelte'
  import { fly, fade } from 'svelte/transition'
  import { flip } from 'svelte/animate'
  import { cubicOut } from 'svelte/easing'
  import { reduce, leave } from './motion'
  import { trap } from './trap'
  import { t } from './i18n'

  let password = $state('')
  let code = $state('')
  let error = $state('')
  let busy = $state(false)
  let face = $state(false) // the password dialog asks for Face ID instead
  let asking: AbortController | null = null

  $effect(() => { if (dialog.password) untrack(() => show(hasPasskey() && !prefersPassword())) })
  function show(f: boolean) {
    asking?.abort()
    face = f; error = ''; password = ''; busy = false
    if (f) useFace()
  }
  async function useFace() {
    const p = dialog.password, mine = (asking = new AbortController())
    busy = true; error = ''
    try {
      await confirmWithPasskey(mine.signal)
      preferPassword(false)
      p?.resolve(true)
      if (dialog.password === p) dialog.password = null
    } catch (e: any) {
      if (asking !== mine) return // closed, or the password was chosen meanwhile
      if (e instanceof ApiError) show(false) // the PC did not take it: only the password is left
      error = passkeyError(e)
    } finally {
      if (asking === mine) busy = false
    }
  }

  async function submitPassword(e: SubmitEvent) {
    e.preventDefault()
    if (busy || !password) return
    busy = true
    error = ''
    const p = dialog.password // resolve this prompt, not one opened while the request ran
    try {
      await post('/api/auth/confirm', { password })
      password = ''
      busy = false
      if (dialog.password === p) dialog.password = null
      if (hasPasskey()) preferPassword(true)
      else if (canPasskey() && !prefersPassword()) await offerPasskey().catch(() => {}) // asked once; what was being done goes on in any case
      p?.resolve(true)
    } catch (e: any) {
      error = e.message
    } finally {
      busy = false
    }
  }
  function cancelPassword() { asking?.abort(); asking = null; busy = false; password = ''; error = ''; dialog.password?.resolve(false); dialog.password = null }
  async function useFromNow(e: SubmitEvent) {
    e.preventDefault()
    const d = dialog.passkey
    if (busy || !d) return
    busy = true
    error = ''
    try {
      d.question ??= await post('/api/auth/passkey/new', { code })
      await addPasskey(d.question!)
      closeOffer()
    } catch (e: any) {
      if (e instanceof ApiError) { d.question = null; code = '' } // it expired, or the code was wrong: the next attempt asks again
      error = passkeyError(e)
    } finally {
      busy = false
    }
  }
  function closeOffer(no = false) { if (no) preferPassword(true); code = ''; error = ''; dialog.passkey?.resolve(); dialog.passkey = null }
  function closeConfirm(ok: boolean) { dialog.confirm?.resolve(ok); dialog.confirm = null }
  function submitInput(e: SubmitEvent) {
    e.preventDefault()
    const d = dialog.input
    if (!d) return
    dialog.input = null
    d.resolve(d.value)
  }
  function cancelInput() { dialog.input?.resolve(null); dialog.input = null }
  function focus(node: HTMLElement, on = true) { if (on) node.focus() }

  // a toast goes with a flick up, or a drag past half its height; pulled down it resists and settles back.
  // Velocity counts, not only distance: a quick flick is enough, as with iOS banners. Hovered or held, it stays.
  function swipe(node: HTMLElement, t: Toast) {
    let start: { y: number; at: number; id: number } | null = null
    let dy = 0
    let hover = false
    const down = (e: PointerEvent) => {
      if (start) return // a second finger does not take over
      start = { y: e.clientY, at: performance.now(), id: e.pointerId }
      dy = 0
      t.held = true
      node.setPointerCapture(e.pointerId)
      node.style.transition = 'none'
    }
    const move = (e: PointerEvent) => {
      if (start?.id !== e.pointerId) return
      const d = e.clientY - start.y
      dy = d < 0 ? d : 3 * Math.sqrt(d) // downwards there is nowhere to go: rising friction instead of a wall
      node.style.transform = `translateY(${dy}px)`
    }
    const up = (e: PointerEvent) => {
      if (start?.id !== e.pointerId) return
      const v = -dy / Math.max(1, performance.now() - start.at)
      start = null
      if (dy < -node.offsetHeight / 2 || (dy < -8 && v > 0.11)) { node.dataset.dy = String(dy); dismiss(t.id); return }
      node.style.transition = 'transform 320ms var(--ease-out)'
      node.style.transform = ''
      t.held = hover
    }
    const enter = (e: PointerEvent) => { if (e.pointerType === 'mouse') { hover = true; t.held = true } }
    const exit = (e: PointerEvent) => { if (e.pointerType === 'mouse') { hover = false; if (!start) t.held = false } }
    const on: [string, (e: PointerEvent) => void][] = [['pointerdown', down], ['pointermove', move], ['pointerup', up], ['pointercancel', up], ['pointerenter', enter], ['pointerleave', exit]]
    for (const [k, f] of on) node.addEventListener(k, f as EventListener)
    return { destroy() { for (const [k, f] of on) node.removeEventListener(k, f as EventListener) } }
  }
  // the way out carries on from where the finger let go; untouched, the toast just lifts away
  function away(node: HTMLElement) {
    const dy = Number(node.dataset.dy ?? 0)
    const to = dy ? -node.offsetHeight - 16 : -8
    return { duration: dy ? 200 : 180, easing: cubicOut, css: (t: number) => (reduce ? `opacity: ${t}` : `opacity: ${t}; transform: translateY(${dy + (1 - t) * to}px)`) }
  }
</script>

<svelte:window onkeydown={e => { if (e.key === 'Escape') { if (dialog.password) cancelPassword(); else if (dialog.passkey) closeOffer(true); else if (dialog.input) cancelInput(); else if (dialog.confirm) closeConfirm(false) } }} />

<!-- leaving is quicker than arriving: the scrim lifts while the sheet sinks back -->
{#if dialog.password}
  <div class="scrim" out:fade={{ duration: 180 }}>
    <div class="dlg" role="dialog" aria-modal="true" aria-labelledby="pw-title" use:trap out:leave><form class="sheet glass-sheet" onsubmit={submitPassword}>
      {#if face}<span class="ib big"><Icon name={passkeyIcon} size={32} /></span>{/if}
      <h2 id="pw-title">{face ? t('Confirm with {name}', { name: passkeyName }) : t('Confirm with your password')}</h2>
      <p class="muted small">{t('Needed for sensitive actions. Valid for 5 minutes.')}</p>
      {#if !face}<input type="password" bind:value={password} autocomplete="current-password" aria-label={t('Password')} use:focus />{/if}
      {#if error}<p class="err small" role="alert">{error}</p>{/if}
      <div class="actions">
        <button type="button" onclick={cancelPassword}>{t('Cancel')}</button>
        {#if face}<button type="button" class="primary" aria-busy={busy} onclick={() => show(true)} use:focus>{t('Use {name}', { name: passkeyName })}</button>
        {:else}<button class="primary" disabled={busy || !password}>{t('Confirm')}</button>{/if}
      </div>
      {#if hasPasskey()}<button type="button" class="plain" onclick={() => show(!face)}>{face ? t('Use the password') : t('Use {name}', { name: passkeyName })}</button>{/if}
    </form></div>
  </div>
{/if}

{#if dialog.passkey && !dialog.password}
  <div class="scrim" out:fade={{ duration: 180 }}>
    <div class="dlg" role="dialog" aria-modal="true" aria-labelledby="pk-title" use:trap out:leave><form class="sheet glass-sheet" onsubmit={useFromNow}>
      <span class="ib big"><Icon name={passkeyIcon} size={32} /></span>
      <h2 id="pk-title">{t('Use {name} in place of the password?', { name: passkeyName })}</h2>
      <p class="muted small">{t('To confirm and to sign in, on this device. You can change it in Settings.')}</p>
      {#if dialog.passkey.totp && !dialog.passkey.question}
        <label for="pk-code">{t('Authenticator app or recovery code')}</label>
        <input id="pk-code" bind:value={code} autocomplete="one-time-code" autocapitalize="characters" spellcheck="false" maxlength="20" required use:focus />
      {/if}
      {#if error}<p class="err small" role="alert">{error}</p>{/if}
      <div class="actions">
        <button type="button" onclick={() => closeOffer(true)}>{t('Not now')}</button>
        <button class="primary" aria-busy={busy} use:focus={!dialog.passkey.totp}>{t('Use {name}', { name: passkeyName })}</button>
      </div>
    </form></div>
  </div>
{/if}

{#if dialog.confirm}
  <div class="scrim" out:fade={{ duration: 180 }}>
    <div class="sheet glass-sheet" role="alertdialog" out:leave aria-modal="true" aria-labelledby="c-title" use:trap>
      <h2 id="c-title">{dialog.confirm.title}</h2>
      <p class="muted">{dialog.confirm.message}</p>
      <div class="actions">
        <!-- a destructive action never gets the initial focus: Enter must not trigger it -->
        <button onclick={() => closeConfirm(false)} use:focus={dialog.confirm.danger}>{t('Cancel')}</button>
        <button class={dialog.confirm.danger ? 'danger solid' : 'primary'} onclick={() => closeConfirm(true)} use:focus={!dialog.confirm.danger}>{dialog.confirm.action}</button>
      </div>
    </div>
  </div>
{/if}

{#if dialog.input}
  <div class="scrim" out:fade={{ duration: 180 }}>
    <div class="dlg" role="dialog" aria-modal="true" aria-labelledby="in-title" use:trap={cancelInput} out:leave><form class="sheet glass-sheet" onsubmit={submitInput}>
      <h2 id="in-title">{dialog.input.title}</h2>
      {#if dialog.input.message}<p class="muted small">{dialog.input.message}</p>{/if}
      <input type="text" bind:value={dialog.input.value} placeholder={dialog.input.placeholder} aria-label={dialog.input.title} use:focus />
      <div class="actions">
        <button type="button" onclick={cancelInput}>{t('Cancel')}</button>
        <button class="primary">{dialog.input.action}</button>
      </div>
    </form></div>
  </div>
{/if}

<div class="toasts" aria-live="polite">
  {#each toasts as t (t.id)}
    <div class="toast glass-sheet {t.level}" animate:flip={{ duration: reduce ? 0 : 280, easing: cubicOut }} in:fly={{ y: reduce ? 0 : -12, duration: 320, easing: cubicOut }} out:away use:swipe={t}><span class="tdot"></span>{t.text}</div>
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
  .toast { pointer-events: auto; touch-action: none; user-select: none; -webkit-user-select: none; color: var(--text); padding: 12px 18px; border-radius: var(--pill); font-size: var(--fs-sub); font-weight: 500; display: flex; align-items: center; gap: 10px; --t: var(--accent); }
  .tdot { width: 8px; height: 8px; border-radius: 50%; background: var(--t); flex-shrink: 0; box-shadow: 0 0 8px var(--t); }
  .toast.ok { --t: var(--ok); }
  .toast.warn { --t: var(--warn); }
  .toast.error { --t: var(--bad); }
  @keyframes fade { from { opacity: 0; } }
  @keyframes pop { from { opacity: 0; transform: scale(0.95) translateY(6px); } }
  /* reduced motion keeps the fade (it says "something appeared"), only the movement goes */
  @media (prefers-reduced-motion: reduce) { .scrim, .sheet { animation: fade var(--dur-2) var(--ease) !important; } }
</style>
