<script lang="ts">
  import { untrack } from 'svelte'
  import { post, ApiError } from './api'
  import { dialog, toasts, dismiss, type Toast } from './confirm.svelte'
  import { canPasskey, passkeyName, passkeyIcon, passkeyError, hasPasskey, prefersPassword, preferPassword, confirmWithPasskey, offerPasskey, addPasskey } from './passkey.svelte'
  import Icon from './Icon.svelte'
  import Slide from './Slide.svelte'
  import { flip } from 'svelte/animate'
  import { cubicOut } from 'svelte/easing'
  import { drag, FLICK, Mover, project, reduce, rubber, shake, tick } from './motion'
  import { above, rise, sink } from './sheet'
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
      password = ''
      shake(box)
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
      shake(box)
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

  let box: HTMLElement | undefined = $state()

  // a notice grows out of the edge of the screen, as the island of an iPhone does, and goes back into it: the lower edge, where it does not
  // cover the title of the page; the upper one over a panel (not one that is closing: inert), the keyboard, the remote desktop and the bars and cards at the bottom of a page (Files, Ai), which need the lower part (--from: 1 lower, -1 upper).
  // A flick towards its edge sends it away; pulled the other way it resists and settles back. Hovered or held, it stays
  const from = (node: HTMLElement) => +getComputedStyle(node).getPropertyValue('--from') || -1
  const pill = (node: HTMLElement, k: number, side: number) => { // k: 1 closed, a small pill at its edge; 0 open
    const w = node.offsetWidth, h = node.offsetHeight, near = Math.max(0, k * 4).toFixed(1), far = Math.max(0, k * (h - 34)).toFixed(1)
    return `inset(${side < 0 ? near : far}px ${Math.max(0, (k * (w - 96)) / 2).toFixed(1)}px ${side < 0 ? far : near}px round ${(26 - 9 * k).toFixed(1)}px)`
  }
  function island(node: HTMLElement, t: Toast) {
    if (t.level === 'error') tick(24)
    const inner = node.firstElementChild as HTMLElement, side = from(node)
    if (reduce) node.animate({ opacity: [0, 1] }, 200)
    else {
      const open = new Mover(1, [[node, k => ({ clipPath: pill(node, k, side), scale: (1 - 0.06 * k).toFixed(3), translate: `0 ${(14 * side * k).toFixed(1)}px`, opacity: String(Math.min(1, (1 - k) * 8)) })], [inner, k => ({ opacity: String(Math.max(0, 1 - k * 1.7)) })]], 0.002)
      open.to(0, { damping: 0.7, response: 0.46 }).then(done => { if (done) open.clear() })
    }
    let hover = false
    const y = new Mover(0, [[node, y => ({ transform: `translateY(${y.toFixed(1)}px)` })]])
    const off = drag(node, {
      axis: 'y', mouse: true, can: () => true,
      start: () => { t.held = true },
      move: d => y.set(d * side > 0 ? d : rubber(d, 70)),
      end: (d, v) => {
        if (d * side > 0 && (d + project(v)) * side > node.offsetHeight / 2) { node.dataset.gone = '1'; dismiss(t.id) }
        else { y.to(0, FLICK); t.held = hover }
      },
    })
    const enter = (e: PointerEvent) => { if (e.pointerType === 'mouse') hover = t.held = true }
    const exit = (e: PointerEvent) => { if (e.pointerType === 'mouse') hover = t.held = false }
    node.addEventListener('pointerenter', enter)
    node.addEventListener('pointerleave', exit)
    return { destroy: off }
  }
  function away(node: HTMLElement) {
    if (reduce) return { duration: 160, css: (t: number) => `opacity: ${t}` }
    const side = from(node)
    if (node.dataset.gone) { const b = node.getBoundingClientRect(), out = 40 + (side < 0 ? b.bottom : innerHeight - b.top); return { duration: 220, easing: cubicOut, css: (_: number, u: number) => `translate: 0 ${side * out * u}px` } }
    return { duration: 260, easing: cubicOut, css: (t: number, u: number) => `clip-path: ${pill(node, u, side)}; translate: 0 ${14 * side * u}px; opacity: ${Math.min(1, t * 3)}` }
  }
</script>

<!-- the page changed under them (the swipe from the edge of Safari): the answer is no -->
<svelte:window onpopstate={() => { if (dialog.password) cancelPassword(); if (dialog.passkey) closeOffer(true); if (dialog.input) cancelInput(); if (dialog.confirm) closeConfirm(false) }} />

