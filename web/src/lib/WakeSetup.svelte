<script lang="ts">
  // Remote power-on, step by step: what the PC checks by itself, what only the user can do (BIOS, FRITZ!Box, VPN),
  // safe Windows fixes applied only after consent, and two real tests. "Pronta" only after a test really passed.
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import { attempt, confirm } from './confirm.svelte'
  import Icon from './Icon.svelte'

  type Check = { id: string; label: string; state: 'ok' | 'fail' | 'warn' | 'manual' | 'unknown'; detail: string; fix: string | null }
  // sleep: ok = woken by the network card, unknown = Windows did not say, other = something else woke it
  // shutdown: online = back within 30 min (Windows cannot tell what powered it on), late = later than that
  type Test = { started: number; result: 'pending' | 'ok' | 'unknown' | 'other' | 'online' | 'late'; source: string | null; confirmed: boolean }
  type Wake = {
    overall: 'ready' | 'partial' | 'blocked' | 'unverified'
    nic: { name: string; description: string; mac: string; ip: string | null } | null
    checks: Check[]
    tests: { sleep?: Test; shutdown?: Test }
  }
  let w = $state<Wake | null>(null)
  let failed = $state(false)
  const load = () => get<Wake>('/api/power/wake').then(x => { w = x; failed = false }, () => (failed = true))
  onMount(load)

  const overall = {
    ready: ['Pronta', 'ok', 'Requisiti a posto e prova superata.'],
    partial: ['Da completare', 'warn', 'Completa i passaggi segnati qui sotto, poi fai una prova.'],
    blocked: ['Non funzionante', 'bad', 'Un requisito manca: correggilo qui sotto.'],
    unverified: ['Non verificata', '', 'I requisiti sono a posto: fai una prova per esserne certo.'],
  } as const
  const mark = { ok: ['check', 'ok', 'A posto'], fail: ['close', 'bad', 'Manca'], warn: ['info', 'warn', 'Da controllare'], manual: ['edit', 'warn', 'Da fare a mano'], unknown: ['info', '', 'Non rilevabile'] } as const
  const passed = (t?: Test) => !!t && (t.result === 'ok' || t.confirmed)
  const clock = (ms: number) => new Date(ms).toLocaleString('it-IT', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })

  async function fix(c: Check) {
    if (!(await confirm(`${c.label}: correggere?`, `${c.detail} Il valore attuale viene salvato e si può ripristinare. Ti verrà chiesta la password.`, 'Correggi'))) return
    if (await attempt(() => post('/api/power/wake/fix', { id: c.id }), 'Impostazione corretta') !== undefined) load()
  }
  async function manual(c: Check, done: boolean) {
    if (await attempt(() => post('/api/power/wake/manual', { id: c.id, done })) !== undefined) load()
  }
  async function test(kind: 'sleep' | 'shutdown') {
    const ok = kind === 'sleep'
      ? await confirm('Prova dalla sospensione', 'Il PC va in sospensione tra 3 secondi. Poi, dal FRITZ!Box (Rete domestica, Rete, il PC, «Avvia computer»), risveglialo. Quando torna, qui vedrai cosa lo ha risvegliato.', 'Sospendi e prova')
      : await confirm('Prova dallo spegnimento', 'Il PC si spegne tra 5 secondi. Poi accendilo dal FRITZ!Box con «Avvia computer». Quando torna online, qui ti chiederò di confermare.', 'Spegni e prova', true)
    if (ok && await attempt(() => post('/api/power/wake/test', { kind }), kind === 'sleep' ? 'Sospensione tra 3 secondi' : 'Spegnimento tra 5 secondi') !== undefined) load()
  }
  async function confirmTest(kind: 'sleep' | 'shutdown') {
    if (await attempt(() => post('/api/power/wake/confirm', { kind }), 'Prova superata') !== undefined) load()
  }
</script>

