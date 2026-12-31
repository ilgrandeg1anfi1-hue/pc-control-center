<script lang="ts">
  import { seg } from '../lib/motion'
  import { onMount } from 'svelte'
  import { get, post, del } from '../lib/api'
  import { peekCache } from '../lib/cache'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import WakeSetup from '../lib/WakeSetup.svelte'
  import { t, locale, tc } from '../lib/i18n'

  type Caps = { sleep: boolean; modernStandby: boolean; hibernate: boolean; scheduled: { action: string; at: number } | null }

  let caps = $state<Caps | null>(peekCache('/api/power') ?? null)
  let delay = $state(0)
  let now = $state(Date.now())

  const delays = [[0, t('Immediately')], [60, '1 min'], [300, '5 min'], [900, '15 min'], [1800, '30 min'], [3600, '1 h'], [7200, '2 h']] as const
  const labels: Record<string, string> = { shutdown: t('Shutdown'), restart: t('Reboot') }

  // "Away mode": on and reachable at minimum consumption, until "Back to normal" or the next restart
  let away = $state<{ active: boolean; since: number | null } | null>(peekCache('/api/power/away') ?? null)
  let closeApps = $state(true)
  let awayBusy = $state(false)
  async function load() {
    caps = await get<Caps>('/api/power').catch(() => caps)
    away = await get('/api/power/away').catch(() => away)
  }
  async function awayOn() {
    if (awayBusy) return
    const msg = t('Low-power plan: CPU at 30% (20% on battery) without boost, screen off after 1 minute, never asleep, monitoring paused. While you use the app from another device the CPU goes up by half and monitoring runs. The remote desktop works, slower.')
      + (closeApps ? ' ' + t('Browsers, games and launchers are closed: unsaved work in those apps is lost.') : '') + ' ' + t('It cancels itself at restart.')
    if (!(await confirm(t('Turn on Away mode?'), msg, t('Enable'), closeApps))) return
    awayBusy = true
    try {
      const ok = await attempt(async () => {
        if (closeApps) {
          const r = await post('/api/u/away/close-apps')
          if (r?.closed?.length) toast(t('Closed: {apps}', { apps: r.closed.join(', ') }))
        }
        await post('/api/power/away')
        return true
      }, t('Away mode active'))
      if (ok) load()
    } finally { awayBusy = false }
  }
  async function awayOff() {
    if (awayBusy) return
    awayBusy = true
    try {
      if (await attempt(() => del('/api/power/away'), t('PC back to normal')) !== undefined) load()
    } finally { awayBusy = false }
  }
  onMount(() => {
    load()
    const t = setInterval(() => { if (caps?.scheduled) now = Date.now() }, 1000)
    return () => clearInterval(t)
  })

  async function act(action: string, title: string, message: string) {
    const d = action === 'shutdown' || action === 'restart' ? delay : 0
    const label = delays.find(x => x[0] === d)?.[1] ?? ''
    const question = d ? t('{action} in {delay}?', { action: title, delay: label }) : action === 'shutdown' ? t('Shut down the PC?') : action === 'restart' ? t('Restart the PC?') : t('{action}?', { action: title })
    if (!(await confirm(question, message, title, true, action === 'shutdown' ? t('Slide to power off') : action === 'restart' ? t('Slide to restart') : ''))) return
    await attempt(() => post('/api/power', { action, delay: d }), d ? t('{action} scheduled', { action: title }) : t('{action} in progress', { action: title }))
    load()
  }

  async function lock() {
    if (!(await confirm(t('Lock the PC?'), t('The PC screen goes to the lock screen. You can unlock it from the remote desktop.'), t('Lock')))) return
    attempt(() => post('/api/u/lock'), t('PC locked'))
  }

  async function cancel() {
    await attempt(() => post('/api/power', { action: 'cancel' }), t('Cancelled'))
    load()
  }

  const left = $derived(caps?.scheduled ? Math.max(0, caps.scheduled.at * 1000 - now) : 0)
  const mmss = (ms: number) => { const s = Math.ceil(ms / 1000); return s >= 3600 ? `${Math.floor(s / 3600)} h ${Math.floor((s % 3600) / 60)} min` : `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` }
</script>

