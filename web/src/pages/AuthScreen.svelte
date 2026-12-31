<script lang="ts">
  import { post } from '../lib/api'
  import { auth, live, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { shake } from '../lib/motion'
  import { above } from '../lib/sheet'
  import { hasPasskey, passkeyError, passkeyIcon, passkeyName, signInWithPasskey } from '../lib/passkey.svelte'
  import { t } from '../lib/i18n'

  let code = $state('')
  let password = $state('')
  let password2 = $state('')
  let error = $state('')
  let form: HTMLFormElement | undefined = $state()
  $effect(() => { if (error) shake(form) })
  let busy = $state(false)
  let needTotp = $state(false)
  let totp = $state('')
  let remember = $state(true)
  let withPassword = $state(false)
  const face = $derived(hasPasskey() && !withPassword)

  async function useFace() {
    error = ''
    busy = true
    try { await signInWithPasskey(auth.remember && remember); await auth.refresh(true) }
    catch (e: any) { error = passkeyError(e) }
    finally { busy = false }
  }

  async function submit(e: SubmitEvent) {
    e.preventDefault()
    error = ''
    if (auth.setup && password !== password2) { error = t('The two passwords do not match'); return }
    busy = true
    try {
      const first = auth.setup
      const stay = auth.remember && remember
      if (first) await post('/api/auth/setup', { code, password, remember: stay })
      else await post('/api/auth/login', { password, code: needTotp ? totp : undefined, remember: stay })
      password = password2 = totp = ''
      needTotp = false
      // setup wizard, last step: offer the optional second factor
      if (first) navigate('/settings/two-step') // the wizard ends on the optional second factor
      await auth.refresh(true)
    } catch (e: any) {
      if (e.data?.totp) { if (needTotp) totp = ''; needTotp = true }
      error = e.message
    } finally {
      busy = false
    }
  }
</script>

<main use:above>
  <form onsubmit={submit} bind:this={form}>
    <div class="head"><span class="mark"><Icon name="desktop" size={42} stroke={1.7} /></span>
    <h1>{auth.machine || 'PC Control Center'}</h1></div>
    {#if !live.online}
      <p class="muted">{t('The PC does not respond: it may be off, asleep or offline.')}</p>
      <button type="button" onclick={() => auth.refresh()}>{t('Try again')}</button>
    {:else if auth.paused}
      <p class="muted">{t('Remote access is paused. Turn it back on from the icon in the PC notification area.')}</p>
      <button type="button" onclick={() => auth.refresh()}>{t('Try again')}</button>
    {:else}
      {#if auth.setup}
        <p class="muted">{t('First setup. Enter the code shown on the PC (the PC Control Center icon in the notification area) and choose a password.')}</p>
        <div>
          <label for="code">{t('Setup code')}</label>
          <input id="code" bind:value={code} autocomplete="one-time-code" autocapitalize="characters" spellcheck="false" maxlength="12" required />
        </div>
      {/if}
      {#if !face}<div>
        <label for="pw">{auth.setup ? t('New password (at least 10 characters)') : t('Password')}</label>
        <input id="pw" type="password" bind:value={password} autocomplete={auth.setup ? 'new-password' : 'current-password'} required />
      </div>{/if}
      {#if needTotp}
        <div>
          <label for="totp">{t('Authenticator app or recovery code')}</label>
          <!-- svelte-ignore a11y_autofocus -->
          <input id="totp" bind:value={totp} autocomplete="one-time-code" autocapitalize="characters" spellcheck="false" maxlength="20" required autofocus />
        </div>
      {/if}
      {#if auth.setup}
        <div>
          <label for="pw2">{t('Repeat the password')}</label>
          <input id="pw2" type="password" bind:value={password2} autocomplete="new-password" required />
        </div>
      {/if}
      {#if auth.remember}<label class="stay">{t('Remember this device')}<input type="checkbox" role="switch" bind:checked={remember} /></label>{/if}
      {#if error}<p class="error" role="alert">{error}</p>{/if}
      {#if face}
        <button type="button" class="primary" disabled={busy} onclick={useFace}><Icon name={passkeyIcon} size={20} />{t('Sign in with {name}', { name: passkeyName })}</button>
        <button type="button" class="plain" onclick={() => { withPassword = true; error = '' }}>{t('Use the password')}</button>
      {:else}<button class="primary" disabled={busy}>{auth.setup ? t('Set up and sign in') : t('Sign in')}</button>{/if}
    {/if}
  </form>
</main>

<style>
  main { min-height: calc(100% - var(--kb, 0px)); display: grid; place-items: center; padding: calc(24px + var(--safe-t)) calc(20px + var(--safe-r)) calc(24px + var(--safe-b)) calc(20px + var(--safe-l)); }
  main { background: radial-gradient(60% 50% at 50% 35%, color-mix(in srgb, var(--accent) 12%, transparent), transparent 70%); }
  form { width: min(360px, 100%); display: grid; gap: 16px; text-align: left; }
  .head { display: grid; justify-items: center; gap: 16px; text-align: center; margin-bottom: 10px; }
  .mark { width: 88px; height: 88px; border-radius: 26px; display: grid; place-items: center; color: #fff; background: var(--gloss-lit), var(--accent); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.4), 0 24px 48px -20px color-mix(in srgb, var(--accent) 75%, transparent); }
  h1 { font-size: 30px; }
  .error { color: var(--bad); font-size: 14px; }
  .stay { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin: 0 4px; font-size: var(--fs-body); color: var(--text); }
  button.primary { min-height: 50px; margin-top: 4px; }
</style>
