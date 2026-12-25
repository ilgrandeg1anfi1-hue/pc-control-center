<script lang="ts" module>
  export type WinItem = { handle: number; title: string; process: string; app?: string }
</script>

<script lang="ts">
  // The apps open on the PC as on a phone: icon and name. The rest (minimize, maximize, close) comes by holding one.
  import Icon from '../../Icon.svelte'
  import { q } from '../../api'
  import { t } from '../../i18n'

  let { wins, failed, onfocus, onshow, onclose, ondesktop }: {
    wins: WinItem[] | null
    failed: boolean
    onfocus: (w: WinItem) => void
    onshow: (w: WinItem, how: 'min' | 'max') => void
    onclose: (w: WinItem) => void
    ondesktop: () => void
  } = $props()

  const appOf = (w: WinItem) => w.app || w.process
  // two windows of the same app: only their titles tell them apart
  const nameOf = (w: WinItem) => wins!.filter(x => appOf(x) === appOf(w)).length > 1 ? w.title : appOf(w)
  let noIcon = $state.raw(new Set<number>())

  let held = $state<WinItem | null>(null)
  const picked = $derived(held && wins?.find(w => w.handle === held!.handle))
  let timer = 0
  let opened = false // the hold that showed the actions must not also bring the window to the front
  function pick(w: WinItem) { clearTimeout(timer); opened = true; held = w; navigator.vibrate?.(12) }
  function down(w: WinItem) { opened = false; clearTimeout(timer); timer = window.setTimeout(() => pick(w), 450) }
  const up = () => clearTimeout(timer)
  $effect(() => up)
</script>

{#snippet act(icon: string, label: string, run: () => void, danger = false)}
  <button type="button" class:danger onclick={run}><Icon name={icon} size={18} stroke={2} />{label}</button>
{/snippet}

{#if failed}
  <p class="note">{t('List not available: the PC did not respond.')}</p>
{:else}
  <ul>
    <li><button type="button" class="app" onclick={ondesktop}><span class="pic"><Icon name="desktop" size={30} /></span><span class="name">{t('Desktop')}</span></button></li>
    {#if wins === null}
      {#each { length: 3 } as _, i (i)}<li class="app" aria-hidden="true"><span class="pic skeleton"></span></li>{/each}
    {:else}
      {#each wins as w (w.handle)}
        <li><button type="button" class="app" class:picked={picked === w} onpointerdown={() => down(w)} onpointerup={up} onpointercancel={up} onpointerleave={up}
          oncontextmenu={e => { e.preventDefault(); pick(w) }} onclick={() => { if (!opened) onfocus(w) }}>
          <span class="pic">{#if noIcon.has(w.handle)}<Icon name="window" size={30} />
            {:else}<img src={'/api/u/windows/icon' + q({ handle: w.handle, app: appOf(w) })} alt="" draggable="false" onerror={() => (noIcon = new Set(noIcon).add(w.handle))} />{/if}</span>
          <span class="name">{nameOf(w)}</span>
        </button></li>
      {/each}
    {/if}
  </ul>
  {#if picked}
    <div class="actions" role="group" aria-label={picked.title}>
      <span class="ellipsis">{picked.title}</span>
      {@render act('minimize', t('Minimize'), () => onshow(picked, 'min'))}
      {@render act('fullscreen', t('Maximize'), () => onshow(picked, 'max'))}
      {@render act('close', t('Close'), () => onclose(picked), true)}
    </div>
  {:else if wins}
    <p class="note">{wins.length ? t('Tap an app to bring it to the front. Hold it to minimize, maximize or close it.') : t('No open windows.')}</p>
  {/if}
{/if}

<style>
  ul { list-style: none; margin: 0; padding: 0; display: grid; grid-template-columns: repeat(auto-fill, minmax(76px, 1fr)); gap: 12px 0; }
  .app { display: grid; justify-items: center; align-content: start; gap: 6px; width: 100%; min-width: 0; min-height: 0; padding: 4px 2px; border-radius: var(--radius-l); background: none; box-shadow: none; touch-action: pan-y; -webkit-touch-callout: none; }
  .app:hover:not(:disabled) { background: none; }
  .app:active:not(:disabled) { transform: none; }
  .pic { display: grid; place-items: center; width: 60px; height: 60px; border-radius: 18px; color: var(--c-desk); background: var(--gloss), var(--surface-2); box-shadow: var(--key-edge); transition: transform 380ms var(--spring), background-color var(--dur-2) var(--ease); }
  .pic img { width: 40px; height: 40px; object-fit: contain; }
  .app:active .pic { transform: scale(0.9); transition: transform 60ms ease-out; }
  .picked .pic { background: var(--gloss-lit), var(--accent); }
  .name { max-width: 100%; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; overflow: hidden; overflow-wrap: anywhere; line-height: 1.2; text-align: center; font-size: 12px; font-weight: 550; letter-spacing: -0.01em; }
  .actions { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 8px; padding: 12px; border-radius: var(--radius-l); background: var(--surface-2); animation: rise var(--dur-3) var(--settle); }
  .actions span { grid-column: 1 / -1; font-weight: 600; font-size: var(--fs-sub); }
  .actions button { flex-direction: column; gap: 3px; min-height: 56px; padding: 6px 4px; border-radius: 16px; font-size: var(--fs-cap); }
  .note { text-align: center; font-size: var(--fs-cap); color: var(--text-3); }
  @keyframes rise { from { opacity: 0; transform: translateY(10px) scale(0.97); } }
</style>
