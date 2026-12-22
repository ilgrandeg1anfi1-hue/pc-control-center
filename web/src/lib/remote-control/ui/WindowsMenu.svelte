<script lang="ts">
  import Icon from '../../Icon.svelte'
  import { t } from '../../i18n'

  export type WinItem = { handle: number; title: string; process: string }

  let {
    wins,
    failed,
    onfocus,
    onshow,
    onclose,
    onaction,
  }: {
    wins: WinItem[] | null
    failed: boolean
    onfocus: (w: WinItem) => void
    onshow: (w: WinItem, how: 'min' | 'max') => void
    onclose: (w: WinItem) => void
    onaction: (...codes: string[]) => void
  } = $props()
</script>

<div class="win-actions">
  <button onclick={() => onaction('MetaLeft', 'KeyD')}>{t('Desktop')}</button>
  <button onclick={() => onaction('MetaLeft', 'Tab')}>{t('Task view')}</button>
  <button onclick={() => onaction('MetaLeft', 'KeyE')}>{t('File Explorer')}</button>
</div>
{#if wins === null}
  <p class="small faint">{t('Loading windows…')}</p>
{:else if failed}
  <p class="small faint">{t('List not available: the PC did not respond.')}</p>
{:else if !wins.length}
  <p class="small faint">{t('No open windows.')}</p>
{:else}
  <ul class="wins">
    {#each wins as w (w.handle)}
      <li>
        <button class="win" onclick={() => onfocus(w)}><span class="t">{w.title}</span><span class="small faint">{w.process}</span></button>
        <button class="icon" aria-label={t('Minimize: {title}', { title: w.title })} onclick={() => onshow(w, 'min')}><Icon name="minimize" size={18} /></button>
        <button class="icon" aria-label={t('Maximize: {title}', { title: w.title })} onclick={() => onshow(w, 'max')}><Icon name="fullscreen" size={18} /></button>
        <button class="icon" aria-label={t('Close: {title}', { title: w.title })} onclick={() => onclose(w)}><Icon name="close" size={18} /></button>
      </li>
    {/each}
  </ul>
{/if}

<style>
  .win-actions { display: flex; flex-wrap: wrap; gap: 6px; }
  .win-actions button { background: rgba(255, 255, 255, 0.1); color: #fff; box-shadow: none; min-height: 40px; }
  .wins { list-style: none; margin: 0; padding: 0; display: grid; gap: 2px; }
  .wins li { display: flex; align-items: center; gap: 2px; }
  .wins li :global(button.icon) { color: rgba(255, 255, 255, 0.8); flex-shrink: 0; }
  .wins .win { flex: 1; min-width: 0; display: grid; justify-items: start; justify-content: stretch; gap: 1px; text-align: left; background: none; box-shadow: none; color: #fff; padding: 8px 10px; min-height: 48px; border-radius: 14px; }
  .wins .win .t { max-width: 100%; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 600; }
  @media (hover: hover) and (pointer: fine) {
    .wins .win:hover { background: rgba(255, 255, 255, 0.08); }
  }
  .faint { color: rgba(235, 240, 250, 0.62); }
</style>
