<script lang="ts">
  // The room: a fixed layer behind everything, tinted by the PC's screen (lib/ambient.svelte.ts).
  // Painted once per change: the new light fades in over the last one. Colors that change by
  // themselves (registered, with a transition) would paint the whole screen again at every frame.
  import { fade } from 'svelte/transition'
  import { ambient } from './ambient.svelte'
  import { reduce } from './motion'
  // inside: the backdrop of a page on the move (Shell.svelte), so that it covers the one below without looking like a different room
  let { inside = false }: { inside?: boolean } = $props()
  const look = $derived(ambient.tones?.map((t, i) => `--amb-${i + 1}:${t}`).join(';') ?? '')
  const duration = $derived(inside ? 0 : reduce ? 200 : 1600)
  const stay = (_: Element) => ({ duration }) // it does not fade too: the bare page would show through the two
</script>

{#key look}<div class="ambient" class:inside aria-hidden="true" style={look} in:fade={{ duration }} out:stay></div>{/key}

<style>
  .ambient {
    position: fixed; inset: 0; z-index: -1; pointer-events: none;
    --amb-1: hsl(222 30% 24%); --amb-2: hsl(28 22% 20%); --amb-3: hsl(250 16% 22%);
    background:
      radial-gradient(70vmax 55vmax at -4% -10%, color-mix(in srgb, var(--amb-1) 70%, transparent), transparent 68%),
      radial-gradient(60vmax 50vmax at 104% 112%, color-mix(in srgb, var(--amb-3) 62%, transparent), transparent 66%),
      radial-gradient(48vmax 36vmax at 62% 22%, color-mix(in srgb, var(--amb-2) 34%, transparent), transparent 70%),
      var(--bg);
  }
  .inside { position: absolute; inset: auto; left: var(--ox, 0); top: var(--oy, 0); width: 100vw; height: 100vh; height: 100lvh; }
  .inside::after { display: none; }
  /* a grain finer than a pixel at 3%: it breaks the banding of wide, dark gradients on 8-bit screens */
  .ambient::after {
    content: ''; position: absolute; inset: 0; opacity: 0.035; mix-blend-mode: overlay;
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='160' height='160'%3E%3Cfilter id='n'%3E%3CfeTurbulence type='fractalNoise' baseFrequency='.9' numOctaves='2' stitchTiles='stitch'/%3E%3C/filter%3E%3Crect width='100%25' height='100%25' filter='url(%23n)'/%3E%3C/svg%3E");
  }
  /* light: the same tones, lifted toward white, so the room is a tint and never a stain */
  :global(:root[data-theme='light']) .ambient {
    background:
      radial-gradient(70vmax 55vmax at -4% -10%, color-mix(in oklab, var(--amb-1) 30%, #fff), transparent 68%),
      radial-gradient(60vmax 50vmax at 104% 112%, color-mix(in oklab, var(--amb-3) 24%, #fff), transparent 66%),
      radial-gradient(48vmax 36vmax at 62% 22%, color-mix(in oklab, var(--amb-2) 16%, #fff), transparent 70%),
      var(--bg);
  }
  @media (prefers-reduced-transparency: reduce) { .ambient { background: var(--bg) !important; } .ambient::after { display: none; } }
</style>
