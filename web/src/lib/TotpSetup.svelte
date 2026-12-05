<script lang="ts">
  // Optional second factor: set up with a QR code (PC screen) or the otpauth link (same phone), recovery codes shown once.
  import { onMount } from 'svelte'
  import type qrcodeGen from 'qrcode-generator'
  import { get, post } from './api'
  import { attempt, confirm, toast } from './confirm.svelte'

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
    if (!(await confirm('Disattivare la verifica in due passaggi?', 'Per accedere basterà di nuovo la sola password.', 'Disattiva', true))) return
    if (await attempt(() => post('/api/auth/totp/disable', { code: code.trim() }), 'Verifica in due passaggi disattivata') !== undefined) { disabling = false; code = ''; load() }
  }
  async function copy() {
    try { await navigator.clipboard.writeText(recovery!.join('\n')); toast('Codici copiati', 'ok') } catch { toast('Copia non disponibile: trascrivili', 'warn') }
  }
</script>

<div class="group">
  {#if recovery}
    <div class="row col">
      <b>Codici di recupero</b>
      <span class="muted small">Ognuno vale una volta, al posto del codice dell'app, se perdi il telefono. Salvali ora: non verranno più mostrati.</span>
      <ol class="codes mono">{#each recovery as c}<li>{c}</li>{/each}</ol>
      <div class="actions"><button onclick={copy}>Copia</button><button class="primary" onclick={() => (recovery = null)}>Li ho salvati</button></div>
    </div>
  {:else if setup}
    <form class="row col" onsubmit={enable}>
      <span class="muted small">Aggiungi questo account alla tua app di autenticazione (Password di iPhone, Google Authenticator, 1Password…), poi scrivi il codice a 6 cifre che mostra.</span>
      {#if qr}
        <svg class="qr" viewBox="-2 -2 {qr.n + 4} {qr.n + 4}" role="img" aria-label="Codice QR per l'app di autenticazione"><rect x="-2" y="-2" width={qr.n + 4} height={qr.n + 4} fill="#fff" /><path d={qr.d} fill="#000" /></svg>
      {/if}
      <a class="plain" href={setup.uri}>Sei sul telefono? Aggiungi direttamente</a>
      <span class="small muted">Chiave manuale: <span class="mono sel">{setup.secret.match(/.{1,4}/g)?.join(' ')}</span></span>
      <label for="totp-code">Codice di verifica</label>
      <input id="totp-code" class="short num" bind:value={code} inputmode="numeric" autocomplete="one-time-code" maxlength="7" required />
      <div class="actions"><button type="button" onclick={() => (setup = null)}>Annulla</button><button class="primary">Attiva</button></div>
    </form>
  {:else if disabling}
    <form class="row col" onsubmit={disable}>
      <label for="totp-off">Per disattivarla scrivi il codice dell'app di autenticazione, o un codice di recupero</label>
      <input id="totp-off" class="short num" bind:value={code} autocomplete="one-time-code" maxlength="20" required />
      <div class="actions"><button type="button" onclick={() => { disabling = false; code = '' }}>Annulla</button><button class="danger solid">Disattiva</button></div>
    </form>
  {:else if info}
    <div class="row">
      <div class="grow">
        <div>Verifica in due passaggi</div>
        <div class="faint small">{info.enabled ? `Attiva. Codici di recupero rimasti: ${info.recoveryLeft}` : 'Al login, oltre alla password, chiede un codice dall\'app di autenticazione del telefono.'}</div>
      </div>
      {#if info.enabled}<button class="danger" onclick={() => { disabling = true; code = '' }}>Disattiva</button>{:else}<button class="primary" onclick={begin}>Attiva</button>{/if}
    </div>
  {/if}
</div>

<style>
  .col { display: grid; gap: 10px; justify-items: start; }
  .qr { width: 200px; height: 200px; border-radius: 8px; }
  .codes { columns: 2; margin: 4px 0; padding-left: 22px; font-size: 15px; line-height: 1.8; }
  .sel { user-select: all; }
  .actions { display: flex; gap: 8px; justify-self: end; }
</style>
