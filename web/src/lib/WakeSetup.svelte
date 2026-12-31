<script lang="ts">
  // Remote power-on, step by step: what the PC checks by itself, what only the user can do (BIOS, FRITZ!Box, VPN),
  // safe Windows fixes applied only after consent, and two real tests. "Ready" only after a test really passed.
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import { peekCache } from './cache'
  import { attempt, confirm } from './confirm.svelte'
  import Failed from './Failed.svelte'
  import Icon from './Icon.svelte'
  import { t, say, locale, tc } from './i18n'

  type Check = { id: string; label: string; state: 'ok' | 'fail' | 'warn' | 'manual' | 'unknown'; detail: string; parts: string[] | null; fix: string | null; undo: boolean }
  // sleep: ok = woken by the network card, unknown = Windows did not say, other = something else woke it
  // shutdown: online = back within 30 min (Windows cannot tell what powered it on), late = later than that
  type Test = { started: number; result: 'pending' | 'ok' | 'unknown' | 'other' | 'online' | 'late'; source: string | null; confirmed: boolean }
  type Wake = {
    overall: 'ready' | 'partial' | 'blocked' | 'unverified'
    nic: { name: string; description: string; mac: string; ip: string | null; gateway?: string | null; broadcast?: string | null } | null
    checks: Check[]
    tests: { sleep?: Test; shutdown?: Test }
  }
  let w = $state<Wake | null>(peekCache('/api/power/wake') ?? null)
  let failed = $state(false)
  const load = () => get<Wake>('/api/power/wake').then(x => {
    w = x; failed = false
    if (x.nic) {
      try { localStorage.setItem('wake.info', JSON.stringify({ mac: x.nic.mac, gateway: x.nic.gateway ?? null, broadcast: x.nic.broadcast ?? null })) } catch {}
    }
  }, () => (failed = true))
  onMount(load)

  const overall = {
    ready: [tc('wake', 'Ready'), 'ok', t('Requirements met and test passed.')],
    partial: [t('To complete'), 'warn', t('Complete the steps marked below, then run a test.')],
    blocked: [t('Not working'), 'bad', t('A requirement is missing: fix it below.')],
    unverified: [t('Not verified'), '', t('The requirements are met: run a test to be sure.')],
  } as const
  const mark = { ok: ['check', 'ok', t('OK')], fail: ['close', 'bad', t('Missing')], warn: ['info', 'warn', t('To check')], manual: ['edit', 'warn', t('To do by hand')], unknown: ['info', '', t('Cannot be detected')] } as const
  const passed = (x?: Test) => !!x && (x.result === 'ok' || x.confirmed)
  const clock = (ms: number) => new Date(ms).toLocaleString(locale, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })

  async function fix(c: Check) {
    if (!(await confirm(t('{label}: fix?', { label: t(c.label) }), `${say({ message: c.detail, parts: c.parts })} ${t('The current value is saved and can be restored. You will be asked for your password.')}`, t('Fix')))) return
    if (await attempt(() => post('/api/power/wake/fix', { id: c.id }), t('Setting fixed')) !== undefined) load()
  }
  async function undo(c: Check) {
    if (!(await confirm(t('{label}: restore?', { label: t(c.label) }), t('The value from before the fix comes back. You will be asked for your password.'), t('Restore')))) return
    if (await attempt(() => post('/api/power/wake/fix', { id: c.id, undo: true }), t('Setting restored')) !== undefined) load()
  }
  async function manual(c: Check, done: boolean) {
    if (await attempt(() => post('/api/power/wake/manual', { id: c.id, done })) !== undefined) load()
  }
  async function test(kind: 'sleep' | 'shutdown') {
    const ok = kind === 'sleep'
      ? await confirm(t('Test from sleep'), t('The PC goes to sleep in 3 seconds. Then wake it from the FRITZ!Box (Home network, Network, the PC, "Start computer"). When it comes back, you will see here what woke it.'), t('Sleep and test'))
      : await confirm(t('Test from shutdown'), t('The PC shuts down in 5 seconds. Then turn it on from the FRITZ!Box with "Start computer". When it is back online, you will be asked to confirm here.'), t('Shut down and test'), true)
    if (ok && await attempt(() => post('/api/power/wake/test', { kind }), kind === 'sleep' ? t('Sleep in 3 seconds') : t('Shutdown in 5 seconds')) !== undefined) load()
  }
  async function confirmTest(kind: 'sleep' | 'shutdown') {
    if (await attempt(() => post('/api/power/wake/confirm', { kind }), t('Test passed')) !== undefined) load()
  }
</script>

