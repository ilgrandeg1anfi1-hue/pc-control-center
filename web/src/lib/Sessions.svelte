<script lang="ts">
  // Who is signed in to this PC, and a way to sign any of them out (password confirmation is asked by the API).
  import { onMount } from 'svelte'
  import { get, post } from './api'
  import { attempt, confirm } from './confirm.svelte'
  import { fmt } from './state.svelte'
  import { t } from './i18n'
  import Failed from './Failed.svelte'

  // signedOut: it has no session, but its Face ID or fingerprint would open a new one, or its shortcut can still send files (share:)
  type Session = { id: string; current: boolean; device: string | null; ip: string; created: number; lastSeen: number; remote: boolean; remembered: boolean; signedOut: boolean }
  let list = $state<Session[] | null>(null)
  let failed = $state(false)
  const load = () => get<Session[]>('/api/auth/sessions').then(l => { list = l.sort((a, b) => Number(b.current) - Number(a.current) || b.lastSeen - a.lastSeen); failed = false }, () => (failed = true))
  onMount(load)

  async function revoke(s: Session) {
    if (!(await confirm(t('Disconnect {device}?', { device: s.device || t('this device') }), s.remote ? t('The remote desktop open on that device will close. To get back in, the password will be needed again.') : t('To get back in, the password will be needed again.'), t('Disconnect'), true))) return
    if (await attempt(() => post('/api/auth/sessions/revoke', { id: s.id }), t('Device disconnected')) !== undefined) load()
  }
  async function revokeOthers() {
    if (!(await confirm(t('Disconnect the other devices?'), t('Only this one stays connected. On the others, the password will be needed again.'), t('Disconnect all'), true))) return
    if (await attempt(() => post('/api/auth/sessions/revoke', { all: true }), t('Other devices disconnected')) !== undefined) load()
  }
</script>

{#if failed}<Failed text="List not available." onretry={load} />
{:else if !list}<div class="skeleton" aria-busy="true" aria-label={t('Loading…')}></div>
{:else}
  <div class="group">
    {#each list as s (s.id)}
      <div class="row">
        <div class="grow">
          <div>{s.device || t('Unknown device')}{#if s.current}<span class="badge ok">{t('This device')}</span>{/if}{#if s.remote}<span class="badge">{t('Remote desktop in use')}</span>{/if}</div>
          <div class="faint small num">{#if s.signedOut}{s.id.startsWith('share:') ? t('Signed out. Its shortcut can still send files to the PC.') : t('Signed out. It can come back with Face ID or a fingerprint.')}{:else}<details><summary>{t('Last active {when}', { when: fmt.ago(s.lastSeen) })}</summary>{t('Address: {ip}', { ip: s.ip })}</details>{#if s.remembered}{t('Stays signed in')}{/if}{/if}</div>
        </div>
        {#if !s.current}<button class="plain danger" aria-label={t('Disconnect {device}', { device: s.device || t('unknown device') })} onclick={() => revoke(s)}>{t('Disconnect')}</button>{/if}
      </div>
    {/each}
    {#if list.some(s => !s.current)}
      <button class="row danger" onclick={revokeOthers}>{t('Disconnect all other devices')}</button>
    {/if}
  </div>
{/if}

<style>
  .skeleton { height: 140px; }
  .group > .row.danger { justify-content: center; color: var(--bad); }
  summary { cursor: pointer; list-style: none; }
  summary::after { content: ' ›'; }
  summary::-webkit-details-marker { display: none; }
  .badge { margin-left: 8px; vertical-align: 1px; }
  .num { overflow-wrap: anywhere; } /* an IPv6 address is one long word */
</style>
