<script lang="ts">
  // How long the call has lasted.
  import { call } from './call.svelte'
  let now = $state(Date.now())
  $effect(() => { const i = setInterval(() => (now = Date.now()), 1000); return () => clearInterval(i) })
  const s = $derived(Math.max(0, Math.floor((now - call.since) / 1000)))
</script>

{Math.floor(s / 60)}:{String(s % 60).padStart(2, '0')}
