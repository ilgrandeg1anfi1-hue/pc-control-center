<script lang="ts">
  import { seg } from '../lib/motion'
  import Icon from '../lib/Icon.svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { applyTheme, theme, auth } from '../lib/state.svelte'
  import { onMount } from 'svelte'
  import TotpSetup from '../lib/TotpSetup.svelte'
  import RemoteAccess from '../lib/RemoteAccess.svelte'
  import Sessions from '../lib/Sessions.svelte'

  let idle = $state(30)
  let autostart = $state<boolean | null>(null) // null: not installed as a service (development run)
  let uploadMax = $state<number | null>(null)
  let protect = $state(true)
  let winToasts = $state<boolean | null>(null)
  let current = $state('')
  let next = $state('')
  let next2 = $state('')

  type Upd = { current: string; latest: string | null; notes: string | null; page: string | null; available: boolean; checkedAt: number | null; error: string | null; installing: boolean; canInstall: boolean }
  let upd = $state<Upd | null>(null)
  let checking = $state(false)

  let source = $state('auto')
  let limits = $state({ cpuTemp: 90, gpuTemp: 85, ram: 92, diskFree: 8 })
  const sources = [['auto', 'Automatica'], ['hwinfo', 'Solo HWiNFO'], ['lhm', 'LibreHardwareMonitor'], ['basic', 'Solo Windows']]

  onMount(() => {
    // setup wizard, last step: bring the optional second factor into view
    if (sessionStorage.getItem('pcc.offer2fa')) { sessionStorage.removeItem('pcc.offer2fa'); setTimeout(() => document.getElementById('2fa')?.scrollIntoView({ block: 'start' }), 300) }
    get('/api/u/context/settings').then(r => (winToasts = r.toasts)).catch(() => {})
    attempt(async () => { const r = await get('/api/settings'); idle = r.idleMinutes; autostart = r.autostart ?? null })
    attempt(async () => { upd = await get('/api/update') })
    attempt(async () => { const r = await get('/api/monitor/settings'); source = r.source; limits = r.thresholds })
    get('/api/u/files/roots').then(r => { uploadMax = r.uploadMaxMb; protect = r.protectSystem }).catch(() => {})
  })

  async function saveMonitor() {
    if (Object.values(limits).some(empty)) { toast('Compila tutte le soglie', 'error'); return }
    const t = Object.fromEntries(Object.entries(limits).map(([k, v]) => [k, Number(v)]))
    await attempt(() => post('/api/monitor/settings', { source, thresholds: t }), 'Salvato')
  }

  // an emptied number field reads as null and Number(null) is 0: refuse it instead of saving 0
  const empty = (v: unknown) => v == null || v === ''
  async function saveUpload() {
    if (empty(uploadMax)) { toast('Inserisci il limite in MB', 'error'); return }
    await attempt(() => post('/api/u/files/settings', { uploadMaxMb: Number(uploadMax), protectSystem: protect }), 'Salvato')
  }

  async function setAutostart(on: boolean) {
    if (await attempt(() => post('/api/settings', { autostart: on }), on ? 'Si avvierà con Windows' : 'Non si avvierà più con Windows') === undefined) autostart = !on
  }

  async function checkUpdate() {
    checking = true
    const r = await attempt(() => post('/api/update/check'))
    if (r) upd = r
    checking = false
  }

  async function installUpdate() {
    if (!upd?.latest || !(await confirm(`Installare la versione ${upd.latest}?`, 'PC Control Center si chiude e riparte da solo: la connessione si interrompe per circa un minuto. Impostazioni e dati restano; se la nuova versione non parte, torna quella attuale.', 'Installa'))) return
    const r = await attempt(() => post('/api/update/install'), 'Aggiornamento avviato: ricarica la pagina tra un minuto')
    if (r) upd = r
  }

  async function saveIdle() {
    if (empty(idle)) { toast('Inserisci i minuti', 'error'); return }
    await attempt(() => post('/api/settings', { idleMinutes: Number(idle) }), 'Salvato')
  }

  async function changePassword(e: SubmitEvent) {
    e.preventDefault()
    if (next !== next2) { toast('Le due password non coincidono', 'error'); return }
    const ok = await attempt(() => post('/api/auth/password', { current, password: next }), 'Password cambiata. Le altre sessioni sono state chiuse.')
    if (ok !== undefined) current = next = next2 = ''
  }

  async function logout() {
    await attempt(() => post('/api/auth/logout'))
    await auth.refresh()
  }
