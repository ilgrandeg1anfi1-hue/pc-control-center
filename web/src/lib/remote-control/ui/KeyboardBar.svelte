<script lang="ts">
  // The keys a phone's keyboard does not have: one row, and the ones to move and edit behind "…".
  import { t } from '../../i18n'
  import Icon from '../../Icon.svelte'
  import { leave, seg } from '../../motion'
  import { textDiff } from '../keyboard'
  import type { ModifierId, ModifierState } from '../types'

  let { open, wide = false, modifiers, listening, onClose, onCycleMod, onKey, onText, onCopy, onPaste, onUndo, onDictate }: {
    open: boolean
    /** A phone on its side: no height for a second row, but room for the arrows in the first. */
    wide?: boolean
    modifiers: Record<ModifierId, ModifierState>
    listening: boolean
    onClose: () => void
    onCycleMod: (id: ModifierId) => void
    onKey: (code: string) => void
    onText: (text: string) => void
    onCopy: () => void
    onPaste: () => void
    onUndo: () => void
    onDictate: () => void
  } = $props()

  let inputEl: HTMLTextAreaElement
  // The field keeps a sentinel before the caret: Android sends nothing for ⌫ on an empty one. Every change is compared with
  // the previous text, so autocorrect and IME composition reach the PC as the deletions and insertions they really are.
  const SENTINEL = '··'
  let prev = SENTINEL
  let composing = false
  let tidy = 0
  let more = $state(false)

  /** Must run inside the tap itself: iOS opens its keyboard only then. That is why the field is always in the page. */
  export function focus() {
    resetField()
    inputEl.focus({ preventScroll: true })
  }
  export function blur() { inputEl.blur() }

  function handleBeforeInput(e: InputEvent) {
    if (e.inputType === 'insertLineBreak' || e.inputType === 'insertParagraph') {
      e.preventDefault()
      onKey('Enter')
    }
  }

  function resetField() {
    prev = SENTINEL
    inputEl.value = SENTINEL
    inputEl.setSelectionRange(SENTINEL.length, SENTINEL.length)
  }

  function handleInput() {
    const now = inputEl.value
    const { removed, added } = textDiff(prev, now)
    prev = now
    for (let i = 0; i < removed; i++) onKey('Backspace')
    if (added) onText(added)
    clearTimeout(tidy)
    if (!composing && !now.startsWith(SENTINEL)) resetField()
    // not while the text is still coming: the phone keyboard's dictation rewrites what it has already typed
    else if (now.length > 40) tidy = window.setTimeout(() => { if (!composing) resetField() }, 5000)
  }

  function handleCompositionEnd() {
    composing = false
    handleInput()
  }

  // the phone put its keyboard away: the bar goes with it. Not for a focus that comes straight back
  function handleBlur() { setTimeout(() => { if (open && document.activeElement !== inputEl) onClose() }, 150) }

  // a held key repeats, as on a real keyboard
  let timer = 0
  let repeated = false
  let repeating = $state('') // the drop of glass stays on it: a finger that drifts must not stop it
  const stop = () => { clearTimeout(timer); repeating = '' }
  function hold(code: string) {
    stop()
    repeated = false
    const again = () => { repeated = true; repeating = code; onKey(code); timer = window.setTimeout(again, 55) }
    timer = window.setTimeout(again, 420)
  }
  $effect(() => () => clearTimeout(tidy))
  // the bar closing or changing rows takes the button away from under the finger: no pointerup comes, and the key would repeat forever
  $effect(() => { void open; void wide; void more; return stop })

  const keep = (e: PointerEvent) => e.preventDefault() // the focus stays in the field, or the phone's keyboard would close
</script>

