<script lang="ts">
  // Tiny live sparkline: values 0..max over a fixed window, area + line in the metric's color.
  let { values, color, max = 100, height = 34 }: { values: number[]; color: string; max?: number; height?: number } = $props()
  const W = 120
  const top = $derived(Math.max(max, ...values, 1))
  const pts = $derived(values.map((v, i) => [values.length < 2 ? W : (i / (values.length - 1)) * W, height - (Math.max(0, v) / top) * (height - 2) - 1]))
  const line = $derived(pts.map(([x, y], i) => `${i ? 'L' : 'M'}${x.toFixed(1)},${y.toFixed(1)}`).join(''))
  const gid = $props.id()
</script>

<svg viewBox="0 0 {W} {height}" preserveAspectRatio="none" style="height:{height}px" aria-hidden="true">
  {#if pts.length > 1}
    <defs><linearGradient id="s{gid}" x1="0" y1="0" x2="0" y2="1"><stop offset="0" style="stop-color:{color};stop-opacity:.3" /><stop offset="1" style="stop-color:{color};stop-opacity:0" /></linearGradient></defs>
    <path d="{line}L{W},{height}L0,{height}Z" fill="url(#s{gid})" />
    <path d={line} style="fill:none;stroke:{color}" stroke-width="1.8" vector-effect="non-scaling-stroke" stroke-linejoin="round" stroke-linecap="round" />
  {:else}
    <!-- first seconds: a quiet baseline keeps the space instead of a hole -->
    <path d="M0,{height - 1}L{W},{height - 1}" style="stroke:{color};opacity:.35" stroke-width="1" stroke-dasharray="2 4" vector-effect="non-scaling-stroke" />
  {/if}
</svg>

<style>
  svg { width: 100%; display: block; overflow: visible; }
</style>