</script>

<div class="page narrow">
  <div class="page-head"><h1>Impostazioni</h1></div>

  <h3 class="section-title"><span class="ib" style="--ib: var(--m-net)"><Icon name="signal" size={13} stroke={2.4} /></span>Accesso dal telefono</h3>
  <RemoteAccess />

  <h3 class="section-title"><span class="ib" style="--ib: var(--c-ai)"><Icon name="eye" size={13} stroke={2.4} /></span>Aspetto</h3>
  <div class="group">
    <div class="row">
      <span class="grow">Tema</span>
      <div class="seg" use:seg role="group" aria-label="Tema">
        {#each [['dark', 'Scuro'], ['light', 'Chiaro'], ['system', 'Sistema']] as [v, l]}
          <button aria-pressed={theme.value === v} onclick={() => applyTheme(v as any)}>{l}</button>
        {/each}
      </div>
    </div>
  </div>

  <h3 class="section-title"><span class="ib" style="--ib: var(--m-temp)"><Icon name="cpu" size={13} stroke={2.4} /></span>Monitoraggio</h3>
  <div class="group">
    <div class="row">
      <label class="grow" for="src" style="margin:0;color:var(--text);font-size:15px">Fonte dei sensori</label>
      <select id="src" style="width:auto;max-width:55%" bind:value={source}>{#each sources as [v, l]}<option value={v}>{l}</option>{/each}</select>
    </div>
    {#each [['cpuTemp', 'Avvisa se la CPU supera (°C)', 40, 110], ['gpuTemp', 'Avvisa se la GPU supera (°C)', 40, 110], ['ram', 'Avvisa se la memoria in uso supera (%)', 50, 100], ['diskFree', 'Avvisa se lo spazio libero scende sotto (%)', 1, 50]] as [k, l, min, max]}
      <div class="row">
        <label class="grow" for={'t-' + k} style="margin:0;color:var(--text);font-size:15px">{l}</label>
        <input id={'t-' + k} class="short num" type="number" {min} {max} bind:value={(limits as any)[k]} />
      </div>
    {/each}
    <div class="row"><span class="grow small muted">Automatica usa HWiNFO quando condivide i sensori, altrimenti LibreHardwareMonitor. Gli avvisi partono dopo 30 secondi sopra soglia.</span><button onclick={saveMonitor} aria-label="Salva monitoraggio">Salva</button></div>
  </div>

  {#if uploadMax !== null}
    <h3 class="section-title"><span class="ib" style="--ib: var(--c-files)"><Icon name="folder" size={13} stroke={2.4} /></span>File</h3>
    <div class="group">
      <div class="row">
        <label class="grow" for="upmax" style="margin:0;color:var(--text);font-size:15px">Dimensione massima di un file caricato (MB)</label>
        <input id="upmax" class="short num" type="number" min="1" max="1048576" bind:value={uploadMax} />
      </div>
      <div class="row">
        <label class="grow" for="protect" style="margin:0;color:var(--text);font-size:15px">Proteggi Windows, Programmi e i profili degli altri utenti</label>
        <input id="protect" type="checkbox" role="switch" bind:checked={protect} />
      </div>
      <div class="row"><span class="grow small muted">Con la protezione attiva il file manager può leggere queste cartelle ma non modificarle.</span><button onclick={saveUpload} aria-label="Salva file">Salva</button></div>
    </div>
  {/if}

  {#if winToasts !== null}
    <h3 class="section-title"><span class="ib" style="--ib: var(--c-dash)"><Icon name="now" size={13} stroke={2.4} /></span>Adesso</h3>
    <div class="group">
      <label class="row">
        <span class="grow"><span>Mostra le notifiche di Windows</span><span class="faint small block">Nella schermata Adesso compaiono i messaggi arrivati sul PC (WhatsApp, Discord e altre app), letti solo da questo PC.</span></span>
        <input type="checkbox" role="switch" checked={winToasts} onchange={e => { const on = e.currentTarget.checked; attempt(() => post('/api/u/context/settings', { toasts: on }), on ? 'Notifiche di Windows attive' : 'Notifiche di Windows nascoste').then(r => { if (r === undefined) winToasts = !on; else winToasts = on }) }} />
      </label>
    </div>
  {/if}

  {#if autostart !== null}
    <h3 class="section-title"><span class="ib" style="--ib: var(--ok)"><Icon name="power" size={13} stroke={2.4} /></span>Avvio</h3>
    <div class="group">
      <label class="row">
        <span class="grow"><span>Avvia con Windows</span><span class="faint small block">{autostart ? "Il sito è raggiungibile appena il PC si accende, anche dopo un'accensione da remoto." : "Dopo un'accensione da remoto il PC si accende ma questo sito no: servirà avviarlo dal PC."}</span></span>
        <input type="checkbox" role="switch" checked={autostart} onchange={e => setAutostart((autostart = e.currentTarget.checked))} />
      </label>
    </div>
  {/if}

  {#if upd}
    <h3 class="section-title"><span class="ib" style="--ib: var(--accent)"><Icon name="download" size={13} stroke={2.4} /></span>Aggiornamenti</h3>
    <div class="group">
      <div class="row">
        <span class="grow"><span>Versione {upd.current}</span><span class="faint small block">{upd.error ?? (upd.available ? `Disponibile la versione ${upd.latest}` : upd.checkedAt ? 'È la versione più recente' : 'Controllo automatico una volta al giorno su GitHub')}</span></span>
        <button onclick={checkUpdate} disabled={checking || upd.installing} aria-label="Controlla aggiornamenti">{checking ? 'Controllo…' : 'Controlla'}</button>
      </div>
      {#if upd.available}
        {#if upd.notes}<div class="row"><pre class="notes small muted">{upd.notes}</pre></div>{/if}
        {#if upd.canInstall}
          <button class="row" onclick={installUpdate} disabled={upd.installing}>{upd.installing ? 'Aggiornamento in corso…' : `Installa la versione ${upd.latest}`}</button>
        {:else if upd.page}
          <a class="row" href={upd.page} target="_blank" rel="noopener noreferrer">Scarica la versione {upd.latest}</a>
        {/if}
      {/if}
    </div>
  {/if}

  <h3 class="section-title"><span class="ib" style="--ib: var(--c-desk)"><Icon name="desktop" size={13} stroke={2.4} /></span>Dispositivi connessi</h3>
  <Sessions />

  <h3 class="section-title"><span class="ib" style="--ib: var(--c-gear)"><Icon name="lock" size={13} stroke={2.4} /></span>Sessione</h3>
  <div class="group">
    <div class="row">
      <label class="grow" for="idle" style="margin:0;color:var(--text);font-size:15px">Disconnetti dopo minuti di inattività</label>
      <input id="idle" class="short num" type="number" min="5" max="720" bind:value={idle} />
      <button onclick={saveIdle} aria-label="Salva sessione">Salva</button>
    </div>
    <button class="row danger" onclick={logout}>Esci da questo dispositivo</button>
  </div>

  <h3 class="section-title"><span class="ib" style="--ib: var(--warn)"><Icon name="lock" size={13} stroke={2.4} /></span>Password</h3>
  <form class="card stack" onsubmit={changePassword}>
    <div><label for="cur">Password attuale</label><input id="cur" type="password" bind:value={current} autocomplete="current-password" required /></div>
    <div><label for="new">Nuova password (almeno 10 caratteri)</label><input id="new" type="password" bind:value={next} autocomplete="new-password" required /></div>
    <div><label for="new2">Ripeti la nuova password</label><input id="new2" type="password" bind:value={next2} autocomplete="new-password" required /></div>
    <div><button class="primary">Cambia password</button></div>
  </form>
  <p class="small muted note">Password dimenticata? Si reimposta solo dal PC: icona PC Control Center nell'area di notifica → Reimposta password. Il reset disattiva anche la verifica in due passaggi.</p>

  <h3 class="section-title" id="2fa"><span class="ib" style="--ib: var(--accent)"><Icon name="shield" size={13} stroke={2.4} /></span>Verifica in due passaggi</h3>
  <TotpSetup />
</div>

<style>
  .block { display: block; margin-top: 1px; }
  .narrow { max-width: 720px; }
  .short { width: 90px; }
  .group .row.danger { color: var(--bad); }
  .note { margin: 10px 16px; }
  .notes { margin: 0; white-space: pre-wrap; font: inherit; max-height: 220px; overflow: auto; }
  .section-title { display: flex; align-items: center; gap: 8px; }
  .section-title .ib { width: 22px; height: 22px; border-radius: 7px; }
</style>
