<script lang="ts" module>
  type Tab = 'control' | 'picture' | 'sound' | 'more'
  let last: Tab | null = null // the panel opens again where it was
</script>

<script lang="ts">
  import { dec, t, tc } from '../../i18n'
  import Icon from '../../Icon.svelte'
  import MediaCard from '../../MediaCard.svelte'
  import { seg } from '../../motion'
  import { fill } from '../../touch'
  import { qualities, type Info, type Quality, type Side } from '../../remote'
  import type { ControlSettings, HostCapabilities } from '../types'
  import PlacePicker from './PlacePicker.svelte'

  export type DMode = { width: number; height: number; hz: number }
  export type DisplayInfo = { current: DMode; modes: DMode[] }
  export type VolumeInfo = { level: number; muted: boolean }

  let { settings, padOnly, onPadOnly, modes, caps, quality, connection, info, volume, display, audio, stats, coarse, extra, onSettings, onQuality, onMonitor, onVolume, onDisplay, onAudio, onStats, onReport, onRelease, onWebcam, onFullscreen, onExit }: {
    settings: ControlSettings
    /** Trackpad and keyboard without the picture; null where it makes no sense. */
    padOnly: boolean | null
    onPadOnly: (on: boolean) => void
    /** Trackpad or touch: upright the choice is always in sight, above the picture. */
    modes: boolean
    caps: HostCapabilities
    quality: Quality
    /** Which way, and how long it takes. */
    connection: [string, string]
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
    onMonitor: (i: number) => void
    onVolume: (level: number, muted: boolean) => void
    onDisplay: (m: DMode) => void
    onAudio: () => void
    onStats: () => void
    onReport: () => void
    onRelease: () => void
    onWebcam: () => void
    /** Null where the browser has no full screen (iPhone). */
    onFullscreen: (() => void) | null
    onExit: () => void
  } = $props()

  // a mouse and a keyboard have nothing to set
  // svelte-ignore state_referenced_locally
  const tabs: [Tab, string][] = [...(coarse ? [['control', t('Control')] as [Tab, string]] : []), ...(padOnly ? [] : [['picture', t('Picture')] as [Tab, string]]), ['sound', t('Audio')], ['more', tc('options', 'Other')]]
  let tab = $state<Tab>(tabs.some(x => x[0] === last) ? last! : tabs[0][0])
  $effect(() => { last = tab })
  let content = $state<HTMLElement>()
  function show(id: Tab) {
    content!.parentElement!.scrollTop = 0
    tab = id
  }

  const set = <K extends keyof ControlSettings>(key: K, val: ControlSettings[K]) => onSettings({ ...settings, [key]: val })
  const num = (e: Event) => +(e.currentTarget as HTMLInputElement).value
  const modeKey = (m: DMode) => `${m.width}x${m.height}@${m.hz}`

  const gestures: Record<ControlSettings['mode'], [string, string][]> = {
    mouse: [
      [t('One finger'), t('moves the pointer')],
      [t('Tap'), t('left click')],
      [t('Tap with two fingers, or hold'), t('right click')],
      [t('Tap, then tap again and move'), t('drags')],
      [t('Two fingers'), t('scroll; opening or closing them zooms the view')],
      [t('Three fingers'), t('up: open windows; down: desktop; sideways: switch app; tap: wheel click')],
    ],
    touch: [
      [t('Tap'), t('left click; twice for a double click')],
      [t('One finger'), t('scrolls the page')],
      [t('Hold'), t('right click')],
      [t('Hold, then move'), t('aims with the lens: the click lands where you lift')],
      [t('Two fingers'), t('move and zoom the view; a tap is the right click')],
      [t('Wheel, Right and Drag'), t('choose what the next touch does')],
    ],
  }
</script>

