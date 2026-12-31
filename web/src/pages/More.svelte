<script lang="ts">
  import { navigate, live } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { openNow } from './Now.svelte'
  import { canFullscreen, screenState, toggleFullscreen } from '../lib/fullscreen.svelte'
  import { t } from '../lib/i18n'
  let { items, onpalette }: { items: { path: string; icon: string; label: string; c: string }[]; onpalette?: () => void } = $props()
  const hint: Record<string, string> = {
    '/now': t('What is on the PC, and its controls'),
    '/call': t('Talk with whoever is at the PC'),
    '/share': t('Text, links and files, both ways'),
    '/devices': t('Microphone, speaker, second screen'),
    '/ai': t('Sessions, projects and terminal'),
    '/tools': t('Routines, updates, cleanup, security'),
    '/power': t('Shut down, restart, remote power-on'),
    '/notifications': t('Sign-ins, alerts and finished tasks'),
    '/settings': t('Access, appearance, security'),
  }
</script>

<div class="page">
  <div class="page-head"><h1>{t('More')}</h1></div>
  {#if onpalette}
    <div class="group cmd">
      <button type="button" class="row" onclick={onpalette}>
        <span class="ib" style="--ib: var(--accent)"><Icon name="search" size={18} stroke={2} /></span>
        <span class="grow"><span class="t">{t('Quick command')}</span><span class="faint small ellipsis">{t('Search or type a command')}</span></span>
        <span class="faint chev"><Icon name="chevron" size={18} /></span>
      </button>
    </div>
  {/if}
  <div class="group">
    {#each items as item}
      <a class="row" href={item.path} onclick={e => { e.preventDefault(); item.path === '/now' ? openNow() : navigate(item.path) }}>
        <span class="ib" style="--ib:{item.c}"><Icon name={item.icon} size={18} stroke={2} /></span>
        <span class="grow"><span class="t">{item.label}</span><span class="faint small ellipsis">{hint[item.path] ?? ''}</span></span>
        {#if item.path === '/notifications' && live.unread > 0}<span class="badge bad">{live.unread}</span>{/if}
        <span class="faint chev"><Icon name="chevron" size={18} /></span>
      </a>
    {/each}
  </div>
  {#if canFullscreen}
    <div class="group full">
      <button class="row" aria-pressed={screenState.full} onclick={toggleFullscreen}>
        <span class="ib" style="--ib: var(--accent)"><Icon name="fullscreen" size={18} stroke={2} /></span>
        <span class="grow"><span class="t">{screenState.full ? t('Exit full screen') : t('Full screen')}</span><span class="faint small ellipsis">{matchMedia('(pointer: fine)').matches ? t('Hides the browser bars (also with F11)') : t('Hides the browser bars')}</span></span>
      </button>
    </div>
  {/if}
</div>

<style>
  a.row, button.row { color: var(--text); min-height: 60px; }
  button.row { width: 100%; text-align: left; }
  .cmd { margin-bottom: var(--sp-3); }
  .full { margin-top: var(--sp-3); }
  .grow { display: grid; }
  .t { font-weight: 500; }
</style>
