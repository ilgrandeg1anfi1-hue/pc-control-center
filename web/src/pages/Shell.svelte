<script lang="ts">
  import { route, navigate, live, auth } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  import Dashboard from './Dashboard.svelte'
  import Monitor from './Monitor.svelte'
  import Desktop from './Desktop.svelte'
  import Webcam from './Webcam.svelte'
  import Apps from './Apps.svelte'
  import Files from './Files.svelte'
  import Ai from './Ai.svelte'
  import Tools from './Tools.svelte'
  import Power from './Power.svelte'
  import Notifications from './Notifications.svelte'
  import Settings from './Settings.svelte'
  import More from './More.svelte'
  import Offline from '../lib/Offline.svelte'
  import { post } from '../lib/api'
  import { attempt } from '../lib/confirm.svelte'

  const primary = [
    { path: '/', icon: 'dashboard', label: 'Dashboard' },
    { path: '/desktop', icon: 'desktop', label: 'Desktop' },
    { path: '/apps', icon: 'apps', label: 'App' },
    { path: '/files', icon: 'folder', label: 'File' },
  ]
  const secondary = [
    { path: '/ai', icon: 'ai', label: 'Agenti AI' },
    { path: '/tools', icon: 'tools', label: 'Strumenti' },
    { path: '/power', icon: 'power', label: 'Alimentazione' },
    { path: '/notifications', icon: 'bell', label: 'Notifiche' },
    { path: '/settings', icon: 'settings', label: 'Impostazioni' },
  ]
  const section = $derived('/' + (route.path.split('/')[1] ?? ''))
  const isActive = (p: string) => section === p || (p === '/more' && secondary.some(s => s.path === section))
  // where "back" leads on phones and the landscape rail, where these pages have no entry of their own on screen
  async function resume() {
    const r = await attempt(() => post('/api/mode', { mode: 'active' }))
    if (r) { auth.mode = r.mode; live.modeUntil = r.until ?? null }
  }
  let powerOn = $state(false) // the user asked to switch the PC on: the offline screen takes the page's place
  $effect(() => { if (live.online) powerOn = false })
  const parent = $derived(secondary.some(s => s.path === section) ? { path: '/more', label: 'Altro' } : section === '/monitor' ? { path: '/', label: 'Dashboard' } : null)
</script>

