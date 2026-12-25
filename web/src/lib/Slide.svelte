<script lang="ts">
  // "Slide to power off": a gesture nobody does by mistake, in place of a button.
  import { onMount } from 'svelte'
  import Icon from './Icon.svelte'
  import { FLICK, Mover, drag, reduce, tick } from './motion'

  let { label, action, icon = 'power', onslide }: { label: string; action: string; icon?: string; onslide: () => void } = $props()
  let track: HTMLElement, knob: HTMLElement, fill: HTMLElement, text: HTMLElement

  onMount(() => {
    const room = () => track.clientWidth - knob.offsetWidth - 10
    const x = new Mover(0, [
      [knob, x => ({ transform: `translateX(${x.toFixed(1)}px)` })],
      [fill, x => ({ transform: `translateX(${(x - room()).toFixed(1)}px)`, opacity: x > 2 ? '1' : '0' })],
      [text, x => ({ opacity: String(Math.max(0, 1 - (x / room()) * 1.8)) })],
    ])
    x.set(0)
    let sent = false
    const off = drag(track, {
      axis: 'x', mouse: true, can: () => !sent, start: () => {},
      move: d => x.set(Math.min(room(), Math.max(0, d))),
      end: async (d, v, lost) => {
        if (lost || d < room() * 0.85) return void x.to(0, { v, ...FLICK }) // all the way: speed alone is not enough here
        sent = true
        tick(18)
        await x.to(room(), { v, response: 0.2 })
        onslide()
      },
    })
    return () => { off(); x.clear() }
  })
</script>

<div class="slide" data-own bind:this={track}>
  <span class="fill" bind:this={fill}></span>
  <span class="text" class:still={reduce} bind:this={text} aria-hidden="true">{label}</span>
  <span class="knob" bind:this={knob}><Icon name={icon} size={24} stroke={2.2} /></span>
  <!-- for who cannot slide: a screen reader, a keyboard -->
  <button type="button" class="press" onclick={onslide}>{action}</button>
</div>

<style>
  .slide { position: relative; height: 66px; border-radius: 33px; overflow: hidden; background: var(--surface-2); box-shadow: inset 0 1px 3px rgba(0, 0, 0, 0.3); touch-action: none; user-select: none; -webkit-user-select: none; cursor: grab; }
  .fill { position: absolute; inset: 0 66px 0 0; right: 0; border-radius: 33px; background: color-mix(in srgb, var(--bad) 34%, transparent); }
  .knob { position: absolute; top: 5px; left: 5px; width: 56px; height: 56px; border-radius: 50%; display: grid; place-items: center; color: var(--bad); background: #fff; box-shadow: 0 3px 10px rgba(0, 0, 0, 0.35); }
  .text { position: absolute; inset: 0 12px 0 66px; display: grid; place-items: center; font-size: var(--fs-body); font-weight: 560; }
  /* light running over the words, towards where the finger goes */
  .text:not(.still) { color: transparent; background: linear-gradient(100deg, var(--text-2) 40%, var(--text) 50%, var(--text-2) 60%) 100% 0 / 260% 100%; -webkit-background-clip: text; background-clip: text; animation: shine 2.6s linear infinite; }
  @keyframes shine { to { background-position: -30% 0; } }
  .press { position: absolute; left: 50%; bottom: 0; width: 1px; height: 1px; min-height: 0; padding: 0; overflow: hidden; clip-path: inset(50%); }
  .press:focus-visible { inset: 5px; width: auto; height: auto; clip-path: none; }
</style>
