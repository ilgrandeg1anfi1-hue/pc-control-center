<script lang="ts">
  // Shown while the PC does not answer. A page served by the PC cannot switch it on (a browser cannot send the
  // magic packet), so "Turn on" guides the user through the FRITZ!Box, then waits for the PC to really answer.
  import { onMount } from 'svelte'
  import { auth, live, lastSeen, navigate } from './state.svelte'
  import StatusCapsule from './StatusCapsule.svelte'
  import Icon from './Icon.svelte'
  import { t, locale } from './i18n'

  const TIMEOUT = 4 * 60_000
  let phase = $state<'off' | 'steps' | 'waking' | 'failed'>('off')
  let wakeStart = 0
  let elapsed = $state(0)
  const wakeInfo = (() => {
    try { return JSON.parse(localStorage.getItem('wake.info') || 'null') as { mac?: string; gateway?: string | null; broadcast?: string | null } | null }
    catch { return null }
  })()
  const routerUrl = wakeInfo?.gateway && /^(10\.|172\.(1[6-9]|2\d|3[01])\.|192\.168\.)[\d.]+$/.test(wakeInfo.gateway) ? `http://${wakeInfo.gateway}` : 'http://192.168.178.1'

  const when = $derived.by(() => {
    if (!lastSeen.at) return ''
    const d = new Date(lastSeen.at), today = new Date().toDateString() === d.toDateString()
    const yesterday = new Date(Date.now() - 86_400_000).toDateString() === d.toDateString()
    const time = d.toLocaleTimeString(locale, { hour: '2-digit', minute: '2-digit' })
    const day = today ? t('today') : yesterday ? t('yesterday') : d.toLocaleDateString(locale, { day: 'numeric', month: 'long' })
    return t('Last response {day} at {time}.', { day, time })
  })

  // asks the PC itself: only its answer counts as "on"
  async function probe() {
    try {
      const r = await fetch('/api/auth/state', { credentials: 'same-origin', cache: 'no-store', signal: AbortSignal.timeout(5000) })
      if (!r.ok) return false
      const waking = phase === 'waking'
      await auth.refresh()
      if (waking && live.online) navigate('/desktop') // what the user powered it on for; after a login they land there too
      return live.online
    } catch { return false }
  }

  let alive = true, delay = 3000, timer: ReturnType<typeof setTimeout>, loopGen = 0
  async function loop(gen: number) {
    if (!alive || gen !== loopGen) return
    if (phase === 'waking') {
      elapsed = Date.now() - wakeStart
      if (elapsed > TIMEOUT) phase = 'failed'
    }
    if (await probe()) return
    if (!alive || gen !== loopGen) return
    // every 3 s while waking, otherwise slowing down to 30 s: nobody is waiting for it
    delay = phase === 'waking' ? 3000 : Math.min(30_000, delay * 1.5)
    timer = setTimeout(() => loop(gen), delay)
  }
  onMount(() => {
    const gen = ++loopGen
    timer = setTimeout(() => loop(gen), delay)
    const clock = setInterval(() => { if (phase === 'waking') elapsed = Date.now() - wakeStart }, 1000)
    // Returning from the WireGuard VPN app back to Tailscale: probe immediately instead of waiting up to 30 s
    const probeNow = () => {
      if (!alive || document.hidden) return
      clearTimeout(timer)
      delay = 3000
      const g = ++loopGen
      timer = setTimeout(() => loop(g), 150)
    }
    document.addEventListener('visibilitychange', probeNow)
    addEventListener('online', probeNow)
    addEventListener('pageshow', probeNow)
    return () => {
      alive = false
      clearTimeout(timer)
      clearInterval(clock)
      document.removeEventListener('visibilitychange', probeNow)
      removeEventListener('online', probeNow)
      removeEventListener('pageshow', probeNow)
    }
  })

  // check at once and then every 3 s: the idle backoff may be at 30 s
  function started() {
    phase = 'waking'; wakeStart = Date.now(); elapsed = 0; delay = 3000
    clearTimeout(timer)
    const gen = ++loopGen
    timer = setTimeout(() => loop(gen), 3000)
  }
</script>