{#if failed}
  <Failed text="Status not available." onretry={load} />
{:else if !w}
  <div class="group"><div class="row muted small">{t('Checking the requirements…')}</div></div>
{:else}
  {@const [title, tone, hint] = overall[w.overall]}
  <div class="group">
    <div class="row">
      <div class="grow"><div>{t('Status')}</div><div class="faint small">{hint}</div></div>
      <span class="badge {tone}">{title}</span>
    </div>
    {#if w.nic}
      <div class="row">
        <div class="grow"><div>{w.nic.description}</div><div class="faint small">{w.nic.name}{w.nic.ip ? `, ${w.nic.ip}` : ''}</div></div>
      </div>
      <div class="row">
        <div class="grow"><div>{t('Card code')}</div><div class="faint small num">{w.nic.mac}</div></div>
        <button class="icon" aria-label={t('{mac}, copy MAC address', { mac: w.nic.mac })} onclick={() => w?.nic && attempt(() => navigator.clipboard.writeText(w!.nic!.mac), t('Copied'))}><Icon name="copy" size={18} /></button>
      </div>
    {/if}
  </div>

  <div class="group checks">
    {#each w.checks as c (c.id)}
      {@const [icon, ctone, ctext] = mark[c.state]}
      <div class="row">
        <span class="state {ctone}" title={ctext}><Icon name={icon} size={14} stroke={2.6} /><span class="sr">{ctext}</span></span>
        <div class="grow">
          <div>{t(c.label)}</div>
          {#if c.detail}<div class="faint small detail">{say({ message: c.detail, parts: c.parts })}</div>{/if}
        </div>
        {#if c.fix && c.state !== 'ok'}
          <button class="tinted" onclick={() => fix(c)}>{t('Fix')}</button>
        {:else if c.undo}
          <button class="plain" onclick={() => undo(c)}>{t('Restore')}</button>
        {:else if c.state === 'manual'}
          <button class="tinted" onclick={() => manual(c, true)}>{t('Done')}</button>
        {:else if c.state === 'ok' && ['bios', 'router', 'vpn'].includes(c.id)}
          <button class="plain" onclick={() => manual(c, false)}>{t('Cancel')}</button>
        {/if}
      </div>
    {/each}
  </div>

  <h3 class="section-title">{t('Tests')}</h3>
  <div class="group tests">
    {#each [['sleep', t('Test from sleep'), t('The PC goes to sleep and you wake it from the FRITZ!Box: checks the network card and the router.')], ['shutdown', t('Test from shutdown'), t('The PC shuts down and you turn it on from the FRITZ!Box: checks the BIOS too.')]] as [kind, title, idle]}
      {@const rec = w.tests[kind as 'sleep' | 'shutdown']}
      <div class="row">
        <div class="grow">
          <div>{title}{#if passed(rec)}<span class="badge ok">{t('Passed')}</span>{/if}</div>
          <div class="faint small">
            {#if !rec}{idle}
            {:else if passed(rec)}{rec.source ? t('Passed, test of {date}: woken by {source}.', { date: clock(rec.started), source: rec.source }) : t('Passed, test of {date}.', { date: clock(rec.started) })}
            {:else if rec.result === 'pending'}{t('Started {date}. {action} the PC from the FRITZ!Box: the result appears when it comes back.', { date: clock(rec.started), action: kind === 'sleep' ? t('Wake') : t('Turn on') })}
            {:else if rec.result === 'other'}{t('Not passed: the PC was woken by {source}, not by the network.', { source: rec.source ?? '' })}
            {:else if rec.result === 'late'}{t('Not passed: the PC came back online more than 30 minutes later.')}
            {:else}{kind === 'sleep' ? t('The PC came back ({date}), but Windows does not record what woke it. Did you do it from the FRITZ!Box?', { date: clock(rec.started) }) : t('The PC came back ({date}), but Windows does not record what turned it on. Did you do it from the FRITZ!Box?', { date: clock(rec.started) })}{/if}
          </div>
        </div>
        {#if rec && !passed(rec) && (rec.result === 'unknown' || rec.result === 'online')}
          <button class="primary" onclick={() => confirmTest(kind as 'sleep' | 'shutdown')}>{t('Yes, from the FRITZ!Box')}</button>
        {:else}
          <button onclick={() => test(kind as 'sleep' | 'shutdown')}>{rec ? t('Repeat') : t('Test')}</button>
        {/if}
      </div>
    {/each}
  </div>
  <p class="faint small">{t('Away from home: turn on the FRITZ!Box VPN on the phone, use "Start computer", then go back to Tailscale. If the PC does not respond, the site shows the steps.')}</p>
{/if}

<style>
  .checks { margin-top: 16px; }
  p { margin: 10px 16px 0; }
  .checks .row { align-items: flex-start; }
  .checks button { align-self: center; }
  .state { width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; flex-shrink: 0; margin-top: 1px; color: #fff; background: var(--text-3); }
  .state.ok { background: var(--ok); }
  .state.bad { background: var(--bad); }
  .state.warn { background: var(--warn); color: var(--bg); }
  @media (max-width: 380px) { :is(.checks, .tests) .row { flex-wrap: wrap; } .checks .grow { flex-basis: calc(100% - 40px); } .tests .grow { flex-basis: 100%; } :is(.checks, .tests) .row > button { width: 100%; } }
  .badge { margin-left: 8px; vertical-align: 1px; }
  .detail { white-space: pre-line; }
  .sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); }
</style>
