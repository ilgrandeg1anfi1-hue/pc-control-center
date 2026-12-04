<script lang="ts">
  // The PC's state at a glance, with the one action that matters now. Used by the dashboard and the offline screen.
  import type { Snippet } from 'svelte'
  import Icon from './Icon.svelte'
  let { state, title, detail = '', children }: { state: 'online' | 'paused' | 'offline' | 'waking'; title: string; detail?: string; children?: Snippet } = $props()
</script>

<section class="capsule {state}" aria-live="polite">
  <span class="ring" aria-hidden="true"><Icon name={state === 'paused' ? 'pause' : 'power'} size={22} stroke={2.2} /></span>
  <div class="text">
    <h2>{title}</h2>
    {#if detail}<p>{detail}</p>{/if}
  </div>
  {#if children}<div class="actions">{@render children()}</div>{/if}
</section>

<style>
  .capsule {
    --s: var(--ok);
    display: flex; align-items: center; gap: 14px; flex-wrap: wrap; padding: 14px 16px 14px 14px; border-radius: 26px;
    background: radial-gradient(160px 110px at 36px 50%, color-mix(in srgb, var(--s) 20%, transparent), transparent 70%), var(--surface);
    box-shadow: var(--hairline);
  }
  .paused { --s: var(--warn); }
  .offline { --s: var(--text-3); }
  .waking { --s: var(--accent); }
  .ring {
    position: relative; width: 48px; height: 48px; flex-shrink: 0; border-radius: 50%; display: grid; place-items: center; color: var(--s);
    background: color-mix(in srgb, var(--s) 16%, var(--surface));
    box-shadow: inset 0 0.5px 0 rgba(255, 255, 255, 0.25), 0 0 0 1px color-mix(in srgb, var(--s) 30%, transparent), 0 6px 18px -8px var(--s);
  }
  /* waking: an arc runs around the ring until the PC answers (the only motion here, and it answers the user's "Accendi") */
  .waking .ring::after {
    content: ''; position: absolute; inset: -4px; border-radius: 50%;
    background: conic-gradient(var(--s) 0 22%, transparent 22%);
    -webkit-mask: radial-gradient(farthest-side, transparent calc(100% - 2.5px), #000 calc(100% - 2px));
    mask: radial-gradient(farthest-side, transparent calc(100% - 2.5px), #000 calc(100% - 2px));
    animation: spin 1.1s linear infinite;
  }
  @keyframes spin { to { transform: rotate(1turn); } }
  .text { flex: 1; min-width: 150px; }
  h2 { font-size: 19px; font-weight: 650; letter-spacing: -0.015em; }
  p { font-size: 14px; color: var(--text-2); margin-top: 1px; }
  .actions { display: flex; gap: 8px; flex-wrap: wrap; margin-left: auto; }
  @media (prefers-reduced-motion: reduce) { .waking .ring::after { animation: none; background: conic-gradient(var(--s) 0 100%); opacity: 0.5; } }
</style>
