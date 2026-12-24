<script lang="ts">
  import { t } from '../../i18n'
  import Icon from '../../Icon.svelte'
  import { textDiff } from '../keyboard'
  import type { ModifierId, ModifierState } from '../types'

  let { open, oneRow = false, modifiers, listening, onClose, onCycleMod, onKey, onText, onPaste, onDictate }: {
    open: boolean
    oneRow?: boolean
    modifiers: Record<ModifierId, ModifierState>
    listening: boolean
    onClose: () => void
    onCycleMod: (id: ModifierId) => void
    onKey: (code: string) => void
    onText: (text: string) => void
    onPaste: () => void
    onDictate: () => void
  } = $props()

  let inputEl: HTMLTextAreaElement
  // The field keeps a sentinel before the caret: Android sends nothing for ⌫ on an empty one. Every change is compared with
  // the previous text, so autocorrect and IME composition reach the PC as the deletions and insertions they really are.
  const SENTINEL = '··'
  let prev = SENTINEL
  let composing = false
  let tidy = 0
  let focused = $state(false) // the phone's keyboard is up: no need of the key that opens it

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

  // a held key repeats, as on a real keyboard
  let timer = 0
  let repeated = false
  const stop = () => clearTimeout(timer)
  function hold(code: string) {
    stop()
    repeated = false
    const again = () => { repeated = true; onKey(code); timer = window.setTimeout(again, 55) }
    timer = window.setTimeout(again, 420)
  }
  $effect(() => () => clearTimeout(tidy))
  // the bar closing or changing rows takes the button away from under the finger: no pointerup comes, and the key would repeat forever
  $effect(() => { void open; void oneRow; return stop })

  const mods: [ModifierId, string][] = [['ctrl', 'Ctrl'], ['alt', 'Alt'], ['shift', 'Shift'], ['win', 'Win']]
  const rest: [string, string, string?][] = [
    ['←', 'ArrowLeft', t('Left arrow')], ['↓', 'ArrowDown', t('Down arrow')], ['↑', 'ArrowUp', t('Up arrow')], ['→', 'ArrowRight', t('Right arrow')],
    [t('Del'), 'Delete'], ['Home', 'Home'], [t('End'), 'End'], [t('PgUp'), 'PageUp'], [t('PgDn'), 'PageDown'], ['Ins', 'Insert'], [t('Menu'), 'ContextMenu'],
    ...Array.from({ length: 12 }, (_, i): [string, string] => [`F${i + 1}`, `F${i + 1}`]),
  ]
</script>

{#snippet key(label: string, code: string, name?: string)}
  <button type="button" class="k-btn" aria-label={name} onpointerdown={e => { e.preventDefault(); hold(code) }} onpointerup={stop} onpointercancel={stop} onpointerleave={stop}
    onclick={() => { if (!repeated) onKey(code); repeated = false }}>{label}</button>
{/snippet}
{#snippet modKeys()}
  {@render key('Esc', 'Escape')}
  {@render key('Tab', 'Tab')}
  {#each mods as [id, label] (id)}
    <button type="button" class="k-btn" class:latched={modifiers[id] === 'latched'} class:locked={modifiers[id] === 'locked'} aria-pressed={modifiers[id] !== 'off'}
      onpointerdown={e => e.preventDefault()} onclick={() => onCycleMod(id)}>{label}</button>
  {/each}
{/snippet}
{#snippet otherKeys()}
  <button type="button" class="k-btn accent" onpointerdown={e => e.preventDefault()} onclick={onPaste}>{t('Paste')}</button>
  {#each rest as [label, code, name] (code)}{@render key(label, code, name)}{/each}
{/snippet}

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
  onfocus={() => (focused = true)}
  onblur={() => (focused = false)}
></textarea>

{#if open}
  <div class="kb-glass" role="toolbar" aria-label={t('Remote keyboard')}>
    <div class="kb-top-row">
      <div class="kb-scroll">{@render modKeys()}{#if oneRow}{@render otherKeys()}{/if}</div>
      <button type="button" class="k-btn" class:locked={listening} aria-label={t('Dictation')} aria-pressed={listening} onpointerdown={e => e.preventDefault()} onclick={onDictate}><Icon name="mic" size={20} /></button>
      {#if !focused}<button type="button" class="k-btn" aria-label={t('Open the phone keyboard')} onpointerdown={e => e.preventDefault()} onclick={focus}><Icon name="keyboard" size={20} /></button>{/if}
      <button type="button" class="k-btn off" aria-label={t('Close keyboard')} onclick={onClose}><Icon name="keyboardoff" size={24} stroke={2} />{t('Close')}</button>
    </div>
    {#if !oneRow}<div class="kb-scroll">{@render otherKeys()}</div>{/if}
  </div>
{/if}

<style>
  .kb-bridge { position: fixed; left: 0; top: 40%; width: 1px; height: 1px; min-height: 0; opacity: 0; pointer-events: none; border: 0; padding: 0; font-size: 16px; resize: none; }
  .kb-glass {
    flex: none;
    position: relative;
    z-index: 45;
    display: grid;
    gap: 7px;
    padding: 8px max(10px, var(--safe-r)) 8px max(10px, var(--safe-l));
    background: rgba(28, 30, 40, 0.78);
    -webkit-backdrop-filter: blur(30px) saturate(180%);
    backdrop-filter: blur(30px) saturate(180%);
    box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.2);
    animation: kb-slide 240ms var(--ease-drawer);
  }
  .kb-top-row { display: flex; align-items: center; gap: 6px; min-width: 0; }
  .kb-scroll { flex: 1 1 auto; min-width: 0; display: flex; gap: 6px; overflow-x: auto; touch-action: pan-x; overscroll-behavior-x: contain; scrollbar-width: none; padding-right: 14px;
    -webkit-mask-image: linear-gradient(to right, #000 calc(100% - 18px), transparent); mask-image: linear-gradient(to right, #000 calc(100% - 18px), transparent); }
  .kb-scroll::-webkit-scrollbar { display: none; }
  .k-btn { flex: none; min-width: 44px; min-height: 44px; padding: 0 11px; border-radius: 13px; background: rgba(255, 255, 255, 0.13); box-shadow: inset 0 1px 0 rgba(255, 255, 255, 0.2); color: #fff; font-size: 14px; font-weight: 600; touch-action: pan-x; }
  .k-btn:active:not(:disabled) { transform: scale(0.92); background: rgba(255, 255, 255, 0.34); }
  .k-btn.accent { background: rgba(255, 255, 255, 0.24); }
  /* the way out: the only light key of the bar */
  .k-btn.off { gap: 6px; padding: 0 14px 0 11px; border-radius: 22px; background: rgba(255, 255, 255, 0.94); box-shadow: 0 2px 12px rgba(0, 0, 0, 0.35); color: #111; font-weight: 700; }
  .k-btn.off:active:not(:disabled) { background: #fff; }
  .k-btn.latched { background: rgba(10, 132, 255, 0.36); box-shadow: inset 0 0 0 1.5px #5eaeff; }
  .k-btn.locked { background: #0a84ff; }
  @keyframes kb-slide { from { opacity: 0; transform: translateY(18px); } }
</style>
