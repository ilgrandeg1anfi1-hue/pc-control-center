<script lang="ts">
  // Text, links and files from this device to the PC and back, without opening the remote desktop. What another app shares arrives here too, and
  // waits for a tap: any site could have sent it.
  import { onMount } from 'svelte'
  import { get, post } from '../lib/api'
  import { attempt, confirm, toast } from '../lib/confirm.svelte'
  import Icon from '../lib/Icon.svelte'
  import { t } from '../lib/i18n'
  import { ios } from '../lib/push.svelte'
  import { filesToPc, pick, sending } from '../lib/remote-control/exchange.svelte'
  import { takeShared } from '../lib/shared'
  import { fmt } from '../lib/state.svelte'

  let text = $state('')
  let files = $state.raw<File[]>([])
  let picker: HTMLInputElement
  const linkIn = (s: string) => (/^https?:\/\/\S+$/i.test(s.trim()) ? s.trim() : /https?:\/\/\S+/i.exec(s)?.[0]) ?? ''
  const link = $derived(linkIn(text))

  onMount(async () => {
    if (location.hash === '#failed') {
      toast(t('What was shared did not arrive: try again, or choose the files here'), 'error')
      history.replaceState(history.state, '', location.pathname) // said once, not at every way back here
    }
    const s = await takeShared().catch(() => null)
    if (s) ({ text, files } = s)
  })
  // shared again while the page is open: the browser loads it anew, so there is nothing to listen for

  const LONG = () => toast(t('Long text: only the first 100,000 characters were copied'), 'warn')
  async function copyThere() {
    const r = await attempt(() => post<{ cut: boolean }>('/api/u/clipboard', { text }))
    if (r) r.cut ? LONG() : toast(t('Copied on the PC: paste it there with Ctrl+V'), 'ok')
  }
  const openThere = () => attempt(() => post('/api/u/apps/open-url', { url: link }), t('Opened on the PC'))
  async function send() {
    const done = await attempt(async () => {
      for (const f of files) { // one by one: those already there leave the list, and are not sent twice if one fails
        if (!(await filesToPc([f])).length) return false // stopped
        files = files.filter(x => x !== f)
      }
      return true
    })
    if (done) toast(t('Sent: they are in the Download folder of the PC'), 'ok')
  }

  let fromPc = $state<string | null>(null)
  const linkThere = $derived(linkIn(fromPc ?? ''))
  async function fetchText() {
    const r = await attempt(() => get<{ text: string | null; cut: boolean }>('/api/u/clipboard', {}))
    if (!r) return
    fromPc = r.text ?? ''
    if (r.cut) LONG()
  }
  async function copyHere(s: string) {
    try { await navigator.clipboard.writeText(s); toast(t('Copied to this device'), 'ok') }
    catch { toast(t('The browser does not allow copying: press and hold the text to select it'), 'error') }
  }

  // ---- an iPhone has no place for web apps in its share sheet: a shortcut takes it, with a key good only for this
  let share = $state<{ can: boolean; on: boolean } | null>(null)
  let key = $state('')
  if (ios) onMount(() => { get('/api/auth/share', {}).then(s => (share = s), () => {}) })
  async function makeKey() {
    if (share?.on && !(await confirm(t('Make a new key?'), t('The shortcut you have now stops working until you put the new key in it.'), t('Make a new key')))) return
    const r = await attempt(() => post<{ key: string }>('/api/auth/share/new'))
    if (r) { key = r.key; share = { can: true, on: true } }
  }
  async function removeKey() {
    if (await attempt(() => post('/api/auth/share/off'), t('Removed: the shortcut no longer works')) !== undefined) { key = ''; share = { can: true, on: false } }
  }
  const address = location.origin + '/api/u/files/share'
</script>

