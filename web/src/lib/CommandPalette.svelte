<script lang="ts">
  import { onMount, tick } from 'svelte'
  import { get, post } from './api'
  import { peekCache, swr } from './cache'
  import { attempt, askInput, confirm, toast } from './confirm.svelte'
  import { canFullscreen, screenState, toggleFullscreen } from './fullscreen.svelte'
  import { t } from './i18n'
  import Icon from './Icon.svelte'
  import { watch } from './Jobs.svelte'
  import { auth, navigate, setMode } from './state.svelte'
  import { trap } from './trap'

  type Item = {
    id: string
    group: string
    label: string
    hint?: string
    icon: string
    keywords?: string
    run: () => void | Promise<void>
  }

  let { open = $bindable(false) }: { open: boolean } = $props()
  let query = $state('')
  let selected = $state(0)
  let inputEl: HTMLInputElement | undefined = $state()
  let startApps = $state<{ id: string; name: string }[]>(peekCache('/api/u/apps/start') ?? [])
  let routines = $state<{ id: number; name: string; icon?: string; hasDanger?: boolean }[]>(peekCache('/api/routines') ?? [])
  let customActions = $state<{ id: number; name: string; icon?: string; args?: string; kind?: string }[]>(peekCache('/api/u/actions') ?? [])

  async function hydrate() {
    if (!auth.authenticated || auth.mode === 'paused') return
    swr<{ id: string; name: string }[]>('/api/u/apps/start', () => get('/api/u/apps/start'), d => (startApps = d), 60_000).catch(() => {})
    swr<{ id: number; name: string; icon?: string; hasDanger?: boolean }[]>('/api/routines', () => get('/api/routines'), d => (routines = d), 30_000).catch(() => {})
    swr<{ id: number; name: string; icon?: string; args?: string; kind?: string }[]>('/api/u/actions', () => get('/api/u/actions'), d => (customActions = d), 30_000).catch(() => {})
  }

  export async function show() {
    open = true
    query = ''
    selected = 0
    hydrate()
    await tick()
    inputEl?.focus()
  }

  function close() { open = false }

  onMount(() => {
    const win = window as any
    win.__pccOpenPalette = () => { show() }
    return () => { delete win.__pccOpenPalette }
  })

  const baseItems = $derived<Item[]>([
    { id: 'nav-dash', group: t('Navigation'), label: t('Dashboard'), icon: 'dashboard', run: () => navigate('/') },
    { id: 'nav-now', group: t('Navigation'), label: t('Now'), icon: 'now', run: () => navigate('/now') },
    { id: 'nav-desktop', group: t('Navigation'), label: t('Desktop'), hint: t('Remote desktop'), icon: 'desktop', run: () => navigate('/desktop') },
    { id: 'nav-apps', group: t('Navigation'), label: t('Apps'), icon: 'apps', run: () => navigate('/apps') },
    { id: 'nav-files', group: t('Navigation'), label: t('Files'), icon: 'folder', run: () => navigate('/files') },
    { id: 'nav-call', group: t('Navigation'), label: t('Call'), icon: 'phone', run: () => navigate('/call') },
    { id: 'nav-devices', group: t('Navigation'), label: t('Devices'), icon: 'phone', run: () => navigate('/devices') },
    { id: 'nav-ai', group: t('Navigation'), label: t('AI agents'), icon: 'ai', run: () => navigate('/ai') },
    { id: 'nav-tools', group: t('Navigation'), label: t('Tools'), icon: 'tools', run: () => navigate('/tools') },
    { id: 'nav-power', group: t('Navigation'), label: t('Power'), icon: 'power', run: () => navigate('/power') },
    { id: 'nav-settings', group: t('Navigation'), label: t('Settings'), hint: 'MCP · Tokens · 2FA', icon: 'settings', keywords: 'mcp token agent api', run: () => navigate('/settings') },
    {
      id: 'act-mode',
      group: t('Quick actions'),
      label: auth.mode === 'paused' ? t('Resume PC Control Center') : t('Pause PC Control Center (1 hour)'),
      icon: auth.mode === 'paused' ? 'play' : 'pause',
      keywords: 'pause resume mode',
      run: async () => {
        const r = await attempt(() => post('/api/mode', auth.mode === 'paused' ? { mode: 'active' } : { mode: 'paused', minutes: 60 }))
        if (r) setMode(r)
      },
    },
    {
      id: 'act-media-toggle',
      group: t('Quick actions'),
      label: t('Play / Pause media'),
      icon: 'play',
      keywords: 'music spotify youtube audio media',
      run: async () => { await attempt(() => post('/api/u/media', { id: '', action: 'toggle' }), t('Media toggled')) },
    },
    {
      id: 'act-media-next',
      group: t('Quick actions'),
      label: t('Next track'),
      icon: 'next',
      keywords: 'skip music media',
      run: async () => { await attempt(() => post('/api/u/media', { id: '', action: 'next' }), t('Next track')) },
    },
    {
      id: 'act-lock',
      group: t('Quick actions'),
      label: t('Lock PC'),
      icon: 'lock',
      keywords: 'power screen lock',
      run: async () => { await attempt(() => post('/api/u/lock'), t('PC locked')) },
    },
    ...(canFullscreen ? [{
      id: 'act-full',
      group: t('Quick actions'),
      label: screenState.full ? t('Exit full screen') : t('Full screen'),
      hint: 'F11',
      icon: 'fullscreen',
      run: () => toggleFullscreen(),
    }] : []),
  ])

  const allItems = $derived<Item[]>([
    ...baseItems,
    ...routines.map(r => ({
      id: `routine-${r.id}`,
      group: t('Routines'),
      label: r.name,
      hint: t('Run'),
      icon: r.icon || 'play',
      keywords: 'routine automation',
      run: async () => {
        if (r.hasDanger && !(await confirm(t('Run "{name}"?', { name: r.name }), t('This routine includes a power or destructive action on the PC.'), t('Run'), true))) return
        const res = await attempt(() => post(`/api/routines/${r.id}/run`), t('Routine started: {name}', { name: r.name }))
        if (res?.id) watch('system', res.id, t('Routine: {name}', { name: r.name }))
      },
    })),
    ...customActions.map(a => ({
      id: `action-${a.id}`,
      group: t('Custom actions'),
      label: a.name,
      hint: t('Run'),
      icon: a.icon || 'terminal',
      keywords: 'action custom shortcut',
      run: async () => {
        let input: string | undefined
        if ((a.args ?? '').includes('{input}')) {
          const v = await askInput(t('Text for "{name}"', { name: a.name }), '', '', '', t('Run'))
          if (v === null) return
          input = v
        }
        const res = await attempt(() => post(`/api/u/actions/${a.id}/run`, { input }))
        if (res?.id) watch('user', res.id, a.name)
      },
    })),
    ...startApps.map(a => ({
      id: `app-${a.id}`,
      group: t('Launch app'),
      label: a.name,
      hint: t('Launch'),
      icon: 'apps',
      keywords: 'open start app',
      run: async () => { await attempt(() => post('/api/u/apps/launch', { id: a.id }), t('Launched {name}', { name: a.name })) },
    })),
  ])

  const filtered = $derived.by(() => {
    const q = query.trim().toLowerCase()
    if (!q) return allItems.slice(0, 14)
    const terms = q.split(/\s+/)
    return allItems
      .filter(it => {
        const hay = `${it.label} ${it.group} ${it.hint ?? ''} ${it.keywords ?? ''}`.toLowerCase()
        return terms.every(term => hay.includes(term))
      })
      .slice(0, 20)
  })

  $effect(() => {
    filtered.length
    if (selected >= filtered.length) selected = Math.max(0, filtered.length - 1)
  })

  async function execute(it: Item | undefined) {
    if (!it) return
    close()
    await it.run()
  }

  function onKey(e: KeyboardEvent) {
    if (e.key === 'Escape') { e.preventDefault(); close() }
    else if (e.key === 'ArrowDown') { e.preventDefault(); if (filtered.length) selected = (selected + 1) % filtered.length }
    else if (e.key === 'ArrowUp') { e.preventDefault(); if (filtered.length) selected = (selected - 1 + filtered.length) % filtered.length }
    else if (e.key === 'Enter') { e.preventDefault(); execute(filtered[selected]) }
  }
