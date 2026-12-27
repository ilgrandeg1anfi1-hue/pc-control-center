<script lang="ts">
  // What can be done on the PC with one tap: first what passes between the two devices, then the user's own keys as a home screen: hold one to edit, then
  // drag, remove, add from the catalog or build a combination.
  import { flip } from 'svelte/animate'
  import { t, tc } from '../../i18n'
  import { reduce } from '../../motion'
  import { CATALOG, comboId, keyName, MAX_STEPS, stepsName, tileOf, type Tile } from '../shortcuts'
  import KeyTile from './KeyTile.svelte'

  let { exchange, ids, editing = $bindable(false), active, available, onRun, onChange }: {
    exchange: { label: string; icon: string; tint: string; on: boolean; run: (e: MouseEvent) => void }[]
    ids: string[]
    editing?: boolean
    active: (tile: Tile) => boolean
    available: (tile: Tile) => boolean
    onRun: (tile: Tile, e: MouseEvent) => void
    onChange: (ids: string[]) => void
  } = $props()

  const tiles = $derived(ids.map(tileOf).filter((x): x is Tile => !!x))
  let grid: HTMLElement
  let holdTimer = 0
  let held = false // the hold that opened the editor must not also press the key
  let drag = $state<{ id: string; pointer: number; dx: number; dy: number } | null>(null)

  function down(e: PointerEvent, tile: Tile) {
    held = false
    if (!editing) {
      clearTimeout(holdTimer)
      holdTimer = window.setTimeout(() => { held = true; editing = true; navigator.vibrate?.(12) }, 480)
      return
    }
    if (drag) return
    ;(e.currentTarget as HTMLElement).setPointerCapture(e.pointerId)
    drag = { id: tile.id, pointer: e.pointerId, dx: 0, dy: 0 }
    place(e)
  }
  function place(e: PointerEvent) {
    if (!drag || drag.pointer !== e.pointerId) return
    // equal cells: the slot under the finger comes from the grid's own measures
    const box = grid.getBoundingClientRect(), first = grid.firstElementChild as HTMLElement
    const cols = getComputedStyle(grid).gridTemplateColumns.split(' ').length
    const cw = box.width / cols, ch = first.offsetHeight + 12
    const col = Math.max(0, Math.min(cols - 1, Math.floor((e.clientX - box.left) / cw)))
    const to = Math.max(0, Math.min(ids.length - 1, Math.max(0, Math.floor((e.clientY - box.top) / ch)) * cols + col))
    move(drag.id, to)
    const at = ids.indexOf(drag.id)
    drag = { ...drag, dx: e.clientX - (box.left + (at % cols + 0.5) * cw), dy: e.clientY - (box.top + Math.floor(at / cols) * ch + first.offsetHeight / 2) }
  }
  function move(id: string, to: number) {
    const from = ids.indexOf(id)
    if (from === to || to < 0 || to >= ids.length) return
    const next = ids.filter(x => x !== id)
    next.splice(to, 0, id)
    onChange(next)
  }
  function up(e: PointerEvent) {
    clearTimeout(holdTimer)
    if (drag?.pointer === e.pointerId) drag = null
  }
  function onKey(e: KeyboardEvent, id: string) {
    if (!editing) return
    const by = { ArrowLeft: -1, ArrowRight: 1 }[e.key]
    if (by) { e.preventDefault(); move(id, ids.indexOf(id) + by) }
    else if (e.key === 'Delete' || e.key === 'Backspace') { e.preventDefault(); remove(id) }
  }
  const remove = (id: string) => onChange(ids.filter(x => x !== id))
  const add = (id: string) => { if (!ids.includes(id)) onChange([...ids, id]) }

  // ---- the user's own combination
  const mods = ['ControlLeft', 'ShiftLeft', 'AltLeft', 'MetaLeft']
  const keys = [
    ...'ABCDEFGHIJKLMNOPQRSTUVWXYZ'.split('').map(c => 'Key' + c), ...'1234567890'.split('').map(c => 'Digit' + c),
    ...Array.from({ length: 12 }, (_, i) => 'F' + (i + 1)), 'Enter', 'Escape', 'Tab', 'Space', 'Backspace', 'Delete', 'Insert', 'Home', 'End', 'PageUp', 'PageDown',
    'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'Minus', 'Equal', 'Comma', 'Period', 'Slash', 'PrintScreen',
  ]
  let picked = $state<string[]>(['ControlLeft'])
  let key = $state('KeyC')
  let name = $state('')
  const combo = $derived([...mods.filter(m => picked.includes(m)), key])
  let before = $state<string[][]>([]) // of a sequence: the combinations already chosen, pressed one after the other
  function addCombo() { add(comboId([...before, combo], name)); name = ''; before = [] }