<div class="page">
  <div class="page-head"><h1>{t('Power')}</h1></div>

  {#if caps?.scheduled}
    <div class="banner">
      <span class="ib" style="--ib: var(--warn)"><Icon name="power" size={18} stroke={2.2} /></span>
      <div class="grow"><b role="status">{t('{action} scheduled', { action: labels[caps.scheduled.action] ?? t('Action') })}</b><div class="muted small num">{left > 0 ? t('in {time}', { time: mmss(left) }) : t('in progress')}</div></div>
      <button class="primary" onclick={cancel}>{t('Cancel')}</button>
    </div>
  {/if}

  {#if away?.active}
    <div class="banner ok">
      <span class="ib" style="--ib: var(--ok)"><Icon name="moon" size={18} stroke={2.2} /></span>
      <div class="grow"><b role="status">{t('Away mode active')}</b><div class="muted small">{away.since ? t('Minimum power use since {time}, until restart', { time: new Date(away.since).toLocaleTimeString(locale, { hour: '2-digit', minute: '2-digit' }) }) : t('Minimum power use, until restart')}</div></div>
      <button class="primary" disabled={awayBusy} onclick={awayOff}>{t('Back to normal')}</button>
    </div>
  {/if}

  <div class="grid">
    <button class="tile" style="--t: var(--bad)" onclick={() => act('shutdown', t('Shutdown'), t('Open apps are closed: unsaved work is lost. To turn the PC back on you need Wake on LAN from the router.'))}>
      <span class="disc"><Icon name="power" size={26} stroke={2} /></span><span class="t">{t('Shut down')}</span><span class="d">{t('Closes everything')}</span>
    </button>
    <button class="tile" style="--t: var(--accent)" onclick={() => act('restart', t('Reboot'), t('Open apps are closed: unsaved work is lost. PC Control Center is available again after the restart.'))}>
      <span class="disc"><Icon name="refresh" size={26} stroke={2} /></span><span class="t">{t('Restart')}</span><span class="d">{t('Comes back online by itself')}</span>
    </button>
    {#if !caps || caps.sleep}<!-- not known yet: in their place all the same, or Lock would move under the finger -->
      <button class="tile" disabled={!caps} style="--t: var(--c-desk)" onclick={() => act('sleep', tc('power', 'Sleep'), t('The PC will not respond until it is woken up (Wake on LAN from the router or in person).'))}>
        <span class="disc"><Icon name="moon" size={26} stroke={2} /></span><span class="t">{t('Suspend')}</span><span class="d">{t('Minimum power use')}</span>
      </button>
    {/if}
    {#if !caps || caps.hibernate}
      <button class="tile" disabled={!caps} style="--t: var(--c-files)" onclick={() => act('hibernate', t('Hibernation'), t('The PC saves the session to disk and shuts down.'))}>
        <span class="disc"><Icon name="snow" size={26} stroke={2} /></span><span class="t">{t('Hibernate')}</span><span class="d">{t('Save the session')}</span>
      </button>
    {/if}
    <button class="tile" style="--t: var(--c-gear)" onclick={lock}><span class="disc"><Icon name="lock" size={26} stroke={2} /></span><span class="t">{t('Lock')}</span><span class="d">{t('Lock screen')}</span></button>
  </div>

  <div class="when">
    <span class="muted small">{t('Delay for shutdown and restart')}</span>
    <div class="seg" use:seg role="group" aria-label={t('Delay')}>
      {#each delays as [v, l]}<button aria-pressed={delay === v} onclick={() => (delay = v)}>{l}</button>{/each}
    </div>
  </div>
  {#if delay > 0}<p class="faint small">{t("With a delay, Windows warns on the PC and you can cancel until the last moment.")}</p>{/if}

  <h2 id="away">{t('Away mode')}</h2>
  <p class="muted small">{t('Without Wake on LAN, the PC must be left on. This mode keeps it on and reachable while using as little power as possible, only until the next restart.')}</p>
  {#if away && !away.active}
    <div class="group">
      <label class="row"><span class="grow">{t('Close browsers, games and launchers')}</span><input type="checkbox" role="switch" bind:checked={closeApps} /></label>
      <button class="row go" disabled={awayBusy} onclick={awayOn}>{t('Turn on Away mode')}</button>
    </div>
  {:else if away}
    <div class="group"><button class="row go" disabled={awayBusy} onclick={awayOff}>{t('Back to normal')}</button></div>
  {/if}

  <h2 id="wake">{t('Remote power-on')}</h2>
  <p class="muted small">{t('When the PC is off, this site does not respond and cannot turn it on: the FRITZ!Box does, by sending a "magic packet" to the network card. Here you check the requirements and run a test.')}</p>
  <WakeSetup />
</div>

<style>
  .banner { display: flex; align-items: center; gap: 14px; margin-bottom: 18px; padding: 12px 12px 12px 14px; border-radius: var(--radius-l);
    background: color-mix(in srgb, var(--warn) 12%, var(--surface)); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--warn) 32%, transparent); }
  .banner.ok { background: color-mix(in srgb, var(--ok) 12%, var(--surface)); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--ok) 32%, transparent); }
  .banner .grow { flex: 1; }
  .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(124px, 1fr)); gap: 12px; }
  .tile { flex-direction: column; align-items: flex-start; justify-content: flex-start; gap: 2px; min-height: 140px; padding: 16px; text-align: left;
    background: var(--surface); border-radius: var(--radius-xl); box-shadow: var(--edge); }
  .disc { width: 50px; height: 50px; border-radius: 50%; display: grid; place-items: center; color: var(--t);
    background: var(--gloss), color-mix(in srgb, var(--t) 24%, var(--surface-2)); box-shadow: var(--key-edge);
    transition: transform var(--dur-2) var(--spring); }
  .t { font-size: var(--fs-head); font-weight: 650; margin-top: 14px; }
  .d { font-size: var(--fs-foot); font-weight: 400; color: var(--text-2); }
  @media (hover: hover) and (pointer: fine) { .tile:hover:not(:disabled) { background: var(--surface-hover); } .tile:hover .disc { transform: scale(1.06); } }
  .when { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; margin-top: 22px; }
  /* seven delays on one line: it scrolls sideways on narrow phones instead of breaking into a ragged second row */
  .seg { max-width: 100%; overflow-x: auto; scrollbar-width: none; }
  .seg button { flex: none; }
  h2 { margin: 36px 4px 6px; font-size: var(--fs-head); }
  .row.go { color: var(--accent-text); }
  p { margin: 8px 4px 0; max-width: 70ch; }
  h2 + p { margin-bottom: 14px; }
  @media (max-width: 420px) { .grid { grid-template-columns: 1fr 1fr; } .tile { min-height: 124px; } .tile:last-child:nth-child(odd) { grid-column: 1 / -1; } }
</style>
