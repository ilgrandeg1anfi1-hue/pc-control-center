<script lang="ts">
  import { seg } from '../lib/motion'
  import Icon from '../lib/Icon.svelte'
  import { call, get, post } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { applyTheme, theme, auth, fmt } from '../lib/state.svelte'
  import { onMount } from 'svelte'
  import TotpSetup from '../lib/TotpSetup.svelte'
  import AgentTokensSetup from '../lib/AgentTokensSetup.svelte'
  import RemoteAccess from '../lib/RemoteAccess.svelte'
  import Sessions from '../lib/Sessions.svelte'
  import { canPasskey, offerPasskey, passkeyName } from '../lib/passkey.svelte'
  import { t, lang, languages, setLang, tc } from '../lib/i18n'

  let idle = $state(30)
  let autostart = $state<boolean | null>(null) // null: not installed as a service (development run)
  let uploadMax = $state<number | null>(null)
  let protect = $state(true)
  let winToasts = $state<boolean | null>(null)
  let current = $state('')
  let next = $state('')
  let next2 = $state('')

  type AutoUpd = { enabled: boolean; idleOnly: boolean; idleMinutes: number; quietHoursEnabled: boolean; quietStartHour: number; quietEndHour: number; cooldownMinutes: number; lastDeferReason: string | null; lastFailureAt: number | null }
  type Upd = { current: string; latest: string | null; notes: string | null; page: string | null; available: boolean; checkedAt: number | null; error: string | null; installing: boolean; canInstall: boolean; autoUpdate?: AutoUpd }
  let upd = $state<Upd | null>(null)
  let checking = $state(false)

  type Diag = {
    version: string
    mode: string
    port: number
    machine: string
    uptimeSec: number
    systemUptimeSec: number
    process: { pid: number; workingSetBytes: number; privateBytes: number; threads: number; handles: number }
    database: { bytes: number; walBytes: number; sessions: number; routines: number; agentTokens: number; events: number }
    helpers: {
      serviceMode: boolean
      user: { alive: boolean; pid: number | null; session: number | null }
      desktop: { alive: boolean; pid: number | null; session: number | null }
    }
    streams: { hubClients: number; remoteDesktop: boolean; webcam: boolean; phone: boolean }
    sensors: { source: string; state: string; note: string | null }
    pause: { paused: boolean; until: number | null }
    jobsRunning: number
  }
  let diag = $state<Diag | null>(null)
  let diagLoading = $state(false)

  async function loadDiag() {
    diagLoading = true
    diag = await get<Diag>('/api/diagnostics').catch(() => diag)
    diagLoading = false
  }

  let source = $state('auto')
  let limits = $state({ cpuTemp: 90, gpuTemp: 85, ram: 92, diskFree: 8 })
  const sources = [['auto', tc('source', 'Automatic')], ['hwinfo', t('HWiNFO only')], ['lhm', 'LibreHardwareMonitor'], ['basic', t('Windows only')]]

  onMount(() => {
    // setup wizard, last step: bring the optional second factor into view
    if (sessionStorage.getItem('pcc.offer2fa')) { sessionStorage.removeItem('pcc.offer2fa'); setTimeout(() => document.getElementById('2fa')?.scrollIntoView({ block: 'start' }), 300) }
    get('/api/u/context/settings').then(r => (winToasts = r.toasts)).catch(() => {})
    attempt(async () => { const r = await get('/api/settings'); idle = r.idleMinutes; autostart = r.autostart ?? null })
    attempt(async () => { upd = await get('/api/update') })
    loadDiag()
    attempt(async () => { const r = await get('/api/monitor/settings'); source = r.source; limits = r.thresholds })
    get('/api/u/files/roots').then(r => { uploadMax = r.uploadMaxMb; protect = r.protectSystem }).catch(() => {})
  })

  async function saveMonitor() {
    if (Object.values(limits).some(empty)) { toast(t('Fill in all the thresholds'), 'error'); return }
    const thresholds = Object.fromEntries(Object.entries(limits).map(([k, v]) => [k, Number(v)]))
    await attempt(() => post('/api/monitor/settings', { source, thresholds }), t('Saved'))
  }

  // an emptied number field reads as null and Number(null) is 0: refuse it instead of saving 0
  const empty = (v: unknown) => v == null || v === ''
  async function saveUpload() {
    if (empty(uploadMax)) { toast(t('Enter the limit in MB'), 'error'); return }
    await attempt(() => post('/api/u/files/settings', { uploadMaxMb: Number(uploadMax), protectSystem: protect }), t('Saved'))
  }

  async function setAutostart(on: boolean) {
    if (await attempt(() => post('/api/settings', { autostart: on }), on ? t('It will start with Windows') : t('It will no longer start with Windows')) === undefined) autostart = !on
  }

  async function checkUpdate() {
    checking = true
    const r = await attempt(() => post('/api/update/check'))
    if (r) upd = r
    checking = false
  }

  async function installUpdate() {
    if (!upd?.latest || !(await confirm(t('Install version {version}?', { version: upd.latest }), t('PC Control Center closes and restarts by itself: the connection is interrupted for about a minute. Settings and data stay; if the new version does not start, the current one is restored.'), t('Install')))) return
    const r = await attempt(() => post('/api/update/install'), t('Update started: reload the page in a minute'))
    if (r) upd = r
  }

  async function saveAutoUpdate(patch: Partial<AutoUpd>) {
    if (!upd?.autoUpdate) return
    const nextCfg = { ...upd.autoUpdate, ...patch }
    const r = await attempt(() => call<Upd>('PUT', '/api/update/auto', nextCfg), t('Saved'))
    if (r) upd = r
  }

  async function saveIdle() {
    if (empty(idle)) { toast(t('Enter the minutes'), 'error'); return }
    await attempt(() => post('/api/settings', { idleMinutes: Number(idle) }), t('Saved'))
  }

  async function togglePasskey(e: Event & { currentTarget: HTMLInputElement }) {
    const el = e.currentTarget
    await attempt(async () => {
      if (el.checked) await offerPasskey()
      else { await post('/api/auth/passkey/off'); auth.passkey = false }
    })
    el.checked = auth.passkey // it may have been refused, here or by the device
  }

  async function changePassword(e: SubmitEvent) {
    e.preventDefault()
    if (next !== next2) { toast(t('The two passwords do not match'), 'error'); return }
    const ok = await attempt(() => post('/api/auth/password', { current, password: next }), t('Password changed. The other sessions were closed.'))
    if (ok !== undefined) current = next = next2 = ''
  }

  async function logout() {
    await attempt(() => post('/api/auth/logout'))
    await auth.refresh(true)
  }
