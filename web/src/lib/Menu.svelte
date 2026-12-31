<script lang="ts">
  // The app's menu: glass that grows out of the button, or of the point held down; a finger already down can slide onto an entry and let go there.
  import { cubicOut } from 'svelte/easing'
  import { menu, type Entry } from './popup.svelte'
  import { Mover, reduce, tick } from './motion'
  import { trap } from './trap'
  import { t } from './i18n'
  import Icon from './Icon.svelte'

  const close = () => (menu.open = null)
  function choose(e: Entry) { if (e.disabled || !menu.open?.entries.includes(e)) return; close(); e.run() } // once: a click may still follow
  let over = $state(-1)
  let held = false // the finger that opened it has not been lifted
  let fresh = true // a press or a key since it opened: the click of the long press that opened it chooses nothing and closes nothing

  /** Beside its button, on the side with room, and out of the edges; it opens from the button's middle. */
  function place(node: HTMLElement) {
    const { at } = menu.open!, w = node.offsetWidth, h = node.offsetHeight, gap = 8, W = innerWidth, H = innerHeight
    const mid = (at.left + at.right) / 2, left = Math.min(W - w - gap, Math.max(gap, mid > W / 2 ? at.right - w : at.left))
    const below = at.bottom + 6 + h < H - gap || at.top < H / 2, top = Math.max(gap, Math.min(H - h - gap, below ? at.bottom + 6 : at.top - 6 - h))
    Object.assign(node.style, { left: `${left}px`, top: `${top}px`, transformOrigin: `${mid - left}px ${Math.min(h, Math.max(0, (at.top + at.bottom) / 2 - top))}px` })
    node.style.touchAction = node.scrollHeight > node.clientHeight ? 'pan-y' : 'none'
    const grow = new Mover(1, [[node, k => ({ transform: `scale(${(1 - 0.8 * k).toFixed(4)})`, opacity: String(Math.min(1, (1 - k) * 2)) })]], 0.002)
    if (reduce) node.animate({ opacity: [0, 1] }, 160)
    else grow.to(0, { damping: 0.76, response: 0.3 })
    node.querySelector<HTMLElement>('button:not(:disabled)')?.focus({ preventScroll: true })

    // the finger that opened it is still down: it chooses by letting go
    let slid = false
    held = !menu.open!.from
    fresh = !held
    const under = (e: PointerEvent) => { const b = document.elementFromPoint(e.clientX, e.clientY)?.closest<HTMLElement>('[data-entry]'); return b && node.contains(b) ? Number(b.dataset.entry) : -1 }
    const move = (e: PointerEvent) => { if (e.pointerType === 'mouse') return; const i = under(e); if (i !== over) { over = i; if (i >= 0) { slid = true; tick(5) } } }
    const up = (e: PointerEvent) => { const i = under(e), it = slid && i >= 0 ? menu.open?.entries[i] : null; over = -1; stop(); if (it) choose(it) }
    const cancel = () => { over = -1; stop() }
    const stop = () => { held = false; removeEventListener('pointermove', move); removeEventListener('pointerup', up); removeEventListener('pointercancel', cancel) }
    if (!menu.open!.from) { addEventListener('pointermove', move); addEventListener('pointerup', up); addEventListener('pointercancel', cancel) }
    return { destroy: stop }
  }
  /** The page behind stays still, or the menu would be left away from its button. */
  const still = (e: WheelEvent) => { const n = e.currentTarget as HTMLElement; if (n.scrollHeight <= n.clientHeight) e.preventDefault() }
  function shrink(_: Element) { return { duration: 140, easing: cubicOut, css: (t: number) => (reduce ? `opacity: ${t}` : `opacity: ${t}; transform: scale(${0.3 + 0.7 * t})`) } }
  function keys(e: KeyboardEvent) {
    const all = [...(e.currentTarget as HTMLElement).querySelectorAll<HTMLElement>('button:not(:disabled)')], i = all.indexOf(document.activeElement as HTMLElement)
    const to = e.key === 'ArrowDown' ? i + 1 : e.key === 'ArrowUp' ? i - 1 : e.key === 'Home' ? 0 : e.key === 'End' ? all.length - 1 : null
    if (to === null) return
    e.preventDefault()
    all[(to + all.length) % all.length]?.focus()
  }
</script>

<!-- not for the resize the pages announce when they land (Shell.svelte) -->
<svelte:window onpointerdowncapture={() => (fresh = true)} onkeydowncapture={() => (fresh = true)} onresize={e => { if (e.isTrusted) close() }} onpopstate={close} />

{#if menu.open}
  {@const m = menu.open}
  <!-- the touch that closes it does nothing else -->
  <div class="away" role="presentation" onwheel={still} onclick={() => { if (fresh) close() }} oncontextmenu={e => { e.preventDefault(); if (!held) close() }}></div>
  <div class="menu glass-sheet" role="menu" tabindex="-1" aria-label={m.title ?? t('Menu')} use:place use:trap={close} onwheel={still} onkeydown={keys} out:shrink>
    {#if m.title}<div class="title ellipsis">{m.title}</div>{/if}
    {#each m.entries as e, i}
      {#if e?.head}<div class="head">{e.label}</div>
      {:else if e}
        <button type="button" role={e.checked === undefined ? 'menuitem' : 'menuitemradio'} aria-checked={e.checked} data-entry={i} class:danger={e.danger} class:over={over === i} disabled={e.disabled} onclick={() => { if (fresh) choose(e) }}>
          {#if e.checked !== undefined}<span class="tick">{#if e.checked}<Icon name="check" size={17} stroke={2.4} />{/if}</span>{/if}
          <span class="lbl">{e.label}</span>{#if e.icon}<Icon name={e.icon} size={19} />{/if}
        </button>
      {:else}<div class="line" role="separator"></div>{/if}
    {/each}
  </div>
{/if}

<style>
  .away { position: fixed; inset: 0; z-index: 95; touch-action: none; }
  .menu { position: fixed; z-index: 96; min-width: 220px; max-width: min(320px, calc(100vw - 16px)); max-height: calc(100dvh - 16px); overflow-y: auto; overscroll-behavior: contain; padding: 7px; border-radius: 26px; display: grid; outline: none; }
  .head { padding: 8px 14px 4px; font-size: var(--fs-foot); font-weight: 600; color: var(--text-2); }
  .title { padding: 7px 14px 8px; font-size: var(--fs-foot); color: var(--text-2); border-bottom: 1px solid var(--sep); margin-bottom: 4px; }
  button { justify-content: flex-start; gap: 12px; width: 100%; min-height: 44px; padding: 8px 14px; background: none; border-radius: 19px; font-weight: 480; font-size: var(--fs-body); text-align: left; }
  .lbl { flex: 1; }
  .tick { width: 18px; display: grid; }
  button.over, button:active:not(:disabled) { background: var(--surface-3); transform: none; }
  @media (hover: hover) and (pointer: fine) { button { min-height: 38px; } button:hover:not(:disabled) { background: var(--surface-3); } }
  .line { height: 1px; margin: 5px 14px; background: var(--sep); }
</style>
