<script lang="ts">
  // The PC's state at a glance, with the one action that matters now. Used by the dashboard and the offline screen.
  import type { Snippet } from 'svelte'
  import Icon from './Icon.svelte'
  let { state, title, detail = '', children }: { state: 'online' | 'paused' | 'offline' | 'waking'; title: string; detail?: string; children?: Snippet } = $props()
</script>

<section class="capsule {state}" aria-live="polite">
  <div class="head">
    <span class="ring" aria-hidden="true"><Icon name={state === 'paused' ? 'pause' : 'power'} size={22} stroke={2.2} /></span>
    <div class="text">
      <h2>{title}</h2>
      {#if detail}<p>{detail}</p>{/if}
    </div>
  </div>
  {#if children}<div class="actions">{@render children()}</div>{/if}
</section>

<style>
  .capsule {
    --s: var(--ok);
    /* the actions sit beside the state when they fit, under it when they don't */
    display: flex; flex-wrap: wrap; align-items: center; gap: 14px; padding: 16px; border-radius: var(--radius-xl);
    background: var(--surface); box-shadow: var(--edge);
  }
  .paused { --s: var(--warn); }
  .offline { --s: var(--text-3); }
  .waking { --s: var(--accent); }
  .head { flex: 1 1 320px; display: flex; align-items: center; gap: 14px; min-width: 0; }
  .ring {
    position: relative; width: 48px; height: 48px; flex-shrink: 0; border-radius: 50%; display: grid; place-items: center; color: var(--s);
    /* a flat disc of the state's hue: the state reads from the color, not from a glow */
    background: color-mix(in srgb, var(--s) 14%, transparent); transition: color var(--dur-3) var(--ease), background-color var(--dur-3) var(--ease);
  }
  /* online: a slow breath of light, the only ambient motion in the app (stops with reduced motion) */
  /* transform and opacity only: composited, no repaint per frame */
  .online .ring::before { content: ''; position: absolute; inset: 0; border-radius: 50%; border: 1.5px solid var(--s); opacity: 0; animation: breathe 3.6s var(--ease-out) infinite; }
  @keyframes breathe { 0% { transform: scale(1); opacity: 0.55; } 60%, 100% { transform: scale(1.4); opacity: 0; } }
  /* waking: an arc runs around the ring until the PC answers (it answers the user's "Turn on") */
  .waking .ring::after {
    content: ''; position: absolute; inset: -4px; border-radius: 50%;
    background: conic-gradient(var(--s) 0 22%, transparent 22%);
    -webkit-mask: radial-gradient(farthest-side, transparent calc(100% - 2.5px), #000 calc(100% - 2px));
    mask: radial-gradient(farthest-side, transparent calc(100% - 2.5px), #000 calc(100% - 2px));
    animation: spin 1.1s linear infinite;
  }
  @keyframes spin { to { transform: rotate(1turn); } }
  .text { flex: 1; min-width: 0; }
  h2 { font-size: min(var(--fs-t3), 5vw); font-weight: 680; letter-spacing: -0.02em; }
  p { font-size: var(--fs-sub); color: var(--text-2); margin-top: 1px; }
  .actions { flex: 1 1 auto; display: flex; justify-content: flex-end; gap: 8px; flex-wrap: wrap; }
  .actions > :global(button) { flex: 1 1 auto; }
  .actions > :global(.seg) { flex: 1 1 100%; }
  @media (prefers-reduced-motion: reduce) {
    .online .ring::before { animation: none; }
    .waking .ring::after { animation: none; background: conic-gradient(var(--s) 0 100%); opacity: 0.5; }
  }
</style>
