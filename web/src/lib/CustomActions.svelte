<script lang="ts" module>
  import { post } from './api'
  import { attempt, askInput } from './confirm.svelte'
  import { watch } from './Jobs.svelte'
  import { fill } from './touch'
  import { t } from './i18n'

  export type CustomAction = {
    id: number
    name: string
    file: string
    args: string
    icon?: string
    category?: string
    kind?: string
    config?: Record<string, any>
    description?: string
  }

  /** Also used by "Now". */
  export async function runAction(a: CustomAction) {
    let input: string | undefined
    if ((a.kind ?? 'program') === 'program' && (a.args ?? '').includes('{input}')) {
      const v = await askInput(
        a.name,
        '',
        '',
        t('Write here'),
        t('Run'),
      )
      if (v === null) return
      input = v
    }
    const r = await attempt(() => post(`/api/u/actions/${a.id}/run`, { input }))
    if (r?.id) watch('user', r.id, a.name)
  }
</script>

<script lang="ts">
  // Simplified, guided Custom Actions: choose a friendly action type (website, app, volume, media, folder, or program),
  // configure only what is needed with smart defaults, and run, edit, duplicate, or delete with one tap.
  import { get, del, call } from './api'
  import { confirm } from './confirm.svelte'
  import AppPick from './AppPick.svelte'
  import FolderPicker from './FolderPicker.svelte'
  import { iconName } from './iconNames'
  import Icon from './Icon.svelte'
  import Panel from './Panel.svelte'
  import { openMenu } from './popup.svelte'
  import { hold, swipe } from './touch'

  let { actions, onchanged }: { actions: CustomAction[]; onchanged: () => void } = $props()

  type ActionKind = 'open_url' | 'launch_app' | 'volume' | 'media' | 'open_folder' | 'program'
  type Category = 'general' | 'gaming' | 'work' | 'media' | 'web' | 'system'

  const categories: [Category, string][] = [
    ['general', t('General')],
    ['gaming', t('Gaming')],
    ['work', t('Work')],
    ['media', t('Media')],
    ['web', t('Web')],
    ['system', t('System')],
  ]

  const kindOptions: { id: ActionKind; label: string; hint: string; icon: string; defaultCat: Category }[] = [
    { id: 'open_url', label: t('Open a website'), hint: t('Opens a link in your default browser'), icon: 'globe', defaultCat: 'web' },
    { id: 'launch_app', label: t('Open an app'), hint: t('Starts any app from the Start menu'), icon: 'apps', defaultCat: 'general' },
    { id: 'volume', label: t('Adjust volume'), hint: t('Sets PC volume or mutes audio'), icon: 'volume', defaultCat: 'media' },
    { id: 'media', label: t('Media control'), hint: t('Play, pause, next or previous track'), icon: 'music', defaultCat: 'media' },
    { id: 'open_folder', label: t('Open a folder'), hint: t('Opens a folder in File Explorer'), icon: 'folder', defaultCat: 'work' },
    { id: 'program', label: t('Run program or script'), hint: t('For who knows how: starts a program with its own command'), icon: 'terminal', defaultCat: 'system' },
  ]

  const iconChoices = ['bolt', 'globe', 'apps', 'volume', 'music', 'folder', 'terminal', 'game', 'briefcase', 'book', 'moon', 'shield', 'tools', 'play']
  const mediaActions: [string, string][] = [
    ['toggle', t('Play / Pause')],
    ['play', t('Play')],
    ['pause', t('Pause')],
    ['next', t('Next track')],
    ['prev', t('Previous track')],
  ]

  type Draft = {
    id: number | null
    name: string
    kind: ActionKind
    icon: string
    category: Category
    description: string
    url: string
    path: string
    appId: string
    appName: string
    level: number
    muted: boolean
    muteOnly: boolean
    mediaAction: string
    file: string
    args: string
  }

  let draft = $state<Draft | null>(null)
  let saved = '' // the draft as it was opened: past it, closing asks
  async function leaveDraft() { if (JSON.stringify(draft) === saved || await confirm(t('Discard the changes?'), t('What you changed here is lost.'), t('Discard'), true)) draft = null }
  let apps = $state<{ id: string; name: string }[]>([])
  let folders = $state<any>(null) // the usual places and the drives, while a folder is being chosen
  async function browse() { folders = (await attempt(() => get('/api/u/files/roots'))) ?? null }
  const examples: Record<ActionKind, string> = { open_url: t('Open GitHub'), launch_app: t('Open Spotify'), volume: t('Quiet volume'), media: t('Next song'), open_folder: t('Work folder'), program: t('Back up projects') }
  let catFilter = $state<'all' | Category>('all')
  let busy = $state(false)

  async function ensureApps() {
    if (!apps.length) apps = await get<{ id: string; name: string }[]>('/api/u/apps/start').catch(() => [])
  }

  function openNew(kind: ActionKind = 'open_url') {
    const meta = kindOptions.find(k => k.id === kind) ?? kindOptions[0]
    draft = {
      id: null,
      name: '',
      kind,
      icon: meta.icon,
      category: meta.defaultCat,
      description: '',
      url: 'https://',
      path: '%USERPROFILE%\\Documents',
      appId: '',
      appName: '',
      level: 50,
      muted: false,
      muteOnly: false,
      mediaAction: 'toggle',
      file: '',
      args: '',
    }
    saved = JSON.stringify(draft)
    if (kind === 'launch_app') ensureApps().then(() => {
      if (draft && !draft.appId && apps[0]) { draft.appId = apps[0].id; draft.appName = apps[0].name }
    })
  }

  function openEdit(a: CustomAction, duplicate = false) {
    const kind = (['open_url', 'launch_app', 'volume', 'media', 'open_folder', 'program'].includes(a.kind ?? '') ? a.kind : 'program') as ActionKind
    const cfg = a.config ?? {}
    draft = {
      id: duplicate ? null : a.id,
      name: duplicate ? `${a.name} (${t('copy')})` : a.name,
      kind,
      icon: a.icon || kindOptions.find(k => k.id === kind)?.icon || 'terminal',
      category: (categories.some(c => c[0] === a.category) ? a.category : 'general') as Category,
      description: a.description ?? '',
      url: cfg.url ?? (kind === 'open_url' ? a.file : 'https://'),
      path: cfg.path ?? (kind === 'open_folder' ? a.file : '%USERPROFILE%\\Documents'),
      appId: cfg.appId ?? (kind === 'launch_app' ? a.file : ''),
      appName: cfg.appName ?? '',
      level: typeof cfg.level === 'number' ? cfg.level : 50,
      muted: cfg.muted === true,
      muteOnly: cfg.muted === true && cfg.level == null,
      mediaAction: cfg.action ?? 'toggle',
      file: kind === 'program' ? a.file : '',
      args: kind === 'program' ? a.args : '',
    }
    saved = JSON.stringify(draft)
    if (kind === 'launch_app') ensureApps()
  }

  function selectKind(k: ActionKind) {
    if (!draft) return
    const meta = kindOptions.find(x => x.id === k)
    draft.kind = k
    if (meta) {
      draft.icon = meta.icon
      if (!draft.id) draft.category = meta.defaultCat
    }
    if (k === 'launch_app') ensureApps().then(() => {
      if (draft && !draft.appId && apps[0]) { draft.appId = apps[0].id; draft.appName = apps[0].name }
    })
  }

  function summaryFor(a: CustomAction): string {
    const kind = a.kind ?? 'program'
    const cfg = a.config ?? {}
    if (kind === 'open_url') return t('Open {url}', { url: cfg.url ?? a.file })
    if (kind === 'open_folder') return t('Open folder {path}', { path: cfg.path ?? a.file })
    if (kind === 'launch_app') return t('Open {name}', { name: cfg.appName || a.file })
    if (kind === 'volume') return cfg.muted ? t('Mute audio') : t('Set volume to {level}%', { level: cfg.level ?? 50 })
    if (kind === 'media') return mediaActions.find(m => m[0] === (cfg.action ?? a.args))?.[1] ?? t('Media control')
    return `${a.file}${a.args ? ' ' + a.args : ''}`
  }

  const options = (a: CustomAction) => [
    { label: t('Run'), icon: 'play', run: () => runAction(a) },
    { label: t('Edit'), icon: 'edit', run: () => openEdit(a) },
    { label: t('Duplicate'), icon: 'copy', run: () => openEdit(a, true) },
    null,
    { label: t('Remove'), icon: 'trash', danger: true, run: () => removeAction(a) },
  ]
  const categoryLabel = (c?: string) => categories.find(x => x[0] === c)?.[1] ?? t('General')
  const usedCategories = $derived([...new Set(actions.map(a => (a.category || 'general') as Category))])
  const visibleActions = $derived(catFilter === 'all' ? actions : actions.filter(a => (a.category || 'general') === catFilter))

  async function save(e: SubmitEvent) {
    e.preventDefault()
    if (!draft || busy) return
    const d = draft
    const payload: Record<string, any> = {
      name: d.name.trim(),
      kind: d.kind,
      icon: d.icon,
      category: d.category,
      description: d.description.trim(),
    }
    if (d.kind === 'open_url') {
      const url = d.url.trim()
      payload.config = { url: /^https?:\/\//i.test(url) ? url : 'https://' + url }
    } else if (d.kind === 'open_folder') {
      payload.config = { path: d.path.trim() }
    } else if (d.kind === 'launch_app') {
      const app = apps.find(x => x.id === d.appId)
      payload.config = { appId: d.appId, appName: app?.name ?? d.appName ?? d.appId }
    } else if (d.kind === 'volume') {
      payload.config = d.muteOnly ? { muted: true } : { level: d.level, muted: d.muted }
    } else if (d.kind === 'media') {
      payload.config = { action: d.mediaAction }
    } else {
      payload.file = d.file.trim()
      payload.args = d.args.trim()
    }

    busy = true
    try {
      const r = await attempt(
        () => (d.id ? call('PUT', `/api/u/actions/${d.id}`, payload) : post('/api/u/actions', payload)),
        d.id ? t('Action updated') : t('Action added'),
      )
      if (r !== undefined) {
        if (draft === d) draft = null // closed meanwhile, and another one begun: that one stays
        onchanged()
      }
    } finally {
      busy = false
    }
  }

  async function removeAction(a: CustomAction) {
    if (!(await confirm(t('Remove "{name}"?', { name: a.name }), t("The action is only removed from the list. The program is not touched."), t('Remove'), true))) return
    if (await attempt(() => del('/api/u/actions/' + a.id)) !== undefined) onchanged()
  }
</script>

{#if usedCategories.length > 1}
  <div class="cats" role="group" aria-label={t('Filter by category')}>
    <button type="button" class="pill" aria-pressed={catFilter === 'all'} onclick={() => (catFilter = 'all')}>{t('All')}</button>
    {#each usedCategories as c}
      <button type="button" class="pill" aria-pressed={catFilter === c} onclick={() => (catFilter = c)}>{categoryLabel(c)}</button>
    {/each}
  </div>
{/if}

<div class="group">
  {#each visibleActions as a (a.id)}
    <div class="row act-row" use:hold={at => openMenu(at, options(a), a.name)} use:swipe={() => [{ label: t('Edit'), icon: 'edit', color: 'var(--accent)', run: () => openEdit(a) }, { label: t('Remove'), icon: 'trash', color: 'var(--bad)', run: () => removeAction(a) }]}>
      <button type="button" class="run-btn" aria-label={t('Run {name}', { name: a.name })} onclick={() => runAction(a)}>
        <Icon name={a.icon || 'terminal'} size={18} stroke={2} />
      </button>
      <button type="button" class="grow text" onclick={() => openEdit(a)}>
        <span class="line name">{a.name}</span>
        <span class="faint small line">{summaryFor(a)}</span>
      </button>
      <button type="button" class="icon" aria-label={t('More options for {name}', { name: a.name })} aria-haspopup="menu" onclick={e => openMenu(e, options(a), a.name)}><Icon name="more" size={20} /></button>
    </div>
  {:else}
    {#if !draft}
      <div class="row muted">{t('Create one-tap shortcuts to open websites, apps, folders, control audio, or run scripts.')}</div>
    {/if}
  {/each}
  {#if !draft}
    <button type="button" class="row add-row" onclick={() => openNew('open_url')}>
      <span class="ib plus" style="--ib: var(--accent)"><Icon name="plus" size={18} stroke={2.4} /></span>
      <span class="grow">{t('New custom action')}</span>
      <span class="faint chev"><Icon name="chevron" size={16} /></span>
    </button>
  {/if}
</div>

{#if draft}
  <Panel title={draft.id ? t('Edit action') : t('New action')} done={t('Cancel')} onClose={leaveDraft}>
  <form class="stack editor" onsubmit={save}>
    <div class="field">
      <span class="lbl">{t('What should this action do?')}</span>
      <div class="kind-grid">
        {#each kindOptions as k (k.id)}
          <button type="button" class="kind-tile" class:active={draft.kind === k.id} onclick={() => selectKind(k.id)}>
            <span class="kt-ic"><Icon name={k.icon} size={18} stroke={2} /></span>
            <span class="kt-lbl">{k.label}</span>
            <span class="kt-hint faint">{k.hint}</span>
          </button>
        {/each}
      </div>
    </div>

    <div class="two">
      <div>
        <label for="ca-name">{t('Name')}</label>
        <input id="ca-name" bind:value={draft.name} required placeholder={t('For example: {name}', { name: examples[draft.kind] })} />
      </div>
      <div>
        <label for="ca-cat">{t('Category')}</label>
        <select id="ca-cat" bind:value={draft.category}>
          {#each categories as [v, l]}<option value={v}>{l}</option>{/each}
        </select>
      </div>
    </div>

    {#if draft.kind === 'open_url'}
      <div>
        <label for="ca-url">{t('Website address')}</label>
        <input id="ca-url" type="url" bind:value={draft.url} required placeholder="https://example.com" />
        <p class="faint small hint">{t('Opens in your PC default browser.')}</p>
      </div>
    {:else if draft.kind === 'open_folder'}
      <div>
        <label for="ca-path">{t('Folder path')}</label>
        <input id="ca-path" bind:value={draft.path} required placeholder="%USERPROFILE%\Documents" />
        <button type="button" class="tinted browse" onclick={browse}><Icon name="folder" size={18} />{t('Choose the folder')}</button>
        <p class="faint small hint">{t('You can use Windows shortcuts like %USERPROFILE%\\Desktop or C:\\Projects.')}</p>
      </div>
    {:else if draft.kind === 'launch_app'}
      <div>
        <span class="lbl">{t('Choose an app')}</span>
        <AppPick {apps} value={draft.appId} label={t('Choose an app')} onpick={(id, name) => { draft!.appId = id; draft!.appName = name; if (!draft!.name.trim()) draft!.name = name }} />
      </div>
    {:else if draft.kind === 'volume'}
      <div class="vol-box">
        <label class="chk-row">
          <span>{t('Mute audio')}</span>
          <input type="checkbox" role="switch" bind:checked={draft.muteOnly} />
        </label>
        {#if !draft.muteOnly}
          <div class="slider-row">
            <Icon name="volume" size={18} />
            <input type="range" min="0" max="100" bind:value={draft.level} use:fill={draft.level} aria-label={t('Volume level')} />
            <b class="num">{draft.level}%</b>
          </div>
          <label class="chk-row small muted">
            <span>{t('Keep audio muted after setting level')}</span>
            <input type="checkbox" role="switch" bind:checked={draft.muted} />
          </label>
        {/if}
      </div>
    {:else if draft.kind === 'media'}
      <div class="field">
        <span class="lbl">{t('Media command')}</span>
        <div class="pills">
          {#each mediaActions as [v, l]}
            <button type="button" class="pill" aria-pressed={draft.mediaAction === v} onclick={() => (draft!.mediaAction = v)}>{l}</button>
          {/each}
        </div>
      </div>
    {:else}
      <div>
        <label for="ca-file">{t('Program or script')}</label>
        <input id="ca-file" bind:value={draft.file} required placeholder={t('robocopy.exe or C:\\path\\script.bat')} />
      </div>
      <div>
        <label for="ca-args">{t('Arguments (optional)')}</label>
        <input id="ca-args" bind:value={draft.args} placeholder={t('"%USERPROFILE%\\Projects" "D:\\Backup" /MIR')} />
        <p class="faint small hint">{t('Runs as your Windows user. Type {input} in the arguments to ask for text each time you run it.')}</p>
      </div>
    {/if}

    <div class="field">
      <span class="lbl">{t('Icon')}</span>
      <div class="icon-grid">
        {#each iconChoices as ic (ic)}
          <button type="button" class="ic-pick" class:active={draft.icon === ic} aria-label={iconName(ic)} aria-pressed={draft.icon === ic} onclick={() => (draft!.icon = ic)}>
            <Icon name={ic} size={17} stroke={2} />
          </button>
        {/each}
      </div>
    </div>

    <div class="actions">
      <button class="primary" disabled={busy}>{draft.id ? t('Save changes') : t('Save action')}</button>
    </div>
  </form>
  </Panel>
{/if}
{#if folders && draft}<FolderPicker roots={folders} onpick={async p => { draft!.path = p; folders = null }} onClose={() => (folders = null)} />{/if}

<style>
  .cats { display: flex; gap: 6px; flex-wrap: wrap; margin-bottom: 10px; }
  .pill {
    padding: 5px 12px; min-height: max(32px, var(--tap)); border-radius: 999px; font-size: 13px; font-weight: 520;
    background: var(--surface-2); color: var(--text-2);
  }
  .pill[aria-pressed='true'] { background: var(--accent); color: #fff; box-shadow: none; }
  .act-row { gap: 10px; }
  .run-btn { width: 40px; height: 40px; min-height: 0; padding: 0; flex-shrink: 0; border-radius: 13px; color: var(--accent-text); background: var(--gloss), color-mix(in srgb, var(--accent) 22%, var(--surface-2)); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.24), inset 0 0 0 1px color-mix(in srgb, var(--accent) 18%, transparent); }
  .text { display: block; text-align: left; min-width: 0; background: none; padding: 0; color: inherit; font-weight: 400; box-shadow: none; }
  .name { font-weight: 520; }
  .line { display: block; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .add-row { width: 100%; text-align: left; gap: 10px; }
  .plus { width: 40px; height: 40px; border-radius: 13px; }
  .browse { margin-top: 8px; }
  .editor :is(.two, .editor > div) label, .editor > div > label:not(.chk-row) { font-size: 13px; font-weight: 560; }
  .editor { display: grid; gap: 18px; }
  .field { display: grid; gap: 8px; }
  .lbl { font-size: 13px; font-weight: 560; color: var(--text-2); }
  .kind-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(155px, 1fr)); gap: 8px; }
  .kind-tile {
    display: grid; grid-template-columns: minmax(0, 1fr); gap: 3px; text-align: left; align-content: start; padding: 13px 15px; border-radius: var(--radius-l);
    background: var(--surface-2); color: var(--text); font-weight: 400;
  }
  .kind-tile.active {
    background: color-mix(in srgb, var(--accent) 15%, var(--surface));
    box-shadow: inset 0 0 0 1.5px var(--accent);
  }
  .kt-ic { color: var(--accent-text); display: flex; margin-bottom: 2px; }
  .kt-lbl { font-size: 14px; font-weight: 560; line-height: 1.25; }
  .kt-hint { font-size: 12px; line-height: 1.3; }
  .two { display: grid; grid-template-columns: 1fr 160px; gap: 10px; }
  @media (max-width: 520px) { .two { grid-template-columns: 1fr; } }
  .vol-box { display: grid; gap: 10px; padding: 14px 16px; border-radius: var(--radius-l); background: var(--surface-2); }
  .chk-row { display: flex; align-items: center; justify-content: space-between; gap: 10px; margin: 0; font-size: 14px; color: var(--text); }
  .slider-row { display: flex; align-items: center; gap: 10px; }
  .slider-row input { flex: 1; }
  .pills { display: flex; gap: 6px; flex-wrap: wrap; }
  .icon-grid { display: flex; gap: 6px; flex-wrap: wrap; }
  .ic-pick {
    width: max(36px, var(--tap)); height: max(36px, var(--tap)); min-height: 0; padding: 0; border-radius: 14px;
    display: grid; place-items: center; background: var(--surface-2); color: var(--text-2); box-shadow: none;
  }
  .ic-pick.active { background: var(--accent); color: #fff; }
  .hint { margin: 5px 2px 0; }
  .actions { display: grid; }
  .actions button { min-height: 48px; }
</style>
