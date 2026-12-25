<script lang="ts">
  // The face of a key: a tile of glass lit from above, with the glyph in the hue of its group and the name below.
  import Icon from '../../Icon.svelte'
  import type { Tile } from '../shortcuts'

  let { tile, active = false }: { tile: Pick<Tile, 'label' | 'icon' | 'text' | 'tint'>; active?: boolean } = $props()
</script>

<span class="face ib" style:--ib={tile.tint} class:active class:small={(tile.text?.length ?? 0) > 2}>
  {#if tile.icon}<Icon name={tile.icon} size={27} stroke={1.9} />{:else}{tile.text}{/if}
</span>
<span class="name">{tile.label}</span>

<style>
  .face {
    --g1: 0.55; --g2: 0.14; /* the glyph is glass too: deeper than on the other pages */
    width: 56px;
    height: 56px;
    border-radius: 17px;
    font-size: 21px;
    font-weight: 600;
    letter-spacing: -0.02em;
    background: var(--gloss), linear-gradient(180deg, color-mix(in srgb, var(--ib) 24%, var(--surface-2)), color-mix(in srgb, var(--ib) 10%, var(--surface-2)));
    box-shadow: var(--key-edge), inset 0 0 0 1px color-mix(in srgb, var(--ib) 20%, transparent);
    transition: background-color var(--dur-2) var(--ease), color var(--dur-2) var(--ease);
  }
  .face.small { font-size: 14px; }
  .face.active { background: var(--gloss-lit), var(--accent); color: #fff; }
  .name { max-width: 100%; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; overflow: hidden; overflow-wrap: anywhere; line-height: 1.2; text-align: center;
    font-size: 11.5px; font-weight: 550; letter-spacing: -0.01em; color: var(--text-2); }
</style>
