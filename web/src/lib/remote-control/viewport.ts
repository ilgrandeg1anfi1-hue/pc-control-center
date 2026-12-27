import type { Rect, ViewportTransform } from './types'

/**
 * Pure coordinate transformation engine (zero DOM dependencies).
 * Maps client CSS pixels <-> rendered video content rect <-> normalized desktop [0..1]
 * accounting for letterboxing/pillarboxing, zoom (Z >= 1), and pan.
 */
export function computeContainedVideoRect(
  container: Rect,
  streamWidth: number,
  streamHeight: number,
  alignTop = false,
): Rect {
  if (container.width <= 0 || container.height <= 0 || streamWidth <= 0 || streamHeight <= 0) {
    return { x: container.x, y: container.y, width: Math.max(0, container.width), height: Math.max(0, container.height) }
  }
  const containerAspect = container.width / container.height
  const streamAspect = streamWidth / streamHeight

  let width: number
  let height: number
  if (streamAspect > containerAspect) {
    width = container.width
    height = container.width / streamAspect
  } else {
    height = container.height
    width = container.height * streamAspect
  }

  const x = container.x + (container.width - width) / 2
  const y = alignTop ? container.y : container.y + (container.height - height) / 2
  return { x, y, width, height }
}

/** A zoomed picture can be pulled this far inside the view: just enough for its corners to come out from under the keys at the sides. */
const SLACK = 0.17
/** Five times the width of the view: the picture itself can be a stamp in it, on its side and with the phone's keyboard up. */
const mostZoom = (videoRect: Rect, view: Rect) => 5 * Math.max(1, view.width / Math.max(1, videoRect.width))

export function clampTransform(videoRect: Rect, t: ViewportTransform, view: Rect = videoRect): ViewportTransform {
  const zoom = Math.max(1, Math.min(mostZoom(videoRect, view), Number.isFinite(t.zoom) ? t.zoom : 1))
  if (zoom <= 1.001) return { zoom: 1, panX: 0, panY: 0 }
  const slack = SLACK * Math.min(1, zoom - 1) // none at 1×: the picture settles back in place without a jump
  const clamp = (pan: number, start: number, size: number, vStart: number, vSize: number) => {
    const max = Math.max(0, vStart + slack * vSize - start)
    const min = Math.min(size * (1 - zoom), vStart + (1 - slack) * vSize - start - size * zoom)
    return Math.max(min, Math.min(max, Number.isFinite(pan) ? pan : 0))
  }
  return {
    zoom,
    panX: clamp(t.panX, videoRect.x, videoRect.width, view.x, view.width),
    panY: clamp(t.panY, videoRect.y, videoRect.height, view.y, view.height),
  }
}

export function clientToNorm(
  clientX: number,
  clientY: number,
  videoRect: Rect,
  transform: ViewportTransform,
): { u: number; v: number } {
  const w = Math.max(1, videoRect.width * transform.zoom)
  const h = Math.max(1, videoRect.height * transform.zoom)
  const u = Math.max(0, Math.min(1, (clientX - videoRect.x - transform.panX) / w))
  const v = Math.max(0, Math.min(1, (clientY - videoRect.y - transform.panY) / h))
  return { u, v }
}

/** In the empty room around the picture, further than a finger that aimed at its edge can miss it. */
export function beside(x: number, y: number, videoRect: Rect, t: ViewportTransform): boolean {
  const left = videoRect.x + t.panX, top = videoRect.y + t.panY
  return x < left - BAND || x > left + videoRect.width * t.zoom + BAND || y < top - BAND || y > top + videoRect.height * t.zoom + BAND
}

/** A finger is never reported on the last pixels of the device: within EDGE of them it means the edge. The gap closes over BAND, so nothing jumps. */
const EDGE = 3
const BAND = 24

/** Stretches a touched point towards the edges of the picture that lie on the edge of the view. Where there is room beyond them the finger can get there by itself. */
export function reachEdge(p: { u: number; v: number }, videoRect: Rect, t: ViewportTransform, view: Rect): { u: number; v: number } {
  const pull = (d: number, room: number) => {
    const e = room > -0.5 ? EDGE - Math.max(0, room) : 0 // the edge is out of the view: not what the finger is near
    return e > 0 && d < BAND ? Math.max(0, d - e) * BAND / (BAND - e) : d
  }
  const axis = (n: number, start: number, size: number, vStart: number, vSize: number) => {
    const d = pull(n * size, start - vStart)
    return Math.max(0, Math.min(1, 1 - pull(size - d, vStart + vSize - start - size) / Math.max(1, size)))
  }
  return {
    u: axis(p.u, videoRect.x + t.panX, videoRect.width * t.zoom, view.x, view.width),
    v: axis(p.v, videoRect.y + t.panY, videoRect.height * t.zoom, view.y, view.height),
  }
}

