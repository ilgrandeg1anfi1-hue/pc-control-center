<script lang="ts">
  // Tiny live sparkline: values 0..max over a fixed window, area + line in the metric's color.
  let { values, color, max = 100, height = 38 }: { values: number[]; color: string; max?: number; height?: number } = $props()
  const W = 120
  const top = $derived(Math.max(max, ...values, 1))
  const pts = $derived(values.map((v, i) => [values.length < 2 ? W : (i / (values.length - 1)) * W, height - (Math.max(0, v) / top) * (height - 2) - 1]))
  const line = $derived(pts.map(([x, y], i) => `${i ? 'L' : 'M'}${x.toFixed(1)},${y.toFixed(1)}`).join(''))
</script>

<svg viewBox="0 0 {W} {height}" preserveAspectRatio="none" style="height:{height}px" aria-hidden="true">
  {#if pts.length > 1}
    <path d="{line}L{W},{height}L0,{height}Z" style="fill:{color};opacity:0.16" />
    <path d={line} style="fill:none;stroke:{color}" stroke-width="1.6" vector-effect="non-scaling-stroke" stroke-linejoin="round" />
  {/if}
</svg>

<style>
  svg { width: 100%; display: block; }
</style>
