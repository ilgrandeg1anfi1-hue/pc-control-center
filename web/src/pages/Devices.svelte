<script lang="ts">
  // What this phone can be for the PC (microphone, speaker, …) and which audio devices Windows uses.
  import { onMount } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt } from '../lib/confirm.svelte'
  import { on, navigate } from '../lib/state.svelte'
  import { seg } from '../lib/motion'
  import Icon from '../lib/Icon.svelte'
  import { phone, micOn, micOff, micQuality, micQualities, speakerOn, speakerOff, speakerVolume, type DeviceState, type MicQuality } from '../lib/phone.svelte'

  type Dev = { id: string; name: string; default: boolean }
  let audio = $state<{ outputs: Dev[]; inputs: Dev[] } | null>(null)
  let cable = $state<string | null | undefined>(undefined) // the virtual microphone on the PC; null = not installed
  let vdd = $state<boolean | undefined>(undefined) // the virtual monitor's driver is on the PC
  let failed = $state('')

  const names: Record<DeviceState, string> = { off: 'Disconnesso', connecting: 'Connessione in corso', connected: 'Connesso', active: 'Attivo', error: 'In errore' }

  async function load() {
    try { [audio, { mic: cable }] = await Promise.all([get('/api/u/audio'), get('/api/u/phone')]); failed = '' }
    catch (e: any) { failed = e.message }
    get<{ installed: boolean }>('/api/d/display/extra').then(r => (vdd = r.installed), () => {})
  }
  onMount(() => {
    load()
    const offs = [on('audio', load), on('reconnect', load)] // plugged in, unplugged, or changed from Windows
    return () => offs.forEach(f => f())
  })
  const choose = (id: string) => attempt(async () => { audio = await post('/api/u/audio/default', { id }) })
</script>

