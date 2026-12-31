<script lang="ts">
  // Tailscale checklist: installed and connected, HTTPS certificates, `tailscale serve` pointing here, direct or relayed path.
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import Failed from './Failed.svelte'
  import Icon from './Icon.svelte'
  import { attempt, toast } from './confirm.svelte'
  import { t, locale, tc, told } from './i18n'

  type Client = { name: string; direct: boolean; relay: string | null; path: 'direct' | 'derp' | 'peer-relay'; region: string | null; endpoint: 'lan' | 'internet' | null; address: string | null; lastHandshake: string | null }
  type Netcheck = { udp: boolean; ipv4: boolean; ipv6: boolean; natEasy: boolean; portMapping: string[]; nearestDerp: { name: string; latencyMs: number | null } | null }
  type Info = { installed: boolean; running?: boolean; url?: string | null; certs?: boolean; serving?: boolean; funnel?: boolean; client?: Client | null; netcheck?: Netcheck | null; hints?: string[]; error?: string }
  let info = $state<Info | null>(null)
  let failed = $state('')
  async function load() {
    failed = ''
    try { info = await get<Info>('/api/remote-access') } catch (e) { failed = (e as Error).message } // not an endless "Checking…"
  }
  onMount(load)

  async function serve() { if (await attempt(() => post('/api/remote-access/serve'), t('Page published on the Tailscale network')) !== undefined) load() }
  function pathLabel(c: Client) {
    if (c.path === 'direct') return t('Direct · {where}', { where: c.endpoint === 'lan' ? 'LAN' : 'Internet' })
    return c.path === 'peer-relay' ? t('Peer relay') : `Relay DERP ${c.region ?? c.relay ?? ''}`
  }
  const yes = (b: boolean) => (b ? t('Yes') : t('No'))
  async function copy() { try { await navigator.clipboard.writeText(info!.url!); toast(t('Address copied'), 'ok') } catch { toast(t('Copy not available'), 'warn') } }
</script>