{#snippet lead(icon: string, hue: string, label: string)}<span class="ib" style:--ib={hue}><Icon name={icon} size={17} stroke={2} /></span><span class="grow">{label}</span>{/snippet}
{#snippet toggle(icon: string, hue: string, label: string, on: boolean, change: () => void)}
  <label class="row">{@render lead(icon, hue, label)}<input type="checkbox" role="switch" checked={on} onchange={change} /></label>
{/snippet}
{#snippet slider(icon: string, hue: string, label: string, value: number, min: number, max: number, change: (v: number) => void)}
  <label class="row slider">{@render lead(icon, hue, label)}<b class="num">{dec(value, 1)}×</b><input type="range" {min} {max} step={0.1} {value} use:fill={value} oninput={e => change(num(e))} /></label>
{/snippet}
{#snippet action(icon: string, hue: string, label: string, run: () => void, chevron = false)}
  <button type="button" class="row" onclick={run}>{@render lead(icon, hue, label)}{#if chevron}<span class="end"><Icon name="chevron" size={18} /></span>{/if}</button>
{/snippet}

<div class="seg tabs" use:seg role="group" aria-label={t('Options')}>
  {#each tabs as [id, name] (id)}<button type="button" aria-pressed={tab === id} onclick={() => show(id)}>{name}</button>{/each}
</div>

{#key tab}
<div class="content" bind:this={content}>
  {#if tab === 'control'}
    {#if modes && !padOnly}
      <div class="seg wide" use:seg role="group" aria-label={t('Control mode')}>
        <button type="button" aria-pressed={settings.mode === 'mouse'} onclick={() => set('mode', 'mouse')}>Trackpad</button>
        <button type="button" aria-pressed={settings.mode === 'touch'} onclick={() => set('mode', 'touch')}>{t('Touch')}</button>
      </div>
    {/if}
    {#if padOnly !== null}
      <div class="group">{@render toggle('mouse', 'var(--c-desk)', t('Trackpad and keyboard only'), padOnly, () => onPadOnly(!padOnly))}</div>
      <p class="hint">{t('This device does not show the screen: for when you look at the PC itself, or at another device connected to it.')}</p>
    {/if}
    <div class="group">
      {#if settings.mode === 'mouse'}
        {@render slider('mouse', 'var(--accent)', t('Pointer speed'), settings.sensitivity, 0.5, 4, v => set('sensitivity', v))}
        {@render slider('bolt', 'var(--accent)', t('Acceleration'), settings.acceleration, 1, 2, v => set('acceleration', v))}
        {@render slider('mclick', 'var(--c-files)', t('Scrolling speed'), settings.scrollSpeed, 0.4, 3, v => set('scrollSpeed', v))}
      {:else}
        {@render slider('mclick', 'var(--c-files)', t('Scrolling speed'), settings.touchScrollSpeed, 0.4, 3, v => set('touchScrollSpeed', v))}
      {/if}
      {@render toggle('undo', 'var(--c-files)', t('Natural scrolling'), settings.naturalScroll, () => set('naturalScroll', !settings.naturalScroll))}
      {#if 'vibrate' in navigator}{@render toggle('phone', 'var(--c-gear)', t('Vibration'), settings.hapticsEnabled, () => set('hapticsEnabled', !settings.hapticsEnabled))}{/if}
      {@render toggle('volume', 'var(--c-gear)', t('Click sound'), settings.audioFeedback, () => set('audioFeedback', !settings.audioFeedback))}
      {#if settings.mode === 'touch' && caps.nativeTouch}{@render toggle('win', 'var(--c-desk)', t('Windows touch gestures'), settings.nativeTouch, () => set('nativeTouch', !settings.nativeTouch))}{/if}
    </div>
    {#if settings.mode === 'touch' && caps.nativeTouch}<p class="hint">{t('Windows touch gestures: Windows itself reads the fingers, as on a touch screen, and three fingers zoom the view. For drawing and games.')}</p>{/if}
    <h3>{t('Gestures')}</h3>
    <dl class="group">
      {#each gestures[settings.mode] as [how, what] (how)}<div class="row"><dt>{how}</dt><dd>{what}</dd></div>{/each}
    </dl>
  {:else if tab === 'picture'}
    <h3>{t('Quality')}</h3>
    <div class="seg wide" use:seg role="group" aria-label={t('Quality')}>
      {#each Object.entries(qualities) as [q, v] (q)}<button type="button" aria-pressed={quality === q} onclick={() => onQuality(q as Quality)}>{v.label}</button>{/each}
    </div>
    {#if !extra && info && info.monitors > 1}
      <h3>{t('PC screen')}</h3>
      <div class="seg wide" use:seg role="group" aria-label={t('PC screen')}>
        {#each Array.from({ length: info.monitors }, (_, i) => i) as i (i)}<button type="button" aria-pressed={info.monitor === i} onclick={() => onMonitor(i)}>{i === 0 ? t('Main') : t('Screen {n}', { n: i + 1 })}</button>{/each}
      </div>
    {/if}
    {#if extra}
      <h3>{t('Size of the second screen')}</h3>
      <div class="seg wide" use:seg role="group" aria-label={t('Size of the second screen')}>
        {#each Object.entries(extra.sizes) as [short, long] (short)}<button type="button" aria-pressed={extra.size === +short} onclick={() => extra.onSize(+short)}>{long}×{short}</button>{/each}
      </div>
      <h3>{t('Position of the second screen')}</h3>
      <PlacePicker sides={extra.sides} side={extra.side} onset={extra.onSide} />
    {/if}
    {#if (display && !extra) || onFullscreen}
      <div class="group">
        {#if display && !extra}
          <label class="row size">{@render lead('desktop', 'var(--c-desk)', t('Resolution'))}
            <select aria-label={t('PC monitor resolution')} value={modeKey(display.current)} onchange={e => { const m = display.modes.find(x => modeKey(x) === e.currentTarget.value); if (m) onDisplay(m); e.currentTarget.value = modeKey(display.current) }}>
              {#each display.modes as m (modeKey(m))}<option value={modeKey(m)}>{m.width}×{m.height}, {m.hz} Hz</option>{/each}
            </select>
          </label>
        {/if}
        {#if onFullscreen}{@render action('fullscreen', 'var(--accent)', t('Full screen'), onFullscreen)}{/if}
      </div>
    {/if}
  {:else if tab === 'sound'}
    <div class="group">
      {@render toggle('phone', 'var(--accent)', t('Hear the PC'), audio, onAudio)}
      {#if volume}
        <div class="row volume">
          <button type="button" class="icon" aria-label={volume.muted ? t('Unmute PC audio') : t('Mute the PC')} onclick={() => onVolume(volume.level, !volume.muted)}><Icon name={volume.muted ? 'mute' : 'volume'} size={20} /></button>
          <input type="range" min="0" max="100" value={volume.level} use:fill={volume.level} aria-label={t('PC volume')} oninput={e => onVolume(num(e), volume.muted)} />
          <b class="num">{volume.level}%</b>
        </div>
      {/if}
    </div>
    <MediaCard compact />
  {:else}
    <div class="group">
      {@render action('camera', 'var(--c-bell)', t('PC webcam'), onWebcam, true)}
      {@render action('keyup', 'var(--c-gear)', t('Release keys'), onRelease)}
    </div>
    <h3>{t('Connection')}</h3>
    <div class="group">
      <div class="row">{@render lead('signal', 'var(--ok)', connection[0])}<span class="end num">{connection[1]}</span></div>
      {@render toggle('info', 'var(--c-gear)', t('Statistics on the screen'), stats, onStats)}
      {@render action('copy', 'var(--c-gear)', t('Copy connection report'), onReport)}
    </div>
    <div class="group">{@render action('back', 'var(--c-bell)', t('Leave the remote desktop'), onExit)}</div>
    {#if !caps.sas}<p class="hint">{t('Ctrl+Alt+Del works only with the installed version of PC Control Center.')}</p>{/if}
  {/if}
</div>
{/key}

<style>
  .tabs, .wide { display: flex; }
  .tabs button, .wide button { flex: 1 0 auto; padding: 4px 8px; min-height: 38px; }
  .tabs { position: sticky; top: 0; z-index: 2; min-height: 44px; background: var(--surface-raised); }
  .content { height: max-content; display: grid; align-content: start; grid-template-columns: minmax(0, 1fr); gap: 12px; animation: swap 240ms var(--ease-out); }
  h3 { margin: 6px 0 -4px 6px; font-size: var(--fs-foot); color: var(--text-2); }
  .group { background: var(--surface-2); margin: 0; }
  .slider { flex-wrap: wrap; row-gap: 2px; }
  .slider b, .volume b { font-weight: 600; color: var(--text-2); }
  .volume b { min-width: 44px; text-align: right; }
  input[type='range'] { width: 100%; min-width: 0; min-height: 40px; }
  .volume { padding-left: 8px; }
  .row select { max-width: 58%; min-height: 40px; }
  .row .end { text-align: right; }
  @media (max-width: 380px) { .size { flex-wrap: wrap; } .size .grow { flex-basis: 60%; } .size select { flex: 1 1 100%; max-width: none; } }
  dt, dd { margin: 0; font-size: var(--fs-sub); line-height: 1.35; }
  dt { flex: 0 0 40%; font-weight: 600; }
  dd { flex: 1; color: var(--text-2); }
  .hint { margin: 0 6px; font-size: var(--fs-cap); line-height: 1.45; color: var(--text-3); }
  @keyframes swap { from { opacity: 0; transform: translateY(8px); } }
</style>