{#if failed}
  <div class="group"><div class="row muted small">Stato non disponibile. <button class="plain" onclick={load}>Riprova</button></div></div>
{:else if !w}
  <div class="group"><div class="row muted small">Controllo dei requisiti…</div></div>
{:else}
  {@const [title, tone, hint] = overall[w.overall]}
  <div class="group">
    <div class="row">
      <div class="grow"><div>Stato</div><div class="faint small">{hint}</div></div>
      <span class="badge {tone}">{title}</span>
    </div>
    {#if w.nic}
      <div class="row">
        <div class="grow"><div>{w.nic.description}</div><div class="faint small">{w.nic.name}{w.nic.ip ? `, ${w.nic.ip}` : ''}</div></div>
        <button class="plain mono" aria-label="{w.nic.mac}, copia indirizzo MAC" onclick={() => w?.nic && attempt(() => navigator.clipboard.writeText(w!.nic!.mac), 'Copiato')}>{w.nic.mac}</button>
      </div>
    {/if}
  </div>

  <div class="group checks">
    {#each w.checks as c (c.id)}
      {@const [icon, ctone, ctext] = mark[c.state]}
      <div class="row">
        <span class="state {ctone}" title={ctext}><Icon name={icon} size={14} stroke={2.6} /><span class="sr">{ctext}</span></span>
        <div class="grow">
          <div>{c.label}</div>
          {#if c.detail}<div class="faint small detail">{c.detail}</div>{/if}
        </div>
        {#if c.fix && c.state !== 'ok'}
          <button class="tinted" onclick={() => fix(c)}>Correggi</button>
        {:else if c.state === 'manual'}
          <button class="tinted" onclick={() => manual(c, true)}>Fatto</button>
        {:else if c.state === 'ok' && ['bios', 'router', 'vpn'].includes(c.id)}
          <button class="plain" onclick={() => manual(c, false)}>Annulla</button>
        {/if}
      </div>
    {/each}
  </div>

  <h3 class="section-title">Prove</h3>
  <div class="group">
    {#each [['sleep', 'Prova dalla sospensione', 'Il PC si sospende e tu lo risvegli dal FRITZ!Box: verifica scheda di rete e router.'], ['shutdown', 'Prova dallo spegnimento', 'Il PC si spegne e tu lo accendi dal FRITZ!Box: verifica anche il BIOS.']] as [kind, title, idle]}
      {@const t = w.tests[kind as 'sleep' | 'shutdown']}
      <div class="row">
        <div class="grow">
          <div>{title}{#if passed(t)}<span class="badge ok">Superata</span>{/if}</div>
          <div class="faint small">
            {#if !t}{idle}
            {:else if passed(t)}Superata, prova del {clock(t.started)}{t.source ? `: risvegliato da ${t.source}` : ''}.
            {:else if t.result === 'pending'}Avviata {clock(t.started)}. {kind === 'sleep' ? 'Risveglia' : 'Accendi'} il PC dal FRITZ!Box: l'esito compare quando torna.
            {:else if t.result === 'other'}Non superata: il PC è stato risvegliato da {t.source}, non dalla rete.
            {:else if t.result === 'late'}Non superata: il PC è tornato online più di 30 minuti dopo.
            {:else}Il PC è tornato ({clock(t.started)}), ma Windows non registra cosa lo ha {kind === 'sleep' ? 'risvegliato' : 'acceso'}. L'hai fatto tu dal FRITZ!Box?{/if}
          </div>
        </div>
        {#if t && !passed(t) && (t.result === 'unknown' || t.result === 'online')}
          <button class="primary" onclick={() => confirmTest(kind as 'sleep' | 'shutdown')}>Sì, dal FRITZ!Box</button>
        {:else}
          <button onclick={() => test(kind as 'sleep' | 'shutdown')}>{t ? 'Ripeti' : 'Prova'}</button>
        {/if}
      </div>
    {/each}
  </div>
  <p class="faint small">Da fuori casa: attiva la VPN del FRITZ!Box sul telefono, usa «Avvia computer», poi torna su Tailscale. Se il PC non risponde, il sito mostra i passaggi.</p>
{/if}

<style>
  .checks .row { align-items: flex-start; }
  .checks button { align-self: center; }
  .state { width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; flex-shrink: 0; margin-top: 1px; color: #fff; background: var(--text-3); }
  .state.ok { background: var(--ok); }
  .state.bad { background: var(--bad); }
  .state.warn { background: var(--warn); }
  .badge { margin-left: 8px; vertical-align: 1px; }
  .detail { white-space: pre-line; }
  .sr { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); }
</style>
