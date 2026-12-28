<script lang="ts">
  import { reduce } from './motion'
  // Live trace of the last minute: a smooth line over a soft fill in the metric's hue, a dot on the newest value.
  // Once the window is full each new sample scrolls the trace by one step over one second: it glides instead of jumping.
  let { values, color, max = 100, height = 36 }: { values: number[]; color: string; max?: number; height?: number } = $props()
  const W = 120
  const top = $derived(Math.max(max, ...values, 1))
  const step = $derived(values.length > 1 ? W / (values.length - 1) : W)
  const pts = $derived(values.map((v, i) => [values.length < 2 ? W : i * step, height - (Math.max(0, v) / top) * (height - 4) - 2] as const))
  // monotone cubic (Fritsch-Carlson): smooth, and never overshoots above a peak or below zero
  const line = $derived.by(() => {
    const n = pts.length
    if (n < 2) return ''
    const d = pts.slice(0, -1).map(([x, y], i) => (pts[i + 1][1] - y) / (pts[i + 1][0] - x))
    const m = pts.map((_, i) => (i === 0 ? d[0] : i === n - 1 ? d[n - 2] : d[i - 1] * d[i] <= 0 ? 0 : (d[i - 1] + d[i]) / 2))
    let s = `M${pts[0][0].toFixed(1)},${pts[0][1].toFixed(1)}`
    for (let i = 0; i < n - 1; i++) {
      const [x0, y0] = pts[i], [x1, y1] = pts[i + 1], h = (x1 - x0) / 3
      s += `C${(x0 + h).toFixed(1)},${(y0 + m[i] * h).toFixed(1)} ${(x1 - h).toFixed(1)},${(y1 - m[i + 1] * h).toFixed(1)} ${x1.toFixed(1)},${y1.toFixed(1)}`
    }
    return s
  })
  const last = $derived(pts.at(-1))
  const gid = $props.id()
  let svg: SVGSVGElement | undefined = $state()
  let seen = 0
  $effect(() => {
    const n = values.length
    // a full window that got a new sample: shift; while the window fills, the trace just grows.
    // The whole picture moves, not a part of it: that the browser does without drawing it again at every frame
    if (svg && !reduce && n > 1 && n === seen) svg.animate([{ transform: `translateX(${(100 * step) / W}%)` }, { transform: 'none' }], { duration: 1000, easing: 'linear' })
    seen = n
  })
</script>

<span class="spark" style="height:{height}px">
  <span class="window"><svg bind:this={svg} viewBox="0 0 {W} {height}" preserveAspectRatio="none" aria-hidden="true">
    {#if pts.length > 1}
      <defs><linearGradient id="s{gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" style="stop-color:{color};stop-opacity:.24" /><stop offset="1" style="stop-color:{color};stop-opacity:0" /></linearGradient></defs>
      <path d="{line}L{W},{height}L0,{height}Z" fill="url(#s{gid})" />
      <path d={line} style="fill:none;stroke:{color}" stroke-width="1.6" vector-effect="non-scaling-stroke" stroke-linejoin="round" stroke-linecap="round" />
    {:else}
      <!-- first seconds: a quiet baseline keeps the space instead of a hole -->
      <path d="M0,{height - 1}L{W},{height - 1}" style="stroke:{color};opacity:.3" stroke-width="1" stroke-dasharray="2 4" vector-effect="non-scaling-stroke" />
    {/if}
  </svg></span>
  {#if last && pts.length > 1}<i class="tip" style="transform: translateY({last[1]}px); background:{color}"></i>{/if}
</span>

<style>
  .spark { position: relative; display: block; }
  .window { display: block; height: 100%; overflow: hidden; }
  svg { width: 100%; height: 100%; display: block; overflow: hidden; }
  /* the newest value, outside the svg so the stretched viewBox cannot squash it into an ellipse */
  .tip { position: absolute; top: 0; right: -3px; width: 6px; height: 6px; margin-top: -3px; border-radius: 50%; transition: transform 1s linear; }
</style>
