<script lang="ts">
  // The face of a key: the icon tile of the other pages (.ib), bigger and with its name below.
  import Icon from '../../Icon.svelte'
  import type { Tile } from '../shortcuts'

  let { tile, active = false, name = true }: { tile: Tile; active?: boolean; name?: boolean } = $props()
</script>

<span class="face ib" style:--ib={tile.tint} class:active class:small={(tile.text?.length ?? 0) > 2}>
  {#if tile.icon}<Icon name={tile.icon} size={24} stroke={1.9} />{:else}{tile.text}{/if}
</span>
{#if name}<span class="name">{tile.label}</span>{/if}

<style>
  .face {
    width: var(--face, 54px);
    height: var(--face, 54px);
    border-radius: calc(var(--face, 54px) * 0.27);
    font-size: 21px;
    font-weight: 600;
    letter-spacing: -0.02em;
    transition: background-color 160ms ease, box-shadow 160ms ease;
  }
  .face.small { font-size: 14px; }
  .face.active { background: #0a84ff; box-shadow: none; color: #fff; }
  .name { max-width: 100%; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: var(--lines, 2); line-clamp: var(--lines, 2); overflow: hidden; line-height: 1.2; text-align: center; font-size: 11px; font-weight: 550; letter-spacing: -0.01em; color: rgba(255, 255, 255, 0.86); }
</style>
