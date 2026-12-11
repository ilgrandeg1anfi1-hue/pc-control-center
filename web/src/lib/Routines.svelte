<script lang="ts">
  // Routines: steps run as one job, by a tap or on a schedule. Steps reuse what the Tools page already offers.
  import { onMount } from 'svelte'
  import { get, post, del, call } from './api'
  import { attempt, confirm } from './confirm.svelte'
  import Icon from './Icon.svelte'
  import { watch } from './Jobs.svelte'
  import { t, locale } from './i18n'

  type Step = { kind: string; id?: string | number; scope?: string; action?: string; seconds?: number; label?: string }
  type Routine = { id: number; name: string; trigger: string; steps: Step[]; lastRun: number | null; next: string | null }
  type Target = { id: string; title: string; scope: 'system' | 'user' }
  let { targets, actions }: { targets: Target[]; actions: { id: number; name: string }[] } = $props()

  let list = $state<Routine[]>([])
  let edit = $state<{ id: number | null; name: string; when: string; day: number; time: string; steps: Step[] } | null>(null)
  let apps = $state<{ id: string; name: string }[]>([])
  let adding = $state('')

  const days = [t('Sunday'), t('Monday'), t('Tuesday'), t('Wednesday'), t('Thursday'), t('Friday'), t('Saturday')]
  const kinds: [string, string][] = [
    ['action', t('Custom action')], ['launch', t("Open an app")], ['cleanup', t('Cleanup')], ['updates', t('Windows Update')],
    ['components', t('Windows component cleanup')], ['defender', t('Defender quick scan')], ['wait', t('Pause')], ['power', t('Power')],
  ]
  const powers: [string, string][] = [['lock', t('Lock the PC')], ['sleep', t('Sleep')], ['restart', t('Restart')], ['shutdown', t('Shut down')]]

  onMount(load)
  let failed = $state('')
  // an error must not read as "no routines"
  async function load() { try { list = await get<Routine[]>('/api/routines'); failed = '' } catch (e) { failed = (e as Error).message } }

  function describeTrigger(trig: string) {
    const p = trig.split(' ')
    if (p[0] === 'daily') return t('Every day at {time}', { time: p[1] })
    if (p[0] === 'weekly') return t('Every {day} at {time}', { day: days[+p[1]], time: p[2] })
    if (p[0] === 'boot') return t("At PC startup")
    return t('With a tap')
  }
  function stepText(s: Step) {
    switch (s.kind) {
      case 'wait': return t('Pause for {seconds} s', { seconds: s.seconds ?? '' })
      case 'power': return powers.find(p => p[0] === s.action)?.[1] ?? s.action
      case 'action': case 'launch': case 'cleanup': return t('{kind}: {label}', { kind: kinds.find(k => k[0] === s.kind)?.[1] ?? '', label: s.label ?? '' })
      default: return kinds.find(k => k[0] === s.kind)?.[1] ?? s.kind
    }
  }

  function open(r?: Routine) {
    const p = r?.trigger.split(' ') ?? ['manual']
    edit = {
      id: r?.id ?? null, name: r?.name ?? '', when: p[0],
      day: p[0] === 'weekly' ? +p[1] : 0, time: p[0] === 'daily' ? p[1] : p[0] === 'weekly' ? p[2] : '09:00',
      steps: r ? r.steps.map(s => ({ ...s })) : [],
    }
  }

  async function addStep(kind: string) {
    adding = ''
    if (!edit || !kind) return
    const e = edit
    if (kind === 'launch' && !apps.length) apps = await get('/api/u/apps/start').catch(() => [])
    if (edit !== e) return // cancelled, or another routine opened, while the app list loaded
    const first = kind === 'action' ? actions[0] : kind === 'launch' ? apps[0] : kind === 'cleanup' ? targets[0] : null
    const step: Step = { kind }
    if ((kind === 'action' || kind === 'launch') && first) Object.assign(step, { id: (first as { id: string | number }).id, label: (first as { name: string }).name })
    if (kind === 'cleanup' && first) Object.assign(step, { id: (first as Target).id, scope: (first as Target).scope, label: (first as Target).title })
    if (kind === 'wait') step.seconds = 30
    if (kind === 'power') step.action = 'lock'
    e.steps.push(step)
  }
  function pick(s: Step, value: string) {
    if (s.kind === 'action') { const a = actions.find(x => String(x.id) === value); if (a) Object.assign(s, { id: a.id, label: a.name }) }
    if (s.kind === 'launch') { const a = apps.find(x => x.id === value); if (a) Object.assign(s, { id: a.id, label: a.name }) }
    if (s.kind === 'cleanup') { const t = targets.find(x => x.scope + ':' + x.id === value); if (t) Object.assign(s, { id: t.id, scope: t.scope, label: t.title }) }
  }
  function move(i: number, d: number) {
    if (!edit) return
    const j = i + d
    if (j < 0 || j >= edit.steps.length) return
    ;[edit.steps[i], edit.steps[j]] = [edit.steps[j], edit.steps[i]]
  }

  async function save(e: SubmitEvent) {
    e.preventDefault()
    if (!edit) return
    const trigger = edit.when === 'daily' ? `daily ${edit.time}` : edit.when === 'weekly' ? `weekly ${edit.day} ${edit.time}` : edit.when
    const body = { name: edit.name, trigger, steps: edit.steps }
    const r = await attempt(() => (edit!.id ? call('PUT', `/api/routines/${edit!.id}`, body) : post('/api/routines', body)), t('Routine saved'))
    if (r !== undefined) { edit = null; load() }
  }
  async function remove(r: Routine) {
    if (!(await confirm(t('Delete "{name}"?', { name: r.name }), t("The routine is only removed from the list."), t('Delete'), true))) return
    if (await attempt(() => del('/api/routines/' + r.id)) !== undefined) load()
  }
  async function run(r: Routine) {
    const res = await attempt(() => post(`/api/routines/${r.id}/run`))
    if (res) { navigator.vibrate?.(10); watch('system', res.id, t('Routine: {name}', { name: r.name })); load() }
  }
  const nextText = (iso: string | null) => iso ? new Date(iso).toLocaleString(locale, { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : ''
</script>

<div class="group">
  {#if failed}<div class="row"><span class="grow muted">{t('Routines not loaded: {error}', { error: t(failed) })}</span><button onclick={load}>{t('Retry')}</button></div>{/if}
  {#each list as r (r.id)}
    <div class="row">
      <button class="run" aria-label={t('Run {name}', { name: r.name })} onclick={() => run(r)}><Icon name="play" size={18} /></button>
      <button class="grow text" onclick={() => open(r)}>
        <div class="line">{r.name}</div>
        <div class="faint small">{describeTrigger(r.trigger)}{r.next ? ' · ' + t('next {when}', { when: nextText(r.next) }) : ''} · {r.steps.length === 1 ? t('1 step') : t('{n} steps', { n: r.steps.length })}</div>
      </button>
      <button class="icon" aria-label={t('Delete {name}', { name: r.name })} onclick={() => remove(r)}><Icon name="trash" size={18} /></button>
    </div>
  {/each}
  {#if !edit}<button class="row" onclick={() => open()}><Icon name="plus" size={18} /><span class="grow">{t('New routine')}</span></button>{/if}
</div>

{#if edit}
  <form class="card stack" onsubmit={save}>
    <div><label for="r-name">{t('Name')}</label><input id="r-name" bind:value={edit.name} required placeholder={t('Sunday cleanup')} /></div>
    <div class="when">
      <div><label for="r-when">{t('When')}</label>
        <select id="r-when" bind:value={edit.when}>
          <option value="manual">{t('With a tap')}</option><option value="daily">{t('Every day')}</option>
          <option value="weekly">{t('Every week')}</option><option value="boot">{t('At PC startup')}</option>
        </select>
      </div>
      {#if edit.when === 'weekly'}
        <div><label for="r-day">{t('Day')}</label><select id="r-day" bind:value={edit.day}>{#each days as d, i}<option value={i}>{d}</option>{/each}</select></div>
      {/if}
      {#if edit.when === 'daily' || edit.when === 'weekly'}
        <div><label for="r-time">{t('Time')}</label><input id="r-time" type="time" bind:value={edit.time} required /></div>
      {/if}
    </div>

    <div class="steps">
      {#each edit.steps as s, i}
        <div class="step">
          <span class="n num">{i + 1}</span>
          <div class="grow">
            {#if s.kind === 'action'}
              <select aria-label={t('Action')} value={String(s.id)} onchange={e => pick(s, e.currentTarget.value)}>{#each actions as a}<option value={String(a.id)}>{a.name}</option>{/each}</select>
            {:else if s.kind === 'launch'}
              <select aria-label={t('App')} value={String(s.id)} onchange={e => pick(s, e.currentTarget.value)}>{#each apps as a}<option value={a.id}>{a.name}</option>{/each}</select>
            {:else if s.kind === 'cleanup'}
              <select aria-label={t('Cleanup')} value={s.scope + ':' + s.id} onchange={e => pick(s, e.currentTarget.value)}>{#each targets as t}<option value={t.scope + ':' + t.id}>{t.title}</option>{/each}</select>
            {:else if s.kind === 'power'}
              <select aria-label={t('Power')} bind:value={s.action}>{#each powers as [v, l]}<option value={v}>{l}</option>{/each}</select>
            {:else if s.kind === 'wait'}
              <label class="inline">{t('Pause for')} <input type="number" min="1" max="3600" bind:value={s.seconds} /> {t('seconds')}</label>
            {:else}<span>{stepText(s)}</span>{/if}
          </div>
          <button type="button" class="icon" aria-label={t('Move up')} disabled={i === 0} onclick={() => move(i, -1)}><Icon name="up" size={16} /></button>
          <button type="button" class="icon" aria-label={t('Move down')} disabled={i === edit.steps.length - 1} onclick={() => move(i, 1)}><Icon name="down" size={16} /></button>
          <button type="button" class="icon" aria-label={t('Remove step')} onclick={() => edit!.steps.splice(i, 1)}><Icon name="close" size={16} /></button>
        </div>
      {/each}
      <select aria-label={t('Add a step')} bind:value={adding} onchange={() => addStep(adding)}>
        <option value="">{t('+ Add a step…')}</option>
        {#each kinds as [k, l]}<option value={k} disabled={k === 'action' && !actions.length}>{l}</option>{/each}
      </select>
    </div>
    <p class="faint small">{t("Steps run one after another: each waits for the previous one to finish. If the PC is off at the scheduled time, the routine skips that run.")}</p>
    <div class="actions"><button type="button" onclick={() => (edit = null)}>{t('Cancel')}</button><button class="primary" disabled={!edit.steps.length}>{t('Save')}</button></div>
  </form>
{/if}

<style>
  .row .text { display: block; text-align: left; min-width: 0; background: none; padding: 0; color: inherit; font-weight: 400; }
  .run { width: 36px; height: 36px; border-radius: 50%; display: grid; place-items: center; padding: 0; background: var(--accent); color: #fff; flex-shrink: 0; }
  .line { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .stack { display: grid; gap: 14px; margin-top: 12px; }
  .stack p { margin: 0; }
  .when { display: flex; gap: 10px; flex-wrap: wrap; }
  .when > div { flex: 1; min-width: 140px; }
  .steps { display: grid; gap: 8px; }
  .step { display: flex; align-items: center; gap: 6px; }
  .step .grow { flex: 1; min-width: 0; }
  .step select { width: 100%; }
  .n { width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; font-size: 12px; background: var(--surface-3, var(--surface-2)); flex-shrink: 0; }
  .inline { display: flex; align-items: center; gap: 6px; margin: 0; }
  .inline input { width: 80px; }
  .actions { display: flex; gap: 8px; justify-content: flex-end; }
</style>
