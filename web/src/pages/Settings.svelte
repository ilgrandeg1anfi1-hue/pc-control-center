<script lang="ts">
  import { seg } from '../lib/motion'
  import Failed from '../lib/Failed.svelte'
  import Icon from '../lib/Icon.svelte'
  import { notes } from '../lib/notes'
  import { call, get, post } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import { applyTheme, theme, auth, fmt, navigate } from '../lib/state.svelte'
  import { peekCache } from '../lib/cache'
  import { onMount } from 'svelte'
  import TotpSetup from '../lib/TotpSetup.svelte'
  import AgentTokensSetup from '../lib/AgentTokensSetup.svelte'
  import RemoteAccess from '../lib/RemoteAccess.svelte'
  import Sessions from '../lib/Sessions.svelte'
  import { canPasskey, offerPasskey, passkeyIcon, passkeyName } from '../lib/passkey.svelte'
  import { t, lang, languages, setLang, tc, told } from '../lib/i18n'

  // The list, with what is set now on the right, and one page for each group: /settings/<id>
  let { path }: { path: string } = $props()
  // svelte-ignore state_referenced_locally (every page of the settings is an instance of its own)
  const id = path.split('/')[2] ?? ''
  const pages: Record<string, { title: string; icon: string; c: string }> = {
    access: { title: t('Access from the phone'), icon: 'phone', c: 'var(--m-net)' },
    devices: { title: t('Connected devices'), icon: 'desktop', c: 'var(--c-desk)' },
    appearance: { title: t('Appearance'), icon: 'eye', c: 'var(--c-ai)' },
    password: { title: t('Password and session'), icon: 'lock', c: 'var(--warn)' },
    'two-step': { title: t('Two-step verification'), icon: 'shield', c: 'var(--accent)' },
    monitoring: { title: t('Monitoring'), icon: 'cpu', c: 'var(--m-temp)' },
    files: { title: t('Files'), icon: 'folder', c: 'var(--c-files)' },
    updates: { title: t('Updates'), icon: 'download', c: 'var(--accent)' },
    agents: { title: t('AI Agents & MCP'), icon: 'ai', c: 'var(--c-ai)' },
    diagnostics: { title: t('System diagnostics'), icon: 'signal', c: 'var(--c-tools)' },
  }

  let idle = $state<number | null>(null)
  let autostart = $state<boolean | null>(null) // null: not installed as a service (development run)
  let uploadMax = $state<number | null>(null)
  let protect = $state(true)
  let winToasts = $state<boolean | null>(null)
  let current = $state('')
  let next = $state('')
  let next2 = $state('')

  type AutoUpd = { enabled: boolean; idleOnly: boolean; idleMinutes: number; quietHoursEnabled: boolean; quietStartHour: number; quietEndHour: number; cooldownMinutes: number; lastDeferReason: string | null; lastFailureAt: number | null }
  type Upd = { current: string; latest: string | null; notes: string | null; page: string | null; available: boolean; checkedAt: number | null; error: string | null; installing: boolean; canInstall: boolean; autoUpdate?: AutoUpd }
  let upd = $state<Upd | null>(peekCache('/api/update') ?? null)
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
  let diag = $state<Diag | null>(peekCache('/api/diagnostics') ?? null)
  let diagLoading = $state(false)

  async function loadDiag() {
    diagLoading = true
    diag = await get<Diag>('/api/diagnostics').then(d => { failed = ''; return d }, e => { if (!diag) failed = e.message; return diag })
    diagLoading = false
  }

  let source = $state('')
  let limits = $state<Record<string, number | null> | null>(null)
  const sources = [['auto', tc('source', 'Automatic')], ['hwinfo', t('HWiNFO only')], ['lhm', 'LibreHardwareMonitor'], ['basic', t('Windows only')]]

  let sessions = $state<number | null>(null), tokens = $state<number | null>(null), twoStep = $state<boolean | null>(null)
  /** What the PC has: the last answer at once, then the new one. Some parts are missing on a PC run for development. */
  let failed = $state('') // a page never shows values of its own invention: they would be saved over the real ones
  let edits = 0 // what is written while an answer is on its way is newer than the answer
  function load(url: string, use: (r: any) => void) {
    const last = peekCache<any>(url), n = edits
    if (last) use(last)
    get(url).then(r => { failed = ''; if (!last || n === edits) use(r) }, e => { if (!last) failed = e.message })
  }
  const general = () => load('/api/settings', r => { idle = r.idleMinutes; autostart = r.autostart ?? null })
  const monitor = () => load('/api/monitor/settings', r => { source = r.source; limits = { ...r.thresholds } })
  const files = () => load('/api/u/files/roots', r => { uploadMax = r.uploadMaxMb; protect = r.protectSystem })
  function loadAll() {
    const at = (...ids: string[]) => ids.includes(id)
    if (at('', 'password')) general()
    if (at('', 'monitoring')) monitor()
    if (at('', 'files')) files()
    if (at('', 'updates')) load('/api/update', r => (upd = r))
    if (at('diagnostics')) loadDiag()
    if (id) return
    load('/api/u/context/settings', r => (winToasts = r.toasts))
    load('/api/auth/sessions', r => (sessions = r.length))
    load('/api/auth/totp', r => (twoStep = r.enabled))
    load('/api/agent-tokens', r => (tokens = r.length))
  }
  onMount(loadAll)

  let typed = $state(false) // an emptied field is null too: it must not vanish under the fingers
  // every control saves by itself; what is refused goes back to what the PC has
  const save = async (url: string, body: unknown, back: () => void) => { if (await attempt(() => post(url, body), t('Saved')) === undefined) back() }
  // an emptied number field reads as null and Number(null) is 0: refuse it instead of saving 0
  const empty = (v: unknown) => v == null || v === ''
  function saveMonitor() {
    if (!limits) return
    if (Object.values(limits).some(empty)) { toast(t('Fill in all the thresholds'), 'error'); return monitor() }
    save('/api/monitor/settings', { source, thresholds: Object.fromEntries(Object.entries(limits).map(([k, v]) => [k, Number(v)])) }, monitor)
  }
  function saveUpload() {
    if (empty(uploadMax)) { toast(t('Enter the limit in MB'), 'error'); return files() }
    save('/api/u/files/settings', { uploadMaxMb: Number(uploadMax), protectSystem: protect }, files)
  }
  function saveIdle() {
    if (empty(idle)) { toast(t('Enter the minutes'), 'error'); return general() }
    save('/api/settings', { idleMinutes: Number(idle) }, general)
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

  // refused, a switch goes back to what the PC has: its value never changed here, so the page would not move it
  async function saveAutoUpdate(el: HTMLInputElement, what: 'enabled' | 'idleOnly' | 'quietHoursEnabled') {
    if (!upd?.autoUpdate) return
    const nextCfg = { ...upd.autoUpdate, [what]: el.checked }
    const r = await attempt(() => call<Upd>('PUT', '/api/update/auto', nextCfg), t('Saved'))
    if (r) upd = r
    el.checked = upd.autoUpdate![what]
  }
  async function setToasts(el: HTMLInputElement) {
    const on = el.checked
    if (await attempt(() => post('/api/u/context/settings', { toasts: on }), on ? t('Windows notifications on') : t('Windows notifications hidden')) !== undefined) winToasts = on
    el.checked = winToasts!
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

{#snippet go(to: string, value: string | number | null = null, badge = '')}
  {@const p = pages[to]}
  <a class="row" href="/settings/{to}" onclick={e => { e.preventDefault(); navigate('/settings/' + to) }}>
    <span class="ib" style="--ib: {p.c}"><Icon name={p.icon} size={17} stroke={2} /></span>
    <span class="title">{p.title}</span>
    {#if badge}<span class="badge {badge}">{value}</span>{:else if value !== null}<span class="value ellipsis">{value}</span>{/if}
    <span class="faint chev"><Icon name="chevron" size={16} /></span>
  </a>
{/snippet}

<svelte:window oninput={() => edits++} />

<div class="page narrow">
  <div class="page-head"><h1>{pages[id]?.title ?? t('Settings')}</h1></div>

  {#if id && failed}
    <Failed text={failed} onretry={loadAll} />
  {:else if (id === 'updates' && !upd) || (id === 'monitoring' && !limits) || (id === 'diagnostics' && !diag) || (!typed && ((id === 'password' && idle === null) || (id === 'files' && uploadMax === null)))}
    <div class="skeleton" aria-busy="true" aria-label={t('Loading…')}></div>
  {/if}

  {#if id === 'access'}
    <RemoteAccess />
  {:else if id === 'devices'}
    <Sessions />
  {:else if id === 'appearance'}
    <div class="group">
      <div class="row choice">
        <span class="grow">{t('Theme')}</span>
        <div class="seg" use:seg role="group" aria-label={t('Theme')}>
          {#each [['dark', t('Dark')], ['light', t('Light')], ['system', t('System')]] as [v, l]}
            <button aria-pressed={theme.value === v} onclick={() => applyTheme(v as any)}>{l}</button>
          {/each}
        </div>
      </div>
      <div class="row choice">
        <span class="grow">{t('Language')}</span>
        <div class="seg" use:seg role="group" aria-label={t('Language')}>
          {#each languages as [code, name]}
            <button aria-pressed={lang === code} onclick={() => setLang(code)}>{name}</button>
          {/each}
        </div>
      </div>
    </div>
  {:else if id === 'password'}
    {#if idle !== null || typed}<div class="group">
      <div class="row phrase">
        <label id="idle-a" for="idle">{t('Sign out after')}</label>
        <input id="idle" class="short num" type="number" min="5" max="720" aria-labelledby="idle-a idle-b" bind:value={idle} oninput={() => (typed = true)} onchange={saveIdle} />
        <span id="idle-b">{t('minutes of inactivity')}</span>
      </div>
    </div>
    <p class="small muted note">{t('Remembered devices stay signed in.')}</p>{/if}
    <h3 class="section-title">{t('Change password')}</h3>
    <form class="card stack" onsubmit={changePassword}>
      <div><label for="cur">{t('Current password')}</label><input id="cur" type="password" bind:value={current} autocomplete="current-password" required /></div>
      <div><label for="new">{t('New password (at least 10 characters)')}</label><input id="new" type="password" bind:value={next} autocomplete="new-password" required /></div>
      <div><label for="new2">{t('Repeat the new password')}</label><input id="new2" type="password" bind:value={next2} autocomplete="new-password" required /></div>
      <div><button class="primary send">{t('Change password')}</button></div>
    </form>
    <p class="small muted note">{t('Forgot your password? It can only be reset from the PC: the PC Control Center icon in the notification area → Reset password. The reset also turns off two-step verification.')}</p>
  {:else if id === 'two-step'}
    <TotpSetup />
  {:else if id === 'monitoring'}
    {#if limits}<div class="group">
      <div class="row">
        <label class="whole" for="src">{t('Sensor source')}</label>
        <select id="src" class="set" bind:value={source} onchange={saveMonitor}>{#each sources as [v, l]}<option value={v}>{l}</option>{/each}</select>
      </div>
    </div>
    <p class="small muted note">{t('Automatic uses HWiNFO when it shares the sensors, otherwise LibreHardwareMonitor.')}</p>
    <h3 class="section-title">{t('Tell me when')}</h3>
    <div class="group">
      {#each [['cpuTemp', t('The CPU exceeds'), '°C', 40, 110], ['gpuTemp', t('The GPU exceeds'), '°C', 40, 110], ['ram', t('Memory in use exceeds'), '%', 50, 100], ['diskFree', t('Free disk space drops below'), '%', 1, 50]] as [k, l, unit, min, max]}
        <div class="row">
          <label class="grow" for={'t-' + k}>{l}</label>
          <input id={'t-' + k} class="short num" type="number" {min} {max} bind:value={limits[k]} onchange={saveMonitor} /><span class="unit">{unit}</span>
        </div>
      {/each}
    </div>
    <p class="small muted note">{t('Alerts start after 30 seconds above the threshold.')}</p>{/if}
  {:else if id === 'files'}
    {#if uploadMax !== null || typed}<div class="group">
      <div class="row">
        <label class="grow" for="upmax">{t('Largest file you can upload')}</label>
        <input id="upmax" class="short num" type="number" min="1" max="1048576" bind:value={uploadMax} oninput={() => (typed = true)} onchange={saveUpload} /><span class="unit">MB</span>
      </div>
      <label class="row">
        <span class="grow">{t("Protect Windows, Programs and other users' profiles")}<span class="faint small block">{t('With protection on, the file manager can read these folders but not change them.')}</span></span>
        <input type="checkbox" role="switch" bind:checked={protect} onchange={saveUpload} />
      </label>
    </div>{/if}
  {:else if id === 'updates'}
    {#if upd}
      <div class="group">
        <div class="row">
          <span class="grow"><span>{t('Version {version}', { version: upd.current })}</span><span class="faint small block">{upd.error ? told(upd.error) : (upd.available ? t('Version {version} available', { version: upd.latest ?? '' }) : upd.checkedAt ? t('This is the latest version') : t('Automatic check once a day on GitHub'))}</span></span>
          <button onclick={checkUpdate} disabled={checking || upd.installing} aria-label={t('Check for updates')}>{checking ? tc('update', 'Checking…') : t('Check')}</button>
        </div>
        {#if upd.available}
          {#if upd.notes}<div class="row"><div class="notes small muted">
            {#each notes(upd.notes, lang) as b}<svelte:element this={b.kind === 'title' ? 'h4' : 'p'} class={b.kind}>{#each b.pieces as p}{#if p.bold}<b>{p.text}</b>{:else}{p.text}{/if}{/each}</svelte:element>{/each}
          </div></div>{/if}
          {#if upd.canInstall}
            {#if upd.installing}
              <div class="row" role="status"><span class="spinner" aria-hidden="true"></span><span class="grow">{t('Update in progress…')}<span class="faint small block">{t('The PC disconnects for a moment, then the page comes back by itself.')}</span></span></div>
            {:else}<div class="row"><button class="primary wide" onclick={installUpdate}>{t('Install version {version}', { version: upd.latest ?? '' })}</button></div>{/if}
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
            <input type="checkbox" role="switch" checked={upd.autoUpdate.enabled} onchange={e => saveAutoUpdate(e.currentTarget, 'enabled')} />
          </label>
          {#if upd.autoUpdate.enabled}
            <label class="row">
              <span class="grow">{t('Only when idle')}</span>
              <input type="checkbox" role="switch" checked={upd.autoUpdate.idleOnly} onchange={e => saveAutoUpdate(e.currentTarget, 'idleOnly')} />
            </label>
            <label class="row">
              <span class="grow">{t('Quiet hours only')}<span class="faint small block">{t('From {a}:00 to {b}:00', { a: upd.autoUpdate.quietStartHour, b: upd.autoUpdate.quietEndHour })}</span></span>
              <input type="checkbox" role="switch" checked={upd.autoUpdate.quietHoursEnabled} onchange={e => saveAutoUpdate(e.currentTarget, 'quietHoursEnabled')} />
            </label>
          {/if}
        {/if}
      </div>
    {/if}
  {:else if id === 'agents'}
    <AgentTokensSetup />
  {:else if id === 'diagnostics'}
    {#if diag}
      <div class="group">
        <div class="row">
          <div class="grow">
            <div>{diag.mode === 'service' ? t('Windows service') : diag.mode === 'portable' ? t('Portable mode') : t('Development mode')} · v{diag.version}</div>
            <div class="faint small num">{t('Service uptime {time}', { time: fmt.duration(diag.uptimeSec) })} · {t('Port {port}', { port: diag.port })}</div>
          </div>
          <button class="icon" onclick={loadDiag} disabled={diagLoading} aria-label={t('Read this data again')}><Icon name="refresh" size={19} /></button>
        </div>
        <div class="row">
          <div class="grow">
            <div>{t('Service memory')}</div>
            <div class="faint small num">{t('{threads} threads · {handles} handles', { threads: diag.process.threads, handles: diag.process.handles })}</div>
          </div>
          <span class="num small muted">{fmt.bytes(diag.process.workingSetBytes)} ({fmt.bytes(diag.process.privateBytes)})</span>
        </div>
        {#if diag.helpers.serviceMode}
          <div class="row choice">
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
            <div class="faint small">{t('Sensors')}: {sources.find(x => x[0] === diag!.sensors.source)?.[1] ?? diag.sensors.source}{diag.sensors.state === 'ok' ? '' : ` (${diag.sensors.state})`}</div>
          </div>
          <span class="badge ok num">{diag.streams.hubClients}</span>
          {#if diag.streams.remoteDesktop}<span class="badge warn">{t('Remote desktop')}</span>{/if}
        </div>
      </div>
    {/if}
  {:else}
    <div class="group">
      {@render go('access')}
      {@render go('devices', sessions)}
    </div>
    <div class="group">
      {@render go('appearance', theme.value === 'dark' ? t('Dark') : theme.value === 'light' ? t('Light') : t('System'))}
      {#if winToasts !== null}
        <label class="row">
          <span class="ib" style="--ib: var(--bad)"><Icon name="bell" size={17} stroke={2} /></span>
          <span class="grow"><span>{t('Show Windows notifications')}</span><span class="faint small block">{t('WhatsApp, Discord and other apps, in the Now screen')}</span></span>
          <input type="checkbox" role="switch" checked={winToasts} onchange={e => setToasts(e.currentTarget)} />
        </label>
      {/if}
      {#if autostart !== null}
        <label class="row">
          <span class="ib" style="--ib: var(--ok)"><Icon name="power" size={17} stroke={2} /></span>
          <span class="grow"><span>{t('Start with Windows')}</span>{#if !autostart}<span class="faint small block">{t("After a remote power-on the PC turns on but this site does not: you will need to start it from the PC.")}</span>{/if}</span>
          <input type="checkbox" role="switch" checked={autostart} onchange={e => setAutostart((autostart = e.currentTarget.checked))} />
        </label>
      {/if}
    </div>
    <div class="group">
      {#if canPasskey()}
        <label class="row">
          <span class="ib" style="--ib: var(--ok)"><Icon name={passkeyIcon} size={17} stroke={2} /></span>
          <span class="grow">{t('Use {name}', { name: passkeyName })}<span class="faint small block">{t('In place of the password, on this device.')}</span></span>
          <input type="checkbox" role="switch" checked={auth.passkey} onchange={togglePasskey} />
        </label>
      {/if}
      {@render go('password')}
      {@render go('two-step', twoStep === null ? null : twoStep ? tc('state', 'On') : tc('state', 'Off'))}
    </div>
    <div class="group">
      {@render go('monitoring', sources.find(x => x[0] === source)?.[1])}
      {#if uploadMax !== null}{@render go('files')}{/if}
      {@render go('updates', upd?.available ? t('Available') : (upd?.current ?? null), upd?.available ? 'warn' : '')}
      {@render go('agents', tokens)}
      {@render go('diagnostics')}
    </div>
    <div class="group"><button class="row danger" onclick={logout}>{t('Sign out of this device')}</button></div>
  {/if}
</div>

<style>
  .block { display: block; margin-top: 1px; }
  .narrow { max-width: 720px; }
  .group + .group { margin-top: 22px; }
  .skeleton { height: 120px; margin-bottom: 22px; }
  /* the name whole, on two lines where it must; what is set now gives way */
  .title { flex: 1 1 0; min-width: min-content; }
  .value { min-width: 0; color: var(--text-2); }
  @media (max-width: 380px) { .value { font-size: var(--fs-foot); } }
  .whole { flex: 1 0 auto; }
  .phrase { flex-wrap: wrap; gap: 6px 8px; }
  @media (max-width: 380px) { .choice { flex-wrap: wrap; } .choice .grow { flex-basis: 100%; } }
  .wide { width: 100%; }
  @media (max-width: 600px) { .send { width: 100%; } }
  .row label { margin: 0; color: var(--text); font-size: var(--fs-body); font-weight: 400; }
  /* a value on the right, as text until it is touched */
  .short { width: 76px; padding: 6px 10px; text-align: right; }
  .set { min-width: 0; text-align: right; }
  .unit { width: 22px; margin-left: -6px; color: var(--text-2); }
  .group .row.danger { justify-content: center; color: var(--bad); }
  .note { margin: 10px 16px; }
  .notes { max-height: 260px; overflow: auto; overscroll-behavior: contain; }
  .notes :is(h4, p) { margin: 0 0 6px; }
  .notes h4 { margin-top: 12px; font-size: var(--fs-sub); color: var(--text); }
  .notes h4:first-child { margin-top: 0; }
  .notes .point { display: list-item; list-style: disc; margin-left: 18px; }
</style>