{#snippet key(code: string, label: string, icon = '')}
  <button type="button" aria-label={icon ? label : undefined} data-hold={repeating === code || null} onpointerdown={e => { keep(e); hold(code) }} onpointerup={stop} onpointercancel={() => { stop(); repeated = false }} onpointerleave={stop}
    onclick={() => { if (!repeated) onKey(code); repeated = false }}>{#if icon}<Icon name={icon} size={20} stroke={2.1} />{:else}<span>{label}</span>{/if}</button>
{/snippet}
{#snippet mod(id: ModifierId, label: string)}
  <button type="button" class:latched={modifiers[id] === 'latched'} class:locked={modifiers[id] === 'locked'} aria-pressed={modifiers[id] !== 'off'} onpointerdown={keep} onclick={() => onCycleMod(id)}><span>{label}</span></button>
{/snippet}
{#snippet command(icon: string, label: string, run: () => void)}<button type="button" aria-label={label} onpointerdown={keep} onclick={run}><Icon name={icon} size={20} stroke={2} /></button>{/snippet}
{#snippet mic()}<button type="button" class:locked={listening} aria-label={t('Dictation')} aria-pressed={listening} onpointerdown={keep} onclick={onDictate}><Icon name="mic" size={20} stroke={2} /></button>{/snippet}

<!-- a 1 px field: the phone keyboard types here -->
<textarea
  bind:this={inputEl}
  class="kb-bridge"
  tabindex="-1"
  autocapitalize="off"
  autocomplete="off"
  autocorrect="off"
  spellcheck="false"
  aria-label={t('Text for the PC')}
  oncompositionstart={() => { composing = true }}
  oncompositionend={handleCompositionEnd}
  onbeforeinput={handleBeforeInput}
  oninput={handleInput}
  onblur={handleBlur}
></textarea>

{#if open}
  <div class="kb-glass glass-bar" data-own class:wide use:seg={'press'} out:leave={{ y: 32, scale: 1 }} role="toolbar" aria-label={t('Remote keyboard')}>
    {#if more && !wide}
      <div class="keys more">
        {@render mod('shift', 'Shift')}{@render command('copy', t('Copy'), onCopy)}{@render key('Home', 'Home')}{@render key('ArrowUp', t('Up arrow'), 'aup')}{@render key('End', t('End'))}{@render key('PageUp', t('PgUp'))}{@render key('Delete', t('Del'))}
        {@render mic()}{@render command('paste', t('Paste'), onPaste)}{@render key('ArrowLeft', t('Left arrow'), 'aleft')}{@render key('ArrowDown', t('Down arrow'), 'adown')}{@render key('ArrowRight', t('Right arrow'), 'aright')}{@render key('PageDown', t('PgDn'))}{@render command('undo', t('Undo'), onUndo)}
      </div>
    {/if}
    <div class="keys">
      {@render key('Escape', 'Esc')}{@render key('Tab', 'Tab')}{@render mod('ctrl', 'Ctrl')}{@render mod('alt', 'Alt')}{@render mod('win', 'Win')}
      {#if wide}
        {@render key('ArrowLeft', t('Left arrow'), 'aleft')}{@render key('ArrowUp', t('Up arrow'), 'aup')}{@render key('ArrowDown', t('Down arrow'), 'adown')}{@render key('ArrowRight', t('Right arrow'), 'aright')}{@render key('Delete', t('Del'))}{@render mic()}
      {:else}
        <button type="button" class:latched={more} aria-label={t('More keys')} aria-expanded={more} onpointerdown={keep} onclick={() => (more = !more)}><Icon name="more" size={20} /></button>
      {/if}
      <button type="button" class="off" aria-label={t('Close keyboard')} onclick={onClose}><Icon name="keyboardoff" size={23} stroke={2} /></button>
    </div>
  </div>
{/if}

<style>
  .kb-bridge { position: fixed; left: 0; top: 40%; width: 1px; height: 1px; min-height: 0; opacity: 0; pointer-events: none; border: 0; padding: 0; font-size: 16px; resize: none; }
  .kb-glass { flex: none; position: relative; z-index: 45; display: grid; gap: 6px; padding: 8px max(8px, var(--safe-r)) 8px max(8px, var(--safe-l)); border-radius: 22px 22px 0 0; animation: kb-slide var(--dur-3) var(--settle); }
  .kb-glass:global([inert]) { position: absolute; left: 0; right: 0; bottom: 0; }
  .keys { display: grid; grid-template-columns: repeat(7, minmax(0, 1fr)); gap: 6px; width: 100%; max-width: 620px; margin: 0 auto; }
  .wide .keys { grid-template-columns: repeat(12, minmax(0, 1fr)); max-width: 820px; }
  .more { animation: unfold var(--dur-3) var(--settle); }
  button { min-width: 0; min-height: 44px; padding: 0; border-radius: 13px; background: var(--gloss), var(--surface-3); box-shadow: var(--key-edge); font-size: 13px; font-weight: 600; letter-spacing: -0.02em; }
  /* the drop of glass is over the keys and under what is drawn on them, which grows as under a lens */
  .kb-glass > :global(.lens) { --rise: 1.2 1.24; z-index: 1; border-radius: 13px; }
  button > :global(*) { position: relative; z-index: 2; transition: scale 380ms var(--spring); }
  button:global([data-over]) > :global(*) { scale: 1.25; }
  /* once: until the next key. Again: until it is pressed a third time */
  .latched { color: var(--accent-text); box-shadow: var(--key-edge), inset 0 0 0 1.5px var(--accent); }
  .locked { background: var(--gloss-lit), var(--accent); color: #fff; }
  .off { background: var(--text); color: var(--bg); box-shadow: none; }
  @keyframes kb-slide { from { opacity: 0; transform: translateY(24px); } }
  @keyframes unfold { from { opacity: 0; transform: translateY(14px); } }
</style>
