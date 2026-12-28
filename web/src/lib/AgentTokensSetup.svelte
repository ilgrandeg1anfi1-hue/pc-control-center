<script lang="ts">
  import { onMount } from 'svelte'
  import { del, get, post } from './api'
  import { attempt, confirm, toast } from './confirm.svelte'
  import { t, locale } from './i18n'
  import Icon from './Icon.svelte'
  import { swipe } from './touch'

  type TokenInfo = { id: string; name: string; scopes: string[]; created: number; lastUsed: number }
  type Created = { id: string; name: string; scopes: string[]; token: string }

  let tokens = $state<TokenInfo[]>([])
  let failed = $state('')
  let name = $state('Antigravity / MCP')
  const scopeNames: Record<string, string> = { read: t('Read'), control: t('Control'), danger: t('Danger') }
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

<p class="small muted note">{t('Connect external AI agents (Antigravity, Claude Desktop, Cursor) over local MCP (pcc mcp) or CLI (pcc ctl). Tokens work strictly on localhost and never over Tailscale.')}</p>

{#if created}
  <div class="group made">
    <div class="row col">
      <b>{t('Copy now — shown once:')}</b>
      <pre class="code">{created.token}</pre>
      <div class="two">
        <button type="button" class="tinted" onclick={() => copy(created!.token, t('Token copied'))}><Icon name="copy" size={17} />{t('Copy token')}</button>
        <button type="button" class="tinted" onclick={() => copy(mcpSnippet(created!.token), t('MCP config copied'))}><Icon name="ai" size={17} />{t('Copy MCP JSON')}</button>
      </div>
    </div>
  </div>
{/if}

{#if failed}
  <div class="group"><div class="row" role="alert"><span class="grow muted">{t(failed)}</span><button type="button" class="plain" onclick={load}>{t('Retry')}</button></div></div>
{:else if tokens.length}
  <div class="group">
    {#each tokens as tk (tk.id)}
      <div class="row" use:swipe={() => [{ label: t('Revoke'), icon: 'trash', color: 'var(--bad)', run: () => revoke(tk) }]}>
        <div class="grow">
          <div class="ellipsis">{tk.name}</div>
          <div class="small faint">{tk.scopes.map(s => scopeNames[s] ?? s).join(' · ')}{tk.lastUsed ? ` · ${t('Last used')} ${new Date(tk.lastUsed * 1000).toLocaleString(locale)}` : ''}</div>
        </div>
        <button type="button" class="icon danger" onclick={() => revoke(tk)} aria-label={t('Revoke')}><Icon name="trash" size={19} /></button>
      </div>
    {/each}
  </div>
{/if}

<h3 class="section-title">{t('New access')}</h3>
<form onsubmit={createToken}>
  <div class="group">
    <div class="row"><input type="text" class="bare" bind:value={name} placeholder={t('Agent name (e.g. Antigravity)')} aria-label={t('Agent name (e.g. Antigravity)')} maxlength="80" required /></div>
    <label class="row"><span class="grow">{t('Read')}<span class="faint small block">{t('Metrics, apps and screen')}</span></span><input type="checkbox" role="switch" bind:checked={scopeRead} /></label>
    <label class="row"><span class="grow">{t('Control')}<span class="faint small block">{t('Apps, media, volume and routines')}</span></span><input type="checkbox" role="switch" bind:checked={scopeControl} /></label>
    <label class="row"><span class="grow">{t('Danger')}<span class="faint small block">{t('Power, processes and tools')}</span></span><input type="checkbox" role="switch" bind:checked={scopeDanger} /></label>
  </div>
  <button class="primary wide" disabled={creating}>{creating ? t('Creating…') : t('Create token')}</button>
</form>

<style>
  .note { margin: 0 16px 18px; max-width: 64ch; }
  .made { margin-bottom: 22px; }
  .block { display: block; margin-top: 1px; }
  .col { display: grid; gap: 12px; }
  .two { display: grid; grid-template-columns: repeat(auto-fit, minmax(150px, 1fr)); gap: 8px; }
  .code { margin: 0; padding: 10px 12px; border-radius: var(--radius-s); background: var(--surface-2); font-size: 13px; overflow-x: auto; user-select: all; }
  .bare { padding: 0; min-height: 30px; border: 0; background: none; box-shadow: none; }
  .wide { width: 100%; margin-top: 16px; min-height: 50px; }
  .danger { color: var(--bad); }
</style>
