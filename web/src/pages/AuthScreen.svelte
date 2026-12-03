<script lang="ts">
  import { post } from '../lib/api'
  import { auth, live, navigate } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'

  let code = $state('')
  let password = $state('')
  let password2 = $state('')
  let error = $state('')
  let busy = $state(false)
  let needTotp = $state(false)
  let totp = $state('')

  async function submit(e: SubmitEvent) {
    e.preventDefault()
    error = ''
    if (auth.setup && password !== password2) { error = 'Le due password non coincidono'; return }
    busy = true
    try {
      const first = auth.setup
      if (first) await post('/api/auth/setup', { code, password })
      else await post('/api/auth/login', { password, code: needTotp ? totp : undefined })
      password = password2 = totp = ''
      needTotp = false
      // setup wizard, last step: offer the optional second factor
      if (first) { sessionStorage.setItem('pcc.offer2fa', '1'); navigate('/settings') }
      await auth.refresh()
    } catch (e: any) {
      if (e.data?.totp) { if (needTotp) totp = ''; needTotp = true }
      error = e.message
    } finally {
      busy = false
    }
  }
</script>

<main>
  <form onsubmit={submit}>
    <div class="mark"><Icon name="desktop" size={34} /></div>
    <h1>{auth.machine || 'PC Control Center'}</h1>
    {#if !live.online}
      <p class="muted">Il PC non risponde: potrebbe essere spento, in sospensione o senza rete.</p>
      <button type="button" onclick={() => auth.refresh()}>Riprova</button>
    {:else if auth.paused}
      <p class="muted">L'accesso remoto è in pausa. Riattivalo dall'icona nell'area di notifica del PC.</p>
      <button type="button" onclick={() => auth.refresh()}>Riprova</button>
    {:else}
      {#if auth.setup}
        <p class="muted">Prima configurazione. Inserisci il codice mostrato sul PC (icona PC Control Center nell'area di notifica) e scegli una password.</p>
        <div>
          <label for="code">Codice di configurazione</label>
          <input id="code" bind:value={code} autocomplete="one-time-code" autocapitalize="characters" spellcheck="false" maxlength="12" required />
        </div>
      {/if}
      <div>
        <label for="pw">{auth.setup ? 'Nuova password (almeno 10 caratteri)' : 'Password'}</label>
        <input id="pw" type="password" bind:value={password} autocomplete={auth.setup ? 'new-password' : 'current-password'} required />
      </div>
      {#if needTotp}
        <div>
          <label for="totp">Codice dell'app di autenticazione o di recupero</label>
          <!-- svelte-ignore a11y_autofocus -->
          <input id="totp" bind:value={totp} autocomplete="one-time-code" inputmode="numeric" spellcheck="false" maxlength="12" required autofocus />
        </div>
      {/if}
      {#if auth.setup}
        <div>
          <label for="pw2">Ripeti la password</label>
          <input id="pw2" type="password" bind:value={password2} autocomplete="new-password" required />
        </div>
      {/if}
      {#if error}<p class="error" role="alert">{error}</p>{/if}
      <button class="primary" disabled={busy}>{auth.setup ? 'Configura e accedi' : 'Accedi'}</button>
    {/if}
  </form>
</main>

<style>
  main { min-height: 100%; display: grid; place-items: center; padding: calc(24px + var(--safe-t)) 20px calc(24px + var(--safe-b)); }
  main { background: radial-gradient(60% 50% at 50% 35%, color-mix(in srgb, var(--accent) 12%, transparent), transparent 70%); }
  form { width: min(360px, 100%); display: grid; gap: 16px; text-align: left; animation: rise var(--dur-3) var(--ease-out) backwards; }
  .mark { width: 64px; height: 64px; border-radius: 18px; background: var(--surface); display: grid; place-items: center; color: var(--accent); box-shadow: var(--hairline), var(--lift); }
  h1 { font-size: 28px; }
  .error { color: var(--bad); font-size: 14px; }
  button.primary { min-height: 46px; margin-top: 4px; }
</style>
