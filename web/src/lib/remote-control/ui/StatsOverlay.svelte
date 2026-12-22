<script lang="ts">
  import { live } from '../../state.svelte'
  import { dec, t } from '../../i18n'
  import type { Info, Net, Summary } from '../../remote'

  export type RouteInfo = { direct: boolean; path: 'direct' | 'derp' | 'peer-relay'; region: string | null; relay: string | null; endpoint: 'lan' | 'internet' | null }

  let {
    stats,
    info,
    ping,
    net,
    route,
    routeLabel,
    sum,
  }: {
    stats: { fps: number; kbps: number; dec: number; codec: string }
    info: Info
    ping: number
    net: Net
    route: RouteInfo | null
    routeLabel: (r: RouteInfo) => string
    sum: Summary | null
  } = $props()

  const ms = (v: number) => (v < 10 ? dec(v, 1) : Math.round(v)) + ' ms'
</script>

<div class="stats small num" aria-hidden="true">
  <span>{stats.fps} fps · {info.w}×{info.h} · {stats.codec || 'H.264'} {info.hardware ? 'GPU' : 'CPU'}</span>
  <span>{t('network (ping) {ping} ms · full frame {rtt} ms', { ping, rtt: net.rtt })}</span>
  {#if route}<span>{t('Tailscale path: {route}', { route: routeLabel(route) })}</span>{/if}
  {#if sum}<span>{sum.transport} · ping TCP p50 {sum.rtt.p50} · p95 {sum.rtt.p95} · jitter {sum.rtt.jitter} ms{#if sum.lostPings} · {t('lost {lost}/{sent}', { lost: sum.lostPings, sent: sum.sentPings })}{/if}</span>{/if}
  {#if sum?.rtc}<span>{t('UDP ping p50 {p50} · p95 {p95} · ICE {ice} ms · loss {loss}% · opened in {open} ms', { p50: sum.rtc.p50, p95: sum.rtc.p95, ice: sum.rtc.pairRtt, loss: sum.rtc.loss, open: sum.rtc.openMs })}</span>{/if}
  <span>{t('capture {cap} · encoding {enc} · decoding {dec}', { cap: ms(net.cap), enc: ms(net.enc), dec: ms(stats.dec) })}</span>
  <span>{stats.kbps >= 1000 ? dec(stats.kbps / 1000, 1) + ' Mbit/s' : stats.kbps + ' kbit/s'}{#if net.kbps} / {dec(net.kbps / 1000, 1)}{/if}{#if net.held} · {t('waiting {held}%', { held: net.held })}{/if}</span>
  {#if live.metrics}<span>{t('PC: CPU {cpu}%', { cpu: Math.round(live.metrics.cpu?.load ?? 0) })}{#if live.metrics.gpus?.[0]} · GPU {Math.round(live.metrics.gpus[0].load ?? 0)}%{/if}</span>{/if}
</div>

<style>
  .stats {
    position: absolute;
    right: calc(10px + var(--safe-r));
    top: calc(60px + var(--safe-t));
    z-index: 2;
    display: grid;
    gap: 2px;
    padding: 8px 12px;
    border-radius: 14px;
    background: rgba(5, 7, 11, 0.72);
    -webkit-backdrop-filter: blur(12px);
    backdrop-filter: blur(12px);
    box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.08);
    color: rgba(255, 255, 255, 0.88);
    pointer-events: none;
    font-size: 12px;
  }
  :global(.portrait) .stats { top: calc(10px + var(--safe-t)); }
  :global(.landscape) .stats { grid-column: view; grid-row: 1; top: max(10px, var(--safe-t)); right: 10px; }
</style>
