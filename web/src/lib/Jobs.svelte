<script lang="ts" module>
  // Jobs of both runners (service = system, user helper = user), kept live from "job" messages.
  import { get, post, del } from './api'
  import { on } from './state.svelte'

  export type Job = { id: number; scope: 'system' | 'user'; kind: string; title: string; started: number; status: string; exitCode: number | null; output?: string }
  const base = (scope: string) => (scope === 'system' ? '/api/jobs' : '/api/u/jobs')
  const key = (j: { scope: string; id: number }) => `${j.scope}:${j.id}`

  export const jobs = $state({ list: [] as Job[], open: null as Job | null })

  export async function loadJobs() {
    const [s, u] = await Promise.all([get<Job[]>('/api/jobs').catch(() => []), get<Job[]>('/api/u/jobs').catch(() => [])])
    // in dev mode both prefixes reach the same runner: drop duplicates
    const seen = new Set<string>()
    jobs.list = [...s, ...u].filter(j => !seen.has(key(j)) && seen.add(key(j))).sort((a, b) => b.started - a.started)
  }

  export async function openJob(j: Job) {
    jobs.open = { ...j, output: '' }
    const full = await get<Job>(`${base(j.scope)}/${j.id}`).catch(e => { if (e?.status === 403) jobs.open = null; return null }) // a transcript, and no password given
    if (full && jobs.open && key(jobs.open) === key(j)) jobs.open = full
  }

  /** Starts watching a job returned by a "start" endpoint and opens its output. */
  export function watch(scope: 'system' | 'user', id: number, title: string) {
    const j: Job = { id, scope, kind: '', title, started: Date.now(), status: 'running', exitCode: null, output: '' }
    // the job's first messages can arrive before the start request answers (a fast job may even be over):
    // read its real state and output from the server instead of assuming "running, no output"
    // Also match by id across scopes in dev mode where /api/jobs and /api/u/jobs share one runner.
    const known = jobs.list.find(x => key(x) === key(j) || x.id === id)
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
    const i = jobs.list.findIndex(x => key(x) === key(d) || (x.id === d.id && x.kind === ''))
    const { append, ...meta } = d
    if (i >= 0) jobs.list[i] = { ...jobs.list[i], ...meta }
    else jobs.list = [meta, ...jobs.list]
    if (jobs.open && (key(jobs.open) === key(d) || (jobs.open.id === d.id && jobs.open.kind === '')))
      jobs.open = { ...jobs.open, ...meta, output: (jobs.open.output ?? '') + append }
  })
</script>

<script lang="ts">
  import Icon from './Icon.svelte'
  import { attempt } from './confirm.svelte'
  import { onMount } from 'svelte'
  import { trap } from './trap'
  import { t } from './i18n'
  // output and status changes pushed while the socket was down are lost: read them again (only while the jobs are on screen)
  onMount(() => on('reconnect', () => { loadJobs(); if (jobs.open?.status === 'running') openJob(jobs.open) }))
  let pre = $state<HTMLPreElement>()
  $effect(() => { jobs.open?.output; if (pre && pre.scrollHeight - pre.scrollTop - pre.clientHeight < 80) pre.scrollTop = pre.scrollHeight })
  const labels: Record<string, [string, string]> = { running: [t('In progress'), 'warn'], done: [t('Completed'), 'ok'], failed: [t('Failed'), 'bad'], stopped: [t('Interrupted'), ''], interrupted: [t('Interrupted by restart'), ''] }
</script>

{#if jobs.open}
  {@const j = jobs.open}
  <div class="scrim" role="presentation" onclick={e => e.target === e.currentTarget && (jobs.open = null)}>
    <div class="sheet glass-sheet" role="dialog" aria-modal="true" aria-label={j.title} use:trap={() => (jobs.open = null)}>
      <div class="head">
        <div class="grow"><b>{j.title}</b><div class="small"><span class="badge {labels[j.status]?.[1] ?? ''}">{labels[j.status]?.[0] ?? j.status}</span>{#if j.exitCode != null && j.status !== 'running'}<span class="faint"> {t('code {code}', { code: j.exitCode ?? '' })}</span>{/if}</div></div>
        {#if j.status === 'running'}<button class="danger" onclick={() => attempt(() => stopJob(j))}><Icon name="stop" size={18} />{t('Stop job')}</button>{/if}
        <button class="icon" aria-label={t('Close')} onclick={() => (jobs.open = null)}><Icon name="close" size={22} /></button>
      </div>
      <pre bind:this={pre}>{j.output || (j.status === 'running' ? t('Waiting for output…') : '')}</pre>
    </div>
  </div>
{/if}

<style>
  .scrim { position: fixed; inset: 0; z-index: 60; background: var(--scrim); display: grid; place-items: center;
    padding: calc(16px + var(--safe-t)) calc(16px + var(--safe-r)) calc(16px + var(--safe-b)) calc(16px + var(--safe-l)); }
  .sheet { width: min(900px, 100%); height: min(80vh, 700px); border-radius: var(--radius-xl); display: grid; grid-template-rows: auto 1fr; overflow: hidden; }
  .head { display: flex; align-items: center; gap: 10px; padding: 12px 14px; border-bottom: 0.5px solid var(--sep); }
  .grow { flex: 1; min-width: 0; }
  pre { margin: 0; padding: 12px 14px; overflow: auto; font: 12.5px/1.45 var(--mono); white-space: pre-wrap; word-break: break-word; background: var(--bg); }
  @media (max-width: 600px) { .scrim { padding: 0; } .sheet { height: 100dvh; border-radius: 0; padding-top: var(--safe-t); padding-bottom: var(--safe-b); } }
</style>
