<script lang="ts">
  import Icon from '../../Icon.svelte'
  import { seg } from '../../motion'
  import { t } from '../../i18n'
  import type { Side } from '../../remote'

  let {
    sides,
    side,
    onset,
  }: {
    sides: [Side, string][]
    side: Side
    onset: (s: Side) => void
  } = $props()
</script>

<div class="place" role="group" aria-label={t('Side of the PC monitor')}>
  <span class="pc" aria-hidden="true"><Icon name="desktop" size={26} /></span>
  {#each sides as [s, name]}
    <button class={s} aria-pressed={side === s} onclick={() => onset(s)}>{name}</button>
  {/each}
</div>

<style>
  .place { display: grid; grid-template: '. above .' 'left pc right' '. below .' / 1fr 1fr 1fr; gap: 6px; max-width: 330px; justify-self: center; width: 100%; }
  .place .pc { grid-area: pc; display: grid; place-items: center; min-height: 44px; border-radius: 12px; color: rgba(255, 255, 255, 0.8); box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.25); }
  .place button { min-height: 44px; padding: 4px 8px; border-radius: 12px; font-size: 14px; color: #fff; background: rgba(255, 255, 255, 0.09); box-shadow: none; }
  .place button[aria-pressed='true'] { background: var(--accent); }
  .place .above { grid-area: above; }
  .place .below { grid-area: below; }
  .place .left { grid-area: left; }
  .place .right { grid-area: right; }
</style>
