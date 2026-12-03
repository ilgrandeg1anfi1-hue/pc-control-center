<script lang="ts">
  import { navigate, live } from '../lib/state.svelte'
  import Icon from '../lib/Icon.svelte'
  let { items }: { items: { path: string; icon: string; label: string }[] } = $props()
</script>

<div class="page">
  <div class="page-head"><h1>Altro</h1></div>
  <div class="group">
    {#each items as item}
      <a class="row" href={item.path} onclick={e => { e.preventDefault(); navigate(item.path) }}>
        <span class="ic"><Icon name={item.icon} size={20} /></span>
        <span class="grow">{item.label}</span>
        {#if item.path === '/notifications' && live.unread > 0}<span class="badge bad">{live.unread}</span>{/if}
        <span class="faint"><Icon name="chevron" size={18} /></span>
      </a>
    {/each}
  </div>
</div>

<style>
  .ic { width: 30px; height: 30px; border-radius: 8px; background: var(--accent); color: #fff; display: grid; place-items: center; }
  a.row { color: var(--text); }
</style>
