<script lang="ts">
  // A number that glides to its new value, with its unit set smaller (Apple-style figures).
  import { Tween } from 'svelte/motion'
  import { cubicOut } from 'svelte/easing'
  let { value, unit = '', digits = 0 }: { value: number | null | undefined; unit?: string; digits?: number } = $props()
  const reduce = matchMedia('(prefers-reduced-motion: reduce)').matches
  const t = new Tween(0, { duration: reduce ? 0 : 500, easing: cubicOut })
  $effect(() => { if (value != null) t.target = value })
</script>

{#if value == null}–{:else}<span class="num">{t.current.toFixed(digits).replace('.', ',')}</span>{#if unit}<span class="unit">{unit}</span>{/if}{/if}

<style>
  .unit { font-size: 0.5em; font-weight: 600; margin-left: 0.08em; opacity: 0.75; letter-spacing: 0; }
</style>