<div class="page narrow">
  <div class="page-head"><h1>{t('Share')}</h1></div>

  <h2>{t('To the PC')}</h2>
  <div class="card">
    <textarea rows="3" bind:value={text} placeholder={t('Text or link')} aria-label={t('Text or link')}></textarea>
    <div class="does">
      <button class="primary" disabled={!text.trim()} onclick={copyThere}>{t('Copy on the PC')}</button>
      {#if link}<button class="tinted" onclick={openThere}>{t('Open on the PC')}</button>{/if}
    </div>
    {#if link && link !== text.trim()}<p class="faint small wrap">{link}</p>{/if}
  </div>
  <input type="file" multiple hidden bind:this={picker} onchange={e => { files = [...(e.currentTarget.files ?? [])]; e.currentTarget.value = '' }} />
  <div class="group files">
    {#each files as f}
      <div class="row"><span class="grow ellipsis">{f.name}</span><span class="faint small">{fmt.bytes(f.size)}</span></div>
    {/each}
    {#if sending.stop}
      <div class="row"><progress class="grow" max="1" value={sending.part} aria-label={t('Sending {name}', { name: sending.name })}></progress><button class="plain" onclick={() => sending.stop?.()}>{t('Stop')}</button></div>
    {:else if files.length}
      <div class="row"><button class="primary grow" onclick={send}>{t('Send to the PC')}</button><button class="plain" onclick={() => (files = [])}>{t('Cancel')}</button></div>
    {:else if sending.waiting}
      <div class="row" role="status"><span class="grow">{t('Preparing the files…')}<progress></progress></span><button class="plain" onclick={() => (sending.waiting = false)}>{t('Cancel')}</button></div>
    {:else}
      <button class="row" onclick={() => pick(picker)}><span class="ib" style="--ib: var(--c-files)"><Icon name="upload" size={17} stroke={2} /></span><span class="grow">{t('Choose files')}<br /><span class="faint small">{t('They go to the Download folder of the PC')}</span></span></button>
    {/if}
  </div>

  <h2>{t('From the PC')}</h2>
  <div class="card">
    <button class="tinted" onclick={fetchText}>{t('Get the text copied on the PC')}</button>
    {#if fromPc}
      <pre class="wrap">{fromPc}</pre>
      <div class="does">
        <button class="primary" onclick={() => copyHere(fromPc!)}>{t('Copy to this device')}</button>
        {#if linkThere}<a class="btn" href={linkThere} target="_blank" rel="noopener noreferrer">{t('Open the link')}</a>{/if}
      </div>
    {:else if fromPc === ''}<p class="muted small" role="status">{t('No text is copied on the PC, or it comes from a password manager and stays there.')}</p>{/if}
  </div>

  {#if share?.can}
    <h2>{t('From the other apps of this device')}</h2>
    <div class="card">
      <p class="small">{t('Safari has no place for this app in the share sheet, but a shortcut can take it: you set it up once. It works while Tailscale is connected.')}</p>
      {#if key}
        <ol class="small">
          <li>{t('Copy the address and the key. The key is shown only now.')}
            <div class="does"><button class="tinted" onclick={() => copyHere(address)}>{t('Copy the address')}</button><button class="tinted" onclick={() => copyHere('Bearer ' + key)}>{t('Copy the key')}</button></div>
            <pre class="wrap">{address}{'\n'}Bearer {key}</pre></li>
          <li>{t('In the Shortcuts app make a new shortcut, and in its details turn on “Show in Share Sheet”.')}</li>
          <li>{t('Add the action “Get Contents of URL” and paste the address. Open its options: method POST, a header called Authorization with the key as its value, request body Form.')}</li>
          <li>{t('In the form add a field of type File, called file, and give it the Shortcut Input. For text and links make a second shortcut, with a field of type Text called text.')}</li>
          <li>{t('To read the answer of the PC, add the action “Show Result” at the end.')}</li>
        </ol>
      {/if}
      <div class="does">
        <button class={share.on ? 'tinted' : 'primary'} onclick={makeKey}>{share.on ? t('Make a new key') : t('Set up the shortcut')}</button>
        {#if share.on}<button class="plain danger" onclick={removeKey}>{t('Remove')}</button>{/if}
      </div>
      <p class="faint small">{t('The key works only from this device, and only to send files and text.')}</p>
    </div>
  {/if}
</div>

<style>
  .narrow { max-width: 760px; }
  h2 { margin: 26px 0 8px 4px; font-size: var(--fs-sub); font-weight: 600; color: var(--text-2); }
  .card { display: grid; gap: 12px; }
  .card > button { justify-self: start; }
  textarea { width: 100%; resize: vertical; }
  .files { margin-top: 12px; }
  .does { display: flex; flex-wrap: wrap; gap: 8px; }
  .wrap { overflow-wrap: anywhere; white-space: pre-wrap; }
  p { margin: 0; }
  pre { margin: 0; padding: 12px 14px; max-height: 40vh; overflow: auto; border-radius: var(--radius-l); background: var(--surface-2); font: 13px/1.5 var(--mono); user-select: text; -webkit-user-select: text; }
  ol { margin: 0; padding-left: 20px; display: grid; gap: 10px; }
  li .does { margin: 8px 0; }
</style>
