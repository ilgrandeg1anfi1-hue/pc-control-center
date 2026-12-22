<script lang="ts">
  // Glass panel of the remote desktop: a sheet at the bottom in portrait, a card near its button elsewhere. It grows out of the button that opened it.
  import type { Snippet } from 'svelte'
  import { t } from '../../i18n'
  import { leave, reduce } from '../../motion'
  import { trap } from '../../trap'

  let { title, layout, origin, onClose, actions, children }: {
    title: string
    layout: 'portrait' | 'landscape' | 'wide'
    origin: { x: number; y: number } | null
    onClose: () => void
    actions?: Snippet
    children: Snippet
  } = $props()

  /** Pulled down from its header, or from its content when that is at the top, the panel follows the finger and closes, as on iOS. */
  function pull(node: HTMLElement) {
    const body = node.querySelector<HTMLElement>('.body')!
    let x = 0, y = 0, dy = 0, lastY = 0, lastT = 0, speed = 0
    let state: 'idle' | 'pending' | 'pull' = 'idle'
    const start = (e: TouchEvent) => {
      const el = e.target as HTMLElement
      if (state === 'pull') return end()
      // sliders, and keys being moved, have their own drag
      const own = e.touches.length > 1 || el.closest('input[type=range], select, .editing') || (body.contains(el) && body.scrollTop > 0)
      state = own ? 'idle' : 'pending'
      x = e.touches[0].clientX; y = lastY = e.touches[0].clientY
      dy = speed = 0; lastT = e.timeStamp
    }
    const move = (e: TouchEvent) => {
      if (state === 'idle') return
      const p = e.touches[0]
      if (state === 'pending') {
        const down = p.clientY - y
        if (Math.hypot(p.clientX - x, down) < 6) return
        if (down <= Math.abs(p.clientX - x)) { state = 'idle'; return }
        state = 'pull'
        y = p.clientY // no jump
        node.classList.remove('grow') // a running animation would win over the transform
        node.style.transition = 'none'
      }
      if (e.cancelable) e.preventDefault() // the content does not scroll meanwhile
      dy = Math.max(0, p.clientY - y)
      speed = (p.clientY - lastY) / Math.max(1, e.timeStamp - lastT)
      lastY = p.clientY; lastT = e.timeStamp
      node.style.transform = `translateY(${dy}px)`
    }
    const end = (e?: TouchEvent) => {
      const pulled = state === 'pull'
      state = 'idle'
      if (!pulled) return
      const flick = !!e && e.timeStamp - lastT < 80 && speed > 0.5
      const shut = e?.type === 'touchend' && dy > 12 && (flick || dy > Math.min(140, node.offsetHeight / 3))
      node.style.transition = reduce ? 'none' : `transform ${shut ? 220 : 320}ms var(--ease-drawer)`
      node.style.transform = shut ? `translateY(${innerHeight - node.offsetTop}px)` : ''
      if (shut) setTimeout(() => { node.style.visibility = 'hidden'; onClose() }, reduce ? 0 : 220) // hidden: the leaving animation would start from its place
    }
    node.addEventListener('touchstart', start, { passive: true })
    node.addEventListener('touchmove', move, { passive: false })
    node.addEventListener('touchend', end)
    node.addEventListener('touchcancel', end)
  }

  function grow(node: HTMLElement) {
    if (!origin) return
    const r = node.getBoundingClientRect()
    node.style.transformOrigin = `${origin.x - r.left}px ${origin.y - r.top}px`
    node.classList.add('grow') // measured first: the animation starts scaled down
  }
</script>

<div class="scrim" role="presentation" onclick={onClose}></div>
<div class="panel {layout}" role="dialog" aria-modal="true" aria-label={title} use:grow use:pull use:trap={onClose} out:leave>
  <span class="grab" aria-hidden="true"></span>
  <header>
    <h2>{title}</h2>
    {@render actions?.()}
    <button type="button" class="done" onclick={onClose}>{t('Done')}</button>
  </header>
  <div class="body">{@render children()}</div>
</div>

<style>
  .scrim { position: fixed; inset: 0; z-index: 60; background: rgba(0, 0, 0, 0.28); animation: fade 160ms ease-out; }
  .panel {
    position: fixed;
    z-index: 61;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    color: #fff;
    background: rgba(28, 30, 40, 0.86);
    -webkit-backdrop-filter: blur(36px) saturate(180%);
    backdrop-filter: blur(36px) saturate(180%);
    box-shadow: inset 0 0 0 1px rgba(255, 255, 255, 0.14), inset 0 1px 0 rgba(255, 255, 255, 0.3), 0 18px 50px rgba(0, 0, 0, 0.5);
    border-radius: 28px;
  }
  .panel:global(.grow) { animation: grow 340ms var(--ease-drawer); }
  .panel.portrait { left: 8px; right: 8px; bottom: max(8px, var(--safe-b)); max-height: 78%; max-width: 620px; margin: 0 auto; }
  .panel.landscape { right: max(12px, var(--safe-r)); top: max(8px, var(--safe-t)); bottom: max(8px, var(--safe-b)); width: min(440px, 62%); }
  .panel.wide { left: 0; right: 0; margin: 0 auto; top: 62px; width: min(560px, 94%); max-height: calc(100% - 90px); }
  /* a tablet on its side has the height for a card, not a full-height column */
  @media (min-height: 600px) { .panel.landscape { top: auto; bottom: 84px; max-height: 76%; } }
  .grab { display: none; position: absolute; top: 6px; left: 50%; width: 36px; height: 5px; margin-left: -18px; border-radius: 5px; background: rgba(255, 255, 255, 0.34); }
  header { flex: none; touch-action: none; display: flex; align-items: center; gap: 8px; padding: 14px 14px 10px 20px; }
  @media (pointer: coarse) { .grab { display: block; } header { padding-top: 18px; } }
  h2 { flex: 1; min-width: 0; margin: 0; font-size: 17px; font-weight: 700; letter-spacing: -0.02em; }
  .done { min-height: 36px; padding: 6px 16px; background: rgba(255, 255, 255, 0.92); color: #111; box-shadow: none; font-size: 14px; }
  .body { flex: 1 1 auto; min-height: 0; overflow-y: auto; overscroll-behavior: contain; touch-action: pan-y; padding: 4px 16px 18px; display: grid; gap: 14px; align-content: start; }
  @keyframes grow { from { opacity: 0; transform: scale(0.55); } }
  @keyframes fade { from { opacity: 0; } }
  @media (prefers-reduced-transparency: reduce) { .panel { background: #1c1e28; -webkit-backdrop-filter: none; backdrop-filter: none; } }
</style>