<div class="offline-page">
  <h1>{lastSeen.machine || auth.machine || t('Your PC')}</h1>

  {#if phase === 'waking'}
    <StatusCapsule state="waking" title={t('Waiting for the PC')} detail={t('Checking every 3 seconds. It usually takes 20 seconds to 2 minutes.')}>
      <button class="plain" onclick={() => (phase = 'steps')}>{t('Review the steps')}</button>
    </StatusCapsule>
    <p class="muted small num wait">{t('Waiting: {m} min {s} s. The remote desktop opens as soon as it answers.', { m: Math.floor(elapsed / 60000), s: Math.floor((elapsed % 60000) / 1000) })}</p>
  {:else if phase === 'failed'}
    <StatusCapsule state="offline" title={t('The PC did not respond')} detail={t('No response for 4 minutes.')}>
      <button class="tinted" onclick={() => (phase = 'steps')}>{t('Try again')}</button>
    </StatusCapsule>
    <div class="card causes">
      <h2>{t('Most likely causes')}</h2>
      <ol>
        <li>{t('The VPN or Tailscale is not active on the phone at the right time: sending the command needs the FRITZ!Box VPN, connecting needs Tailscale.')}</li>
        <li>{t('In the BIOS, "ErP Ready" is on or "Power On By PCI-E" is off: the network card gets no power while the PC is off.')}</li>
        <li>{t("There was a power cut after the shutdown: many motherboards do not power on from the network until the PC is switched on by hand once.")}</li>
        <li>{t('The network cable is unplugged or the PC is connected only over Wi-Fi.')}</li>
        <li>{t('The PC was turned off by holding down the power button.')}</li>
      </ol>
      <p class="muted small">{t('When the PC is on, you can check all the requirements and run a test from Power, Remote power-on.')}</p>
    </div>
  {:else}
    <StatusCapsule state="offline" title={t('Off or unreachable')} detail={when || t('The PC does not respond: it may be off, asleep or offline.')}>
      {#if phase === 'off'}<button class="primary" onclick={() => (phase = 'steps')}><Icon name="power" size={18} stroke={2.2} />{t('Turn on')}</button>{/if}
    </StatusCapsule>
  {/if}

  {#if phase === 'steps'}
    <section class="card steps" aria-label={t('How to turn on the PC')}>
      <h2>{t('Turn on the PC from the FRITZ!Box')}</h2>
      <ol>
        <li><b>{t('Turn on the FRITZ!Box VPN')}</b><span>{t('In the WireGuard app on the phone. If the phone keeps only one VPN active at a time, Tailscale turns off: that is normal.')}</span></li>
        <li><b>{t('Start the PC from the FRITZ!Box')}</b><span>{t('Home network, Network: open the PC with the pencil icon and press "Start computer".')}{#if wakeInfo?.mac} <code class="mono">{wakeInfo.mac}</code>{/if}</span>
          <a class="btn" href={routerUrl} target="_blank" rel="noopener noreferrer">{t('Open FRITZ!Box')}</a></li>
        <li><b>{t('Turn Tailscale back on')}</b><span>{t('Turn off the FRITZ!Box VPN if needed, then turn on Tailscale and come back here.')}</span></li>
      </ol>
      <div class="row-actions">
        <button class="plain" onclick={() => (phase = 'off')}>{t('Cancel')}</button>
        <button class="primary" onclick={started}>{t('I started the PC')}</button>
      </div>
    </section>
  {/if}
</div>

<style>
  .offline-page { max-width: 620px; margin: 0 auto; padding: calc(28px + var(--safe-t)) calc(20px + var(--safe-r)) calc(32px + var(--safe-b)) calc(20px + var(--safe-l)); display: grid; gap: 14px; }
  h1 { margin-bottom: 4px; }
  h2 { font-size: 17px; font-weight: 650; margin-bottom: 10px; }
  .wait { padding: 0 6px; }
  .card { background: var(--surface); border-radius: var(--radius-l); padding: 18px; box-shadow: var(--edge); }
  ol { margin: 0; padding-left: 20px; display: grid; gap: 12px; }
  .steps li span { display: block; color: var(--text-2); font-size: 14px; margin-top: 2px; }
  .steps li .btn { margin-top: 8px; background: color-mix(in srgb, var(--accent) 16%, transparent); color: var(--accent); }
  .causes li { font-size: 14px; }
  .causes p { margin-top: 12px; }
  .row-actions { display: flex; justify-content: flex-end; gap: 8px; margin-top: 16px; }
</style>
