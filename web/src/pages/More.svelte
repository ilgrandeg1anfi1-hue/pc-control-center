<script lang="ts">
  import { navigate, live } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import { canFullscreen, screenState, toggleFullscreen } from '../lib/fullscreen.svelte'
  let { items }: { items: { path: string; icon: string; label: string; c: string }[] } = $props()
  const hint: Record<string, string> = {
    '/devices': 'Microfono, altoparlante, secondo schermo',
    '/ai': 'Sessioni, progetti e terminale',
    '/tools': 'Routine, aggiornamenti, pulizia, sicurezza',
    '/power': 'Spegni, riavvia, accensione da remoto',
    '/notifications': 'Accessi, avvisi e attività concluse',
    '/settings': 'Accesso, aspetto, sicurezza',
  }
</script>

<div class="page">
  <div class="page-head"><h1>Altro</h1></div>
  <div class="group">
    {#each items as item}
      <a class="row" href={item.path} onclick={e => { e.preventDefault(); navigate(item.path) }}>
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
        <span class="grow"><span class="t">{screenState.full ? 'Esci da schermo intero' : 'Schermo intero'}</span><span class="faint small ellipsis">Nasconde le barre del browser (anche con F11)</span></span>
      </button>
    </div>
  {/if}
</div>

<style>
  a.row, button.row { color: var(--text); min-height: 60px; }
  button.row { width: 100%; text-align: left; }
  .full { margin-top: var(--sp-3); }
  .grow { display: grid; }
  .t { font-weight: 500; }
  .chev { display: flex; }
</style>