<div class="shell" class:immersive={section === '/desktop'}>
  <nav class="side" aria-label="Sezioni">
    <div class="brand"><Icon name="desktop" size={20} /><span class="ellipsis">{auth.machine}</span></div>
    {#each [...primary, ...secondary] as item, i}
      {#if i === primary.length}<div class="gap"></div>{/if}
      <a href={item.path} class="item" class:secondary={i >= primary.length} aria-current={isActive(item.path) ? 'page' : undefined}
        onclick={e => { e.preventDefault(); navigate(item.path) }}>
        <Icon name={item.icon} />
        <span class="label">{item.label}</span>
        {#if item.path === '/notifications' && live.unread > 0}<span class="dot" role="img" aria-label="{live.unread} non lette"></span>{/if}
      </a>
    {/each}
    <a href="/more" class="item more" aria-current={isActive('/more') ? 'page' : undefined}
      onclick={e => { e.preventDefault(); navigate('/more') }}>
      <Icon name="more" /><span class="label">Altro</span>
      {#if live.unread > 0}<span class="dot"></span>{/if}
    </a>
  </nav>

  <main>
    {#if !live.online}
      {#if powerOn}<Offline />{:else}
        <div class="offline" role="status"><span>Il PC non risponde. Potrebbe essere spento, in sospensione o senza rete. Riprovo in automatico.</span>
          <button class="tinted" onclick={() => (powerOn = true)}>Accendi</button></div>
      {/if}
    {/if}
    {#if live.online && auth.mode === 'paused' && section !== '/' && section !== '/desktop'}
      <div class="offline paused" role="status"><span>PC in pausa: monitoraggio e anteprime sono fermi, i dati qui possono non essere aggiornati.</span>
        <button class="tinted" onclick={resume}>Riprendi</button></div>
    {/if}
    {#if parent}
      <div class="backbar"><a class="back-link" aria-label="Indietro: {parent.label}" href={parent.path} onclick={e => { e.preventDefault(); navigate(parent.path) }}><Icon name="back" size={22} />{parent.label}</a></div>
    {/if}
    {#if !(powerOn && !live.online)}
    {#key section}<div class="view">
    {#if section === '/'}<Dashboard />
    {:else if section === '/monitor'}<Monitor />
    {:else if section === '/desktop'}{#if route.path === '/desktop/webcam'}<Webcam />{:else}<Desktop />{/if}
    {:else if section === '/apps'}<Apps />
    {:else if section === '/files'}<Files />
    {:else if section === '/ai'}<Ai />
    {:else if section === '/tools'}<Tools />
    {:else if section === '/power'}<Power />
    {:else if section === '/notifications'}<Notifications />
    {:else if section === '/settings'}<Settings />
    {:else if section === '/more'}<More items={secondary} />
    {:else}<div class="page empty">Pagina non trovata. <a href="/" onclick={e => { e.preventDefault(); navigate('/') }}>Torna alla dashboard</a></div>
    {/if}
    </div>{/key}
    {/if}
  </main>

  <nav class="tabs glass-bar" aria-label="Sezioni">
    {#each [...primary, { path: '/more', icon: 'more', label: 'Altro' }] as item}
      <a href={item.path} class="tab" aria-current={isActive(item.path) ? 'page' : undefined}
        onclick={e => { e.preventDefault(); navigate(item.path) }}>
        <Icon name={item.icon} size={24} />
        <span>{item.label}</span>
        {#if item.path === '/more' && live.unread > 0}<span class="dot"></span>{/if}
      </a>
    {/each}
  </nav>
</div>

<style>
  .shell { display: flex; min-height: 100%; }
  /* the rail or sidebar takes the left inset; the right one (notch when the phone is turned the other way) is main's */
  main { flex: 1; min-width: 0; padding-top: var(--safe-t); padding-right: var(--safe-r); }
  /* the left inset is added to the width, never taken from it (see the rail below) */
  .side {
    width: calc(232px + var(--safe-l)); flex-shrink: 0; position: sticky; top: 0; height: 100vh; height: 100dvh; overflow-y: auto;
    padding: calc(14px + var(--safe-t)) 10px 14px calc(10px + var(--safe-l)); display: flex; flex-direction: column; gap: 2px;
    background: var(--material); backdrop-filter: blur(30px) saturate(1.8); -webkit-backdrop-filter: blur(30px) saturate(1.8);
    border-right: 0.5px solid var(--sep);
  }
  .brand { display: flex; align-items: center; gap: 8px; padding: 6px 10px 16px; font-weight: 650; color: var(--text-2); font-size: 14px; }
  .gap { height: 14px; }
  .item { display: flex; align-items: center; gap: 11px; padding: 8px 10px; border-radius: 10px; color: var(--text); position: relative; font-size: 15px;
    transition: background-color var(--dur-2) var(--ease), color var(--dur-2) var(--ease), transform var(--dur-2) var(--ease); }
  .item:active { transform: scale(0.97); transition-duration: 80ms; }
  .item :global(svg) { color: var(--accent); flex-shrink: 0; }
  .item[aria-current='page'] { background: linear-gradient(180deg, color-mix(in srgb, var(--accent) 80%, #fff), var(--accent)); color: #fff;
    box-shadow: inset 0 0.5px 0 rgba(255, 255, 255, 0.45), 0 4px 12px -6px color-mix(in srgb, var(--accent) 85%, transparent); }
  .item[aria-current='page'] :global(svg) { color: #fff; }
  @media (hover: hover) { .item:not([aria-current='page']):hover { background: var(--surface-2); } }
  .dot { width: 8px; height: 8px; border-radius: 50%; background: var(--bad); margin-left: auto; }
  .tabs, .item.more { display: none; }
  .offline { margin: 12px 20px 0; padding: 10px 10px 10px 14px; border-radius: 14px; background: color-mix(in srgb, var(--warn) 16%, var(--surface)); font-size: 14px;
    display: flex; align-items: center; gap: 12px; }
  .offline span { flex: 1; }

  /* tablet and phone landscape: icon rail */
  @media (max-width: 1023px), (max-height: 500px) {
    /* root cause of the landscape bug: a fixed 76 px border-box width minus an iPhone's ~59 px notch inset left the items a few
       pixels, so they overflowed and the rail scrolled sideways with the icons under the notch */
    .side { width: calc(76px + var(--safe-l)); padding-left: calc(8px + var(--safe-l)); padding-right: 8px; align-items: stretch; }
    .brand { display: none; }
    .item { flex-direction: column; gap: 3px; padding: 8px 2px; font-size: 10.5px; text-align: center; min-width: 0; }
    .item .label { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
    .dot { position: absolute; top: 6px; right: 14px; }
    .gap { height: 8px; }
  }
  @media (max-height: 500px) {
    .shell.immersive .side { display: none; }
    .item.secondary, .gap { display: none; }
    .item.more { display: flex; }
  }

  .backbar { display: none; }
  /* the back link sits where the page's top margin was: keep the title close to it */
  @media (max-height: 500px), (max-width: 600px) { .backbar + .view :global(.page) { padding-top: 6px; } }
  @media (max-height: 500px) { .backbar { display: block; padding: 8px 20px 0; } }

  /* phone portrait: floating glass tab bar */
  @media (max-width: 600px) and (min-height: 501px) {
    .side { display: none; }
    .backbar { display: block; padding: 6px 16px 0; }
    .tabs {
      display: grid; grid-template-columns: repeat(5, 1fr); position: fixed; z-index: 50;
      left: calc(10px + var(--safe-l)); right: calc(10px + var(--safe-r)); bottom: calc(6px + var(--safe-b));
      padding: 5px; border-radius: 28px;
    }
    .tab { display: flex; flex-direction: column; align-items: center; gap: 1px; font-size: 10.5px; font-weight: 560; color: var(--text-2); position: relative;
      padding: 6px 0 5px; border-radius: 22px; transition: color var(--dur-2) var(--ease), background-color var(--dur-2) var(--ease); }
    .tab :global(svg) { transition: transform var(--dur-2) var(--ease); }
    .tab:active :global(svg) { transform: scale(0.85); transition-duration: 80ms; }
    .tab[aria-current='page'] { color: var(--accent); background: color-mix(in srgb, var(--accent) 14%, transparent); }
    .tab .dot { position: absolute; top: 4px; right: calc(50% - 18px); }
    .offline { margin: 10px 14px 0; }
  }
</style>