{#if failed}<Failed text={failed} onretry={load} />{:else}
<div class="group">
  {#if !info}
    <div class="row muted">{t('Checking Tailscale…')}</div>
  {:else if !info.installed}
    <div class="row col">
      <span>{t('Tailscale is not installed on this PC.')}</span>
      <span class="muted small">{t('It is the private network that lets the phone reach the PC without opening ports. Install it (free) on the PC and the phone and sign in with the same account.')}</span>
      <a class="plain" href="https://tailscale.com/download" target="_blank" rel="noreferrer">{t('Download Tailscale')}</a>
    </div>
  {:else if !info.running}
    <div class="row"><div class="grow col"><span>{t('Tailscale is installed but not connected.')}</span><span class="muted small">{info.error ? told(info.error) : t('Sign in from the Tailscale icon in the notification area, then check again.')}</span></div><button onclick={load}>{t('Check again')}</button></div>
  {:else}
    <div class="row">
      <span class="grow">{t('Tailscale connected')}</span><span class="badge ok">{t('Active')}</span>
    </div>
    <div class="row">
      <div class="grow"><div>{t('HTTPS certificates')}</div>{#if !info.certs}<div class="faint small">{t('They are needed for the remote desktop. Enable them in the Tailscale console: DNS → HTTPS Certificates.')}</div>{/if}</div>
      {#if info.certs}<span class="badge ok">{tc('certs', 'Enabled')}</span>{:else}<a class="plain" href="https://login.tailscale.com/admin/dns" target="_blank" rel="noreferrer">{t('Open the console')}</a>{/if}
    </div>
    <div class="row">
      <div class="grow"><div>{t('Page published on the Tailscale network')}</div>{#if !info.serving}<div class="faint small">{t('Only your Tailscale devices can open it, never the Internet.')}</div>{/if}</div>
      {#if info.serving}<span class="badge ok">{t('Yes')}</span>{:else}<button class="primary" disabled={!info.certs} onclick={serve}>{t('Publish')}</button>{/if}
    </div>
    {#if info.funnel}
      <div class="row"><div class="grow"><div style="color:var(--bad)">{t('Tailscale Funnel is on')}</div><div class="faint small">{t('The page can be reached from the Internet, not only from your devices. Turn it off on the PC with "tailscale funnel reset", then publish the page again from here (the command also clears the publication).')}</div></div><span class="badge bad">{t('Needs turning off')}</span></div>
    {/if}
    {#if info.serving && info.url}
      <div class="row">
        <div class="grow"><div class="mono sel">{#each info.url.match(/[^./]+[./]*|[./]+/g) ?? [] as part}{part}<wbr />{/each}</div><div class="faint small">{t('Open it on the phone and add it to the Home screen (Share → Add to Home Screen).')}</div></div>
        <button onclick={copy}>{t('Copy')}</button>
      </div>
    {/if}
    {#if info.client}
      <div class="row">
        <div class="grow"><div>{t('This device ({name})', { name: info.client.name })}</div>{#if !info.client.direct}<div class="faint small">{t('Traffic goes through a relay: the remote desktop is slower. The causes are in Connection diagnostics.')}</div>{/if}</div>
        <span class="badge {info.client.direct ? 'ok' : 'warn'}">{info.client.direct ? t('Direct connection') : info.client.path === 'peer-relay' ? t('Peer relay') : `Relay ${info.client.region ?? info.client.relay ?? ''}`}</span>
      </div>
    {/if}
    <details class="diag">
      <summary><span class="grow">{t('Connection diagnostics')}</span><Icon name="chevron" size={14} stroke={2.2} /></summary>
      <dl class="small">
        {#if info.client}
          <dt>{t('Path')}</dt><dd>{pathLabel(info.client)}{#if info.client.address}<span class="faint mono"> {info.client.address}</span>{/if}</dd>
          <dt>{t('Last handshake')}</dt><dd>{info.client.lastHandshake ? new Date(info.client.lastHandshake).toLocaleTimeString(locale) : '—'}</dd>
        {/if}
        {#if info.netcheck}
          <dt>UDP</dt><dd>{yes(info.netcheck.udp)}</dd>
          <dt>IPv4 · IPv6</dt><dd>{yes(info.netcheck.ipv4)} · {yes(info.netcheck.ipv6)}</dd>
          <dt>NAT</dt><dd>{info.netcheck.natEasy ? t('Easy') : t('Hard (a different port for each destination)')}</dd>
          <dt>{t('Port mapping')}</dt><dd>{info.netcheck.portMapping.join(', ') || tc('mapping', 'None')}</dd>
          <dt>{t('Nearest relay')}</dt><dd>{info.netcheck.nearestDerp ? `${info.netcheck.nearestDerp.name}${info.netcheck.nearestDerp.latencyMs != null ? ` · ${Math.round(info.netcheck.nearestDerp.latencyMs)} ms` : ''}` : '—'}</dd>
        {:else}
          <dt>{t('PC network')}</dt><dd class="faint">{t('Analysis in progress, reopen shortly')}</dd>
        {/if}
      </dl>
      {#if info.hints?.length}<ul class="small">{#each info.hints as h}<li>{t(h)}</li>{/each}</ul>{/if}
    </details>
  {/if}
</div>
{/if}

<style>
  .col { display: grid; gap: 6px; justify-items: start; }
  .sel { user-select: all; overflow-wrap: anywhere; } /* at its dots; inside a word only if one is longer than the line */
  .diag { position: relative; }
  .diag::before { content: ''; position: absolute; top: 0; left: 16px; right: 0; border-top: 1px solid var(--sep); }
  .diag > summary { display: flex; align-items: center; gap: var(--sp-3); padding: 11px 16px; min-height: 52px; cursor: pointer; list-style: none; color: var(--text-2); }
  .diag > summary::-webkit-details-marker { display: none; }
  .diag > summary :global(svg) { transition: transform var(--dur-2) var(--ease); }
  .diag[open] > summary :global(svg) { transform: rotate(90deg); }
  .diag dl { display: grid; grid-template-columns: auto 1fr; gap: 6px var(--sp-4); margin: 0; padding: 0 16px 12px; }
  .diag dt { color: var(--text-3); }
  .diag dd { margin: 0; min-width: 0; word-break: break-word; }
  .diag ul { margin: 0; padding: 0 16px 14px 34px; display: grid; gap: 6px; color: var(--text-2); }
</style>
