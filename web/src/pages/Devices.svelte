<script lang="ts">
  // What this phone can be for the PC (microphone, speaker, …) and which audio devices Windows uses.
  import { onMount } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt } from '../lib/confirm.svelte'
  import { on, navigate } from '../lib/state.svelte'
  import { seg } from '../lib/motion'
  import { fill } from '../lib/touch'
  import Failed from '../lib/Failed.svelte'
  import Icon from '../lib/Icon.svelte'
  import { t, dec } from '../lib/i18n'
  import { phone, handheld, camOn, camOff, camTurn, micOn, micOff, micClean, micQuality, micQualities, speakerOn, speakerOff, speakerVolume, type DeviceState, type MicQuality } from '../lib/phone.svelte'

  type Dev = { id: string; name: string; default: boolean }
  let audio = $state<{ outputs: Dev[]; inputs: Dev[] } | null>(null)
  let cable = $state<string | null | undefined>(undefined) // the virtual microphone on the PC; null = not installed
  let webcam = $state<{ name: string; problem: string | null } | null>(null) // the camera Windows sees; problem = why it cannot be used
  let vdd = $state<boolean | undefined>(undefined) // the virtual monitor's driver is on the PC
  let failed = $state('')
  let installing = $state(false)
  async function install() {
    installing = true
    if (await attempt(() => post('/api/u/display/extra/install'), t('Driver installed')) !== undefined) load()
    installing = false
  }

  const names: Record<DeviceState, string> = { off: t('Disconnected'), connecting: t('Connecting'), connected: t('Connected'), active: t('Active'), error: t('Error') }

  async function load() {
    try { [audio, { mic: cable, cam: webcam }] = await Promise.all([get('/api/u/audio'), get('/api/u/phone')]); failed = '' }
    catch (e: any) { failed = e.message }
    get<{ installed: boolean }>('/api/d/display/extra').then(r => (vdd = r.installed), () => {})
  }
  onMount(() => {
    load()
    const offs = [on('audio', load), on('reconnect', load)] // plugged in, unplugged, or changed from Windows
    return () => offs.forEach(f => f())
  })
  // on the PC itself its own cameras are already there: the one to use is the phone's
  async function askPhone() {
    if (await attempt(() => post('/api/u/phone/ask-camera'), t('Confirm on the phone, with PC Control Center open')) !== undefined)
      watchCamera()
  }
  async function watchCamera() {
    const list = await attempt(() => get<{ id: string; name: string }[]>('/api/u/webcam'))
    const id = list?.find(c => webcam && c.name.startsWith(webcam.name))?.id // Windows adds "(Fotocamera virtuale di Windows)"
    if (id) { localStorage.setItem('webcam.id', id); navigate('/desktop/webcam') }
  }
  // speaker first: iOS starts sound only inside the tap, before the other two ask for permission
  async function all() { speakerOn(); if (cable !== null) await micOn(); if (!webcam?.problem) await camOn() }
  async function choose(el: HTMLSelectElement, list: 'outputs' | 'inputs') {
    await attempt(async () => { audio = await post('/api/u/audio/default', { id: el.value }) })
    el.value = audio![list].find(d => d.default)?.id ?? '' // Windows refused: back to the one it uses
  }
  const isOn = (s: DeviceState) => s !== 'off' && s !== 'error'
  /** A device that fails at once never changes state, and the switch would stay where the finger left it. */
  async function flip(el: HTMLInputElement, d: { state: DeviceState }, on: () => Promise<void>, off: () => void) {
    if (el.checked) await on(); else off()
    el.checked = isOn(d.state)
  }
</script>

