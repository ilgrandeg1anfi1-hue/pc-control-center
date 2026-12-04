<script lang="ts">
  import { route, navigate, live, auth, fmt } from '../lib/state.svelte'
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
  import Now, { openNow } from './Now.svelte'
  import Offline from '../lib/Offline.svelte'
  import { post } from '../lib/api'
  import { attempt } from '../lib/confirm.svelte'

  // each section has its own badge color, like a settings app: blue stays the color of actions
  const primary = [
    { path: '/', icon: 'dashboard', label: 'Dashboard', c: 'var(--c-dash)' },
    { path: '/now', icon: 'now', label: 'Adesso', c: 'var(--ok)' },
    { path: '/desktop', icon: 'desktop', label: 'Desktop', c: 'var(--c-desk)' },
    { path: '/apps', icon: 'apps', label: 'App', c: 'var(--c-apps)' },
    { path: '/files', icon: 'folder', label: 'File', c: 'var(--c-files)' },
  ]
  const secondary = [
    { path: '/ai', icon: 'ai', label: 'Agenti AI', c: 'var(--c-ai)' },
    { path: '/tools', icon: 'tools', label: 'Strumenti', c: 'var(--c-tools)' },
    { path: '/power', icon: 'power', label: 'Alimentazione', c: 'var(--c-power)' },
    { path: '/notifications', icon: 'bell', label: 'Notifiche', c: 'var(--c-bell)' },
    { path: '/settings', icon: 'settings', label: 'Impostazioni', c: 'var(--c-gear)' },
  ]
  const section = $derived('/' + (route.path.split('/')[1] ?? ''))
  const isActive = (p: string) => section === p || (p === '/more' && secondary.some(s => s.path === section))
  async function resume() {
    const r = await attempt(() => post('/api/mode', { mode: 'active' }))
    if (r) { auth.mode = r.mode; live.modeUntil = r.until ?? null }
  }
  let powerOn = $state(false) // the user asked to switch the PC on: the offline screen takes the page's place
  $effect(() => { if (live.online) powerOn = false })
  // where "back" leads on phones and the landscape rail, where these pages have no entry of their own on screen
  const parent = $derived(secondary.some(s => s.path === section) ? { path: '/more', label: 'Altro' } : section === '/monitor' ? { path: '/', label: 'Dashboard' } : null)
  // the PC's state, always in sight in the sidebar
  const pcState = $derived(!live.online ? 'offline' : auth.mode === 'paused' ? 'paused' : 'online')
  const pcLine = $derived(pcState === 'offline' ? 'Non raggiungibile' : pcState === 'paused' ? 'In pausa' : live.metrics ? `Acceso da ${fmt.duration(live.metrics.uptime)}` : 'Acceso')
</script>

