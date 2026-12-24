<script lang="ts">
  import { dec, t } from '../../i18n'
  import Icon from '../../Icon.svelte'
  import MediaCard from '../../MediaCard.svelte'
  import { seg } from '../../motion'
  import { qualities, type Info, type Quality, type Side, type Transport } from '../../remote'
  import type { ControlSettings, HostCapabilities } from '../types'
  import PlacePicker from './PlacePicker.svelte'

  export type DMode = { width: number; height: number; hz: number }
  export type DisplayInfo = { current: DMode; modes: DMode[] }
  export type VolumeInfo = { level: number; muted: boolean }

  let { settings, caps, quality, link, linkInUse, info, volume, display, audio, stats, coarse, extra, onSettings, onQuality, onLink, onMonitor, onVolume, onDisplay, onAudio, onStats, onReport, onRelease, onWebcam }: {
    settings: ControlSettings
    caps: HostCapabilities
    quality: Quality
    link: Transport
    linkInUse: string
    info: Info | null
    volume: VolumeInfo | null
    display: DisplayInfo | null
    audio: boolean
    stats: boolean
    coarse: boolean
    /** Set when this device is a second monitor. */
    extra: { sizes: Record<number, number>; size: number; onSize: (n: number) => void; sides: [Side, string][]; side: Side; onSide: (s: Side) => void } | null
    onSettings: (next: ControlSettings) => void
    onQuality: (q: Quality) => void
    onLink: (v: Transport) => void
    onMonitor: (i: number) => void
    onVolume: (level: number, muted: boolean) => void
    onDisplay: (m: DMode) => void
    onAudio: () => void
    onStats: () => void
    onReport: () => void
    onRelease: () => void
    onWebcam: () => void
  } = $props()

  const set = <K extends keyof ControlSettings>(key: K, val: ControlSettings[K]) => onSettings({ ...settings, [key]: val })
  const num = (e: Event) => +(e.currentTarget as HTMLInputElement).value
  const modeKey = (m: DMode) => `${m.width}x${m.height}@${m.hz}`
  const links: [Transport, string][] = [['auto', t('Automatic')], ['rtc', 'WebRTC'], ['ws', 'WebSocket']]
</script>