</script>

<!-- it stays while editing, out of use: without it the key just held would jump away from the finger -->
<section class="exchange" inert={editing}>
  <h3>{t('To and from the PC')}</h3>
  <ul class="grid">
    {#each exchange as x (x.label)}<li><button type="button" class="tile" aria-pressed={x.on || undefined} onclick={x.run}><KeyTile tile={x} active={x.on} /></button></li>{/each}
  </ul>
</section>
<section>
<h3>{tc('keys', 'Shortcuts')}</h3>
<ul class="grid own" class:editing data-own={editing || undefined} bind:this={grid}>
  {#each tiles as tile, i (tile.id)}
    <li animate:flip={{ duration: reduce || drag?.id === tile.id ? 0 : 260 }}>
      <button
        type="button"
        class="tile"
        class:lifted={drag?.id === tile.id}
        style:transform={drag?.id === tile.id ? `translate(${drag.dx}px, ${drag.dy}px) scale(1.12)` : null}
        style:--d="{(i % 3) * -90}ms"
        aria-pressed={active(tile) || undefined}
        aria-label={editing ? t('{name}: arrow keys move it, Delete removes it', { name: tile.label }) : tile.label}
        disabled={!editing && !available(tile)}
        onpointerdown={e => down(e, tile)}
        onpointermove={place}
        onpointerup={up}
        onpointercancel={up}
        oncontextmenu={e => e.preventDefault()}
        onkeydown={e => onKey(e, tile.id)}
        onclick={e => { if (!editing && !held) onRun(tile, e) }}
      ><KeyTile {tile} active={active(tile)} /></button>
      {#if editing && drag?.id !== tile.id}
        <button type="button" class="remove" aria-label={t('Remove {name}', { name: tile.label })} onclick={() => remove(tile.id)}><span aria-hidden="true"></span></button>
      {/if}
    </li>
  {/each}
</ul>
{#if !tiles.length}<p class="note">{editing ? t('No keys here yet: add some from the list below.') : t('No keys here yet: tap Edit to add some.')}</p>{/if}
</section>

{#if editing}
  <section class="compose">
    <h3>{t('Your own combination')}</h3>
    <div class="row">
      {#each mods as m (m)}
        <button type="button" class="chip" aria-pressed={picked.includes(m)} onclick={() => (picked = picked.includes(m) ? picked.filter(x => x !== m) : [...picked, m])}>{keyName(m)}</button>
      {/each}
      <select bind:value={key} aria-label={t('Key')}>
        {#each keys as c (c)}<option value={c}>{keyName(c)}</option>{/each}
      </select>
    </div>
    <div class="row steps">
      <button type="button" class="chip" disabled={before.length >= MAX_STEPS - 1} onclick={() => (before = [...before, combo])}>{t('Then another one')}</button>
      {#if before.length}
        <span class="grow small" role="status">{t('First {keys}, then the one above', { keys: stepsName(before) })}</span>
        <button type="button" class="chip" onclick={() => (before = before.slice(0, -1))}>{t('Undo')}</button>
      {/if}
    </div>
    <div class="row">
      <input type="text" maxlength="24" bind:value={name} placeholder={stepsName([...before, combo])} aria-label={t('Name of the combination')} />
      <button type="button" class="chip add" onclick={addCombo}>{t('Add')}</button>
    </div>
  </section>
  {#each CATALOG as group (group.title)}
    {@const rest = group.tiles.filter(x => !ids.includes(x.id) && available(x))}
    {#if rest.length}
      <section>
        <h3>{group.title}</h3>
        <ul class="grid">
          {#each rest as tile (tile.id)}
            <li><button type="button" class="tile" aria-label={t('Add {name}', { name: tile.label })} onclick={() => add(tile.id)}><KeyTile {tile} /></button><span class="plus" aria-hidden="true">+</span></li>
          {/each}
        </ul>
      </section>
    {/if}
  {/each}
{:else}
  <p class="note">{t('Hold a key to move, remove or add keys.')}</p>
{/if}

<style>
  .grid { list-style: none; margin: 0; padding: 0; display: grid; grid-template-columns: repeat(auto-fill, minmax(76px, 1fr)); row-gap: 12px; }
  li { position: relative; display: grid; justify-items: center; align-content: start; min-width: 0; }
  .tile { display: grid; justify-items: center; align-content: start; gap: 6px; width: 100%; min-width: 0; padding: 4px 2px; min-height: 0; border-radius: var(--radius-l); background: none; box-shadow: none; touch-action: pan-y; transition: transform 380ms var(--spring); }
  .tile:hover:not(:disabled) { background: none; }
  .tile > :global(.face) { transition: transform 380ms var(--spring); }
  .tile:active:not(:disabled) { transform: none; }
  .tile:active:not(:disabled) > :global(.face) { transform: scale(0.9); transition: transform 60ms ease-out; }
  .exchange { transition: opacity var(--dur-3) var(--ease); }
  .exchange[inert] { opacity: 0.35; }
  .editing .tile { touch-action: none; cursor: grab; }
  .editing .tile > :global(.face) { animation: jiggle 260ms ease-in-out var(--d) infinite alternate; }
  .tile.lifted, .tile.lifted:active:not(:disabled) { z-index: 3; transition: none; cursor: grabbing; }
  li:has(.lifted) { z-index: 3; }
  .remove { position: absolute; top: -8px; left: calc(50% - 45px); width: 36px; height: 36px; min-width: 0; min-height: 0; padding: 0; background: none; box-shadow: none; }
  .remove span { width: 22px; height: 22px; border-radius: 50%; display: grid; place-items: center; background: #ebeef5; box-shadow: 0 1px 5px rgba(0, 0, 0, 0.4); }
  .remove span::before { content: ''; width: 10px; height: 2px; border-radius: 1px; background: #222; }
  .plus { position: absolute; top: -2px; right: calc(50% - 35px); width: 20px; height: 20px; border-radius: 50%; display: grid; place-items: center; background: var(--ok); color: #fff; font-size: 16px; font-weight: 700; line-height: 1; pointer-events: none; }
  h3 { margin: 0 0 10px 4px; font-size: var(--fs-foot); color: var(--text-2); }
  .compose { padding: 14px; border-radius: var(--radius-l); background: var(--surface-2); }
  .compose h3 { margin-left: 0; }
  .row { display: flex; flex-wrap: wrap; gap: 6px; }
  .row + .row { margin-top: 8px; }
  .steps { align-items: center; }
  .steps .grow { overflow-wrap: anywhere; }
  .chip { min-height: 40px; padding: 6px 14px; font-size: var(--fs-sub); }
  .chip[aria-pressed='true'], .chip.add { background: var(--accent); color: #fff; }
  select, input { flex: 1; min-width: 88px; min-height: 40px; }
  .note { text-align: center; font-size: var(--fs-cap); color: var(--text-3); }
  @keyframes jiggle { from { transform: rotate(-1.6deg); } to { transform: rotate(1.6deg); } }
</style>