{#snippet state(s: DeviceState)}<span class="state {s}" role="status"><span class="dot"></span>{names[s]}</span>{/snippet}

<div class="page">
  <div class="page-head"><h1>{t('Phone devices')}</h1></div>

  <button class="primary all" disabled={[phone.speaker, phone.mic, phone.cam].every(d => isOn(d.state))} onclick={all}><Icon name="phone" size={18} />{t('Connect everything')}</button>
  <p class="small muted">{t('This device becomes the microphone, camera and speaker of the PC, for Discord, Zoom and the others.')}</p>

  {#if failed}<Failed text={failed} onretry={load} />{/if}

  <div class="grid">
    <section class="card dev" aria-label={t('Microphone')}>
      <header>
        <span class="ib" style="--ib: var(--c-ai)"><Icon name="mic" size={18} stroke={2} /></span>
        <div class="grow"><h2>{t('Microphone')}</h2>{@render state(phone.mic.state)}</div>
        <input type="checkbox" role="switch" aria-label={t('Use the phone as the PC microphone')} checked={isOn(phone.mic.state)}
          disabled={cable === null} onchange={e => flip(e.currentTarget, phone.mic, micOn, micOff)} />
      </header>
      {#if cable === null}
        <p class="small muted">{@html t('The PC has no VB-CABLE virtual microphone: without it, Windows programs cannot receive the phone’s voice. Download it from <b>vb-audio.com/Cable</b>; after installing it, check below that the Windows output is still yours.')}</p>
      {:else}
        {#if phone.mic.error}<p class="small bad-text" role="alert">{phone.mic.error}</p>{/if}
        <div class="meter" aria-hidden="true"><span style="transform: scaleX({phone.mic.level})"></span></div>
        <div class="line">
          <button class="tinted" aria-pressed={phone.mic.muted} disabled={!isOn(phone.mic.state)} onclick={() => (phone.mic.muted = !phone.mic.muted)}>{phone.mic.muted ? t('Unmute') : t('Mute')}</button>
          <div class="seg" use:seg role="group" aria-label={t('Microphone quality')}>
            {#each Object.entries(micQualities) as [k, v]}<button aria-pressed={phone.mic.quality === k} onclick={() => micQuality(k as MicQuality)}>{v.label}</button>{/each}
          </div>
        </div>
        <label class="check">{t('Reduce echo and noise')}<input type="checkbox" role="switch" checked={phone.mic.clean} onchange={e => micClean(e.currentTarget.checked)} /></label>
        {#if isOn(phone.speaker.state) && !phone.mic.clean}<p class="small faint">{t('Turn it on, or use headphones, if the person listening hears their own voice.')}</p>{/if}
        <p class="small faint">{micQualities[phone.mic.quality].label}: {micQualities[phone.mic.quality].about}.{#if cable}{' ' + t('In Discord and other apps, choose')} <b>{cable}</b>.{/if}{#if phone.mic.state === 'active'}{' ' + t('Delay on the PC: {ms} ms.', { ms: phone.mic.ms })}{/if}</p>
      {/if}
    </section>

    <section class="card dev" aria-label={t('Hear the PC')}>
      <header>
        <span class="ib" style="--ib: var(--c-dash)"><Icon name="volume" size={18} stroke={2} /></span>
        <div class="grow"><h2>{t('Hear the PC')}</h2>{@render state(phone.speaker.state)}</div>
        <input type="checkbox" role="switch" aria-label={t("Play the PC's audio on the phone")} checked={isOn(phone.speaker.state)}
          onchange={e => flip(e.currentTarget, phone.speaker, speakerOn, speakerOff)} />
      </header>
      {#if phone.speaker.error}<p class="small bad-text" role="alert">{phone.speaker.error}</p>{/if}
      <div class="line">
        <button class="icon" aria-label={phone.speaker.muted ? t('Unmute audio') : t('Mute')} aria-pressed={phone.speaker.muted} onclick={() => { phone.speaker.muted = !phone.speaker.muted; speakerVolume() }}><Icon name={phone.speaker.muted ? 'mute' : 'volume'} size={20} /></button>
        <input type="range" min="0" max="100" aria-label={t('Volume on the phone')} bind:value={phone.speaker.volume} use:fill={phone.speaker.volume} oninput={speakerVolume} />
      </div>
      <p class="small faint">{phone.speaker.state === 'active' && phone.speaker.ms ? t("Output delay of this device: {ms} ms.", { ms: phone.speaker.ms }) : t('The PC’s audio, on this device.')}</p>
    </section>

    <section class="card dev" aria-label={t('Webcam')}>
      <header>
        <span class="ib" style="--ib: var(--c-bell)"><Icon name="camera" size={18} stroke={2} /></span>
        <div class="grow"><h2>{t('Webcam')}</h2>{#if !handheld && phone.cam.state === 'off'}<span class="small faint">{t('The phone camera')}</span>{:else}{@render state(phone.cam.state)}{/if}</div>
        {#if !handheld && phone.cam.state === 'off'}<button class="tinted" disabled={!webcam || !!webcam.problem} onclick={askPhone}>{t('Use the phone')}</button>
        {:else}<input type="checkbox" role="switch" aria-label={t('Use the phone as the PC webcam')} checked={isOn(phone.cam.state)}
          disabled={!!webcam?.problem && phone.cam.state === 'off'} onchange={e => flip(e.currentTarget, phone.cam, camOn, camOff)} />{/if}
      </header>
      {#if webcam?.problem}
        <p class="small muted">{t(webcam.problem)}.</p>
      {:else}
        {#if phone.cam.error}<p class="small bad-text" role="alert">{phone.cam.error}</p>{/if}
        {#if phone.cam.stream}
          <!-- svelte-ignore a11y_media_has_caption -->
          <video class:front={phone.cam.facing === 'user'} srcObject={phone.cam.stream} autoplay muted playsinline aria-label={t('Camera preview')}></video>
        {/if}
        {#if handheld || phone.cam.stream}
          <div class="seg" use:seg role="group" aria-label={t('Camera')}>
            <button aria-pressed={phone.cam.facing === 'user'} onclick={() => camTurn('user')}>{t('Front')}</button>
            <button aria-pressed={phone.cam.facing === 'environment'} onclick={() => camTurn('environment')}>{t('Rear')}</button>
          </div>
        {/if}
        <p class="small faint">{#if webcam}{t('In Discord and other apps, choose')} <b>{webcam.name}</b>.{/if}{#if phone.cam.state === 'active'}{' '}<span class="num">{phone.cam.size}, {phone.cam.fps} fps, {dec(phone.cam.kbps / 1000, 1)} Mbit/s</span>{phone.cam.inUse ? ' · ' + t('in use by a program') : ''}.{/if}</p>
      {/if}
    </section>

    <section class="card dev" aria-label={t('Screen')}>
      <header>
        <span class="ib" style="--ib: var(--c-desk)"><Icon name="desktop" size={18} stroke={2} /></span>
        <div class="grow"><h2>{t('Screen')}</h2><span class="small faint">{t('See and control the PC')}</span></div>
        <button class="tinted" onclick={() => navigate('/desktop')}>{t('Open')}</button>
      </header>
    </section>

    <section class="card dev" aria-label={t('Second screen')}>
      <header>
        <span class="ib" style="--ib: var(--c-desk)"><Icon name="window" size={18} stroke={2} /></span>
        <div class="grow"><h2>{t('Second screen')}</h2><span class="small faint">{t('An extra monitor for the PC')}</span></div>
        <button class="tinted" disabled={!vdd} onclick={() => navigate('/desktop/extra')}>{t('Open')}</button>
      </header>
      {#if vdd === false}
        <p class="small muted">{t('The PC needs the driver of the virtual screen, by Parsec. Windows may ask for a confirmation on the PC.')}</p>
        <button class="tinted" disabled={installing} onclick={install}>{installing ? t('Installing…') : t('Install the driver')}</button>
      {/if}
    </section>
  </div>

  {#if audio}
    <div class="section-title">{t('Windows audio')}</div>
    <div class="group">
      {#each [[t('Output'), 'outputs', 'volume'], [t('Microphone'), 'inputs', 'mic']] as const as [label, key, icon]}
        <label class="row">
          <span class="ib"><Icon name={icon} size={18} stroke={2} /></span>
          <span class="name">{label}</span>
          {#if audio[key].length}
            <select aria-label={t('{label} for Windows', { label })} value={audio[key].find(d => d.default)?.id} onchange={e => choose(e.currentTarget, key)}>
              {#each audio[key] as d (d.id)}<option value={d.id}>{d.name}</option>{/each}
            </select>
          {:else}<span class="end">{t('None')}</span>{/if}
        </label>
      {/each}
    </div>
  {/if}
</div>

<style>
  .grid { display: grid; gap: var(--sp-3); grid-template-columns: repeat(auto-fit, minmax(min(100%, 440px), 1fr)); align-items: start; }
  .dev { display: grid; gap: var(--sp-3); }
  .all + p { margin: 8px 4px var(--sp-4); }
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
  .check { display: flex; align-items: center; justify-content: space-between; gap: 12px; margin: 0; font-size: var(--fs-body); color: var(--text); }
  .dev > .tinted { justify-self: start; }
  .line { display: flex; align-items: center; gap: var(--sp-3); flex-wrap: wrap; }
  .line input[type='range'] { flex: 1; width: auto; }
  video { display: block; width: 100%; max-height: 50vh; object-fit: contain; border-radius: var(--radius-m); background: #000; }
  video.front { transform: scaleX(-1); } /* like a mirror; the PC gets it unflipped */
  .dev > .seg { justify-self: start; }
  .bad-text { color: var(--bad); }
  .name { flex: none; }
  .row select { flex: 1; min-width: 0; width: auto; margin-left: auto; max-width: 420px; text-overflow: ellipsis; text-align: right; text-align-last: right; justify-content: flex-end; }
</style>
