<script lang="ts">
  // The one panel of the app: a sheet from the lower edge on a phone, elsewhere a card that grows out of the button that opened it.
  // Pulled down it follows the finger and closes. The remote desktop places it by itself (layout).
  import type { Snippet } from 'svelte'
  import { t } from './i18n'
  import { above, rise, sink, type Origin } from './sheet'
  import { pressed } from './touch'
  import { trap } from './trap'

  let { title, layout, origin = pressed(), onClose, tall = false, flush = false, done = t('Done'), header, actions, children }: {
    title: string
    layout?: 'portrait' | 'landscape' | 'wide'
    origin?: Origin
    onClose: () => void
    /** as high as it can be, whatever is in it */
    tall?: boolean
    /** the content goes up to the edges */
    flush?: boolean
    done?: string
    /** in place of the title */
    header?: Snippet
    actions?: Snippet
    children: Snippet
  } = $props()
  const phone = matchMedia('(max-width: 600px) and (min-height: 501px)').matches
  const place = $derived(layout ?? (phone ? 'portrait' : 'center'))
</script>

<!-- on its way out it lets touches through: what is behind is used again at once -->
<div class="scrim" data-own role="presentation" onclick={onClose} out:sink></div>
<div class="panel glass-sheet {place}" class:tall role="dialog" aria-modal="true" aria-label={title} tabindex="-1" use:above use:rise={{ onclose: onClose, bottom: place === 'portrait', origin: place === 'portrait' ? null : origin }} use:trap={onClose} out:sink>
  <span class="grab" aria-hidden="true"></span>
  <header>
    {#if header}{@render header()}{:else}
      <h2>{title}</h2>
      {@render actions?.()}
      <button type="button" class="tinted" onclick={onClose}>{done}</button>
    {/if}
  </header>
  <div class="body" class:flush>{@render children()}</div>
</div>

<style>
  .scrim { position: fixed; inset: 0; z-index: 60; background: color-mix(in srgb, var(--scrim) 60%, transparent); touch-action: none; }
  .panel { --kb: 0px; position: fixed; z-index: 61; display: flex; flex-direction: column; overflow: hidden; border-radius: 34px; touch-action: none; will-change: transform; outline: none; }
  .panel.portrait { left: 8px; right: 8px; bottom: max(8px, var(--safe-b), calc(var(--kb) + 8px)); max-height: min(78%, calc(100% - var(--kb) - max(60px, var(--safe-t) + 16px))); max-width: 620px; margin: 0 auto; }
  .panel.portrait.tall { top: calc(max(var(--safe-t), 14px) + 34px); max-height: none; }
  .panel.landscape { right: max(12px, var(--safe-r)); top: max(8px, var(--safe-t)); bottom: max(8px, var(--safe-b)); width: min(460px, 66%); }
  .panel.wide { left: 0; right: 0; margin: 0 auto; top: 66px; width: min(560px, 94%); max-height: calc(100% - var(--kb) - 90px); }
  .panel.center { inset: var(--safe-t) 0 var(--kb); margin: auto; width: min(620px, calc(100% - 24px)); height: fit-content; max-height: min(760px, calc(100% - var(--kb) - 24px)); }
  .panel.center.tall { height: 760px; }
  /* a tablet on its side has the height for a card, not a full-height column */
  @media (min-height: 600px) { .panel.landscape { top: auto; max-height: 76%; } }
  .grab { display: none; position: absolute; top: 6px; left: 50%; width: 36px; height: 5px; margin-left: -18px; border-radius: 5px; background: var(--surface-3); z-index: 3; }
  header { flex: none; display: flex; align-items: center; gap: 8px; padding: 14px 14px 10px 22px; }
  header > :global(button) { min-height: 38px; padding: 6px 16px; font-size: var(--fs-sub); }
  @media (pointer: coarse) { .grab { display: block; } header { padding-top: 20px; } }
  h2 { flex: 1; min-width: 0; font-size: var(--fs-t3); font-weight: 660; line-height: 1.2; overflow-wrap: anywhere; display: -webkit-box; -webkit-box-orient: vertical; -webkit-line-clamp: 2; line-clamp: 2; overflow: hidden; }
  /* none, not contain: from its top the finger pulls the whole panel, and the list must not stretch too */
  /* max-content: a full panel scrolls; its groups cut what overflows, and were squeezed with their last rows out of reach */
  .body { flex: 1 1 auto; min-height: 0; overflow-y: auto; overscroll-behavior: none; touch-action: pan-y; padding: 4px 16px 18px; display: grid; grid-template-columns: minmax(0, 1fr); grid-auto-rows: max-content; gap: 16px; align-content: start; }
  .body.flush { padding: 0; gap: 0; }
</style>
