<script lang="ts">
  // One app out of those of the PC. Each one has its own filter, and what is chosen stays in the list whatever is typed there.
  import { t } from './i18n'
  type App = { id: string; name: string; process?: string | null }
  let { apps, value, onpick, label, byProcess = false }: {
    apps: App[]
    value: string
    onpick: (value: string, name: string) => void
    label: string
    /** its program is what counts, for what looks at the running ones; one that is not in the list can be written */
    byProcess?: boolean
  } = $props()
  let filter = $state(''), own = $state(false)
  const key = (a: App) => (byProcess ? a.process! : a.id)
  const same = (a: App) => key(a).toLowerCase() === value.toLowerCase()
  const all = $derived(byProcess ? apps.filter((a, i) => a.process && apps.findIndex(b => b.process?.toLowerCase() === a.process!.toLowerCase()) === i) : apps)
  const chosen = $derived(all.find(same))
  const shown = $derived(all.filter(a => same(a) || a.name.toLowerCase().includes(filter.trim().toLowerCase())))
</script>

<div class="app-pick">
  {#if all.length > 10}<input type="search" bind:value={filter} placeholder={t('Filter apps…')} aria-label={t('Filter apps…')} class="mini-search" />{/if}
  {#if all.length}
    <select class="field" aria-label={label} value={own ? '*' : chosen ? key(chosen) : value} onchange={e => { const v = e.currentTarget.value; own = v === '*'; if (!own) onpick(v, all.find(a => key(a) === v)?.name ?? v) }}>
      {#if !chosen && !own}<option {value}>{value || t('Choose an app')}</option>{/if}
      {#each shown as a (key(a))}<option value={key(a)}>{a.name}</option>{/each}
      {#if byProcess}<option value="*">{t('Another program…')}</option>{/if}
    </select>
  {/if}
  {#if byProcess && (own || !all.length)}
    <input {value} oninput={e => onpick(e.currentTarget.value, '')} placeholder="Discord" aria-label={label} />
    <p class="faint small">{t('Use the app name as shown in Task Manager (without .exe).')}</p>
  {/if}
</div>

<style>
  .app-pick { display: grid; gap: 8px; }
  p { margin: 0 4px; }
</style>
