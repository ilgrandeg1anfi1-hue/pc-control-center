<script lang="ts">
  // Guided Apple-style Routines: 4-step wizard, ready-made templates, enable/disable toggle, duplicate,
  // natural-language summary, drag-and-drop step ordering, and real-time step-by-step execution feedback.
  import { onMount, tick } from 'svelte'
  import { fresh, get, post, del, call } from './api'
  import AppPick from './AppPick.svelte'
  import Failed from './Failed.svelte'
  import { peekCache } from './cache'
  import { iconName } from './iconNames'
  import { confirmRun, stepName } from './routines'
  import { attempt, confirm } from './confirm.svelte'
  import Icon from './Icon.svelte'
  import { fill, hold, swipe } from './touch'
  import { openMenu } from './popup.svelte'
  import { watch, stopJob } from './Jobs.svelte'
  import { on, fmt } from './state.svelte'
  import { t, locale, told } from './i18n'
  import { seg } from './motion'
  import Panel from './Panel.svelte'

  type Step = {
    kind: string
    id?: string | number
    scope?: string
    action?: string
    seconds?: number
    label?: string
    name?: string
    url?: string
    level?: number
    muted?: boolean
    mode?: string
    minutes?: number
    active?: boolean
    closeApps?: boolean
    stopOnError?: boolean
  }

  type Routine = {
    id: number
    name: string
    trigger: string
    steps: Step[]
    lastRun: number | null
    next: string | null
    enabled?: boolean
    icon?: string
    description?: string
    lastStatus?: string | null
    lastError?: string | null
    runningJobId?: number | null
    hasDanger?: boolean
  }

  type StepRunState = { index: number; kind: string; label: string; status: 'pending' | 'running' | 'done' | 'failed' | 'skipped'; error?: string | null }
  type LiveRun = { routineId: number; jobId: number; name: string; status: string; currentStep: number; steps: StepRunState[] }
  type Target = { id: string; title: string; scope: 'system' | 'user' }

  let { targets, actions }: { targets: Target[]; actions: { id: number; name: string }[] } = $props()

  let list = $state<Routine[]>(peekCache('/api/routines') ?? [])
  let asked = $state(!!peekCache('/api/routines')) // until the PC has answered, nothing is said about there being none
  let failed = $state('')
  type App = { id: string; name: string; process?: string | null }
  let apps = $state<App[]>([])
  let open = $state<App[]>([]) // the windows of now: Store apps, whose program the Start menu does not tell
  let liveRun = $state<LiveRun | null>(null)
  let saving = $state(false)
  let dragIndex = $state<number | null>(null)
  let wizard = $state<HTMLElement>()
  $effect(() => { edit?.step; wizard?.parentElement?.scrollTo(0, 0) }) // every step starts from its top

  type TriggerMode = 'manual' | 'daily' | 'weekly' | 'boot' | 'app_start' | 'app_exit' | 'temp' | 'idle'
  type EditState = {
    id: number | null
    step: 1 | 2 | 3 | 4
    name: string
    icon: string
    enabled: boolean
    when: TriggerMode
    days: number[] // 0=Sun..6=Sat
    time: string
    appProc: string
    steps: Step[]
  } & Limits
  // temp:gpu>=85:60s and idle:1800s, each with an optional pause before the next start (:10m), kept as it was written
  type Limits = { sensor: string; op: string; degrees: number | null; hold: number | null; idleMin: number | null; cooldown: string }
  let edit = $state<EditState | null>(null)
  let saved = '' // the draft as it was opened: past it, closing asks
  const written = () => JSON.stringify({ ...edit, step: 0 })
  async function leaveEdit() { if (written() === saved || await confirm(t('Discard the changes?'), t('What you changed here is lost.'), t('Discard'), true)) edit = null }

  const dayShort = [t('Sun'), t('Mon'), t('Tue'), t('Wed'), t('Thu'), t('Fri'), t('Sat')]
  const daysFull = [t('Sunday'), t('Monday'), t('Tuesday'), t('Wednesday'), t('Thursday'), t('Friday'), t('Saturday')]
  const week = [1, 2, 3, 4, 5, 6, 0]
  const iconChoices = ['play', 'game', 'book', 'briefcase', 'moon', 'power', 'apps', 'trash', 'mute', 'volume', 'music', 'globe', 'bolt', 'shield', 'clock', 'tools']
  const powers: [string, string][] = [
    ['lock', t('Lock the PC')],
    ['sleep', t('Sleep')],
    ['hibernate', t('Hibernate')],
    ['restart', t('Restart')],
    ['shutdown', t('Shut down')],
  ]
  const mediaActs: [string, string][] = [
    ['toggle', t('Play / Pause')],
    ['play', t('Play')],
    ['pause', t('Pause')],
    ['next', t('Next track')],
    ['prev', t('Previous track')],
  ]

  type StepDef = { kind: string; label: string; icon: string; group: string; disabled?: () => boolean }
  const stepCatalog: StepDef[] = [
    { kind: 'launch', label: t('Open an app'), icon: 'apps', group: t('Apps & Web') },
    { kind: 'close_app', label: t('Close an app'), icon: 'close', group: t('Apps & Web') },
    { kind: 'open_url', label: t('Open a website'), icon: 'globe', group: t('Apps & Web') },
    { kind: 'volume', label: t('Adjust volume'), icon: 'volume', group: t('Audio & Media') },
    { kind: 'media', label: t('Media control'), icon: 'music', group: t('Audio & Media') },
    { kind: 'mode', label: t('Monitoring mode'), icon: 'pause', group: t('PC & Power') },
    { kind: 'away', label: t('Away mode'), icon: 'moon', group: t('PC & Power') },
    { kind: 'close_heavy', label: t('Close heavy apps'), icon: 'stop', group: t('PC & Power') },
    { kind: 'power', label: t('Power'), icon: 'power', group: t('PC & Power') },
    { kind: 'wait', label: t('Wait'), icon: 'clock', group: t('Timing & Tools') },
    { kind: 'cleanup', label: t('Cleanup'), icon: 'trash', group: t('Timing & Tools'), disabled: () => !targets.length },
    { kind: 'action', label: t('Custom action'), icon: 'bolt', group: t('Timing & Tools'), disabled: () => !actions.length },
    { kind: 'defender', label: t('Defender quick scan'), icon: 'shield', group: t('Timing & Tools') },
    { kind: 'updates', label: t('Windows Update'), icon: 'download', group: t('Timing & Tools') },
    { kind: 'winget_updates', label: t('App updates'), icon: 'download', group: t('Timing & Tools') },
    { kind: 'components', label: t('Windows component cleanup'), icon: 'tools', group: t('Timing & Tools') },
  ]

  type Template = {
    id: string
    name: string
    subtitle: string
    icon: string
    tint: string
    when: TriggerMode
    time?: string
    build: () => Promise<Step[]> | Step[]
  }

  async function ensureApps() {
    if (!apps.length) apps = await get<App[]>('/api/u/apps/start').catch(() => [])
    return apps
  }
  /** Those that can be told by their program, when it runs. */
  const programs = $derived([...apps, ...open].filter(a => a.process).sort((a, b) => a.name.localeCompare(b.name, locale)))
  async function ensurePrograms() { // not the program that all the Store apps share, nor the desktop: closing it would close them all
    ensureApps()
    if (!open.length) open = await get<{ handle: number; process: string; app?: string }[]>('/api/u/windows').then(l => l.filter(w => !/^(ApplicationFrameHost|explorer|\?)$/i.test(w.process)).map(w => ({ id: String(w.handle), name: w.app || w.process, process: w.process })), () => [])
  }
  const appName = (process: string) => programs.find(a => a.process!.toLowerCase() === process.trim().toLowerCase())?.name ?? process

  function findApp(pattern: RegExp) {
    return apps.find(a => pattern.test(a.name))
  }

  const templates: Template[] = [
    {
      id: 'gaming',
      name: t('Gaming Mode'),
      subtitle: t('Open Discord, set volume to 70% and pause monitoring'),
      icon: 'game',
      tint: 'var(--m-cpu)',
      when: 'manual',
      build: async () => {
        await ensureApps()
        const steps: Step[] = []
        const discord = findApp(/discord/i) ?? apps[0]
        if (discord) steps.push({ kind: 'launch', id: discord.id, label: discord.name })
        steps.push({ kind: 'volume', level: 70, muted: false })
        steps.push({ kind: 'mode', mode: 'paused' })
        return steps
      },
    },
    {
      id: 'study',
      name: t('Study Mode'),
      subtitle: t('Pause media, mute audio and close distracting heavy apps'),
      icon: 'book',
      tint: 'var(--c-ai)',
      when: 'manual',
      build: () => [
        { kind: 'media', action: 'pause' },
        { kind: 'volume', muted: true },
        { kind: 'close_heavy' },
      ],
    },
    {
      id: 'work',
      name: t('Work Mode'),
      subtitle: t('Set volume to 40% and open your main work app'),
      icon: 'briefcase',
      tint: 'var(--accent)',
      when: 'manual',
      build: async () => {
        await ensureApps()
        const steps: Step[] = [{ kind: 'volume', level: 40, muted: false }]
        const app = findApp(/code|chrome|edge|firefox|notion|slack|teams/i) ?? apps[0]
        if (app) steps.push({ kind: 'launch', id: app.id, label: app.name })
        return steps
      },
    },
    {
      id: 'sleep',
      name: t('Sleep Mode'),
      subtitle: t('Pause media, mute audio and put the PC to sleep'),
      icon: 'moon',
      tint: 'var(--c-desk)',
      when: 'manual',
      build: () => [
        { kind: 'media', action: 'pause' },
        { kind: 'volume', muted: true },
        { kind: 'wait', seconds: 3 },
        { kind: 'power', action: 'sleep' },
      ],
    },
    {
      id: 'shutdown',
      name: t('PC Shutdown'),
      subtitle: t('Clean temporary files, wait 5 seconds and shut down'),
      icon: 'power',
      tint: 'var(--bad)',
      when: 'manual',
      build: () => {
        const steps: Step[] = []
        const temp = targets.find(x => x.id === 'temp') ?? targets[0]
        if (temp) steps.push({ kind: 'cleanup', id: temp.id, scope: temp.scope, label: temp.title })
        steps.push({ kind: 'wait', seconds: 5 })
        steps.push({ kind: 'power', action: 'shutdown' })
        return steps
      },
    },
    {
      id: 'favorite-apps',
      name: t('Launch favorite apps'),
      subtitle: t('Open one or more apps in sequence with a single tap'),
      icon: 'apps',
      tint: 'var(--c-apps)',
      when: 'manual',
      build: async () => {
        await ensureApps()
        const first = apps[0]
        return first ? [{ kind: 'launch', id: first.id, label: first.name }] : []
      },
    },
    {
      id: 'cleanup',
      name: t('Clean temporary files'),
      subtitle: t('Free space by cleaning temporary folders on a schedule'),
      icon: 'trash',
      tint: 'var(--m-disk)',
      when: 'weekly',
      time: '10:00',
      build: () => {
        const picks = targets.filter(x => x.id === 'temp' || x.id === 'wintemp')
        const use = picks.length ? picks : targets.slice(0, 1)
        return use.map(x => ({ kind: 'cleanup', id: x.id, scope: x.scope, label: x.title }))
      },
    },
    {
      id: 'silent',
      name: t('Silent Mode'),
      subtitle: t('Immediately pause media playback and mute PC audio'),
      icon: 'mute',
      tint: 'var(--c-gear)',
      when: 'manual',
      build: () => [
        { kind: 'media', action: 'pause' },
        { kind: 'volume', muted: true },
      ],
    },
  ]

  onMount(() => {
    load()
    const offs = [
      on('routine_progress', (p: LiveRun) => {
        liveRun = p
        if (p.status !== 'running') load()
      }),
      on('reconnect', load),
    ]
    return () => offs.forEach(f => f())
  })

  async function load() {
    try {
      list = await fresh('routine_progress', () => get<Routine[]>('/api/routines')); failed = ''; asked = true
      if (list.some(r => r.trigger.startsWith('app_') || r.steps.some(s => s.kind === 'close_app'))) ensurePrograms() // for their names
      // its end was announced while this page was offline: the row below says how it went
      if (liveRun?.status === 'running' && !list.some(r => r.runningJobId === liveRun!.jobId)) liveRun = null
    }
    catch (e) { failed = (e as Error).message }
  }

  const seconds = (d: string) => parseInt(d) * (/h$/i.test(d) ? 3600 : /m$/i.test(d) ? 60 : 1)
  function parseLimits(trig: string): Limits {
    const l: Limits = { sensor: 'gpu', op: '>=', degrees: 85, hold: 60, idleMin: 30, cooldown: '' }
    const temp = /^temp:(cpu|gpu)(>=|<=)([\d.]+):(\d+[smh])(:\d+[smh])?$/i.exec(trig)
    if (temp) return { ...l, sensor: temp[1].toLowerCase(), op: temp[2], degrees: Number(temp[3]), hold: seconds(temp[4]), cooldown: temp[5] ?? '' }
    const idle = /^idle:(\d+[smh])(:\d+[smh])?$/i.exec(trig)
    if (idle) return { ...l, idleMin: seconds(idle[1]) / 60, cooldown: idle[2] ?? '' }
    return l
  }

  function parseTrigger(trig: string): { when: TriggerMode; days: number[]; time: string; appProc: string } {
    const p = trig.split(' ')
    if (p[0] === 'daily' && p[1]) return { when: 'daily', days: [1, 2, 3, 4, 5], time: p[1], appProc: '' }
    if (p[0] === 'weekdays' && p[1]) return { when: 'weekly', days: [1, 2, 3, 4, 5], time: p[1], appProc: '' }
    if (p[0] === 'weekends' && p[1]) return { when: 'weekly', days: [0, 6], time: p[1], appProc: '' }
    if (p[0] === 'weekly' && p[2]) {
      const ds = p[1].split(',').map(Number).filter(n => !Number.isNaN(n) && n >= 0 && n <= 6)
      return { when: 'weekly', days: ds.length ? ds : [0], time: p[2], appProc: '' }
    }
    if (p[0] === 'boot') return { when: 'boot', days: [1, 2, 3, 4, 5], time: '09:00', appProc: '' }
    if (trig.startsWith('app_start:')) return { when: 'app_start', days: [1, 2, 3, 4, 5], time: '09:00', appProc: trig.slice('app_start:'.length) }
    if (trig.startsWith('app_exit:')) return { when: 'app_exit', days: [1, 2, 3, 4, 5], time: '09:00', appProc: trig.slice('app_exit:'.length) }
    const when = trig.startsWith('temp:') ? 'temp' : trig.startsWith('idle:') ? 'idle' : 'manual'
    return { when, days: [1, 2, 3, 4, 5], time: '09:00', appProc: '' }
  }

  function buildTrigger(e: EditState): string {
    if (e.when === 'daily') return `daily ${e.time}`
    if (e.when === 'weekly') {
      const sorted = [...new Set(e.days)].sort((a, b) => a - b)
      if (sorted.join(',') === '1,2,3,4,5') return `weekdays ${e.time}`
      if (sorted.join(',') === '0,6') return `weekends ${e.time}`
      return `weekly ${sorted.length ? sorted.join(',') : '0'} ${e.time}`
    }
    if (e.when === 'boot') return 'boot'
    if (e.when === 'app_start') return `app_start:${e.appProc.trim()}`
    if (e.when === 'app_exit') return `app_exit:${e.appProc.trim()}`
    if (e.when === 'temp') return `temp:${e.sensor}${e.op}${e.degrees}:${e.hold}s${e.cooldown}`
    if (e.when === 'idle') return `idle:${Math.round((e.idleMin ?? 0) * 60)}s${e.cooldown}`
    return 'manual'
  }

  function describeTrigger(trig: string): string {
    const p = trig.split(' ')
    if (p[0] === 'daily') return t('Every day at {time}', { time: p[1] || '…' })
    if (p[0] === 'weekdays') return t('Weekdays at {time}', { time: p[1] })
    if (p[0] === 'weekends') return t('Weekends at {time}', { time: p[1] })
    if (p[0] === 'weekly') {
      const ds = (p[1] ?? '').split(',').map(Number).filter(n => !Number.isNaN(n) && n >= 0 && n <= 6)
      if (ds.length === 1) return t('Every {day} at {time}', { day: daysFull[ds[0]], time: p[2] || '…' })
      return t('{days} at {time}', { days: [...ds].sort((a, b) => week.indexOf(a) - week.indexOf(b)).map(d => dayShort[d]).join(', '), time: p[2] || '…' })
    }
    if (p[0] === 'boot') return t('At PC startup')
    if (trig.startsWith('app_start:')) return t('When {app} opens', { app: appName(trig.slice('app_start:'.length)) })
    if (trig.startsWith('app_exit:')) return t('When {app} closes', { app: appName(trig.slice('app_exit:'.length)) })
    if (trig.startsWith('temp:')) {
      const l = parseLimits(trig), of = { sensor: l.sensor.toUpperCase(), degrees: l.degrees ?? 0, seconds: l.hold ?? 0 }
      return l.op === '>=' ? t('When the {sensor} stays at {degrees} °C or more for {seconds} s', of) : t('When the {sensor} stays at {degrees} °C or less for {seconds} s', of)
    }
    if (trig.startsWith('idle:')) return t('When nobody uses the PC for {minutes} min', { minutes: parseLimits(trig).idleMin ?? 0 })
    return t('With a tap')
  }

  function stepSummary(s: Step): string {
    switch (s.kind) {
      case 'launch': return t('open {name}', { name: s.label || String(s.id ?? '') })
      case 'close_app': return t('close {name}', { name: appName(s.name || s.label || '') })
      case 'open_url': return t('open {url}', { url: noSite(s) ? '…' : s.url! })
      case 'volume': return s.muted ? t('mute audio') : t('set volume to {level}%', { level: s.level ?? 50 })
      case 'media': {
        const m = mediaActs.find(x => x[0] === s.action)?.[1] ?? s.action ?? ''
        return m.toLowerCase()
      }
      case 'mode': return s.mode === 'paused' ? t('pause monitoring') : t('resume monitoring')
      case 'away': return s.active ? t('turn on Away mode') : t('turn off Away mode')
      case 'close_heavy': return t('close heavy apps')
      case 'cleanup': return t('clean {name}', { name: t(s.label || '') })
      case 'action': return t('run "{name}"', { name: s.label || '' })
      case 'wait': return t('wait {seconds} s', { seconds: s.seconds ?? 10 })
      case 'power': return (powers.find(p => p[0] === s.action)?.[1] ?? s.action ?? '').toLowerCase()
      case 'updates': return t('install Windows updates')
      case 'winget_updates': return t('update the apps chosen in Apps › Updates')
      case 'components': return t('clean Windows components')
      case 'defender': return t('run Defender quick scan')
      default: return s.kind
    }
  }

  function humanSentence(e: EditState): string {
    const trig = buildTrigger(e)
    const whenText = e.when === 'manual'
      ? t('When I start "{name}"', { name: e.name.trim() || t('this routine') })
      : describeTrigger(trig)
    if (!e.steps.length) return `${whenText}, …`
    const parts = e.steps.map(stepSummary)
    const joined = parts.length === 1
      ? parts[0]
      : parts.slice(0, -1).join(', ') + ` ${t('and')} ` + parts[parts.length - 1]
    return `${whenText}, ${joined}.`
  }

  function openNew() {
    edit = {
      id: null, step: 1, name: '', icon: 'play', enabled: true,
      when: 'manual', days: [1, 2, 3, 4, 5], time: '09:00', appProc: '', steps: [], ...parseLimits(''),
    }
    saved = written()
  }

  async function openEdit(r: Routine, duplicate = false) {
    const parsed = parseTrigger(r.trigger)
    // Preload Start Menu apps immediately when the routine contains a launch step (fixes blank select on edit).
    if (r.steps.some(s => s.kind === 'launch')) await ensureApps()
    edit = {
      id: duplicate ? null : r.id,
      step: 4,
      name: duplicate ? `${r.name} (${t('copy')})` : r.name,
      icon: r.icon || 'play',
      enabled: r.enabled ?? true,
      when: parsed.when,
      days: parsed.days,
      time: parsed.time,
      appProc: parsed.appProc,
      steps: r.steps.map(s => ({ stopOnError: false, ...(s.kind === 'volume' && { muted: false }), ...s })), // what the switches write by themselves: looking at a step is not a change
      ...parseLimits(r.trigger),
    }
    saved = written()
  }

  async function applyTemplate(tpl: Template) {
    if (!edit) return
    const e = edit, steps = await tpl.build()
    if (edit !== e) return // closed meanwhile
    edit.name = tpl.name
    edit.icon = tpl.icon
    edit.when = tpl.when
    if (tpl.time) edit.time = tpl.time
    edit.steps = steps
    edit.step = 2
  }

  function startScratch() {
    if (!edit) return
    edit.step = 2
  }

  function toggleDay(d: number) {
    if (!edit) return
    const has = edit.days.includes(d)
    if (has && edit.days.length === 1) return // keep at least 1 day selected
    edit.days = has ? edit.days.filter(x => x !== d) : [...edit.days, d].sort((a, b) => a - b)
  }

  async function addStep(kind: string, from: HTMLElement) {
    if (!edit) return
    const e = edit
    if (kind === 'launch') await ensureApps()
    if (kind === 'close_app') ensurePrograms()
    if (edit !== e) return
    const step: Step = { kind }
    if (kind === 'launch') {
      const first = apps[0]
      if (first) { step.id = first.id; step.label = first.name }
    } else if (kind === 'close_app') {
      step.name = 'Discord'; step.label = 'Discord'
    } else if (kind === 'open_url') {
      step.url = 'https://'
    } else if (kind === 'volume') {
      step.level = 50; step.muted = false
    } else if (kind === 'media') {
      step.action = 'toggle'
    } else if (kind === 'mode') {
      step.mode = 'paused'
    } else if (kind === 'away') {
      step.active = true; step.closeApps = false
    } else if (kind === 'cleanup') {
      const first = targets[0]
      if (first) { step.id = first.id; step.scope = first.scope; step.label = first.title }
    } else if (kind === 'action') {
      const first = actions[0]
      if (first) { step.id = first.id; step.label = first.name }
    } else if (kind === 'wait') {
      step.seconds = 10
    } else if (kind === 'power') {
      step.action = 'lock'
    }
    // the step comes in above the list it was chosen from: what is under the finger stays there
    const at = from.getBoundingClientRect().top
    e.steps.push(step)
    await tick()
    wizard?.parentElement?.scrollBy({ top: from.getBoundingClientRect().top - at, behavior: 'instant' })
  }

  function pick(s: Step, value: string) {
    if (s.kind === 'action') { const a = actions.find(x => String(x.id) === value); if (a) Object.assign(s, { id: a.id, label: a.name }) }
    if (s.kind === 'cleanup') { const tg = targets.find(x => x.scope + ':' + x.id === value); if (tg) Object.assign(s, { id: tg.id, scope: tg.scope, label: tg.title }) }
  }

  function move(i: number, d: number) {
    if (!edit) return
    const j = i + d
    if (j < 0 || j >= edit.steps.length) return
    ;[edit.steps[i], edit.steps[j]] = [edit.steps[j], edit.steps[i]]
  }

  function onDrop(targetIdx: number) {
    if (!edit || dragIndex === null || dragIndex === targetIdx) { dragIndex = null; return }
    const [item] = edit.steps.splice(dragIndex, 1)
    edit.steps.splice(targetIdx, 0, item)
    dragIndex = null
  }

  const within = (n: number | null, min: number, max: number) => n != null && n >= min && n <= max // the PC's own limits
  const canProceedWhen = $derived(
    !edit ? false
      : edit.when === 'app_start' || edit.when === 'app_exit' ? edit.appProc.trim().length > 0
      : edit.when === 'temp' ? within(edit.degrees, 20, 120) && within(edit.hold, 10, 3600)
      : edit.when === 'idle' ? within(edit.idleMin, 1, 1440)
      : edit.when === 'daily' || edit.when === 'weekly' ? !!edit.time
      : true
  )
  const noSite = (s: Step) => s.kind === 'open_url' && !/^(https?:\/\/)?[^\s/:]+/i.test((s.url ?? '').trim().replace(/^https?:\/*$/i, ''))
  const noApp = (s: Step) => s.kind === 'close_app' && !s.name?.trim()
  /** Why it cannot be saved yet. */
  const missing = $derived(
    !edit ? ''
      : !canProceedWhen ? t('Under “When”, something is missing.')
      : !edit.steps.length ? t('Add at least one step.')
      : edit.steps.some(noSite) ? t('A step opens a website: write its address.')
      : edit.steps.some(noApp) ? t('A step closes an app: choose which one.')
      : !edit.name.trim() ? t('Write a name to save it.') : ''
  )

  async function save(e: SubmitEvent) {
    e.preventDefault()
    if (!edit || saving || edit.step !== 4) return // Enter in a field of an earlier step
    if (missing) return
    // Normalize URL steps if user omitted https://
    for (const s of edit.steps) {
      if (s.kind === 'open_url' && s.url && !/^https?:\/\//i.test(s.url.trim())) s.url = 'https://' + s.url.trim()
      if (s.kind === 'close_app' && s.name) s.label = appName(s.name)
      if (s.kind === 'volume' && !s.muted) s.level ??= 50 // what the slider shows
    }
    const trigger = buildTrigger(edit)
    const body = {
      name: edit.name.trim() || t('My routine'),
      trigger,
      steps: edit.steps,
      enabled: edit.enabled,
      icon: edit.icon,
      description: humanSentence(edit),
    }
    const mine = edit // the PC can be slow: by then this one may have been left, and another one opened
    saving = true
    try {
      const r = await attempt(
        () => (mine.id ? call('PUT', `/api/routines/${mine.id}`, body) : post('/api/routines', body)),
        t('Routine saved'),
      )
      if (r !== undefined) { if (edit === mine) edit = null; load() }
    } finally {
      saving = false
    }
  }

  const options = (r: Routine) => [
    { label: t('Run'), icon: 'play', disabled: !!r.runningJobId, run: () => run(r) },
    { label: t('Edit'), icon: 'edit', run: () => openEdit(r) },
    { label: t('Duplicate'), icon: 'copy', run: () => openEdit(r, true) },
    null,
    { label: t('Delete'), icon: 'trash', danger: true, run: () => remove(r) },
  ]
  async function toggleEnabled(r: Routine, enabled: boolean) {
    const prev = r.enabled ?? true
    r.enabled = enabled
    const res = await attempt(() => post(`/api/routines/${r.id}/toggle`, { enabled }))
    if (res === undefined) r.enabled = prev
    else load()
  }

  async function remove(r: Routine) {
    if (!(await confirm(t('Delete "{name}"?', { name: r.name }), t("The routine is only removed from the list."), t('Delete'), true))) return
    if (await attempt(() => del('/api/routines/' + r.id)) !== undefined) load()
  }

  async function run(r: Routine) {
    if (r.runningJobId) return
    if (!(await confirmRun(r))) return
    const res = await attempt(() => post<{ id: number }>(`/api/routines/${r.id}/run`))
    if (res?.id) {
      navigator.vibrate?.(10)
      // a short routine can be over before this answer arrives
      if (liveRun?.jobId !== res.id) liveRun = {
        routineId: r.id,
        jobId: res.id,
        name: r.name,
        status: 'running',
        currentStep: 0,
        steps: r.steps.map((s, idx) => ({ index: idx, kind: s.kind, label: stepSummary(s), status: idx === 0 ? 'running' : 'pending' })),
      }
      load()
    }
  }

  async function stopLiveRun() {
    if (!liveRun) return
    await attempt(() => stopJob({ id: liveRun!.jobId, scope: 'system', kind: 'routine', title: liveRun!.name, started: Date.now(), status: 'running', exitCode: null }))
  }

  // only what the line under the name does not say
  const badgeInfo = (r: Routine) => r.runningJobId ? { label: t('Running'), cls: 'warn' } : r.enabled === false && r.trigger !== 'manual' ? { label: t('Paused'), cls: '' } : null

  /** "tonight", "tomorrow", "Saturday 3 January": the hour is in the line above. */
  function nextText(iso: string) {
    const d = new Date(iso), days = Math.round((new Date(d).setHours(0, 0, 0, 0) - new Date().setHours(0, 0, 0, 0)) / 864e5)
    return days === 0 ? (d.getHours() >= 18 ? t('tonight') : t('today')) : days === 1 ? t('tomorrow') : d.toLocaleDateString(locale, days < 7 ? { weekday: 'long' } : { weekday: 'long', day: 'numeric', month: 'long' })
  }
  const upper = (s: string) => s[0].toUpperCase() + s.slice(1)
  const stepsCount = (n: number) => (n === 1 ? t('1 step') : t('{n} steps', { n }))
  const stepGroups = $derived([...new Set(stepCatalog.map(s => s.group))])
</script>

{#if liveRun}
  <div class="card live-run" role="status" aria-live="polite">
    <div class="lr-head">
      <div class="grow">
        <div class="lr-title">
          <b>{liveRun.name}</b>
          <span class="badge {liveRun.status === 'done' ? 'ok' : liveRun.status === 'failed' ? 'bad' : liveRun.status === 'running' ? 'warn' : ''}">
            {liveRun.status === 'running' ? t('In progress') : liveRun.status === 'done' ? t('Completed') : liveRun.status === 'failed' ? t('Failed') : t('Interrupted')}
          </span>
        </div>
        <div class="small faint">
          {t('{done} of {total} steps completed', { done: liveRun.steps.filter(s => s.status === 'done').length, total: liveRun.steps.length })}
        </div>
      </div>
      {#if liveRun.status === 'running'}
        <button type="button" class="danger" onclick={stopLiveRun}><Icon name="stop" size={16} />{t('Stop')}</button>
      {:else}
        <button type="button" class="plain" onclick={() => watch('system', liveRun!.jobId, t('Routine: {name}', { name: liveRun!.name }))}>{t('Log')}</button>
        <button type="button" class="icon" aria-label={t('Close')} onclick={() => (liveRun = null)}><Icon name="close" size={18} /></button>
      {/if}
    </div>
    <ol class="lr-steps">
      {#each liveRun.steps as st (st.index)}
        <li class="lr-step {st.status}">
          <span class="st-dot" aria-hidden="true">
            {#if st.status === 'done'}<Icon name="check" size={13} stroke={2.6} />
            {:else if st.status === 'failed'}<Icon name="close" size={13} stroke={2.6} />
            {:else if st.status === 'running'}<span class="pulse"></span>
            {:else}<span class="num">{st.index + 1}</span>{/if}
          </span>
          <div class="grow">
            <div class="st-lbl">{upper(stepName(st.label) || st.kind)}</div>
            {#if st.error}<div class="small bad-txt">{told(st.error)}</div>{/if}
          </div>
        </li>
      {/each}
    </ol>
  </div>
{/if}

<div class="group">
  {#if failed}
    <Failed text={failed} onretry={load} />
  {/if}
  {#each list as r (r.id)}
    {@const badge = badgeInfo(r)}
    <div class="row r-row" class:disabled={r.enabled === false && r.trigger !== 'manual'} use:hold={at => openMenu(at, options(r), r.name)}
      use:swipe={() => [{ label: t('Edit'), icon: 'edit', color: 'var(--accent)', run: () => openEdit(r) }, { label: t('Delete'), icon: 'trash', color: 'var(--bad)', run: () => remove(r) }]}>
      <button type="button" class="run" disabled={!!r.runningJobId} aria-label={t('Run {name}', { name: r.name })} onclick={() => run(r)}>
        <Icon name={r.runningJobId ? 'clock' : (r.icon || 'play')} size={17} stroke={2} />
      </button>
      <button type="button" class="grow text" onclick={() => openEdit(r)}>
        <div class="r-title">
          <span class="r-name">{r.name}</span>
          {#if badge}<span class="badge {badge.cls}">{badge.label}</span>{/if}
        </div>
        <div class="muted small">{describeTrigger(r.trigger)}</div>
        <div class="faint small">{r.next && r.enabled !== false ? t('Next: {when}', { when: nextText(r.next) }) + ' · ' : ''}{stepsCount(r.steps.length)}</div>
        {#if r.lastRun}
          <div class="small r-last" class:bad-txt={r.lastStatus === 'failed'} class:faint={r.lastStatus !== 'failed'}>
            {t('Last run {when}', { when: fmt.ago(r.lastRun) })}{#if r.lastStatus === 'failed' && r.lastError}{' · ' + t(r.lastError)}{:else if r.lastStatus === 'done'}{' · ' + t('Completed')}{/if}
          </div>
        {/if}
      </button>
      {#if r.trigger !== 'manual'}
        <input type="checkbox" role="switch" checked={r.enabled !== false} aria-label={t('Enable {name}', { name: r.name })}
          onchange={e => toggleEnabled(r, e.currentTarget.checked)} />
      {/if}
      <button type="button" class="icon" aria-label={t('More options for {name}', { name: r.name })} aria-haspopup="menu" onclick={e => openMenu(e, options(r), r.name)}><Icon name="more" size={20} /></button>
    </div>
  {:else}
    {#if !asked && !failed}<div class="row wait" aria-busy="true" aria-label={t('Loading…')}></div>
    {:else if !edit && !failed}
      <div class="row muted">{t('Automate your PC in seconds: choose a ready-made template or build your own routine.')}</div>
    {/if}
  {/each}
  {#if !edit}
    <button type="button" class="row add-row" onclick={openNew}>
      <span class="ib plus" style="--ib: var(--accent)"><Icon name="plus" size={18} stroke={2.4} /></span>
      <span class="grow">{t('New routine')}</span>
      <span class="faint chev"><Icon name="chevron" size={16} /></span>
    </button>
  {/if}
</div>

{#if edit}
  <Panel title={edit.id ? t('Edit routine') : t('New routine')} tall done={t('Cancel')} onClose={leaveEdit}>
  <form class="wizard" onsubmit={save} bind:this={wizard}>
    <div class="seg wiz-tabs" use:seg role="tablist" aria-label={t('Creation steps')}>
      {#each [t('Goal'), t('When'), t('Steps'), t('Summary')] as label, i}
        {#if i || !edit.id}<button type="button" role="tab" aria-selected={edit.step === i + 1} onclick={() => (edit!.step = (i + 1) as 1)}>{label}</button>{/if}
      {/each}
    </div>

    {#if edit.step === 1}
      <div class="wiz-body">
        <p class="muted small">{t('What would you like to achieve? Pick a ready-made template to customize, or start from scratch.')}</p>
        <div class="tpl-grid">
          {#each templates as tpl (tpl.id)}
            <button type="button" class="tpl-card" onclick={() => applyTemplate(tpl)}>
              <span class="ib" style="--ib: {tpl.tint}"><Icon name={tpl.icon} size={17} stroke={2} /></span>
              <span class="tpl-name">{tpl.name}</span>
              <span class="tpl-sub faint">{tpl.subtitle}</span>
            </button>
          {/each}
          <button type="button" class="tpl-card scratch" onclick={startScratch}>
            <span class="ib" style="--ib: var(--accent)"><Icon name="bolt" size={17} stroke={2} /></span>
            <span class="tpl-name">{t('Create your own automation')}</span>
            <span class="tpl-sub faint">{t('Start empty and choose when it starts and its steps')}</span>
          </button>
        </div>
      </div>

    {:else if edit.step === 2}
      <div class="wiz-body">
        <p class="muted small">{t('When should this routine run?')}</p>
        <div class="trig-grid">
          {#each [
            ['manual', 'play', t('When I tap a button'), t('Run manually whenever you want')],
            ['daily', 'clock', t('Every day at a time'), t('Runs once a day at your chosen time')],
            ['weekly', 'clock', t('Specific days of the week'), t('Pick weekdays, weekends or individual days')],
            ['boot', 'power', t('At PC startup'), t('Runs automatically once after Windows boots')],
            ['app_start', 'apps', t('When an app opens'), t('Triggers when a specific app starts')],
            ['app_exit', 'close', t('When an app closes'), t('Triggers when a specific app exits')],
            ['temp', 'bolt', t('When it gets hot'), t('Triggers when the CPU or GPU reaches a temperature')],
            ['idle', 'moon', t('When the PC is not in use'), t('Triggers after some time without mouse or keyboard')],
          ] as [id, ic, title, sub]}
            <button type="button" class="trig-card" class:active={edit.when === id} aria-pressed={edit.when === id} onclick={() => { edit!.when = id as TriggerMode; if (id.startsWith('app_')) ensurePrograms() }}>
              <span class="tc-ic"><Icon name={ic} size={18} stroke={2} /></span>
              <span class="tc-t">{title}</span>
              <span class="tc-s faint">{sub}</span>
            </button>
            {#if edit.when === id}{@render details()}{/if}
          {/each}
        </div>
        {#snippet details()}
        {#if !edit}<!-- closing -->
        {:else if edit.when === 'daily' || edit.when === 'weekly'}
          <div class="sub-panel">
            {#if edit.when === 'weekly'}
              <div class="day-bar">
                <div class="day-presets">
                  <button type="button" class="chip" onclick={() => (edit!.days = [1, 2, 3, 4, 5])}>{t('Weekdays')}</button>
                  <button type="button" class="chip" onclick={() => (edit!.days = [0, 6])}>{t('Weekends')}</button>
                  <button type="button" class="chip" onclick={() => (edit!.days = [0, 1, 2, 3, 4, 5, 6])}>{t('Every day')}</button>
                </div>
                <div class="day-pills" role="group" aria-label={t('Days of the week')}>
                  {#each week as idx}
                    <button type="button" class="day-pill" aria-pressed={edit.days.includes(idx)} onclick={() => toggleDay(idx)}>{dayShort[idx]}</button>
                  {/each}
                </div>
              </div>
            {/if}
            <div class="time-row">
              <label for="r-time">{t('Time')}</label>
              <input id="r-time" type="time" bind:value={edit.time} required />
            </div>
          </div>
        {:else if edit.when === 'app_start' || edit.when === 'app_exit'}
          <div class="sub-panel">
            <span class="lbl">{t('Which app')}</span>
            <AppPick apps={programs} byProcess value={edit.appProc} label={t('Which app')} onpick={v => (edit!.appProc = v)} />
          </div>
        {:else if edit.when === 'temp'}
          <div class="sub-panel">
            <div class="chips" role="group" aria-label={t('Sensor')}>
              {#each ['cpu', 'gpu'] as s}
                <button type="button" class="chip" aria-pressed={edit.sensor === s} onclick={() => (edit!.sensor = s)}>{s.toUpperCase()}</button>
              {/each}
            </div>
            <div class="time-row">
              <label for="r-deg">{t('Temperature (°C)')}</label>
              <input id="r-deg" type="number" min="20" max="120" bind:value={edit.degrees} required />
            </div>
            <div class="time-row">
              <label for="r-hold">{t('For at least (seconds)')}</label>
              <input id="r-hold" type="number" min="10" max="3600" bind:value={edit.hold} required />
            </div>
          </div>
        {:else if edit.when === 'idle'}
          <div class="sub-panel">
            <div class="time-row">
              <label for="r-idle">{t('Minutes without mouse or keyboard')}</label>
              <input id="r-idle" type="number" min="1" max="1440" step="any" bind:value={edit.idleMin} required />
            </div>
          </div>
        {/if}
        {/snippet}

        <div class="wiz-nav">
          {#if !edit.id}<button type="button" onclick={() => (edit!.step = 1)}>{t('Back')}</button>{/if}
          <button type="button" class="primary" disabled={!canProceedWhen} onclick={() => (edit!.step = 3)}>{t('Next: Choose the steps')}</button>
        </div>
      </div>

    {:else if edit.step === 3}
      <div class="wiz-body">
        <p class="muted small">{t('Choose what the PC should do, in order. Drag cards or use arrows to reorder.')}</p>

        {#if edit.steps.length}
          <div class="steps-list">
            {#each edit.steps as s, i (s)}
              <!-- svelte-ignore a11y_no_static_element_interactions -->
              <div class="step-card" class:dragging={dragIndex === i} ondragover={e => e.preventDefault()} ondrop={() => onDrop(i)}>
                <div class="sc-top">
                  <span class="n num">{i + 1}</span>
                  <!-- only the name drags the card: from the fields it would take the slider's knob, the text being selected, a held button -->
                  <strong class="grow sc-kind" draggable="true" ondragend={() => (dragIndex = null)}
                    ondragstart={e => { dragIndex = i; e.dataTransfer?.setDragImage(e.currentTarget.closest('.step-card')!, 40, 20) }}>{stepCatalog.find(x => x.kind === s.kind)?.label ?? s.kind}</strong>
                  <button type="button" class="icon" aria-label={t('Move up')} disabled={i === 0} onclick={() => move(i, -1)}><Icon name="up" size={15} /></button>
                  <button type="button" class="icon" aria-label={t('Move down')} disabled={i === edit.steps.length - 1} onclick={() => move(i, 1)}><Icon name="down" size={15} /></button>
                  <button type="button" class="icon" aria-label={t('Remove step')} onclick={() => edit!.steps.splice(i, 1)}><Icon name="close" size={15} /></button>
                </div>

                <div class="sc-body">
                  {#if s.kind === 'launch'}
                    <AppPick {apps} value={String(s.id ?? '')} label={t('App')} onpick={(id, name) => Object.assign(s, { id, label: name })} />
                  {:else if s.kind === 'close_app'}
                    <AppPick apps={programs} byProcess value={s.name ?? ''} label={t('App to close')} onpick={(v, name) => Object.assign(s, { name: v, label: name || v })} />
                  {:else if s.kind === 'open_url'}
                    <input type="url" bind:value={s.url} placeholder="https://example.com" aria-label={t('Website address')} aria-invalid={noSite(s)} />
                    {#if noSite(s)}<p class="small bad-txt" role="alert">{t('Write the address.')}</p>{/if}
                  {:else if s.kind === 'volume'}
                    <div class="vol-ctrl">
                      <label class="inline-chk"><input type="checkbox" role="switch" bind:checked={s.muted} /> {t('Mute audio')}</label>
                      {#if !s.muted}
                        <div class="slider-row">
                          <Icon name="volume" size={16} />
                          <input type="range" min="0" max="100" value={s.level ?? 50} use:fill={s.level} oninput={e => (s.level = Number(e.currentTarget.value))} aria-label={t('Volume level')} />
                          <span class="num small">{s.level ?? 50}%</span>
                        </div>
                      {/if}
                    </div>
                  {:else if s.kind === 'media'}
                    <div class="chips">
                      {#each mediaActs as [v, l]}
                        <button type="button" class="chip" aria-pressed={s.action === v} onclick={() => (s.action = v)}>{l}</button>
                      {/each}
                    </div>
                  {:else if s.kind === 'mode'}
                    <div class="chips">
                      <button type="button" class="chip" aria-pressed={s.mode === 'paused'} onclick={() => (s.mode = 'paused')}>{t('Pause monitoring')}</button>
                      <button type="button" class="chip" aria-pressed={s.mode === 'active'} onclick={() => (s.mode = 'active')}>{t('Resume monitoring')}</button>
                    </div>
                  {:else if s.kind === 'away'}
                    <div class="chips">
                      <button type="button" class="chip" aria-pressed={s.active === true} onclick={() => (s.active = true)}>{t('Turn on Away mode')}</button>
                      <button type="button" class="chip" aria-pressed={s.active === false} onclick={() => (s.active = false)}>{t('Turn off Away mode')}</button>
                    </div>
                  {:else if s.kind === 'cleanup'}
                    <select class="field" aria-label={t('Cleanup')} value={(s.scope ?? '') + ':' + (s.id ?? '')} onchange={e => pick(s, e.currentTarget.value)}>
                      {#each targets as tg (tg.scope + tg.id)}<option value={tg.scope + ':' + tg.id}>{t(tg.title)}</option>{/each}
                    </select>
                  {:else if s.kind === 'action'}
                    <select class="field" aria-label={t('Action')} value={String(s.id ?? '')} onchange={e => pick(s, e.currentTarget.value)}>
                      {#each actions as a (a.id)}<option value={String(a.id)}>{a.name}</option>{/each}
                    </select>
                  {:else if s.kind === 'power'}
                    <select class="field" aria-label={t('Power')} bind:value={s.action}>
                      {#each powers as [v, l]}<option value={v}>{l}</option>{/each}
                    </select>
                  {:else if s.kind === 'wait'}
                    <div class="wait-ctrl">
                      <div class="chips">
                        {#each [5, 15, 30, 60, 300] as sec}
                          <button type="button" class="chip" aria-pressed={s.seconds === sec} onclick={() => (s.seconds = sec)}>{sec >= 60 ? `${sec / 60} min` : `${sec} s`}</button>
                        {/each}
                      </div>
                      <label class="inline">{t('Pause for')} <input type="number" min="1" max="3600" bind:value={s.seconds} /> {t('seconds')}</label>
                    </div>
                  {:else}
                    <span class="muted small">{stepSummary(s)}</span>
                  {/if}
                  <label class="stop-err small faint"><input type="checkbox" role="switch" bind:checked={s.stopOnError} /> {t('Stop routine if this step fails')}</label>
                </div>
              </div>
            {/each}
          </div>
        {:else}
          <div class="empty-steps faint small">{t('No steps yet. Tap one below to add it to the routine.')}</div>
        {/if}

        <div class="picker">
          <div class="small muted picker-title">{t('Add a step')}</div>
          {#each stepGroups as grp}
            <div class="grp-lbl faint">{grp}</div>
            <div class="picker-grid">
              {#each stepCatalog.filter(x => x.group === grp) as def (def.kind)}
                <button type="button" class="pick-btn" disabled={def.disabled?.()} onclick={e => addStep(def.kind, e.currentTarget)}>
                  <Icon name={def.icon} size={15} stroke={2} />
                  <span>{def.label}</span>
                </button>
              {/each}
            </div>
          {/each}
        </div>

        <div class="wiz-nav">
          <button type="button" onclick={() => (edit!.step = 2)}>{t('Back')}</button>
          <button type="button" class="primary" disabled={!edit.steps.length || edit.steps.some(s => noSite(s) || noApp(s))} onclick={() => (edit!.step = 4)}>{t('Next: Review & save')}</button>
        </div>
      </div>

    {:else}
      <div class="wiz-body">
        <div class="summary-banner">
          <span class="ib" style="--ib: var(--accent)"><Icon name={edit.icon} size={18} stroke={2} /></span>
          <p class="sum-text">{humanSentence(edit)}</p>
        </div>

        <div class="field">
          <label for="r-name">{t('Routine name')}</label>
          <input id="r-name" bind:value={edit.name} required placeholder={t('For example: {name}', { name: t('Good night') })} aria-describedby="r-missing" />
          {#if missing}<p id="r-missing" class="small muted">{missing}</p>{/if}
        </div>

        <div class="field">
          <span class="lbl">{t('Icon')}</span>
          <div class="icon-grid">
            {#each iconChoices as ic (ic)}
              <button type="button" class="ic-pick" class:active={edit.icon === ic} aria-label={iconName(ic)} aria-pressed={edit.icon === ic} onclick={() => (edit!.icon = ic)}>
                <Icon name={ic} size={17} stroke={2} />
              </button>
            {/each}
          </div>
        </div>

        {#if edit.when !== 'manual'}
          <label class="toggle-line">
            <span>{t('Active (runs automatically)')}</span>
            <input type="checkbox" role="switch" bind:checked={edit.enabled} />
          </label>
        {/if}

        <div class="review-steps">
          <div class="rev-head">
            <span class="lbl">{t('Steps ({n})', { n: edit.steps.length })}</span>
            <button type="button" class="plain small" onclick={() => (edit!.step = 3)}>{t('Edit steps')}</button>
          </div>
          {#each edit.steps as s, i (i)}
            <div class="rev-row">
              <span class="n num">{i + 1}</span>
              <span class="grow">{stepSummary(s)}</span>
              <button type="button" class="icon" aria-label={t('Move up')} disabled={i === 0} onclick={() => move(i, -1)}><Icon name="up" size={14} /></button>
              <button type="button" class="icon" aria-label={t('Move down')} disabled={i === edit.steps.length - 1} onclick={() => move(i, 1)}><Icon name="down" size={14} /></button>
              <button type="button" class="icon" aria-label={t('Remove step')} onclick={() => edit!.steps.splice(i, 1)}><Icon name="close" size={14} /></button>
            </div>
          {/each}
        </div>

        <p class="faint small">{t("Steps run one after another: each waits for the previous one to finish. If the PC is off at the scheduled time, the routine skips that run.")}</p>

        <div class="wiz-nav">
          <button type="button" onclick={() => (edit!.step = 3)}>{t('Back')}</button>
          <button class="primary" disabled={saving || !!missing}>{saving ? t('Saving…') : t('Save routine')}</button>
        </div>
      </div>
    {/if}
  </form>
  </Panel>
{/if}

<style>
  /* Live stepper */
  .live-run { display: grid; gap: 12px; margin-bottom: 12px; border: 1px solid color-mix(in srgb, var(--accent) 35%, var(--sep)); }
  .lr-head { display: flex; align-items: center; gap: 10px; }
  .lr-head .grow { flex: 1; min-width: 0; }
  .lr-title { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .lr-steps { list-style: none; margin: 0; padding: 0; display: grid; gap: 8px; }
  .lr-step { display: flex; align-items: flex-start; gap: 10px; font-size: 14px; }
  .st-dot {
    width: 24px; height: 24px; border-radius: 50%; display: grid; place-items: center; flex-shrink: 0;
    font-size: 11px; background: var(--surface-2); color: var(--text-2);
  }
  .lr-step.done .st-dot { background: var(--ok); color: #fff; }
  .lr-step.failed .st-dot { background: var(--bad); color: #fff; }
  .lr-step.running .st-dot { background: color-mix(in srgb, var(--accent) 22%, transparent); color: var(--accent); }
  .lr-step.skipped { opacity: 0.58; }
  .pulse { width: 10px; height: 10px; border-radius: 50%; background: var(--accent); animation: rpulse 1.1s ease-in-out infinite; }
  @keyframes rpulse { 0%, 100% { transform: scale(0.75); opacity: 0.55; } 50% { transform: scale(1.15); opacity: 1; } }
  .st-lbl { line-height: 24px; }
  .bad-txt { color: var(--bad); }

  /* Routine list */
  .r-row { gap: 10px; }
  .r-row.disabled { opacity: 0.62; }
  .r-row .text { display: block; text-align: left; min-width: 0; background: none; padding: 0; color: inherit; font-weight: 400; box-shadow: none; }
  .r-title { display: flex; align-items: center; gap: 7px; min-width: 0; }
  .r-name { font-weight: 540; min-width: 0; overflow-wrap: anywhere; }
  .r-last { margin-top: 2px; overflow-wrap: anywhere; }
  .run { width: 40px; height: 40px; min-height: 0; border-radius: 13px; padding: 0; color: #fff; flex-shrink: 0; background: var(--gloss-lit), var(--accent); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.3); }
  .line { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .add-row { width: 100%; text-align: left; gap: 10px; }
  @media (max-width: 380px) { .r-row, .add-row { gap: 6px; padding-left: 10px; } .r-row { padding-right: 4px; } }
  .plus { width: 40px; height: 40px; border-radius: 13px; }
  .wait { min-height: 220px; }

  /* Wizard */
  .wizard { overflow-anchor: none; display: grid; grid-template-columns: minmax(0, 1fr); gap: 18px; min-width: 0; }
  .wiz-tabs { position: sticky; top: 0; z-index: 2; display: flex; background: linear-gradient(var(--surface-2), var(--surface-2)), var(--surface-solid); box-shadow: 0 0 0 6px var(--surface-solid), 0 14px 14px -4px var(--surface-solid); }
  .wiz-tabs button { flex: 1 0 auto; padding: 4px 10px; }
  .wiz-body { display: grid; grid-template-columns: minmax(0, 1fr); gap: 14px; }
  .wiz-body > p { margin: 0; }
  .wiz-nav { display: grid; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); gap: 10px; padding-top: 6px; }
  .wiz-nav button { min-height: 48px; }

  /* Step 1 Templates */
  .tpl-grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(195px, 1fr)); gap: 10px; }
  .tpl-card {
    display: grid; grid-template-columns: minmax(0, 1fr); gap: 6px; text-align: left; align-content: start; padding: 13px; border-radius: var(--radius-l);
    background: var(--surface-2); color: var(--text); font-weight: 400;
  }
  .tpl-card:hover { background: var(--surface-hover); }
  .tpl-card.scratch { background: color-mix(in srgb, var(--accent) 15%, transparent); }
  .tpl-name { font-weight: 600; font-size: 14.5px; }
  .tpl-sub { font-size: 12.5px; line-height: 1.35; }

  /* Step 2 Triggers */
  .trig-grid { grid-auto-flow: dense; display: grid; grid-template-columns: repeat(auto-fill, minmax(185px, 1fr)); gap: 8px; }
  .trig-card {
    display: grid; grid-template-columns: minmax(0, 1fr); gap: 3px; text-align: left; align-content: start; padding: 14px 16px; border-radius: var(--radius-l);
    background: var(--surface-2); color: var(--text); font-weight: 400;
  }
  .trig-card.active {
    background: color-mix(in srgb, var(--accent) 15%, var(--surface));
    box-shadow: inset 0 0 0 1.5px var(--accent);
  }
  .tc-ic { color: var(--accent-text); display: flex; margin-bottom: 2px; }
  .tc-t { font-size: 14px; font-weight: 580; }
  .tc-s { font-size: 12px; line-height: 1.3; }
  .sub-panel { grid-column: 1 / -1; display: grid; gap: 12px; padding: 16px; border-radius: var(--radius-l); background: var(--surface-2); }
  .day-bar { display: grid; gap: 8px; }
  .day-presets, .chips { display: flex; gap: 6px; flex-wrap: wrap; }
  .day-pills { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 6px; }
  .day-pill {
    padding: 8px 2px; min-height: max(36px, var(--tap)); border-radius: var(--pill); font-size: 13px; font-weight: 560;
    background: var(--surface); color: var(--text-2);
  }
  .day-pill[aria-pressed='true'] { background: var(--accent); color: #fff; box-shadow: none; }
  .chip {
    padding: 5px 11px; min-height: max(30px, var(--tap)); border-radius: 999px; font-size: 12.5px; font-weight: 520;
    background: var(--surface); color: var(--text-2);
  }
  .chip[aria-pressed='true'] { background: var(--accent); color: #fff; box-shadow: none; }
  .time-row { display: flex; align-items: center; gap: 12px; flex-wrap: wrap; }
  .time-row label { margin: 0; }
  .time-row input { width: 140px; font-size: 16px; }

  /* Step 3 Actions */
  .steps-list { display: grid; gap: 8px; }
  .step-card {
    display: grid; gap: 8px; padding: 12px 14px; border-radius: var(--radius-l);
    background: var(--surface-2);
  }
  .step-card.dragging { opacity: 0.45; }
  .sc-top { display: flex; align-items: center; gap: 2px; }
  .sc-top .grow, .rev-row .grow { flex: 1; min-width: 0; margin-left: 6px; }
  .sc-kind { font-size: 14px; cursor: grab; }
  .sc-body { display: grid; gap: 8px; padding-left: 30px; }
  .sc-body p { margin: 0 4px; }
  .sc-body :global(:is(select, input[type='url'], input[type='search'], input:not([type]))) { background-color: var(--surface); width: 100%; }
  .sub-panel :global(:is(select, input[type='search'], input:not([type]))) { background-color: var(--surface); }
  input[aria-invalid='true'] { border-color: var(--bad); }
  .vol-ctrl, .wait-ctrl { display: grid; gap: 8px; }
  .inline-chk { display: flex; flex-direction: row-reverse; align-items: center; justify-content: space-between; gap: 8px; margin: 0; font-size: 14px; color: var(--text); }
  .slider-row { display: flex; align-items: center; gap: 10px; }
  .slider-row input { flex: 1; }
  .stop-err { display: flex; flex-direction: row-reverse; align-items: center; justify-content: space-between; gap: 12px; margin: 2px 0 0; }
  .empty-steps { padding: 16px; text-align: center; border-radius: var(--radius-m); background: var(--surface-2); }
  .picker { display: grid; gap: 8px; padding-top: 6px; border-top: 1px solid var(--sep); }
  .picker-title { font-weight: 600; }
  .grp-lbl { font-size: 11.5px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.04em; margin-top: 4px; }
  .picker-grid { display: flex; gap: 6px; flex-wrap: wrap; }
  .pick-btn {
    display: inline-flex; align-items: center; gap: 6px; padding: 7px 12px; min-height: max(34px, var(--tap));
    border-radius: var(--pill); font-size: 14px; font-weight: 520; background: var(--surface-2); color: var(--text);
  }
  .n { width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; font-size: 12px; background: var(--surface-3, var(--surface)); flex-shrink: 0; }
  .inline { display: flex; align-items: center; gap: 6px; margin: 0; font-size: 14px; color: var(--text); }
  .inline input { width: 84px; }

  /* Step 4 Summary */
  .summary-banner {
    display: flex; align-items: flex-start; gap: 12px; padding: 14px; border-radius: var(--radius-l);
    background: color-mix(in srgb, var(--accent) 12%, var(--surface-2));
    box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--accent) 30%, transparent);
  }
  .summary-banner .ib { width: 34px; height: 34px; border-radius: 10px; flex-shrink: 0; }
  .sum-text { margin: 0; font-size: 15px; line-height: 1.45; font-weight: 520; }
  .field { display: grid; gap: 6px; }
  .field p { margin: 0 4px; }
  .field label { font-weight: 560; margin: 0; font-size: 13px; }
  .lbl { font-size: 13px; font-weight: 560; color: var(--text-2); }
  .icon-grid { display: flex; gap: 6px; flex-wrap: wrap; }
  .ic-pick {
    width: max(36px, var(--tap)); height: max(36px, var(--tap)); min-height: 0; padding: 0; border-radius: 14px;
    display: grid; place-items: center; background: var(--surface-2); color: var(--text-2); box-shadow: none;
  }
  .ic-pick.active { background: var(--accent); color: #fff; }
  .toggle-line {
    display: flex; align-items: center; justify-content: space-between; gap: 10px;
    padding: 12px 16px; border-radius: var(--radius-l); background: var(--surface-2); margin: 0; font-size: var(--fs-body); color: var(--text);
  }
  .review-steps { display: grid; grid-template-columns: minmax(0, 1fr); gap: 6px; }
  .rev-head { display: flex; align-items: center; justify-content: space-between; }
  .rev-row {
    display: flex; align-items: center; gap: 8px; padding: 8px 10px; border-radius: var(--radius-m);
    background: var(--surface-2); font-size: 14px;
  }
  .rev-row .grow { overflow-wrap: anywhere; }
  @media (max-width: 380px) { .rev-row { flex-wrap: wrap; justify-content: flex-end; } .rev-row .grow { flex-basis: calc(100% - 60px); } }
  @media (max-width: 520px) {
    .sc-body { padding-left: 0; }
    .tpl-grid, .trig-grid { grid-template-columns: 1fr; }
  }
</style>
