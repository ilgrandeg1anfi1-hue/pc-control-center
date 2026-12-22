<script lang="ts">
  // The face of a key: a clear glass square with its name below, like an icon on a phone's home screen.
  import Icon from '../../Icon.svelte'
  import type { Tile } from '../shortcuts'

  let { tile, active = false, name = true }: { tile: Tile; active?: boolean; name?: boolean } = $props()
</script>

<span class="face" class:active class:small={(tile.text?.length ?? 0) > 2}>
  {#if tile.icon}<Icon name={tile.icon} size={24} stroke={1.9} />{:else}{tile.text}{/if}
</span>
{#if name}<span class="name">{tile.label}</span>{/if}

<style>
  .face {
    width: var(--face, 54px);
    height: var(--face, 54px);
    flex: none;
    display: grid;
    place-items: center;
    border-radius: calc(var(--face, 54px) * 0.27);
    background: linear-gradient(160deg, rgba(255, 255, 255, 0.24), rgba(255, 255, 255, 0.07) 55%, rgba(255, 255, 255, 0.13));
    box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.16), inset 0 1px 0.5px rgba(255, 255, 255, 0.5), 0 4px 12px rgba(0, 0, 0, 0.22);
    color: #fff;
    font-size: 21px;
    font-weight: 600;
    letter-spacing: -0.02em;
    transition: background-color 160ms ease, box-shadow 160ms ease;
  }
  .face.small { font-size: 14px; }
  .face.active { background: linear-gradient(160deg, #4aa8ff, #0a74ea); box-shadow: inset 0 1px 0.5px rgba(255, 255, 255, 0.6), 0 4px 16px rgba(10, 132, 255, 0.45); }
  .name { max-width: 100%; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: var(--lines, 2); line-clamp: var(--lines, 2); overflow: hidden; line-height: 1.2; text-align: center; font-size: 11px; font-weight: 550; letter-spacing: -0.01em; color: rgba(255, 255, 255, 0.86); }
</style>
