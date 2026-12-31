<script lang="ts">
  import { onMount, tick } from 'svelte'
  import { get, post } from './api'
  import { peekCache, swr } from './cache'
  import { attempt, confirm, toast } from './confirm.svelte'
  import { canFullscreen, screenState, toggleFullscreen } from './fullscreen.svelte'
  import { t } from './i18n'
  import Icon from './Icon.svelte'
  import { watch } from './Jobs.svelte'
  import { auth, navigate, setMode } from './state.svelte'
  import Panel from './Panel.svelte'
  import { runAction, type CustomAction } from './CustomActions.svelte'
  import { confirmRun } from './routines'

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
  const keyboard = matchMedia('(pointer: fine)').matches // on a phone nothing is chosen before it is touched
  let inputEl: HTMLInputElement | undefined = $state()
  let startApps = $state<{ id: string; name: string }[]>(peekCache('/api/u/apps/start') ?? [])
  let routines = $state<{ id: number; name: string; icon?: string; hasDanger?: boolean; steps?: { kind: string }[] }[]>(peekCache('/api/routines') ?? [])
  let customActions = $state<{ id: number; name: string; icon?: string; args?: string; kind?: string }[]>(peekCache('/api/u/actions') ?? [])

  async function hydrate() {
    if (!auth.authenticated || auth.mode === 'paused') return
    swr<{ id: string; name: string }[]>('/api/u/apps/start', () => get('/api/u/apps/start'), d => (startApps = d), 60_000).catch(() => {})
    swr<{ id: number; name: string; icon?: string; hasDanger?: boolean; steps?: { kind: string }[] }[]>('/api/routines', () => get('/api/routines'), d => (routines = d), 30_000).catch(() => {})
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
  // where there is room it hangs from the top, as high as its results: the field stays still while they change
  const layout = matchMedia('(min-width: 601px) and (min-height: 600px)').matches ? 'wide' : undefined
  const hues: Record<string, string> = { [t('Quick actions')]: 'var(--c-apps)', [t('Routines')]: 'var(--c-ai)', [t('Custom actions')]: 'var(--c-desk)', [t('Launch app')]: 'var(--c-files)' }
  const hue = (it: Item) => hues[it.group] ?? 'var(--accent)'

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
    { id: 'nav-call', group: t('Navigation'), label: t('Call'), icon: 'call', run: () => navigate('/call') },
    { id: 'nav-share', group: t('Navigation'), label: t('Share'), hint: t('Text, links and files, both ways'), icon: 'upload', keywords: 'clipboard copy paste link send', run: () => navigate('/share') },
    { id: 'nav-devices', group: t('Navigation'), label: t('Devices'), icon: 'mic', run: () => navigate('/devices') },
    { id: 'nav-ai', group: t('Navigation'), label: t('AI agents'), icon: 'ai', run: () => navigate('/ai') },
    { id: 'nav-tools', group: t('Navigation'), label: t('Tools'), icon: 'tools', run: () => navigate('/tools') },
    { id: 'nav-power', group: t('Navigation'), label: t('Power'), icon: 'power', run: () => navigate('/power') },
    { id: 'nav-settings', group: t('Navigation'), label: t('Settings'), icon: 'settings', run: () => navigate('/settings') },
    { id: 'nav-agents', group: t('Navigation'), label: t('AI Agents & MCP'), hint: t('Settings'), icon: 'ai', keywords: 'mcp token agent api', run: () => navigate('/settings/agents') },
    { id: 'nav-2fa', group: t('Navigation'), label: t('Two-step verification'), hint: t('Settings'), icon: 'shield', keywords: '2fa totp password', run: () => navigate('/settings/two-step') },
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
        if (!(await confirmRun(r))) return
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
      run: () => runAction(a as CustomAction),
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

  const show1 = () => tick().then(() => document.querySelector('.cmd.sel')?.scrollIntoView({ block: 'nearest' }))
  function onKey(e: KeyboardEvent) {
    if (e.key === 'ArrowDown') { e.preventDefault(); if (filtered.length) selected = (selected + 1) % filtered.length; show1() }
    else if (e.key === 'ArrowUp') { e.preventDefault(); if (filtered.length) selected = (selected - 1 + filtered.length) % filtered.length; show1() }
    else if (e.key === 'Enter') { e.preventDefault(); execute(filtered[selected]) }
  }
</script>

<svelte:window onpopstate={close} />

{#if open}
  <Panel title={t('Quick command')} {layout} tall flush onClose={close}>
    {#snippet header()}
      <input type="search" class="ask" bind:this={inputEl} bind:value={query} oninput={() => (selected = 0)} placeholder={t('Search or type a command')} aria-label={t('Quick command')} enterkeyhint="go" autocapitalize="off" autocomplete="off" spellcheck="false" onkeydown={onKey} />
      <button type="button" class="plain" onclick={close}>{t('Close')}</button>
    {/snippet}
    <div class="list" role="listbox" aria-label={t('Quick command')}>
      {#each filtered as it, i (it.id)}
        {#if it.group !== filtered[i - 1]?.group}<div class="head" role="presentation">{it.group}</div>{/if}
        <button type="button" class="cmd" class:sel={keyboard && i === selected} role="option" aria-selected={i === selected}
          onpointermove={e => { if (e.pointerType === 'mouse' && selected !== i) selected = i }} onclick={() => execute(it)}>
          <span class="ib" style="--ib: {hue(it)}"><Icon name={it.icon} size={18} stroke={2} /></span>
          <span class="grow ellipsis">{it.label}</span>
          {#if it.hint}<span class="small faint hint ellipsis">{it.hint}</span>{/if}
        </button>
      {:else}
        <div class="empty">{t('No matching commands.')}</div>
      {/each}
    </div>
  </Panel>
{/if}

<style>
  .ask { flex: 1; min-width: 0; }
  .list { padding: 0 10px 14px; display: grid; grid-template-columns: minmax(0, 1fr); gap: 1px; }
  .head { padding: 14px 12px 6px; font-size: var(--fs-foot); font-weight: 620; color: var(--text-2); }
  .cmd { width: 100%; justify-content: flex-start; gap: 12px; padding: 7px 12px; min-height: 48px; border-radius: 20px; background: none; font-weight: 480; font-size: var(--fs-body); text-align: left; }
  /* the name comes first: what is cut is the note beside it */
  .cmd .grow { flex: none; max-width: calc(100% - 44px); }
  .hint { flex: 1; min-width: 0; text-align: right; }
  .cmd.sel { background: var(--lens); }
</style>
