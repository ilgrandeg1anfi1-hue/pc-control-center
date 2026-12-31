<script lang="ts">
  // Time-series chart (uPlot). Series share the x axis; "scale" groups values on the left (%) or right axis.
  // loaded on first use: uPlot is not needed by most pages, so it stays out of the startup bundle
  import type uPlot from 'uplot'
  import { onMount } from 'svelte'
  import { t, locale } from './i18n'
  let U: typeof uPlot | null = null

  type Series = { label: string; color: string; points: number[][]; scale?: 'y' | 'r'; format?: (v: number) => string; /** the distances that make a round scale */ steps?: number[] }
  let { series, height = 260, yMax }: { series: Series[]; height?: number; yMax?: number } = $props()

  let el: HTMLDivElement
  let plot: uPlot | null = null
  let width = $state(600)
  let loadFailed = $state(false)

  function data(): uPlot.AlignedData {
    // merge timestamps of all series (they are sampled together, so usually identical)
    const at = [...new Set(series.flatMap(s => s.points.map(p => p[0])))].sort((a, b) => a - b)
    // where nothing was recorded (the PC off, the GPU not read at rest) an empty point stops the line, which would join the two ends
    const steps = at.slice(1).map((x, i) => x - at[i]).sort((a, b) => a - b), far = Math.max(60, 10 * steps[steps.length >> 1])
    const xs = at.flatMap((x, i) => (at[i + 1] - x > far ? [x, x + 1] : [x]))
    const idx = new Map(xs.map((x, i) => [x, i]))
    const ys = series.map(s => {
      const arr: (number | null)[] = new Array(xs.length).fill(null)
      for (const [t, v] of s.points) arr[idx.get(t)!] = v
      return arr
    })
    return [xs, ...ys] as uPlot.AlignedData
  }

  function css(name: string) { return getComputedStyle(document.documentElement).getPropertyValue(name).trim() }

  const some = $derived(series.some(s => s.points.length > 1)) // one point has no span: the scale around it would be made up
  function build() {
    plot?.destroy()
    plot = null
    if (!U || !some) return
    const grid = { stroke: css('--sep'), width: 0.5 }
    const font = '12px ' + css('--font')
    const axis = { stroke: css('--text-2'), grid, ticks: { show: false }, font }
    const hasRight = series.some(s => s.scale === 'r')
    plot = new U({
      width, height,
      legend: { show: false },
      cursor: { points: { size: 6 }, drag: { x: false, y: false } },
      scales: { x: { time: true }, y: { range: (_u, min, max) => [Math.min(0, min), yMax ?? Math.max(max * 1.1, 1)] }, r: { range: (_u, _min, max) => [0, Math.max(max * 1.15, 1)] } },
      axes: [
        { ...axis, space: 70, size: 28, values: (_u, vals) => {
          // 24h labels: time for short spans, day/month for long ones
          const span = vals.length > 1 ? vals[vals.length - 1] - vals[0] : 0
          const opt: Intl.DateTimeFormatOptions = span > 2 * 86400 ? { day: 'numeric', month: 'short' }
            : span < 300 ? { hour: '2-digit', minute: '2-digit', second: '2-digit' } : { hour: '2-digit', minute: '2-digit' }
          return vals.map(v => new Date(v * 1000).toLocaleString(locale, opt))
        } },
        { ...axis, scale: 'y', size: yMax ? 56 : 82, /* "1023.9 KB/s" */ ...(series[0]?.steps && { incrs: series[0].steps }), values: (_u, vals) => vals.map(v => series.find(s => (s.scale ?? 'y') === 'y')?.format?.(v) ?? String(v)) },
        ...(hasRight ? [{ ...axis, scale: 'r', side: 1, grid: { show: false }, size: 56, values: (_u: uPlot, vals: number[]) => vals.map(v => series.find(s => s.scale === 'r')?.format?.(v) ?? String(v)) }] : []),
      ],
      series: [{}, ...series.map(s => {
        const c = s.color.startsWith('--') ? css(s.color) : s.color // CSS variable names resolve to the theme's hex
        return { label: s.label, stroke: c, width: 1.6, scale: s.scale ?? 'y', fill: s.scale === 'r' ? undefined : c + '22', points: { show: false } }
      })],
    }, data(), el)
  }

  onMount(() => {
    let alive = true
    Promise.all([import('uplot'), import('uplot/dist/uPlot.min.css')]).then(async ([m]) => {
      do await new Promise(requestAnimationFrame); while (alive && el.closest('.moving')) // drawing it takes several frames: not while its page is still arriving
      if (alive) { U = m.default; width = el.clientWidth; build() }
    }, () => (loadFailed = true))
    const ro = new ResizeObserver(() => { if (!el.clientWidth) return; width = el.clientWidth; plot ? plot.setSize({ width, height }) : build() })
    ro.observe(el)
    // colors are read from the theme when the chart is built: rebuild when the theme changes
    const mo = new MutationObserver(build)
    mo.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] })
    return () => { alive = false; ro.disconnect(); mo.disconnect(); plot?.destroy() }
  })

  $effect(() => { series; if (!plot || !some || plot.series.length !== series.length + 1) build(); else plot.setData(data()) })
</script>

<div bind:this={el} class="chart" style="min-height: {height}px">{#if loadFailed}<p class="muted small">{t('Chart not loaded: check the connection and reload the page.')}</p>{:else if !some}<p class="muted none">{t('The data will be here in a moment.')}</p>{/if}</div>

<style>
  .chart { width: 100%; position: relative; }
  /* not while the first answer is on its way */
  .none { position: absolute; inset: 0; margin: 0; display: grid; place-items: center; text-align: center; animation: fade-in 0.2s 0.8s backwards; }
  .chart :global(.uplot) { animation: fade-in 0.2s; }
  .chart :global(.u-over), .chart :global(.u-under) { border-radius: 6px; }
</style>
