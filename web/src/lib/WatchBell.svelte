<script lang="ts" module>
  // "Tell me when it closes", on a running program
  import { post } from './api'
  import { attempt, confirm, toast } from './confirm.svelte'
  import { push, turnOn, watched } from './push.svelte'
  import { t, tc } from './i18n'

  export async function toggleWatch(pid: number, name: string) {
    const follow = !watched.pids.includes(pid)
    if (await attempt(() => post(`/api/processes/${pid}/watch`, { on: follow })) === undefined) return
    watched.pids = follow ? [...watched.pids, pid] : watched.pids.filter(p => p !== pid)
    if (!follow) return
    toast(t('You will know when {name} closes', { name }), 'ok')
    if (!push.can || push.on || !push.remembered || localStorage.getItem('push')) return
    localStorage.setItem('push', 'asked')
    if (await confirm(t('Notifications with the app closed?'), t('Without them you find out when you open the app again.'), tc('notifications', 'Turn on'))) await turnOn()
  }
</script>

<script lang="ts">
  import Icon from './Icon.svelte'
  let { pid, name, size = 20 }: { pid: number; name: string; size?: number } = $props()
  const on = $derived(watched.pids.includes(pid))
</script>

<button class="icon" aria-pressed={on} aria-label={t('Tell me when {name} closes', { name })} onclick={() => toggleWatch(pid, name)}><Icon name="bell" {size} /></button>

<style>
  button[aria-pressed='true'] { color: var(--accent); }
  button[aria-pressed='true'] :global(svg) { fill: currentColor; }
</style>
