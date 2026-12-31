<script lang="ts">
  // A page of movable blocks (lib/arrange.svelte.ts). In edit mode every block gets a handle to drag it
  // and buttons to move it one slot at a time (keyboard, switch control); its content stays visible but inert.
  import type { Snippet } from 'svelte'
  import type { Arrangement } from './arrange.svelte'
  import Icon from './Icon.svelte'
  import { t } from './i18n'

  let { arr, cols, blocks, template = 'minmax(0, 1fr) minmax(0, 1fr)' }:
    { arr: Arrangement; cols: number; blocks: Record<string, { label: string; body: Snippet }>; template?: string } = $props()
  let root: HTMLElement | undefined = $state()
  const layout = $derived(arr.layout(cols))
  const flat = $derived(layout.flat())
</script>

{#if arr.editing}
  <div class="editbar glass-bar" role="toolbar" aria-label={t('Block layout')}>
    <Icon name="edit" size={17} />
    <span class="hint"><span class="long">{t('Drag the blocks')}</span><span class="short">{t('Drag')}</span></span>
    <button class="plain" onclick={() => arr.reset(cols, root ?? null)}>{t('Restore')}</button>
    <button class="primary" onclick={() => (arr.editing = false)}>{t('Finish')}</button>
  </div>
{/if}

<div class="board" class:edit={arr.editing} class:dragging={!!arr.dragging} bind:this={root} style="--tpl: {cols > 1 ? template : 'minmax(0, 1fr)'}">
  {#each layout as col, c}
    <div class="col" data-col={c}>
      {#each col as id (id)}
        {@const i = flat.indexOf(id)}
        <div class="block" data-block={id} class:held={arr.dragging === id}>
          {#if arr.editing}
            <div class="handle-bar" data-own>
              <button class="grip" aria-label={t('Drag {name}', { name: blocks[id].label })} onpointerdown={e => root && arr.grab(e, cols, id, root)}>
                <svg class="dots" viewBox="0 0 10 16" aria-hidden="true">{#each [3, 8, 13] as y}<circle cx="2.5" cy={y} r="1.5" /><circle cx="7.5" cy={y} r="1.5" />{/each}</svg><span>{blocks[id].label}</span>
              </button>
              <button class="icon" aria-label={t('Move {name} up', { name: blocks[id].label })} disabled={i === 0} onclick={() => arr.step(cols, id, -1, root ?? null)}><Icon name="up" size={16} stroke={2.4} /></button>
              <button class="icon" aria-label={t('Move {name} down', { name: blocks[id].label })} disabled={i === flat.length - 1} onclick={() => arr.step(cols, id, 1, root ?? null)}><Icon name="down" size={16} stroke={2.4} /></button>
            </div>
          {/if}
          <div class="body" inert={arr.editing} data-empty={t('Not visible right now')}>{@render blocks[id].body()}</div>
        </div>
      {/each}
    </div>
  {/each}
</div>

<style>
  .board { display: grid; grid-template-columns: var(--tpl); gap: var(--sp-4); align-items: start; }
  .col { display: grid; gap: var(--sp-4); align-content: start; min-width: 0; }
  .block { position: relative; min-width: 0; }
  .grip span { min-width: 0; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .body { container-type: inline-size; min-width: 0; }
  /* a block with nothing to show right now (paused, nothing playing…) takes no room; while arranging it stays, so it can be placed */
  .board:not(.edit) .block:has(> .body:empty) { display: none; }
  .edit .body:empty::before { content: attr(data-empty); display: block; padding: 18px; border-radius: var(--radius-xl); color: var(--text-3); font-size: var(--fs-sub);
    background: var(--surface); box-shadow: var(--edge); }

  /* arranging: the content stays in sight, out of reach of taps */
  .edit .col { min-height: 120px; border-radius: var(--radius-xl); }
  .edit .col:empty { box-shadow: inset 0 0 0 1.5px var(--sep); }
  /* as the icons of an iPhone: loose, each on its own beat, still while in hand */
  .edit .body { animation: jiggle 260ms ease-in-out infinite alternate; }
  .edit .block:nth-child(even) .body { animation-duration: 290ms; animation-direction: alternate-reverse; }
  .edit .held .body { animation: none; scale: 1.02; transition: scale 380ms var(--spring); }
  @keyframes jiggle { from { rotate: -0.45deg; translate: 0 0.5px; } to { rotate: 0.45deg; translate: 0 -0.5px; } }
  .handle-bar { display: flex; align-items: center; gap: 2px; padding: 0 2px 6px; }
  /* as wide as its name: beside it a finger scrolls the page */
  .grip { min-width: 0; margin-right: auto; justify-content: flex-start; gap: 8px; min-height: max(40px, var(--tap)); padding: 6px 12px; border-radius: var(--pill); background: transparent; box-shadow: none;
    font-size: var(--fs-sub); font-weight: 600; color: var(--text); cursor: grab; touch-action: none; user-select: none; -webkit-user-select: none; -webkit-touch-callout: none; }
  .dots { width: 10px; height: 16px; fill: var(--text-3); flex: none; }
  .handle-bar .icon { min-width: max(40px, var(--tap)); min-height: max(40px, var(--tap)); color: var(--text-2); }
  /* the block in hand floats above the page, lifted and slightly larger, and lets the pointer through to what is under it */
  .held { z-index: 30; pointer-events: none; filter: drop-shadow(0 22px 26px rgba(0, 0, 0, 0.4)); }
  .dragging, .dragging * { cursor: grabbing !important; user-select: none; }

  .editbar { position: sticky; top: calc(8px + var(--safe-t)); z-index: 40; display: flex; align-items: center; gap: 10px; margin-bottom: var(--sp-4);
    padding: 6px 6px 6px 16px; border-radius: var(--pill); animation: bar-in 320ms var(--ease-out); }
  .editbar > :global(svg) { color: var(--accent-text); flex: none; }
  .hint { flex: 1; font-size: var(--fs-sub); font-weight: 560; min-width: 0; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .editbar button { min-height: max(40px, var(--tap)); padding: 8px 16px; }
  @keyframes bar-in { from { opacity: 0; transform: translateY(-8px) scale(0.98); } }
  .short { display: none; }
  @media (max-width: 380px) { .long { display: none; } .short { display: inline; } .editbar button { padding: 8px 12px; } }
</style>