<div class="shell" class:immersive={section === '/desktop' || section === '/now'}>
  <nav class="side glass-bar" aria-label="Sezioni">
    <div class="brand">
      <span class="pc"><Icon name="desktop" size={18} /><span class="led {pcState}"></span></span>
      <span class="who"><span class="ellipsis name">{auth.machine}</span><span class="ellipsis small faint">{pcLine}</span></span>
    </div>
    {#each [...primary, ...secondary] as item, i}
      {#if i === primary.length}<div class="gap" role="separator"></div>{/if}
      <a href={item.path} class="item" class:secondary={i >= primary.length} aria-current={isActive(item.path) ? 'page' : undefined}
        onclick={e => { e.preventDefault(); item.path === '/now' ? openNow() : navigate(item.path) }}>
        <span class="ib" style="--ib:{item.c}"><Icon name={item.icon} size={18} stroke={2} /></span>
        <span class="label">{item.label}</span>
        {#if item.path === '/notifications' && live.unread > 0}<span class="count" role="img" aria-label="{live.unread} non lette">{live.unread > 99 ? '99+' : live.unread}</span>{/if}
      </a>
    {/each}
    <a href="/more" class="item more" aria-current={isActive('/more') ? 'page' : undefined}
      onclick={e => { e.preventDefault(); navigate('/more') }}>
      <span class="ib" style="--ib:var(--c-gear)"><Icon name="more" size={18} /></span><span class="label">Altro</span>
      {#if live.unread > 0}<span class="count dot"></span>{/if}
    </a>
  </nav>

  <main>
    {#if !live.online}
      {#if powerOn}<Offline />{:else}
        <div class="offline" role="status"><Icon name="info" size={18} /><span>Il PC non risponde. Potrebbe essere spento, in sospensione o senza rete. Riprovo in automatico.</span>
          <button class="tinted" onclick={() => (powerOn = true)}>Accendi</button></div>
      {/if}
    {/if}
    {#if live.online && auth.mode === 'paused' && section !== '/' && section !== '/desktop'}
      <div class="offline paused" role="status"><Icon name="pause" size={18} /><span>PC in pausa: monitoraggio e anteprime sono fermi, i dati qui possono non essere aggiornati.</span>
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
    {:else if section === '/now'}<Now />
    {:else if section === '/more'}<More items={secondary} />
    {:else}<div class="page empty">Pagina non trovata. <a href="/" onclick={e => { e.preventDefault(); navigate('/') }}>Torna alla dashboard</a></div>
    {/if}
    </div>{/key}
    {/if}
  </main>

  <nav class="tabs glass-bar" aria-label="Sezioni">
    {#each [...primary, { path: '/more', icon: 'more', label: 'Altro' }] as item}
      <a href={item.path} class="tab" aria-current={isActive(item.path) ? 'page' : undefined}
        onclick={e => { e.preventDefault(); item.path === '/now' ? openNow() : navigate(item.path) }}>
        <Icon name={item.icon} size={24} />
        <span>{item.label}</span>
        {#if item.path === '/more' && live.unread > 0}<span class="count dot"></span>{/if}
      </a>
    {/each}
  </nav>
</div>

<style>
  .shell { display: flex; min-height: 100%; }
  /* the rail or sidebar takes the left inset; the right one (notch when the phone is turned the other way) is main's */
  main { flex: 1; min-width: 0; padding-top: var(--safe-t); padding-right: var(--safe-r); }
  /* the remote desktop places its own bars inside the safe areas */
  .shell.immersive main { padding: 0; }

  /* desktop: a floating glass panel, inset from the window edges */
  .side {
    --w: 244px;
    width: var(--w); flex-shrink: 0; position: sticky; top: 12px; margin: 12px 0 12px calc(12px + var(--safe-l));
    height: calc(100vh - 24px); height: calc(100dvh - 24px); overflow-y: auto; scrollbar-width: none;
    padding: 14px 10px; display: flex; flex-direction: column; gap: 2px; border-radius: var(--radius-xl);
    background: var(--material);
  }
  .brand { display: flex; align-items: center; gap: 11px; padding: 4px 8px 16px; min-width: 0; }
  .pc { position: relative; width: 38px; height: 38px; flex-shrink: 0; border-radius: 12px; display: grid; place-items: center; color: var(--text-2);
    background: var(--surface-2); box-shadow: var(--edge); }
  .led { position: absolute; right: -2px; bottom: -2px; width: 12px; height: 12px; border-radius: 50%; background: var(--ok);
    box-shadow: 0 0 0 2.5px var(--surface-solid), 0 0 10px var(--ok); }
  .led.paused { background: var(--warn); box-shadow: 0 0 0 2.5px var(--surface-solid); }
  .led.offline { background: var(--text-3); box-shadow: 0 0 0 2.5px var(--surface-solid); }
  .who { display: grid; min-width: 0; line-height: 1.25; }
  .who .name { font-weight: 650; font-size: var(--fs-sub); letter-spacing: 0.01em; }
  .gap { height: 1px; margin: 10px 10px; background: var(--sep); }
  .item { display: flex; align-items: center; gap: 11px; padding: 7px 10px 7px 8px; border-radius: 14px; color: var(--text); position: relative; font-size: var(--fs-body); font-weight: 500;
    transition: background-color var(--dur-2) var(--ease), transform var(--dur-1) var(--ease); }
  .item .ib { width: 28px; height: 28px; border-radius: 8px; }
  .item:active { transform: scale(0.97); }
  /* the current section: a pane of light, not a blue slab (blue is for actions) */
  .item[aria-current='page'] { background: var(--surface-3); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.1); font-weight: 600; }
  :global(:root[data-theme='light']) .item[aria-current='page'] { background: rgba(255, 255, 255, 0.9); box-shadow: 0 1px 3px rgba(20, 30, 55, 0.1); }
  @media (hover: hover) and (pointer: fine) { .item:not([aria-current='page']):hover { background: var(--surface-2); } }
  .count { margin-left: auto; min-width: 20px; height: 20px; padding: 0 6px; border-radius: var(--pill); background: var(--bad); color: #fff; font-size: 11.5px; font-weight: 700;
    display: grid; place-items: center; font-variant-numeric: tabular-nums; }
  .count.dot { min-width: 9px; width: 9px; height: 9px; padding: 0; }
  .tabs, .item.more { display: none; }

  .offline { margin: 14px 24px 0; padding: 10px 10px 10px 14px; border-radius: var(--radius-l); font-size: var(--fs-sub);
    background: color-mix(in srgb, var(--warn) 13%, var(--surface)); box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--warn) 30%, transparent);
    display: flex; align-items: center; gap: 12px; animation: drop-in var(--dur-3) var(--ease-out); }
  .offline > :global(svg) { color: var(--warn); flex-shrink: 0; }
  .offline span { flex: 1; }
  @keyframes drop-in { from { opacity: 0; transform: translateY(-6px); } }

  /* tablet and phone landscape: a floating rail of icons */
  @media (max-width: 1023px), (max-height: 500px) {
    /* the left inset is added to the width, never taken from it: a notch must not squeeze the items (landscape bug of 04/12) */
    .side { --w: 78px; margin: 10px 0 10px calc(8px + var(--safe-l)); height: calc(100dvh - 20px); padding: 10px 6px; border-radius: 26px; align-items: stretch; }
    .brand { justify-content: center; padding: 2px 0 10px; }
    .who { display: none; }
    .pc { width: 36px; height: 36px; }
    .item { flex-direction: column; gap: 4px; padding: 7px 2px 6px; font-size: 10.5px; font-weight: 560; text-align: center; min-width: 0; border-radius: 16px; }
    .item .ib { width: 32px; height: 32px; border-radius: 10px; }
    .item .label { white-space: nowrap; overflow: hidden; text-overflow: ellipsis; max-width: 100%; }
    .count { position: absolute; top: 3px; right: 10px; min-width: 18px; height: 18px; font-size: 10.5px; padding: 0 5px; }
    .count.dot { top: 5px; right: 16px; }
    .gap { margin: 6px 10px; }
  }
  @media (max-height: 500px) {
    .shell.immersive .side { display: none; }
    .brand { display: none; }
    .item.secondary, .gap { display: none; }
    .item.more { display: flex; }
    .side { justify-content: center; gap: 4px; }
  }
  /* very short landscape phones: six sections fit only as icons (the names stay for screen readers) */
  @media (max-height: 420px) {
    .item { padding: 6px 2px; }
    .item .label { position: absolute; width: 1px; height: 1px; overflow: hidden; clip-path: inset(50%); white-space: nowrap; }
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
      display: grid; grid-auto-flow: column; grid-auto-columns: minmax(0, 1fr); position: fixed; z-index: 50;
      left: calc(12px + var(--safe-l)); right: calc(12px + var(--safe-r)); bottom: calc(8px + var(--safe-b));
      padding: 6px; border-radius: 32px;
    }
    /* the remote desktop has the whole screen; its own "Esci" leads back */
    .shell.immersive .tabs { display: none; }
    .tab { display: flex; flex-direction: column; align-items: center; gap: 2px; font-size: 10.5px; font-weight: 600; color: var(--text-2); position: relative;
      padding: 7px 0 6px; border-radius: 26px; transition: color var(--dur-2) var(--ease), background-color var(--dur-2) var(--ease); }
    .tab :global(svg) { transition: transform var(--dur-1) var(--ease); }
    .tab:active :global(svg) { transform: scale(0.86); }
    .tab[aria-current='page'] { color: var(--accent); background: var(--surface-3); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.1); }
    :global(:root[data-theme='light']) .tab[aria-current='page'] { background: rgba(255, 255, 255, 0.9); box-shadow: 0 1px 3px rgba(20, 30, 55, 0.12); }
    .tab span:not(.count) { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
    .tab .count { position: absolute; top: 6px; right: calc(50% - 17px); margin: 0; }
    .offline { margin: 10px 14px 0; }
  }
</style>