{#snippet state(s: DeviceState)}<span class="state {s}" role="status"><span class="dot"></span>{names[s]}</span>{/snippet}

<div class="page">
  <div class="page-head"><h1>Dispositivi del telefono</h1></div>

  {#if failed}<div class="card err" role="alert">{failed} <button class="tinted" onclick={load}>Riprova</button></div>{/if}

  <div class="grid">
    <section class="card dev" aria-label="Microfono">
      <header>
        <span class="ib" style="--ib: var(--c-ai)"><Icon name="mic" size={18} stroke={2} /></span>
        <div class="grow"><h2>Microfono</h2>{@render state(phone.mic.state)}</div>
        <input type="checkbox" role="switch" aria-label="Usa il telefono come microfono del PC" checked={phone.mic.state !== 'off' && phone.mic.state !== 'error'}
          disabled={cable === null} onchange={e => { e.currentTarget.checked ? micOn() : micOff() }} />
      </header>
      {#if cable === null}
        <p class="small muted">Sul PC manca il microfono virtuale VB-CABLE: senza, i programmi di Windows non possono ricevere la voce del telefono. Si scarica da <b>vb-audio.com/Cable</b>; dopo l’installazione controlla qui sotto che l’uscita di Windows sia ancora la tua.</p>
      {:else}
        {#if phone.mic.error}<p class="small bad-text" role="alert">{phone.mic.error}</p>{/if}
        <div class="meter" aria-hidden="true"><span style="transform: scaleX({phone.mic.level})"></span></div>
        <div class="line">
          <button class="tinted" aria-pressed={phone.mic.muted} disabled={phone.mic.state === 'off' || phone.mic.state === 'error'} onclick={() => (phone.mic.muted = !phone.mic.muted)}>{phone.mic.muted ? 'Riattiva' : 'Silenzia'}</button>
          <div class="seg" use:seg role="group" aria-label="Qualità del microfono">
            {#each Object.entries(micQualities) as [k, v]}<button aria-pressed={phone.mic.quality === k} onclick={() => micQuality(k as MicQuality)}>{v.label}</button>{/each}
          </div>
        </div>
        <p class="small faint">In Discord e negli altri programmi scegli <b>{cable ?? '…'}</b>.{#if phone.mic.state === 'active'} Ritardo sul PC: {phone.mic.ms} ms.{/if}</p>
      {/if}
    </section>

    <section class="card dev" aria-label="Altoparlante">
      <header>
        <span class="ib" style="--ib: var(--c-dash)"><Icon name="volume" size={18} stroke={2} /></span>
        <div class="grow"><h2>Altoparlante</h2>{@render state(phone.speaker.state)}</div>
        <input type="checkbox" role="switch" aria-label="Ascolta l'audio del PC sul telefono" checked={phone.speaker.state !== 'off' && phone.speaker.state !== 'error'}
          onchange={e => { e.currentTarget.checked ? speakerOn() : speakerOff() }} />
      </header>
      {#if phone.speaker.error}<p class="small bad-text" role="alert">{phone.speaker.error}</p>{/if}
      <div class="line">
        <button class="icon" aria-label={phone.speaker.muted ? 'Riattiva audio' : 'Silenzia'} aria-pressed={phone.speaker.muted} onclick={() => { phone.speaker.muted = !phone.speaker.muted; speakerVolume() }}><Icon name={phone.speaker.muted ? 'mute' : 'volume'} size={20} /></button>
        <input type="range" min="0" max="100" aria-label="Volume sul telefono" bind:value={phone.speaker.volume} oninput={speakerVolume} />
      </div>
      <p class="small faint">{phone.speaker.state === 'active' && phone.speaker.ms ? `Ritardo dell'uscita di questo dispositivo: ${phone.speaker.ms} ms.` : 'L’audio del PC, su questo dispositivo.'}</p>
    </section>

    <section class="card dev" aria-label="Schermo">
      <header>
        <span class="ib" style="--ib: var(--c-desk)"><Icon name="desktop" size={18} stroke={2} /></span>
        <div class="grow"><h2>Schermo</h2><span class="small faint">Vedi e controlla il PC</span></div>
        <button class="tinted" onclick={() => navigate('/desktop')}>Apri</button>
      </header>
    </section>

    <section class="card dev" aria-label="Secondo schermo">
      <header>
        <span class="ib" style="--ib: var(--c-desk)"><Icon name="window" size={18} stroke={2} /></span>
        <div class="grow"><h2>Secondo schermo</h2><span class="small faint">Un monitor in più per il PC</span></div>
        <button class="tinted" disabled={!vdd} onclick={() => navigate('/desktop/extra')}>Apri</button>
      </header>
      {#if vdd === false}<p class="small muted">Sul PC manca il driver del monitor virtuale. Si installa da PowerShell con <code>winget install Parsec.ParsecVDD</code>.</p>{/if}
    </section>
  </div>

  {#if audio}
    <div class="section-title">Audio di Windows</div>
    <div class="group">
      {#each [['Uscita', audio.outputs, 'volume'], ['Microfono', audio.inputs, 'mic']] as [label, list, icon]}
        <label class="row">
          <span class="ib"><Icon name={icon as string} size={18} stroke={2} /></span>
          <span class="name">{label}</span>
          {#if (list as Dev[]).length}
            <select aria-label="{label} di Windows" value={(list as Dev[]).find(d => d.default)?.id} onchange={e => choose(e.currentTarget.value)}>
              {#each list as Dev[] as d (d.id)}<option value={d.id}>{d.name}</option>{/each}
            </select>
          {:else}<span class="end">Nessuno</span>{/if}
        </label>
      {/each}
    </div>
  {/if}
</div>

<style>
  .grid { display: grid; gap: var(--sp-3); grid-template-columns: repeat(auto-fit, minmax(min(100%, 440px), 1fr)); align-items: start; }
  .dev { display: grid; gap: var(--sp-3); }
  header { display: flex; align-items: center; gap: var(--sp-3); }
  h2 { margin: 0; font-size: var(--fs-head); font-weight: 600; }
  p { margin: 0; }
  .grow { flex: 1; min-width: 0; }
  .state { display: inline-flex; align-items: center; gap: 6px; font-size: var(--fs-foot); color: var(--text-2); }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: var(--text-3); transition: background-color var(--dur-3) var(--ease); }
  .connecting .dot { background: var(--warn); animation: pulse 0.9s var(--ease-in-out) infinite alternate; }
  .connected .dot { background: var(--accent); }
  .active .dot { background: var(--ok); }
  .error .dot { background: var(--bad); }
  @keyframes pulse { to { opacity: 0.35; } }
  @media (prefers-reduced-motion: reduce) { .connecting .dot { animation: none; } }
  .meter { height: 6px; border-radius: var(--pill); background: var(--surface-2); overflow: hidden; }
  .meter span { display: block; height: 100%; background: var(--ok); transform-origin: left; transition: transform 90ms linear; }
  .line { display: flex; align-items: center; gap: var(--sp-3); flex-wrap: wrap; }
  .line input[type='range'] { flex: 1; width: auto; }
  .bad-text { color: var(--bad); }
  .err { display: flex; align-items: center; justify-content: space-between; gap: var(--sp-3); margin-bottom: var(--sp-3); }
  .name { flex: none; }
  .row select { flex: 1; min-width: 0; width: auto; margin-left: auto; max-width: 420px; text-overflow: ellipsis; }
</style>
