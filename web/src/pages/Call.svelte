<script lang="ts">
  // A call with the PC: the other side large, this one in the corner. The call itself lives in lib/call.svelte.ts.
  import { call, dial, answer, hangUp, mute, camera, onPc } from '../lib/call.svelte'
  import { auth } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { t } from '../lib/i18n'

  const labels = { off: '', calling: t('Calling…'), ringing: t('Incoming call'), connecting: t('Connecting'), live: '' }
  const who = $derived(onPc ? t('Phone') : auth.machine || t('PC'))
  const hasVideo = (s: MediaStream | null) => !!s?.getVideoTracks().length
  // the sound goes through lib/call.svelte.ts, also when this page is closed: the pictures here are always mute
  const show = (el: HTMLVideoElement, s: MediaStream | null) => {
    el.srcObject = s
    return { update(n: MediaStream | null) { if (el.srcObject !== n) el.srcObject = n } }
  }
  let now = $state(Date.now())
  $effect(() => { if (call.state !== 'live') return; now = Date.now(); const i = setInterval(() => (now = Date.now()), 1000); return () => clearInterval(i) })
  const time = $derived.by(() => { const s = Math.max(0, Math.floor((now - call.since) / 1000)); return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` })
</script>

<div class="page">
  <div class="page-head"><h1>{t('Call')}</h1></div>

  {#if call.state === 'off'}
    <section class="card start">
      <span class="ib" style="--ib: var(--ok)"><Icon name="phone" size={26} stroke={2} /></span>
      {#if call.error}<p class="bad-text" role="alert">{call.error}</p>{/if}
      <button class="primary" onclick={dial}><Icon name="phone" size={18} />{onPc ? t('Call the phone') : t('Call the PC')}</button>
      <p class="muted small">{onPc ? t('It rings on the devices where PC Control Center is open.') : t('The PC rings and somebody there answers. Microphone, camera and speaker work both ways.')}</p>
    </section>
  {:else}
    <section class="stage" aria-label={t('Call')}>
      <!-- svelte-ignore a11y_media_has_caption -->
      <video class="remote" class:none={!hasVideo(call.remote)} use:show={call.remote} autoplay playsinline muted></video>
      <div class="who" role="status"><b>{who}</b><span class="num">{call.state === 'live' ? time : labels[call.state]}</span></div>
      {#if hasVideo(call.local) && !call.camOff}<!-- svelte-ignore a11y_media_has_caption --><video class="self" use:show={call.local} autoplay playsinline muted></video>{/if}
      <div class="bar glass-bar" role="toolbar" aria-label={t('Call')}>
        {#if call.state === 'ringing'}
          <button class="round ok" aria-label={t('Answer')} onclick={answer}><Icon name="phone" size={22} /></button>
        {:else}
          <button class="round" aria-label={t('Mute the microphone')} aria-pressed={call.muted} disabled={!call.local?.getAudioTracks().length} onclick={mute}><Icon name="mic" size={22} /></button>
          <button class="round" aria-label={t('Turn off the camera')} aria-pressed={call.camOff} disabled={!hasVideo(call.local)} onclick={camera}><Icon name="camera" size={22} /></button>
        {/if}
        <button class="round bad" aria-label={call.state === 'ringing' ? t('Decline') : t('Hang up')} onclick={() => hangUp()}><Icon name="close" size={22} /></button>
      </div>
    </section>
  {/if}
</div>

<style>
  .start { display: grid; justify-items: center; gap: 16px; padding: 40px 20px; text-align: center; }
  .start .ib { width: 64px; height: 64px; border-radius: 50%; }
  .start p { margin: 0; max-width: 46ch; }
  .stage { position: relative; height: min(74dvh, 760px); min-height: 280px; border-radius: var(--radius-xl); overflow: hidden; background: #000; box-shadow: var(--edge); }
  .remote { width: 100%; height: 100%; object-fit: contain; }
  .remote.none { visibility: hidden; }
  .who { position: absolute; top: 14px; left: 16px; right: 16px; display: grid; color: #fff; text-shadow: 0 1px 6px rgba(0, 0, 0, 0.7); }
  .self { position: absolute; top: 14px; right: 14px; width: clamp(84px, 22%, 200px); border-radius: var(--radius-l); transform: scaleX(-1); box-shadow: 0 4px 18px rgba(0, 0, 0, 0.5); }
  .bar { position: absolute; bottom: 16px; left: 50%; transform: translateX(-50%); display: flex; gap: 14px; padding: 10px 14px; border-radius: var(--pill); }
  .round { width: 54px; height: 54px; padding: 0; border-radius: 50%; display: grid; place-items: center; justify-content: center; }
  .round[aria-pressed='true'] { background: #fff; color: #000; }
  .round.ok { background: var(--ok); color: #000; }
  .round.bad { background: var(--bad); color: #fff; }
</style>
