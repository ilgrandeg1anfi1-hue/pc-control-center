<script lang="ts">
  // Optional second factor: set up with a QR code (PC screen) or the otpauth link (same phone), recovery codes shown once.
  import { onMount } from 'svelte'
  import type qrcodeGen from 'qrcode-generator'
  import { get, post } from './api'
  import { attempt, confirm, toast } from './confirm.svelte'
  import { t } from './i18n'

  let info = $state<{ enabled: boolean; recoveryLeft: number } | null>(null)
  let setup = $state<{ secret: string; uri: string } | null>(null)
  let code = $state('')
  let recovery = $state<string[] | null>(null)
  let disabling = $state(false) // turning it off asks for a current code: a stolen session alone cannot remove it

  const load = async () => (info = await get('/api/auth/totp').catch(() => null))
  onMount(load)

  // the QR encoder (20 kB) is needed only here, once: loaded on demand instead of with every page
  let qrcode = $state.raw<typeof qrcodeGen | null>(null)
  const qr = $derived.by(() => {
    if (!setup || !qrcode) return null
    const q = qrcode(0, 'M')
    q.addData(setup.uri)
    q.make()
    const n = q.getModuleCount()
    let d = ''
    for (let r = 0; r < n; r++) for (let c = 0; c < n; c++) if (q.isDark(r, c)) d += `M${c} ${r}h1v1h-1z`
    return { n, d }
  })

  async function begin() {
    import('qrcode-generator').then(m => (qrcode = m.default), () => {}) // offline: the link and the manual key still work
    setup = (await attempt(() => post('/api/auth/totp/begin'))) ?? null; code = ''
  }
  async function enable(e: SubmitEvent) {
    e.preventDefault()
    const r = await attempt(() => post('/api/auth/totp/enable', { code }))
    if (r) { recovery = r.recovery; setup = null; load() }
  }
  async function disable(e: SubmitEvent) {
    e.preventDefault()
    if (!(await confirm(t('Turn off two-step verification?'), t('To sign in, the password alone will be enough again.'), t('Turn off'), true))) return
    if (await attempt(() => post('/api/auth/totp/disable', { code: code.trim() }), t('Two-step verification turned off')) !== undefined) { disabling = false; code = ''; load() }
  }
  async function copy() {
    try { await navigator.clipboard.writeText(recovery!.join('\n')); toast(t('Codes copied'), 'ok') } catch { toast(t('Copy not available: write them down'), 'warn') }
  }
</script>

<div class="group">
  {#if recovery}
    <div class="row col">
      <b>{t('Recovery codes')}</b>
      <span class="muted small">{t('Each one works once, in place of the app code, if you lose your phone. Save them now: they will not be shown again.')}</span>
      <ol class="codes mono">{#each recovery as c}<li>{c}</li>{/each}</ol>
      <div class="actions"><button onclick={copy}>{t('Copy')}</button><button class="primary" onclick={() => (recovery = null)}>{t('I have saved them')}</button></div>
    </div>
  {:else if setup}
    <form class="row col" onsubmit={enable}>
      <span class="muted small">{t('Add this account to your authenticator app (iPhone Passwords, Google Authenticator, 1Password…), then enter the 6-digit code it shows.')} {t('The other devices will have to sign in again.')}</span>
      {#if qr}
        <svg class="qr" viewBox="-2 -2 {qr.n + 4} {qr.n + 4}" role="img" aria-label={t('QR code for the authenticator app')}><rect x="-2" y="-2" width={qr.n + 4} height={qr.n + 4} fill="#fff" /><path d={qr.d} fill="#000" /></svg>
      {/if}
      <a class="plain" href={setup.uri}>{t('On your phone? Add it directly')}</a>
      <span class="small muted">{t('Manual key:')} <span class="mono sel">{setup.secret.match(/.{1,4}/g)?.join(' ')}</span></span>
      <label for="totp-code">{t('Verification code')}</label>
      <input id="totp-code" class="short num" bind:value={code} inputmode="numeric" autocomplete="one-time-code" maxlength="7" required />
      <div class="actions"><button type="button" onclick={() => (setup = null)}>{t('Cancel')}</button><button class="primary">{t('Enable')}</button></div>
    </form>
  {:else if disabling}
    <form class="row col" onsubmit={disable}>
      <label for="totp-off">{t('To turn it off, enter the code from the authenticator app or a recovery code')}</label>
      <input id="totp-off" class="short num" bind:value={code} autocomplete="one-time-code" maxlength="20" required />
      <div class="actions"><button type="button" onclick={() => { disabling = false; code = '' }}>{t('Cancel')}</button><button class="danger solid">{t('Turn off')}</button></div>
    </form>
  {:else if info}
    <div class="row">
      <div class="grow">
        <div>{t('Two-step verification')}</div>
        <div class="faint small">{info.enabled ? t('Enabled. Recovery codes left: {n}', { n: info.recoveryLeft }) : t("At sign-in, besides the password, it asks for a code from the phone's authenticator app.")}</div>
      </div>
      {#if info.enabled}<button class="danger" onclick={() => { disabling = true; code = '' }}>{t('Turn off')}</button>{:else}<button class="primary" onclick={begin}>{t('Enable')}</button>{/if}
    </div>
  {/if}
</div>

<style>
  .col { display: grid; gap: 10px; justify-items: start; }
  .qr { width: 200px; height: 200px; border-radius: 8px; }
  .codes { display: grid; grid-template-columns: auto auto; column-gap: 44px; margin: 4px 0; padding-left: 28px; font-size: 15px; line-height: 1.8; }
  .sel { user-select: all; }
  .actions { display: flex; gap: 8px; justify-self: end; }
</style>