</script>

{#if open}
  <!-- svelte-ignore a11y_no_static_element_interactions -->
  <div class="pal-bg" onclick={close} onkeydown={onKey}>
    <!-- svelte-ignore a11y_click_events_have_key_events -->
    <div class="pal glass-sheet" role="dialog" aria-modal="true" aria-label={t('Quick command')} tabindex="-1" use:trap={close} onclick={e => e.stopPropagation()}>
      <div class="pal-in">
        <Icon name="search" size={18} />
        <input bind:this={inputEl} bind:value={query} placeholder={t('Type a command, app, routine or page…')} />
        <kbd>Esc</kbd>
      </div>
      <div class="pal-list" role="listbox">
        {#if filtered.length === 0}
          <div class="pal-empty faint small">{t('No matching commands.')}</div>
        {:else}
          {#each filtered as it, i (it.id)}
            <button type="button" class="pal-row" class:sel={i === selected} role="option" aria-selected={i === selected}
              onmousemove={() => { if (selected !== i) selected = i }} onclick={() => execute(it)}>
              <span class="pal-ic"><Icon name={it.icon} size={17} /></span>
              <span class="pal-lbl ellipsis">{it.label}</span>
              <span class="pal-meta small faint">{it.hint ?? it.group}</span>
            </button>
          {/each}
        {/if}
      </div>
      <div class="pal-foot small faint">
        <span><kbd>↑</kbd><kbd>↓</kbd> {t('Select')}</span>
        <span><kbd>↵</kbd> {t('Run')}</span>
        <span class="right">Ctrl+K</span>
      </div>
    </div>
  </div>
{/if}

<style>
  .pal-bg {
    position: fixed; inset: 0; z-index: 90; display: grid; place-items: start center;
    padding: calc(12vh + var(--safe-t)) calc(16px + var(--safe-r)) calc(16px + var(--safe-b)) calc(16px + var(--safe-l));
    background: var(--scrim);
  }
  .pal {
    width: min(580px, 100%); border-radius: var(--radius-xl); overflow: hidden;
  }
  .pal-in {
    display: flex; align-items: center; gap: 10px; padding: 14px 16px; border-bottom: 1px solid var(--sep); color: var(--text-2);
  }
  .pal-in input {
    flex: 1; min-width: 0; border: 0; background: none; color: var(--text); font-size: 16px; outline: none; box-shadow: none; padding: 0;
  }
  .pal-list { max-height: min(52vh, 380px); overflow-y: auto; padding: 6px; display: flex; flex-direction: column; gap: 2px; }
  .pal-row {
    display: flex; align-items: center; gap: 10px; width: 100%; padding: 9px 11px; border: 0; border-radius: var(--radius-in);
    background: transparent; color: var(--text); text-align: left; cursor: pointer; font: inherit; box-shadow: none;
  }
  .pal-row.sel { background: var(--lens); color: var(--text); }
  .pal-row.sel .pal-ic { color: var(--accent-text); }
  .pal-ic { display: grid; place-items: center; width: 22px; color: var(--text-2); flex: none; }
  .pal-lbl { flex: 1; min-width: 0; font-weight: 520; }
  .pal-meta { flex: none; }
  .pal-empty { padding: 20px; text-align: center; }
  .pal-foot { display: flex; align-items: center; gap: 14px; padding: 8px 14px; border-top: 1px solid var(--sep); }
  .pal-foot .right { margin-left: auto; font-family: ui-monospace, monospace; }
  kbd {
    display: inline-block; padding: 1px 6px; border-radius: 6px; font-size: 11px; font-family: ui-monospace, monospace;
    background: var(--surface-2); border: 1px solid var(--sep); color: var(--text-2);
  }
</style>
