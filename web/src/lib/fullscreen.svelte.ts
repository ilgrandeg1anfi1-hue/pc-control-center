// Full screen for the whole app (sidebar, Altro, F11). Remote desktop and Adesso keep their own buttons.
// iPhone Safari has no Fullscreen API: the control is hidden there (Add to Home Screen gives a full-screen app instead).
export const canFullscreen = document.fullscreenEnabled && !!document.documentElement.requestFullscreen
export const screenState = $state({ full: !!document.fullscreenElement })
document.addEventListener('fullscreenchange', () => (screenState.full = !!document.fullscreenElement))

export function toggleFullscreen() {
  if (document.fullscreenElement) document.exitFullscreen().catch(() => {})
  else document.documentElement.requestFullscreen({ navigationUI: 'hide' }).catch(() => {})
}
