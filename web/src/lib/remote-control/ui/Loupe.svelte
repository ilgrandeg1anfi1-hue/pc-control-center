<script lang="ts">
  // What the finger covers, magnified next to it while it looks for the exact point. The PC's own pointer is in the middle: it also tells a link from a border.
  import { leave } from '../../motion'
  import type { Rect } from '../types'

  let { source, finger, u, v, pcWidth, scale, area, shape, caption }: {
    source: HTMLCanvasElement
    /** On the page, as the area it must stay in. */
    finger: { x: number; y: number }
    /** The point of the PC's screen, 0..1. */
    u: number
    v: number
    pcWidth: number
    /** Page pixels for one of the PC. */
    scale: number
    area: Rect
    shape: { url: string; x: number; y: number; w: number; h: number } | null
    caption: string
  } = $props()

  const R = 66, AWAY = 120
  let el: HTMLCanvasElement
  const at = $derived.by(() => {
    const within = (n: number, from: number, size: number) => Math.max(from + R + 6, Math.min(from + size - R - 6, n))
    const above = finger.y - AWAY
    // no room above: beside the finger, towards the middle
    if (above < area.y + R + 6) return { x: within(finger.x + (finger.x > area.x + area.width / 2 ? -AWAY : AWAY), area.x, area.width), y: within(finger.y, area.y, area.height) }
    return { x: within(finger.x, area.x, area.width), y: above }
  })

  $effect(() => {
    const g = el.getContext('2d', { alpha: false })!
    el.width = el.height = Math.round(2 * R * Math.min(3, devicePixelRatio))
    let raf = requestAnimationFrame(function draw() {
      raf = requestAnimationFrame(draw)
      const side = ((2 * R) / scale) * (source.width / pcWidth) // in pixels of the stream, which may be smaller than the screen
      g.fillRect(0, 0, el.width, el.height)
      g.drawImage(source, u * source.width - side / 2, v * source.height - side / 2, side, side, 0, 0, el.width, el.height)
    })
    return () => cancelAnimationFrame(raf)
  })
</script>

<div class="loupe" aria-hidden="true" style:transform="translate3d({at.x - R}px,{at.y - R}px,0)">
  <div class="glass" out:leave={{ scale: 0.7 }}>
    <canvas bind:this={el}></canvas>
    {#if shape}<img src={shape.url} alt="" style="width:{shape.w * scale}px;height:{shape.h * scale}px;margin:{-shape.y * scale}px 0 0 {-shape.x * scale}px" />
    {:else}<svg width="22" height="22" viewBox="0 0 24 24"><path d="M1 1V19L6 14L9.5 21.5L12.5 20L9 13H15.5Z" fill="#fff" stroke="#0a0a0c" stroke-width="1.5" stroke-linejoin="round" /></svg>{/if}
    <span class="rim"></span>
    <b>{caption}</b>
  </div>
</div>

<style>
  .loupe { position: absolute; z-index: 40; left: 0; top: 0; pointer-events: none; will-change: transform; }
  .glass { position: relative; width: 132px; height: 132px; border-radius: 50%; box-shadow: 0 18px 40px -10px rgba(0, 0, 0, 0.6); transform-origin: 50% 100%; animation: bloom 300ms var(--settle); }
  canvas { width: 100%; height: 100%; border-radius: 50%; }
  img, svg { position: absolute; left: 50%; top: 50%; max-width: none; filter: drop-shadow(0 1px 2px rgba(0, 0, 0, 0.5)); }
  svg { margin: -1px 0 0 -1px; }
  /* the edge of a lens: bright where the light comes in, dark where it goes out */
  .rim { position: absolute; inset: 0; border-radius: 50%; box-shadow: inset 0 0 0 2.5px rgba(255, 255, 255, 0.92), inset 0 6px 14px rgba(255, 255, 255, 0.35), inset 0 -8px 16px rgba(0, 0, 0, 0.28); }
  b { position: absolute; left: 50%; bottom: -10px; translate: -50% 0; padding: 3px 10px; border-radius: var(--pill); background: #fff; color: #111; font-size: 12px; font-weight: 650; white-space: nowrap; box-shadow: 0 2px 8px rgba(0, 0, 0, 0.35); }
  @keyframes bloom { from { opacity: 0; transform: scale(0.4); } }
</style>