</script>

<div class="page narrow">
  <div class="page-head"><h1>{t('Settings')}</h1></div>

  <h3 class="section-title"><span class="ib" style="--ib: var(--m-net)"><Icon name="signal" size={13} stroke={2.4} /></span>{t('Access from the phone')}</h3>
  <RemoteAccess />

  <h3 class="section-title"><span class="ib" style="--ib: var(--c-ai)"><Icon name="eye" size={13} stroke={2.4} /></span>{t('Appearance')}</h3>
  <div class="group">
    <div class="row">
      <span class="grow">{t('Theme')}</span>
      <div class="seg" use:seg role="group" aria-label={t('Theme')}>
        {#each [['dark', t('Dark')], ['light', t('Light')], ['system', t('System')]] as [v, l]}
          <button aria-pressed={theme.value === v} onclick={() => applyTheme(v as any)}>{l}</button>
        {/each}
      </div>
    </div>
    <div class="row">
      <span class="grow">{t('Language')}</span>
      <div class="seg" use:seg role="group" aria-label={t('Language')}>
        {#each languages as [code, name]}
          <button aria-pressed={lang === code} onclick={() => setLang(code)}>{name}</button>
        {/each}
      </div>
    </div>
  </div>

  <h3 class="section-title"><span class="ib" style="--ib: var(--m-temp)"><Icon name="cpu" size={13} stroke={2.4} /></span>{t('Monitoring')}</h3>
  <div class="group">
    <div class="row">
      <label class="grow" for="src" style="margin:0;color:var(--text);font-size:15px">{t('Sensor source')}</label>
      <select id="src" style="width:auto;max-width:55%" bind:value={source}>{#each sources as [v, l]}<option value={v}>{l}</option>{/each}</select>
    </div>
    {#each [['cpuTemp', t('Alert if the CPU exceeds (°C)'), 40, 110], ['gpuTemp', t('Alert if the GPU exceeds (°C)'), 40, 110], ['ram', t('Alert if memory in use exceeds (%)'), 50, 100], ['diskFree', t('Alert if free disk space drops below (%)'), 1, 50]] as [k, l, min, max]}
      <div class="row">
        <label class="grow" for={'t-' + k} style="margin:0;color:var(--text);font-size:15px">{l}</label>
        <input id={'t-' + k} class="short num" type="number" {min} {max} bind:value={(limits as any)[k]} />
      </div>
    {/each}
    <div class="row"><span class="grow small muted">{t('Automatic uses HWiNFO when it shares the sensors, otherwise LibreHardwareMonitor. Alerts start after 30 seconds above the threshold.')}</span><button onclick={saveMonitor} aria-label={t('Save monitoring')}>{t('Save')}</button></div>
  </div>

  {#if uploadMax !== null}
    <h3 class="section-title"><span class="ib" style="--ib: var(--c-files)"><Icon name="folder" size={13} stroke={2.4} /></span>{t('Files')}</h3>
    <div class="group">
      <div class="row">
        <label class="grow" for="upmax" style="margin:0;color:var(--text);font-size:15px">{t('Maximum size of an uploaded file (MB)')}</label>
        <input id="upmax" class="short num" type="number" min="1" max="1048576" bind:value={uploadMax} />
      </div>
      <div class="row">
        <label class="grow" for="protect" style="margin:0;color:var(--text);font-size:15px">{t("Protect Windows, Programs and other users' profiles")}</label>
        <input id="protect" type="checkbox" role="switch" bind:checked={protect} />
      </div>
      <div class="row"><span class="grow small muted">{t('With protection on, the file manager can read these folders but not change them.')}</span><button onclick={saveUpload} aria-label={t('Save files')}>{t('Save')}</button></div>
    </div>
  {/if}

  {#if winToasts !== null}
    <h3 class="section-title"><span class="ib" style="--ib: var(--c-dash)"><Icon name="now" size={13} stroke={2.4} /></span>{t('Now')}</h3>
    <div class="group">
      <label class="row">
        <span class="grow"><span>{t('Show Windows notifications')}</span><span class="faint small block">{t('The Now screen shows messages that arrive on the PC (WhatsApp, Discord and other apps), read only by this PC.')}</span></span>
        <input type="checkbox" role="switch" checked={winToasts} onchange={e => { const on = e.currentTarget.checked; attempt(() => post('/api/u/context/settings', { toasts: on }), on ? t('Windows notifications on') : t('Windows notifications hidden')).then(r => { if (r === undefined) winToasts = !on; else winToasts = on }) }} />
      </label>
    </div>
  {/if}

  {#if autostart !== null}
    <h3 class="section-title"><span class="ib" style="--ib: var(--ok)"><Icon name="power" size={13} stroke={2.4} /></span>{tc('settings', 'Startup')}</h3>
    <div class="group">
      <label class="row">
        <span class="grow"><span>{t('Start with Windows')}</span><span class="faint small block">{autostart ? t("The site is reachable as soon as the PC turns on, even after a remote power-on.") : t("After a remote power-on the PC turns on but this site does not: you will need to start it from the PC.")}</span></span>
        <input type="checkbox" role="switch" checked={autostart} onchange={e => setAutostart((autostart = e.currentTarget.checked))} />
      </label>
    </div>
  {/if}

  {#if upd}
    <h3 class="section-title"><span class="ib" style="--ib: var(--accent)"><Icon name="download" size={13} stroke={2.4} /></span>{t('Updates')}</h3>
    <div class="group">
      <div class="row">
        <span class="grow"><span>{t('Version {version}', { version: upd.current })}</span><span class="faint small block">{upd.error ? t(upd.error) : (upd.available ? t('Version {version} available', { version: upd.latest ?? '' }) : upd.checkedAt ? t('This is the latest version') : t('Automatic check once a day on GitHub'))}</span></span>
        <button onclick={checkUpdate} disabled={checking || upd.installing} aria-label={t('Check for updates')}>{checking ? tc('update', 'Checking…') : t('Check')}</button>
      </div>
      {#if upd.available}
        {#if upd.notes}<div class="row"><pre class="notes small muted">{upd.notes}</pre></div>{/if}
        {#if upd.canInstall}
          <button class="row" onclick={installUpdate} disabled={upd.installing}>{upd.installing ? t('Update in progress…') : t('Install version {version}', { version: upd.latest ?? '' })}</button>
        {:else if upd.page}
          <a class="row" href={upd.page} target="_blank" rel="noopener noreferrer">{t('Download version {version}', { version: upd.latest ?? '' })}</a>
        {/if}
      {/if}
      {#if upd.autoUpdate && upd.canInstall}
        <label class="row">
          <span class="grow">
            <span>{t('Update PC Control Center by itself')}</span>
            <span class="faint small block">{upd.autoUpdate.lastDeferReason ? t('Last status: {reason}', { reason: t(upd.autoUpdate.lastDeferReason.replaceAll('_', ' ')) }) : t('Signed versions only, when nobody is using the PC')}</span>
          </span>
          <input type="checkbox" class="switch" checked={upd.autoUpdate.enabled} onchange={e => saveAutoUpdate({ enabled: (e.currentTarget as HTMLInputElement).checked })} />
        </label>
        {#if upd.autoUpdate.enabled}
          <label class="row">
            <span class="grow">{t('Only when idle')}</span>
            <input type="checkbox" class="switch" checked={upd.autoUpdate.idleOnly} onchange={e => saveAutoUpdate({ idleOnly: (e.currentTarget as HTMLInputElement).checked })} />
          </label>
          <label class="row">
            <span class="grow">{t('Quiet hours only')} ({String(upd.autoUpdate.quietStartHour).padStart(2, '0')}:00–{String(upd.autoUpdate.quietEndHour).padStart(2, '0')}:00)</span>
            <input type="checkbox" class="switch" checked={upd.autoUpdate.quietHoursEnabled} onchange={e => saveAutoUpdate({ quietHoursEnabled: (e.currentTarget as HTMLInputElement).checked })} />
          </label>
        {/if}
      {/if}
    </div>
  {/if}

  <h3 class="section-title"><span class="ib" style="--ib: var(--c-desk)"><Icon name="desktop" size={13} stroke={2.4} /></span>{t('Connected devices')}</h3>
  <Sessions />

  <h3 class="section-title"><span class="ib" style="--ib: var(--c-gear)"><Icon name="lock" size={13} stroke={2.4} /></span>{t('Session')}</h3>
  <div class="group">
    <div class="row" style="flex-wrap: wrap">
      <div class="grow"><label for="idle" style="margin:0;color:var(--text);font-size:15px">{t('Sign out after minutes of inactivity')}</label>
        <div class="faint small">{t('Remembered devices stay signed in.')}</div></div>
      <input id="idle" class="short num" type="number" min="5" max="720" bind:value={idle} />
      <button onclick={saveIdle} aria-label={t('Save session')}>{t('Save')}</button>
    </div>
    {#if canPasskey()}
      <label class="row"><span class="grow">{t('Use {name}', { name: passkeyName })}<br /><span class="faint small">{t('In place of the password, on this device.')}</span></span>
        <input type="checkbox" role="switch" checked={auth.passkey} onchange={togglePasskey} /></label>
    {/if}
    <button class="row danger" onclick={logout}>{t('Sign out of this device')}</button>
  </div>

  <h3 class="section-title"><span class="ib" style="--ib: var(--warn)"><Icon name="lock" size={13} stroke={2.4} /></span>{t('Password')}</h3>
  <form class="card stack" onsubmit={changePassword}>
    <div><label for="cur">{t('Current password')}</label><input id="cur" type="password" bind:value={current} autocomplete="current-password" required /></div>
    <div><label for="new">{t('New password (at least 10 characters)')}</label><input id="new" type="password" bind:value={next} autocomplete="new-password" required /></div>
    <div><label for="new2">{t('Repeat the new password')}</label><input id="new2" type="password" bind:value={next2} autocomplete="new-password" required /></div>
    <div><button class="primary">{t('Change password')}</button></div>
  </form>
  <p class="small muted note">{t('Forgot your password? It can only be reset from the PC: the PC Control Center icon in the notification area → Reset password. The reset also turns off two-step verification.')}</p>

  <h3 class="section-title" id="2fa"><span class="ib" style="--ib: var(--accent)"><Icon name="shield" size={13} stroke={2.4} /></span>{t('Two-step verification')}</h3>
  <TotpSetup />

  <h3 class="section-title" id="mcp"><span class="ib" style="--ib: var(--c-ai)"><Icon name="ai" size={13} stroke={2.4} /></span>{t('AI Agents & MCP')}</h3>
  <AgentTokensSetup />

  {#if diag}
    <h3 class="section-title" id="diagnostics"><span class="ib" style="--ib: var(--c-tools)"><Icon name="signal" size={13} stroke={2.4} /></span>{t('System diagnostics')}</h3>
    <div class="group">
      <div class="row">
        <div class="grow">
          <div>{diag.mode === 'service' ? t('Windows service') : diag.mode === 'portable' ? t('Portable mode') : t('Development mode')} · v{diag.version}</div>
          <div class="faint small num">{t('Service uptime {time}', { time: fmt.duration(diag.uptimeSec) })} · {t('Port {port}', { port: diag.port })}</div>
        </div>
        <button onclick={loadDiag} disabled={diagLoading}>{diagLoading ? t('Refreshing…') : t('Refresh')}</button>
      </div>
      <div class="row">
        <div class="grow">
          <div>{t('Service memory')}</div>
          <div class="faint small num">{t('{threads} threads · {handles} handles', { threads: diag.process.threads, handles: diag.process.handles })}</div>
        </div>
        <span class="num small muted">{fmt.bytes(diag.process.workingSetBytes)} ({fmt.bytes(diag.process.privateBytes)})</span>
      </div>
      {#if diag.helpers.serviceMode}
        <div class="row">
          <span class="grow">{t('Helper processes')}</span>
          <span class="badge {diag.helpers.user.alive ? 'ok' : ''}">{t('User')}: {diag.helpers.user.alive ? t('Active') : t('Idle')}</span>
          <span class="badge {diag.helpers.desktop.alive ? 'ok' : ''}">{t('Desktop')}: {diag.helpers.desktop.alive ? t('Active') : t('Idle')}</span>
        </div>
      {/if}
      <div class="row">
        <div class="grow">
          <div>{t('Local database')}</div>
          <div class="faint small num">{t('{sessions} sessions · {routines} routines · {tokens} agent tokens', { sessions: diag.database.sessions, routines: diag.database.routines, tokens: diag.database.agentTokens })}</div>
        </div>
        <span class="num small muted">{fmt.bytes(diag.database.bytes + diag.database.walBytes)}</span>
      </div>
      <div class="row">
        <div class="grow">
          <div>{t('Active connections')}</div>
          <div class="faint small">{t('Sensors')}: {diag.sensors.source} ({diag.sensors.state})</div>
        </div>
        <span class="badge ok num">{t('{n} live', { n: diag.streams.hubClients })}</span>
        {#if diag.streams.remoteDesktop}<span class="badge warn">{t('Remote desktop')}</span>{/if}
      </div>
    </div>
  {/if}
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