{#snippet toggle(label: string, on: boolean, change: () => void)}
  <label class="line"><span>{label}</span><input type="checkbox" role="switch" checked={on} onchange={change} /></label>
{/snippet}
{#snippet slider(label: string, value: number, min: number, max: number, step: number, change: (v: number) => void)}
  <label class="slider"><span>{label}<b>{dec(value, 1)}×</b></span><input type="range" {min} {max} {step} {value} oninput={e => change(num(e))} /></label>
{/snippet}

<button type="button" class="cam" onclick={onWebcam}><i class="ib" style="--ib: var(--c-bell)"><Icon name="camera" size={18} stroke={2} /></i><span>{t('PC webcam')}</span><Icon name="chevron" size={18} /></button>

{#if coarse}
  <section>
    <h3>{t('Control')}</h3>
    <div class="seg" use:seg role="group" aria-label={t('Control mode')}>
      <button type="button" aria-pressed={settings.mode === 'mouse'} onclick={() => set('mode', 'mouse')}>Trackpad</button>
      <button type="button" aria-pressed={settings.mode === 'touch'} onclick={() => set('mode', 'touch')}>{t('Direct touch')}</button>
    </div>
    {#if settings.mode === 'mouse'}
      {@render slider(t('Pointer speed'), settings.sensitivity, 0.5, 4, 0.1, v => set('sensitivity', v))}
      {@render slider(t('Acceleration'), settings.acceleration, 1, 2, 0.1, v => set('acceleration', v))}
      {@render slider(t('Scrolling speed'), settings.scrollSpeed, 0.4, 3, 0.1, v => set('scrollSpeed', v))}
      {@render toggle(t('Left and right buttons'), settings.showMouseDock, () => set('showMouseDock', !settings.showMouseDock))}
    {:else}
      {@render toggle(t('Windows touch gestures'), settings.nativeTouch && caps.nativeTouch, () => set('nativeTouch', !settings.nativeTouch))}
      <p class="hint">{caps.nativeTouch ? t('On: Windows itself reads the fingers, as on a touch screen, and three fingers zoom the view. For drawing and games.') : t('This PC does not accept touch: the fingers act as a mouse.')}</p>
      {#if !settings.nativeTouch || !caps.nativeTouch}{@render slider(t('Scrolling speed'), settings.touchScrollSpeed, 0.4, 3, 0.1, v => set('touchScrollSpeed', v))}{/if}
    {/if}
    {@render toggle(t('Natural scrolling'), settings.naturalScroll, () => set('naturalScroll', !settings.naturalScroll))}
    {#if 'vibrate' in navigator}{@render toggle(t('Vibration'), settings.hapticsEnabled, () => set('hapticsEnabled', !settings.hapticsEnabled))}{/if}
    {@render toggle(t('Click sound'), settings.audioFeedback, () => set('audioFeedback', !settings.audioFeedback))}
  </section>
{/if}

{#if extra}
  <section>
    <h3>{t('Second screen: position')}</h3>
    <PlacePicker sides={extra.sides} side={extra.side} onset={extra.onSide} />
    <h3 class="sub">{t('Second screen: size')}</h3>
    <div class="seg" use:seg role="group" aria-label={t('Size of the second screen')}>
      {#each Object.entries(extra.sizes) as [short, long] (short)}<button type="button" aria-pressed={extra.size === +short} onclick={() => extra.onSize(+short)}>{long}×{short}</button>{/each}
    </div>
  </section>
{/if}

<section>
  <h3>{t('Sound')}</h3>
  {@render toggle(t('Hear the PC here'), audio, onAudio)}
  {#if volume}
    <div class="volume">
      <button type="button" class="round" aria-label={volume.muted ? t('Unmute PC audio') : t('Mute the PC')} onclick={() => onVolume(volume.level, !volume.muted)}><Icon name={volume.muted ? 'mute' : 'volume'} size={20} /></button>
      <input type="range" min="0" max="100" value={volume.level} aria-label={t('PC volume')} oninput={e => onVolume(num(e), volume.muted)} />
      <b>{volume.level}%</b>
    </div>
  {/if}
  {#if coarse}<MediaCard compact />{/if}
</section>

<section>
  <h3>{t('Picture')}</h3>
  <div class="seg" use:seg role="group" aria-label={t('Quality')}>
    {#each Object.entries(qualities) as [q, v] (q)}<button type="button" aria-pressed={quality === q} onclick={() => onQuality(q as Quality)}>{v.label}</button>{/each}
  </div>
  {#if !extra && info && info.monitors > 1}
    <div class="seg" use:seg role="group" aria-label={t('PC screen')}>
      {#each Array.from({ length: info.monitors }, (_, i) => i) as i (i)}<button type="button" aria-pressed={info.monitor === i} onclick={() => onMonitor(i)}>{i === 0 ? t('Main') : t('Screen {n}', { n: i + 1 })}</button>{/each}
    </div>
  {/if}
  {#if display && !extra}
    <label class="line"><span>{t('PC monitor resolution')}</span>
      <select value={modeKey(display.current)} onchange={e => { const m = display.modes.find(x => modeKey(x) === e.currentTarget.value); if (m) onDisplay(m) }}>
        {#each display.modes as m (modeKey(m))}<option value={modeKey(m)}>{m.width}×{m.height}, {m.hz} Hz</option>{/each}
      </select>
    </label>
  {/if}
</section>

<section>
  <h3>{t('Connection')}{linkInUse && ': ' + t('{link} in use', { link: linkInUse })}</h3>
  <div class="seg" use:seg role="group" aria-label={t('Connection')}>
    {#each links as [v, name] (v)}<button type="button" aria-pressed={link === v} onclick={() => onLink(v)}>{name}</button>{/each}
  </div>
  {@render toggle(t('Show statistics on screen'), stats, onStats)}
  <div class="buttons">
    <button type="button" onclick={onReport}>{t('Copy connection report')}</button>
    <button type="button" onclick={onRelease}>{t('Release keys')}</button>
  </div>
  {#if !caps.sas}<p class="hint">{t('Ctrl+Alt+Del works only with the installed version of PC Control Center.')}</p>{/if}
</section>

{#if coarse}
  <p class="hint">
    {settings.mode === 'mouse'
      ? t('Trackpad: move a finger to move the pointer, tap to click, hold or tap with two fingers for the right button. Tap, then tap again and move to drag. Two fingers scroll, a pinch zooms the view.')
      : t('Direct touch: tap to click, tap twice for a double click, slide one finger to scroll. Hold and release for the right button, hold and move to drag or select. Two fingers zoom and move the view, or tap for the right button.')}
    {#if settings.mode === 'mouse'}{t('Three fingers: up for Task view, down for the desktop, sideways to switch apps, tap for the middle click.')}{/if}
  </p>
{/if}

<style>
  section { display: grid; gap: 8px; padding: 14px; border-radius: 20px; background: rgba(255, 255, 255, 0.07); min-width: 0; }
  .cam { min-height: 52px; padding: 8px 14px; gap: 10px; border-radius: 20px; background: rgba(255, 255, 255, 0.16); box-shadow: none; color: #fff; font-size: 15px; font-weight: 600; }
  .cam span { flex: 1; text-align: left; }
  h3 { margin: 0; font-size: 13px; font-weight: 650; color: rgba(255, 255, 255, 0.7); }
  h3.sub { margin-top: 6px; }
  .seg { display: flex; background: rgba(0, 0, 0, 0.25); --lens: rgba(255, 255, 255, 0.24); --lens-edge: inset 0 1px 0 rgba(255, 255, 255, 0.3); }
  .seg button { flex: 1 0 auto; padding: 4px 10px; color: rgba(255, 255, 255, 0.74); }
  .seg button[aria-pressed='true'] { color: #fff; }
  .line { display: flex; align-items: center; justify-content: space-between; gap: 12px; min-height: 44px; font-size: 15px; }
  .line select { max-width: 60%; color: #fff; background: rgba(0, 0, 0, 0.25); }
  .slider { display: grid; gap: 2px; font-size: 15px; }
  .slider span { display: flex; justify-content: space-between; }
  .slider b, .volume b { font-weight: 600; font-variant-numeric: tabular-nums; color: rgba(255, 255, 255, 0.7); }
  input[type='range'] { width: 100%; min-width: 0; min-height: 36px; accent-color: #fff; }
  .volume { display: flex; align-items: center; gap: 10px; }
  .round { flex: none; width: 44px; height: 44px; padding: 0; background: rgba(255, 255, 255, 0.12); box-shadow: none; color: #fff; }
  .buttons { display: flex; flex-wrap: wrap; gap: 8px; }
  .buttons button { flex: 1 0 auto; background: rgba(255, 255, 255, 0.12); box-shadow: none; color: #fff; font-size: 14px; }
  .hint { margin: 0; font-size: 12.5px; line-height: 1.45; color: rgba(255, 255, 255, 0.62); }
</style>
