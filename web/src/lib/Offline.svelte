<script lang="ts">
  // Shown while the PC does not answer. A page served by the PC cannot switch it on (a browser cannot send the
  // magic packet), so "Accendi" guides the user through the FRITZ!Box, then waits for the PC to really answer.
  import { onMount } from 'svelte'
  import { auth, live, lastSeen, navigate } from './state.svelte'
  import StatusCapsule from './StatusCapsule.svelte'
  import Icon from './Icon.svelte'

  const TIMEOUT = 4 * 60_000
  let phase = $state<'off' | 'steps' | 'waking' | 'failed'>('off')
  let wakeStart = 0
  let elapsed = $state(0)

  const when = $derived.by(() => {
    if (!lastSeen.at) return ''
    const d = new Date(lastSeen.at), today = new Date().toDateString() === d.toDateString()
    const yesterday = new Date(Date.now() - 86_400_000).toDateString() === d.toDateString()
    const t = d.toLocaleTimeString('it-IT', { hour: '2-digit', minute: '2-digit' })
    return `Ultima risposta ${today ? 'oggi' : yesterday ? 'ieri' : d.toLocaleDateString('it-IT', { day: 'numeric', month: 'long' })} alle ${t}.`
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

  let alive = true, delay = 3000, timer: ReturnType<typeof setTimeout>
  async function loop() {
    if (!alive) return
    if (phase === 'waking') {
      elapsed = Date.now() - wakeStart
      if (elapsed > TIMEOUT) phase = 'failed'
    }
    if (await probe()) return
    // every 3 s while waking, otherwise slowing down to 30 s: nobody is waiting for it
    delay = phase === 'waking' ? 3000 : Math.min(30_000, delay * 1.5)
    timer = setTimeout(loop, delay)
  }
  onMount(() => {
    timer = setTimeout(loop, delay)
    return () => { alive = false; clearTimeout(timer) }
  })

  // check at once and then every 3 s: the idle backoff may be at 30 s
  function started() { phase = 'waking'; wakeStart = Date.now(); elapsed = 0; clearTimeout(timer); timer = setTimeout(loop, 3000) }
</script>

<div class="offline-page">
  <h1>{lastSeen.machine || auth.machine || 'Il tuo PC'}</h1>

  {#if phase === 'waking'}
    <StatusCapsule state="waking" title="In attesa del PC" detail="Controllo ogni 3 secondi. Di solito servono da 20 secondi a 2 minuti.">
      <button class="plain" onclick={() => (phase = 'steps')}>Rivedi i passaggi</button>
    </StatusCapsule>
    <p class="muted small num wait">Attesa: {Math.floor(elapsed / 60000)} min {Math.floor((elapsed % 60000) / 1000)} s. Appena risponde si apre il desktop remoto.</p>
  {:else if phase === 'failed'}
    <StatusCapsule state="offline" title="Il PC non ha risposto" detail="Sono passati 4 minuti senza risposta.">
      <button class="tinted" onclick={() => (phase = 'steps')}>Riprova</button>
    </StatusCapsule>
    <div class="card causes">
      <h2>Cause più probabili</h2>
      <ol>
        <li>La VPN o Tailscale non sono attive sul telefono nel momento giusto: per il comando serve la VPN del FRITZ!Box, per collegarti serve Tailscale.</li>
        <li>Nel BIOS «ErP Ready» è attivo o «Power On By PCI-E» è disattivato: la scheda di rete resta senza corrente a PC spento.</li>
        <li>C'è stata un'interruzione di corrente dopo lo spegnimento: molte schede madri non si riaccendono da rete finché il PC non viene acceso una volta a mano.</li>
        <li>Il cavo di rete è scollegato oppure il PC è collegato solo in Wi-Fi.</li>
        <li>Il PC è stato spento tenendo premuto il pulsante di accensione.</li>
      </ol>
      <p class="muted small">Quando il PC è acceso puoi verificare tutti i requisiti e fare una prova da Alimentazione, Accensione da remoto.</p>
    </div>
  {:else}
    <StatusCapsule state="offline" title="Spento o non raggiungibile" detail={when || 'Il PC non risponde: potrebbe essere spento, in sospensione o senza rete.'}>
      {#if phase === 'off'}<button class="primary" onclick={() => (phase = 'steps')}><Icon name="power" size={18} stroke={2.2} />Accendi</button>{/if}
    </StatusCapsule>
  {/if}

  {#if phase === 'steps'}
    <section class="card steps" aria-label="Come accendere il PC">
      <h2>Accendi il PC dal FRITZ!Box</h2>
      <ol>
        <li><b>Attiva la VPN del FRITZ!Box</b><span>Nell'app WireGuard sul telefono. Se il telefono tiene attiva una sola VPN alla volta, Tailscale si spegne: è normale.</span></li>
        <li><b>Avvia il PC dal FRITZ!Box</b><span>Rete domestica, Rete: apri il PC con la matita e premi «Avvia computer».</span>
          <a class="btn" href="http://192.168.178.1" target="_blank" rel="noopener noreferrer">Apri FRITZ!Box</a></li>
        <li><b>Riattiva Tailscale</b><span>Disattiva la VPN del FRITZ!Box se serve, poi attiva Tailscale e torna qui.</span></li>
      </ol>
      <div class="row-actions">
        <button class="plain" onclick={() => (phase = 'off')}>Annulla</button>
        <button class="primary" onclick={started}>Ho avviato il PC</button>
      </div>
    </section>
  {/if}
</div>

<style>
  .offline-page { max-width: 620px; margin: 0 auto; padding: calc(28px + var(--safe-t)) calc(20px + var(--safe-r)) calc(32px + var(--safe-b)) calc(20px + var(--safe-l)); display: grid; gap: 14px; }
  h1 { margin-bottom: 4px; }
  h2 { font-size: 17px; font-weight: 650; margin-bottom: 10px; }
  .wait { padding: 0 6px; }
  .card { background: var(--surface); border-radius: var(--radius-l); padding: 18px; box-shadow: var(--hairline); }
  ol { margin: 0; padding-left: 20px; display: grid; gap: 12px; }
  .steps li span { display: block; color: var(--text-2); font-size: 14px; margin-top: 2px; }
  .steps li .btn { margin-top: 8px; background: color-mix(in srgb, var(--accent) 16%, transparent); color: var(--accent); }
  .causes li { font-size: 14px; }
  .causes p { margin-top: 12px; }
  .row-actions { display: flex; justify-content: flex-end; gap: 8px; margin-top: 16px; }
</style>
