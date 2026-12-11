<script lang="ts">
  // Tailscale checklist: installed and connected, HTTPS certificates, `tailscale serve` pointing here, direct or relayed path.
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import Icon from './Icon.svelte'
  import { attempt, toast } from './confirm.svelte'

  type Client = { name: string; direct: boolean; relay: string | null; path: 'direct' | 'derp' | 'peer-relay'; region: string | null; endpoint: 'lan' | 'internet' | null; address: string | null; lastHandshake: string | null }
  type Netcheck = { udp: boolean; ipv4: boolean; ipv6: boolean; natEasy: boolean; portMapping: string[]; nearestDerp: { name: string; latencyMs: number | null } | null }
  type Info = { installed: boolean; running?: boolean; url?: string | null; certs?: boolean; serving?: boolean; funnel?: boolean; client?: Client | null; netcheck?: Netcheck | null; hints?: string[]; error?: string }
  let info = $state<Info | null>(null)
  let failed = $state('')
  async function load() {
    failed = ''
    try { info = await get<Info>('/api/remote-access') } catch (e) { failed = (e as Error).message } // not an endless "Controllo…"
  }
  onMount(load)

  async function serve() { if (await attempt(() => post('/api/remote-access/serve'), 'Pagina pubblicata sulla rete Tailscale') !== undefined) load() }
  function pathLabel(c: Client) {
    if (c.path === 'direct') return `Diretto · ${c.endpoint === 'lan' ? 'LAN' : 'Internet'}`
    return c.path === 'peer-relay' ? 'Peer relay' : `Relay DERP ${c.region ?? c.relay ?? ''}`
  }
  const yes = (b: boolean) => (b ? 'Sì' : 'No')
  async function copy() { try { await navigator.clipboard.writeText(info!.url!); toast('Indirizzo copiato', 'ok') } catch { toast('Copia non disponibile', 'warn') } }
</script>

<div class="group">
  {#if failed}
    <div class="row"><span class="grow muted">{failed}</span><button onclick={load}>Riprova</button></div>
  {:else if !info}
    <div class="row muted">Controllo di Tailscale…</div>
  {:else if !info.installed}
    <div class="row col">
      <span>Tailscale non è installato su questo PC.</span>
      <span class="muted small">È la rete privata con cui il telefono raggiunge il PC senza aprire porte. Installalo (gratis) sul PC e sul telefono e accedi con lo stesso account.</span>
      <a class="plain" href="https://tailscale.com/download" target="_blank" rel="noreferrer">Scarica Tailscale</a>
    </div>
  {:else if !info.running}
    <div class="row"><div class="grow col"><span>Tailscale è installato ma non connesso.</span><span class="muted small">{info.error ?? "Accedi dall'icona di Tailscale nell'area di notifica, poi controlla di nuovo."}</span></div><button onclick={load}>Controlla di nuovo</button></div>
  {:else}
    <div class="row">
      <span class="grow">Tailscale connesso</span><span class="badge ok">Attivo</span>
    </div>
    <div class="row">
      <div class="grow"><div>Certificati HTTPS</div>{#if !info.certs}<div class="faint small">Servono per il desktop remoto. Attivali nella console di Tailscale: DNS → HTTPS Certificates.</div>{/if}</div>
      {#if info.certs}<span class="badge ok">Attivi</span>{:else}<a class="plain" href="https://login.tailscale.com/admin/dns" target="_blank" rel="noreferrer">Apri la console</a>{/if}
    </div>
    <div class="row">
      <div class="grow"><div>Pagina pubblicata sulla rete Tailscale</div>{#if !info.serving}<div class="faint small">Solo i tuoi dispositivi Tailscale potranno aprirla, mai Internet.</div>{/if}</div>
      {#if info.serving}<span class="badge ok">Sì</span>{:else}<button class="primary" disabled={!info.certs} onclick={serve}>Pubblica</button>{/if}
    </div>
    {#if info.funnel}
      <div class="row"><div class="grow"><div style="color:var(--bad)">Tailscale Funnel è attivo</div><div class="faint small">La pagina può essere raggiungibile da Internet, non solo dai tuoi dispositivi. Disattivalo sul PC con «tailscale funnel reset», poi ripubblica la pagina da qui (il comando azzera anche la pubblicazione).</div></div><span class="badge bad">Da disattivare</span></div>
    {/if}
    {#if info.serving && info.url}
      <div class="row">
        <div class="grow"><div class="mono sel">{info.url}</div><div class="faint small">Aprilo sul telefono e aggiungilo alla schermata Home (Condividi → Aggiungi alla schermata Home).</div></div>
        <button onclick={copy}>Copia</button>
      </div>
    {/if}
    {#if info.client}
      <div class="row">
        <div class="grow"><div>Questo dispositivo ({info.client.name})</div>{#if !info.client.direct}<div class="faint small">Il traffico passa da un relay: il desktop remoto è più lento. Le cause sono in Diagnostica connessione.</div>{/if}</div>
        <span class="badge {info.client.direct ? 'ok' : 'warn'}">{info.client.direct ? 'Connessione diretta' : info.client.path === 'peer-relay' ? 'Peer relay' : `Relay ${info.client.region ?? info.client.relay ?? ''}`}</span>
      </div>
    {/if}
    <details class="diag">
      <summary><span class="grow">Diagnostica connessione</span><Icon name="chevron" size={14} stroke={2.2} /></summary>
      <dl class="small">
        {#if info.client}
          <dt>Percorso</dt><dd>{pathLabel(info.client)}{#if info.client.address}<span class="faint mono"> {info.client.address}</span>{/if}</dd>
          <dt>Ultimo handshake</dt><dd>{info.client.lastHandshake ? new Date(info.client.lastHandshake).toLocaleTimeString('it-IT') : '—'}</dd>
        {/if}
        {#if info.netcheck}
          <dt>UDP</dt><dd>{yes(info.netcheck.udp)}</dd>
          <dt>IPv4 · IPv6</dt><dd>{yes(info.netcheck.ipv4)} · {yes(info.netcheck.ipv6)}</dd>
          <dt>NAT</dt><dd>{info.netcheck.natEasy ? 'Semplice' : 'Difficile (porta diversa per destinazione)'}</dd>
          <dt>Mappatura porte</dt><dd>{info.netcheck.portMapping.join(', ') || 'Nessuna'}</dd>
          <dt>Relay più vicino</dt><dd>{info.netcheck.nearestDerp ? `${info.netcheck.nearestDerp.name}${info.netcheck.nearestDerp.latencyMs != null ? ` · ${Math.round(info.netcheck.nearestDerp.latencyMs)} ms` : ''}` : '—'}</dd>
        {:else}
          <dt>Rete del PC</dt><dd class="faint">Analisi in corso, riapri tra poco</dd>
        {/if}
      </dl>
      {#if info.hints?.length}<ul class="small">{#each info.hints as h}<li>{h}</li>{/each}</ul>{/if}
    </details>
  {/if}
</div>

<style>
  .col { display: grid; gap: 6px; justify-items: start; }
  .sel { user-select: all; word-break: break-all; }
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
