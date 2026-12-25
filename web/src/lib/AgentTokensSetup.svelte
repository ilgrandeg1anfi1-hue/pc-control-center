<script lang="ts">
  import { onMount } from 'svelte'
  import { del, get, post } from './api'
  import { attempt, confirm, toast } from './confirm.svelte'
  import { t, locale } from './i18n'
  import Icon from './Icon.svelte'

  type TokenInfo = { id: string; name: string; scopes: string[]; created: number; lastUsed: number }
  type Created = { id: string; name: string; scopes: string[]; token: string }

  let tokens = $state<TokenInfo[]>([])
  let failed = $state('')
  let name = $state('Antigravity / MCP')
  let scopeRead = $state(true)
  let scopeControl = $state(true)
  let scopeDanger = $state(false)
  let creating = $state(false)
  let created = $state<Created | null>(null)

  async function load() {
    try { tokens = await get<TokenInfo[]>('/api/agent-tokens'); failed = '' }
    catch (e: any) { failed = e?.message ?? String(e) }
  }
  onMount(load)

  async function createToken(e: Event) {
    e.preventDefault()
    const scopes = [scopeRead && 'read', scopeControl && 'control', scopeDanger && 'danger'].filter(Boolean) as string[]
    if (!scopes.length) { toast(t('Select at least one permission scope'), 'error'); return }
    creating = true
    try {
      const res = await attempt(() => post<Created>('/api/agent-tokens', { name: name.trim() || 'local-agent', scopes }), t('Agent token created'))
      if (res) { created = res; await load() }
    } finally { creating = false }
  }

  async function revoke(tk: TokenInfo) {
    if (!(await confirm(t('Revoke token "{name}"?', { name: tk.name }), t('Any local AI agent using this token will lose access immediately.'), t('Revoke'), true))) return
    if (await attempt(() => del(`/api/agent-tokens/${tk.id}`), t('Token revoked')) !== undefined) {
      if (created?.id === tk.id) created = null
      await load()
    }
  }

  function mcpSnippet(rawToken: string) {
    return JSON.stringify({
      mcpServers: {
        'pc-control-center': {
          command: 'C:\\Program Files\\PC Control Center\\pcc.exe',
          args: ['mcp'],
          env: { PCC_TOKEN: rawToken },
        },
      },
    }, null, 2)
  }

  async function copy(text: string, msg: string) {
    try { await navigator.clipboard.writeText(text); toast(msg, 'ok') }
    catch { toast(t('Copy failed'), 'error') }
  }
</script>

<div class="card stack">
  <p class="small muted" style="margin:0">
    {t('Connect external AI agents (Antigravity, Claude Desktop, Cursor) over local MCP (pcc mcp) or CLI (pcc ctl). Tokens work strictly on localhost and never over Tailscale.')}
  </p>

  <form class="stack" onsubmit={createToken}>
    <div class="row-in">
      <input type="text" bind:value={name} placeholder={t('Agent name (e.g. Antigravity)')} maxlength="80" required />
      <button class="primary" disabled={creating}>{creating ? t('Creating…') : t('Create token')}</button>
    </div>
    <div class="scopes small">
      <label><input type="checkbox" role="switch" bind:checked={scopeRead} /> <strong>read</strong> ({t('metrics, apps, screen')})</label>
      <label><input type="checkbox" role="switch" bind:checked={scopeControl} /> <strong>control</strong> ({t('launch, media, volume, routines')})</label>
      <label><input type="checkbox" role="switch" bind:checked={scopeDanger} /> <strong>danger</strong> ({t('power, kill, tools')})</label>
    </div>
  </form>

  {#if created}
    <div class="reveal stack">
      <div class="row-in">
        <span class="small"><strong>{t('Copy now — shown once:')}</strong></span>
        <button type="button" class="tinted" onclick={() => copy(created!.token, t('Token copied'))}><Icon name="copy" size={14} /> {t('Copy token')}</button>
        <button type="button" class="tinted" onclick={() => copy(mcpSnippet(created!.token), t('MCP config copied'))}><Icon name="ai" size={14} /> {t('Copy MCP JSON')}</button>
      </div>
      <pre class="code">{created.token}</pre>
      <pre class="code">{mcpSnippet(created.token)}</pre>
    </div>
  {/if}

  {#if failed}
    <div class="row-in small" role="alert"><span class="muted">{t(failed)}</span><button type="button" class="tinted" onclick={load}>{t('Retry')}</button></div>
  {/if}
  {#if tokens.length > 0}
    <div class="list">
      {#each tokens as tk (tk.id)}
        <div class="tk-row">
          <div class="grow">
            <div class="tk-name">{tk.name}</div>
            <div class="small faint">{tk.scopes.join(' · ')}{tk.lastUsed ? ` · ${t('Last used')} ${new Date(tk.lastUsed * 1000).toLocaleString(locale)}` : ''}</div>
          </div>
          <button type="button" class="icon danger" onclick={() => revoke(tk)} aria-label={t('Revoke')}><Icon name="trash" size={16} /></button>
        </div>
      {/each}
    </div>
  {/if}
</div>

<style>
  .row-in { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
  .row-in input { flex: 1; min-width: 180px; }
  .scopes { display: flex; flex-wrap: wrap; gap: 12px; color: var(--text-2); }
  .scopes label { display: inline-flex; align-items: center; gap: 5px; margin: 0; font-size: 13px; color: var(--text-2); }
  .reveal { padding: 12px; border-radius: var(--radius-in); background: var(--surface-2); border: 1px solid var(--sep); }
  .code { margin: 0; padding: 8px 10px; border-radius: 8px; background: var(--bg); color: var(--text); border: 1px solid var(--sep); font-size: 12px; overflow-x: auto; user-select: all; }
  .list { display: flex; flex-direction: column; gap: 6px; padding-top: 6px; border-top: 1px solid var(--sep); }
  .tk-row { display: flex; align-items: center; gap: 10px; padding: 6px 0; }
  .tk-name { font-weight: 560; }
</style>
