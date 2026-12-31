<script lang="ts" module>
  // Jobs of both runners (service = system, user helper = user), kept live from "job" messages.
  import { fresh, get, post, del } from './api'
  import { on } from './state.svelte'

  export type Job = { id: number; scope: 'system' | 'user'; kind: string; title: string; started: number; status: string; exitCode: number | null; output?: string }
  const base = (scope: string) => (scope === 'system' ? '/api/jobs' : '/api/u/jobs')
  const key = (j: { scope: string; id: number }) => `${j.scope}:${j.id}`

  export const jobs = $state({ list: [] as Job[], open: null as Job | null })

  export async function loadJobs() {
    const [s, u] = await fresh('job', () => Promise.all([get<Job[]>('/api/jobs').catch(() => []), get<Job[]>('/api/u/jobs').catch(() => [])]))
    // in dev mode both prefixes reach the same runner: drop duplicates
    const seen = new Set<string>()
    jobs.list = [...s, ...u].filter(j => !seen.has(key(j)) && seen.add(key(j))).sort((a, b) => b.started - a.started)
  }

  export async function openJob(j: Job) {
    jobs.open = { ...j, output: '' }
    const full = await get<Job>(`${base(j.scope)}/${j.id}`).catch(e => { if (e?.status === 403) jobs.open = null; return null }) // a transcript, and no password given
    if (full && jobs.open && key(jobs.open) === key(j)) {
      // what came while the answer was on its way: its beginning may be in the answer too, and it may have said that the job is over
      const { output: since = '', status, exitCode } = jobs.open, had = full.output ?? ''
      let n = Math.min(had.length, since.length)
      while (!had.endsWith(since.slice(0, n))) n--
      jobs.open = { ...full, ...(status !== 'running' && { status, exitCode }), output: had + since.slice(n) }
    }
    // in the portable version there is one runner, and its scope can differ from the one asked for
    if (full && key(full) !== key(j)) { const { output, ...meta } = full; jobs.list = [meta, ...jobs.list.filter(x => key(x) !== key(j) && key(x) !== key(full))] }
  }

  /** Starts watching a job returned by a "start" endpoint and opens its output. */
  export function watch(scope: 'system' | 'user', id: number, title: string) {
    const j: Job = { id, scope, kind: '', title, started: Date.now(), status: 'running', exitCode: null, output: '' }
    // the job's first messages can arrive before the start request answers (a fast job may even be over):
    // read its real state and output from the server instead of assuming "running, no output"
    // The two runners count on their own: the same number in the other one is another job.
    const known = jobs.list.find(x => key(x) === key(j))
    if (!known) jobs.list = [j, ...jobs.list]
    openJob(known ?? j)
  }

  export const stopJob = (j: Job) => post(`${base(j.scope)}/${j.id}/stop`)
  export async function clearJobs() {
    // one side may be down (user helper not running): an error only when nothing was cleared, not a false "done"
    const r = await Promise.allSettled([del('/api/jobs'), del('/api/u/jobs')])
    loadJobs()
    if (r.every(x => x.status === 'rejected')) throw (r[0] as PromiseRejectedResult).reason
  }

  on('job', (d: Job & { append: string }) => {
    const i = jobs.list.findIndex(x => key(x) === key(d))
    const { append, ...meta } = d
    if (i >= 0) jobs.list[i] = { ...jobs.list[i], ...meta }
    else jobs.list = [meta, ...jobs.list]
    if (jobs.open && key(jobs.open) === key(d))
      jobs.open = { ...jobs.open, ...meta, output: (jobs.open.output ?? '') + append }
  })
</script>

<script lang="ts">
  import Icon from './Icon.svelte'
  import { attempt } from './confirm.svelte'
  import { onMount, tick } from 'svelte'
  import Panel from './Panel.svelte'
  import { t } from './i18n'
  import { routineLog } from './routines'
  // output and status changes pushed while the socket was down are lost: read them again (only while the jobs are on screen)
  onMount(() => on('reconnect', () => { loadJobs(); if (jobs.open?.status === 'running') openJob(jobs.open) }))
  let pre = $state<HTMLPreElement>()
  // what winget means by its numbers
  const codes: Record<string, string> = { '-1978335189': t('No update found'), '-1978335212': t('App not found') }
  // what scrolls is the panel around it: it follows the output while somebody is reading its end. put: where it was left.
  // Above that, a finger is on its way up, and a job that writes often would pull it back down each time
  let put = 0
  $effect.pre(() => {
    jobs.open?.output
    const b = pre?.parentElement
    if (!b) put = 0
    else if (b.scrollTop >= put - 2 && b.scrollHeight - b.scrollTop - b.clientHeight < 80) tick().then(() => { b.scrollTop = b.scrollHeight; put = b.scrollTop })
  })
  const labels: Record<string, [string, string]> = { running: [t('In progress'), 'warn'], done: [t('Completed'), 'ok'], failed: [t('Failed'), 'bad'], stopped: [t('Interrupted'), ''], interrupted: [t('Interrupted by restart'), ''] }
</script>

<svelte:window onpopstate={() => (jobs.open = null)} />

{#if jobs.open}
  {@const j = jobs.open}
  <Panel title={j.title} tall flush onClose={() => (jobs.open = null)}>
    {#snippet actions()}{#if j.status === 'running'}<button class="danger" onclick={() => attempt(() => stopJob(j))}><Icon name="stop" size={16} />{t('Stop job')}</button>{/if}{/snippet}
    <div class="state small"><span class="badge {labels[j.status]?.[1] ?? ''}">{labels[j.status]?.[0] ?? j.status}</span>{#if j.exitCode != null && codes[j.exitCode]}<span>{codes[j.exitCode]}</span>{/if}</div>
    <pre bind:this={pre}>{(j.kind === 'routine' ? routineLog(j.output ?? '') : j.output) || (j.status === 'running' ? t('Waiting for output…') : '')}{#if j.exitCode && j.status !== 'running'}{'\n\n' + t('code {code}', { code: j.exitCode })}{/if}</pre>
  </Panel>
{/if}

<style>
  /* in sight from the end of a long output too */
  .state { position: sticky; top: 0; z-index: 1; display: flex; align-items: center; gap: 10px; padding: 0 22px 14px; background: linear-gradient(var(--surface-solid) 70%, transparent); }
  pre { margin: 0 8px 8px; padding: 14px 16px; border-radius: 26px; font: 12.5px/1.5 var(--mono); white-space: pre-wrap; word-break: break-word; background: color-mix(in srgb, var(--bg) 70%, transparent); min-height: 120px; user-select: text; -webkit-user-select: text; }
</style>
