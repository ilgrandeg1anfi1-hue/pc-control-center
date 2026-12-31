<script lang="ts">
  // The one way an error of the PC shows up in place of what was asked for: what happened, and the way to ask again.
  import Icon from './Icon.svelte'
  import { t } from './i18n'
  let { text, onretry }: { text: string; onretry: () => unknown } = $props()
</script>

<div class="failed card" role="alert">
  <Icon name="info" size={20} stroke={2} />
  <span>{t(text)}</span>
  <button class="tinted" onclick={onretry}>{t('Try again')}</button>
</div>

<style>
  .failed { display: flex; align-items: center; gap: 12px; padding: 10px 10px 10px 16px; margin-bottom: 12px; }
  .failed > :global(svg) { color: var(--bad); flex: none; }
  span { flex: 1; min-width: 0; text-align: left; }
</style>