export function normToClient(
  u: number,
  v: number,
  videoRect: Rect,
  transform: ViewportTransform,
): { x: number; y: number } {
  const x = videoRect.x + transform.panX + Math.max(0, Math.min(1, u)) * videoRect.width * transform.zoom
  const y = videoRect.y + transform.panY + Math.max(0, Math.min(1, v)) * videoRect.height * transform.zoom
  return { x, y }
}

export function zoomAroundPoint(
  videoRect: Rect,
  current: ViewportTransform,
  factor: number,
  anchorX: number,
  anchorY: number,
  view: Rect = videoRect,
): ViewportTransform {
  const nextZoom = Math.max(1, Math.min(mostZoom(videoRect, view), current.zoom * factor))
  if (Math.abs(nextZoom - current.zoom) < 0.001) return current
  return clampTransform(videoRect, zoomFreely(videoRect, current, nextZoom / current.zoom, anchorX, anchorY), view)
}

/** The same without limits: what the fingers ask for. */
export function zoomFreely(videoRect: Rect, current: ViewportTransform, factor: number, anchorX: number, anchorY: number): ViewportTransform {
  const zoom = Math.max(0.1, Math.min(60, current.zoom * factor)), k = zoom / current.zoom
  const x = anchorX - videoRect.x, y = anchorY - videoRect.y
  return { zoom, panX: x - (x - current.panX) * k, panY: y - (y - current.panY) * k }
}

/** What is shown while the fingers ask for more than the limits allow: the picture follows less and less, and rests at `rest` when they lift. */
export function stretch(videoRect: Rect, view: Rect, rest: ViewportTransform, asked: ViewportTransform): ViewportTransform {
  const band = (over: number, size: number) => (over * size * 0.55) / (size + 0.55 * Math.abs(over))
  const zoom = rest.zoom * Math.exp(band(Math.log(asked.zoom / rest.zoom), 1))
  const axis = (restPan: number, askedPan: number, size: number, viewSize: number) => {
    const over = askedPan + (size * asked.zoom) / 2 - (restPan + (size * rest.zoom) / 2) // from centre to centre
    return restPan + (size * (rest.zoom - zoom)) / 2 + band(over, viewSize)
  }
  return { zoom, panX: axis(rest.panX, asked.panX, videoRect.width, view.width), panY: axis(rest.panY, asked.panY, videoRect.height, view.height) }
}

export function panBy(videoRect: Rect, current: ViewportTransform, dx: number, dy: number, view: Rect = videoRect): ViewportTransform {
  if (current.zoom <= 1.001) return { zoom: 1, panX: 0, panY: 0 }
  return clampTransform(videoRect, {
    zoom: current.zoom,
    panX: current.panX + dx,
    panY: current.panY + dy,
  }, view)
}

/** Pans a zoomed view just enough to keep the pointer inside the visible area, clear of the keys along its edges. */
export function followPoint(videoRect: Rect, view: Rect, current: ViewportTransform, u: number, v: number): ViewportTransform {
  if (current.zoom <= 1.001) return current
  const p = normToClient(u, v, videoRect, current)
  const mx = Math.min(155, view.width / 5) // on its side: a notch and a column of keys
  const my = Math.min(80, view.height / 4)
  const dx = Math.max(0, view.x + mx - p.x) - Math.max(0, p.x - (view.x + view.width - mx))
  const dy = Math.max(0, view.y + my - p.y) - Math.max(0, p.y - (view.y + view.height - my))
  return dx || dy ? panBy(videoRect, current, dx, dy, view) : current
}

/** The view with a point of the PC in its middle. */
export function centreOn(videoRect: Rect, view: Rect, zoom: number, u: number, v: number): ViewportTransform {
  return clampTransform(videoRect, {
    zoom,
    panX: view.x + view.width / 2 - videoRect.x - u * videoRect.width * zoom,
    panY: view.y + view.height / 2 - videoRect.y - v * videoRect.height * zoom,
  }, view)
}

export function isInsideRect(x: number, y: number, r: Rect): boolean {
  return x >= r.x && x <= r.x + r.width && y >= r.y && y <= r.y + r.height
}

/** Ensures normalized coordinates map correctly onto negative-offset virtual desktop bounds. */
export function normToVirtualDesktop(
  u: number,
  v: number,
  vx: number,
  vy: number,
  vw: number,
  vh: number,
): { x: number; y: number } {
  return {
    x: vx + Math.round(Math.max(0, Math.min(1, u)) * Math.max(1, vw - 1)),
    y: vy + Math.round(Math.max(0, Math.min(1, v)) * Math.max(1, vh - 1)),
  }
}
