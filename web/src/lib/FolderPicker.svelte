<script lang="ts">
  // A folder of the PC, reached by opening one after the other from the usual places and the drives.
  import { get, post, q } from './api'
  import Failed from './Failed.svelte'
  import { askInput, attempt } from './confirm.svelte'
  import Icon from './Icon.svelte'
  import { locale, t, tc } from './i18n'
  import Panel from './Panel.svelte'

  type Roots = { places: { name: string; path: string }[]; drives: { path: string; label?: string }[] }
  let { roots, onpick, onClose }: { roots: Roots; onpick: (path: string) => Promise<void>; onClose: () => void } = $props()
  const names = new Intl.Collator(locale, { numeric: true, sensitivity: 'base' })

  let trail = $state.raw<string[]>([]) // the folders opened, the last one is in view
  let inside = $state.raw<string[] | null>(null)
  let error = $state('')
  const at = $derived(trail.at(-1) ?? '')
  const join = (dir: string, name: string) => (dir.endsWith('\\') ? dir : dir + '\\') + name

  async function go(to: string[]) {
    trail = to; inside = null; error = ''
    if (!to.length) return
    try {
      const { entries } = await get<{ entries: { name: string; dir: boolean; hidden?: boolean }[] }>('/api/u/files/list' + q({ path: to.at(-1) }))
      if (trail === to) inside = entries.filter(e => e.dir && !e.hidden).map(e => e.name).sort(names.compare) // not a slower answer for a folder already left
    } catch (e: any) { if (trail === to) error = e.message }
  }
  async function create() {
    const from = trail, name = (await askInput(t('New folder'), '', t('New folder'), t('New folder name'), t('Create')))?.trim()
    if (!name) return
    const made = await attempt(() => post<{ path: string }>('/api/u/files/mkdir', { path: from.at(-1), name }))
    if (made && trail === from) go([...from, made.path])
  }
</script>

{#snippet row(icon: string, name: string, open: () => void)}
  <button type="button" class="row" onclick={open}><span class="ib" style="--ib: var({icon === 'drive' ? '--m-disk' : '--c-files'})"><Icon name={icon} size={17} stroke={2} /></span><span class="grow ellipsis">{name}</span><span class="faint chev"><Icon name="chevron" size={16} /></span></button>
{/snippet}

<Panel title={t('Folder')} done={t('Cancel')} {onClose}>
  {#snippet actions()}{#if at && !error}<button type="button" class="primary" onclick={() => onpick(at)}>{t('Choose')}</button>{/if}{/snippet}
  {#if at}
    <div class="group">
      <button type="button" class="row" onclick={() => go(trail.slice(0, -1))}><Icon name="back" size={18} stroke={2.2} /><span class="grow">{t('Back')}<br /><span class="faint small path">{at}</span></span></button>
      {#if !error}<button type="button" class="row" onclick={create}><Icon name="plus" size={18} stroke={2.2} /><span class="grow">{t('New folder')}</span></button>{/if}
    </div>
    {#if error}<Failed text={error} onretry={() => go([...trail])} />
    {:else if !inside}<div class="skeleton" aria-hidden="true"></div>
    {:else if inside.length}<div class="group">{#each inside as name (name)}{@render row('folder', name, () => go([...trail, join(at, name)]))}{/each}</div>
    {:else}<p class="muted">{t('There are no folders in here.')}</p>{/if}
  {:else}
    <div class="group">{#each roots.places as p (p.name)}{@render row('folder', tc('place', p.name), () => go([p.path]))}{/each}</div>
    <div class="group">{#each roots.drives as d (d.path)}{@render row('drive', `${d.label || t('Local disk')} (${d.path.slice(0, 2)})`, () => go([d.path]))}{/each}</div>
  {/if}
</Panel>

<style>
  p { margin: 0 6px; }
  .path { overflow-wrap: anywhere; }
  .skeleton { height: 160px; }
</style>