{#if dialog.password}
  <div class="scrim" out:sink></div>
  <div class="dlg glass-sheet" role="dialog" aria-modal="true" aria-labelledby="pw-title" bind:this={box} use:above use:rise={{ onclose: cancelPassword }} use:trap={cancelPassword} out:sink><form onsubmit={submitPassword}>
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
{/if}

{#if dialog.passkey && !dialog.password}
  <div class="scrim" out:sink></div>
  <div class="dlg glass-sheet" role="dialog" aria-modal="true" aria-labelledby="pk-title" bind:this={box} use:above use:rise={{ onclose: () => closeOffer(true) }} use:trap={() => closeOffer(true)} out:sink><form onsubmit={useFromNow}>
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
{/if}

{#if dialog.confirm}
  <div class="scrim" out:sink></div>
  <div class="dlg glass-sheet" role="alertdialog" aria-modal="true" aria-labelledby="c-title" use:rise={{ onclose: () => closeConfirm(false) }} use:trap={() => closeConfirm(false)} out:sink>
    <h2 id="c-title">{dialog.confirm.title}</h2>
    <p class="muted">{dialog.confirm.message}</p>
    {#if dialog.confirm.slide && matchMedia('(pointer: coarse)').matches}
      <Slide label={dialog.confirm.slide} action={dialog.confirm.action} onslide={() => closeConfirm(true)} />
      <button class="wide" onclick={() => closeConfirm(false)} use:focus>{t('Cancel')}</button>
    {:else}
    <div class="actions">
      <!-- a destructive action never gets the initial focus: Enter must not trigger it -->
      <button onclick={() => closeConfirm(false)} use:focus={dialog.confirm.danger}>{t('Cancel')}</button>
      <button class={dialog.confirm.danger ? 'danger solid' : 'primary'} onclick={() => closeConfirm(true)} use:focus={!dialog.confirm.danger}>{dialog.confirm.action}</button>
    </div>
    {/if}
  </div>
{/if}

{#if dialog.input}
  <div class="scrim" out:sink></div>
  <div class="dlg glass-sheet" role="dialog" aria-modal="true" aria-labelledby="in-title" use:above use:rise={{ onclose: cancelInput }} use:trap={cancelInput} out:sink><form onsubmit={submitInput}>
      <h2 id="in-title">{dialog.input.title}</h2>
      {#if dialog.input.message}<p class="muted small">{dialog.input.message}</p>{/if}
      <input type="text" bind:value={dialog.input.value} placeholder={dialog.input.placeholder} aria-label={dialog.input.title} use:focus />
      <div class="actions">
        <button type="button" onclick={cancelInput}>{t('Cancel')}</button>
        <button class="primary">{dialog.input.action}</button>
      </div>
  </form></div>
{/if}

<div class="toasts" aria-live="polite">
  {#each toasts as t (t.id)}
    <div class="toast {t.level}" animate:flip={{ duration: reduce ? 0 : 280, easing: cubicOut }} out:away use:island={t}><span class="in"><span class="tdot"></span>{t.text}</span></div>
  {/each}
</div>

<style>
  /* a question needs the whole attention: the page dims, and nothing of it can be touched */
  .scrim { position: fixed; inset: 0; z-index: 100; background: var(--scrim); touch-action: none; }
  .dlg { --kb: 0px; position: fixed; z-index: 101; inset: var(--safe-t) 0 var(--kb); margin: auto; width: min(360px, calc(100% - 40px)); height: fit-content; max-height: calc(100% - var(--kb) - 24px); overflow-y: auto; overscroll-behavior: contain; border-radius: 34px; padding: 24px 20px 18px; touch-action: none; }
  .dlg, .dlg form { display: grid; grid-template-columns: minmax(0, 1fr); gap: 10px; }
  .dlg h2 { font-size: var(--fs-head); font-weight: 680; padding: 0 4px; }
  .dlg h2, .dlg p { overflow-wrap: anywhere; } /* a file name may have no spaces */
  .dlg p { padding: 0 4px; }
  .dlg input { margin-top: 4px; }
  .actions { display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 10px; margin-top: 10px; }
  .actions button, .wide { min-height: 48px; }
  .err { color: var(--bad); }
  .toasts { position: fixed; z-index: 120; --from: -1; left: calc(50% + var(--rail) / 2); transform: translateX(-50%); top: calc(max(var(--safe-t), 4px) + 8px); display: grid; justify-items: center; gap: 8px; width: min(420px, calc(100% - var(--rail) - 24px)); pointer-events: none; filter: drop-shadow(0 12px 22px rgba(0, 0, 0, 0.32)); }
  .toasts:empty { display: none; }
  :global(html:not(:has(.view.whole, [aria-modal='true']:not([inert]), .strip.glass-bar:not([inert]), .uploads, .asks, input:focus, textarea:focus))) .toasts { --from: 1; top: auto; bottom: calc(max(var(--safe-b), 8px) + 12px); }
  @media (max-width: 600px) and (min-height: 501px) { :global(html:not(:has(.view.whole, [aria-modal='true']:not([inert]), .strip.glass-bar:not([inert]), .uploads, .asks, input:focus, textarea:focus))) .toasts { bottom: calc(86px + var(--safe-b)); } }
  .toast { pointer-events: auto; touch-action: none; user-select: none; -webkit-user-select: none; cursor: default; max-width: 100%; color: #fff; background: #000; padding: 14px 22px 14px 18px; border-radius: 26px; font-size: var(--fs-sub); font-weight: 540; box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.09); --t: #4aa3ff; overflow-wrap: anywhere; }
  .in { display: flex; align-items: center; gap: 11px; }
  .tdot { width: 9px; height: 9px; border-radius: 50%; background: var(--t); flex-shrink: 0; box-shadow: 0 0 10px var(--t); }
  .toast.ok { --t: #30d158; }
  .toast.warn { --t: #ffd60a; }
  .toast.error { --t: #ff453a; }
</style>
