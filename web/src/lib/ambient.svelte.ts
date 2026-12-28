// The room's color: three tones sampled from the PC's screen preview, toned down to an ambience.
// Kept in localStorage so the next visit opens in the same light instead of flashing from neutral.

type Tones = [string, string, string]
/** A grey or black screen, as most dark windows are, has no colour to give: the room is blue. */
const lively = (tone: string) => parseInt(tone.split(' ')[1]) < 20 ? 'hsl(216 55% 30%)' : tone
const saved = (() => { try { return (JSON.parse(localStorage.getItem('ambient') ?? 'null') as Tones | null)?.map(lively) as Tones ?? null } catch { return null } })()
export const ambient = $state<{ tones: Tones | null }>({ tones: saved })

function hsl(r: number, g: number, b: number): [number, number, number] {
  r /= 255; g /= 255; b /= 255
  const max = Math.max(r, g, b), min = Math.min(r, g, b), l = (max + min) / 2
  if (max === min) return [0, 0, l]
  const d = max - min, s = l > 0.5 ? d / (2 - max - min) : d / (max + min)
  const h = max === r ? (g - b) / d + (g < b ? 6 : 0) : max === g ? (b - r) / d + 2 : (r - g) / d + 4
  return [h * 60, s, l]
}

/** Samples a screen image into three ambient tones (top-left, center, bottom-right). Cheap: an 8x5 bitmap. */
export async function sampleAmbient(blob: Blob) {
  try {
    const bmp = await createImageBitmap(blob, { resizeWidth: 8, resizeHeight: 5, resizeQuality: 'medium' })
    const c = document.createElement('canvas')
    c.width = 8; c.height = 5
    const ctx = c.getContext('2d', { willReadFrequently: true })!
    ctx.drawImage(bmp, 0, 0)
    bmp.close()
    const px = ctx.getImageData(0, 0, 8, 5).data
    const avg = (x0: number, y0: number, x1: number, y1: number) => {
      let r = 0, g = 0, b = 0, n = 0
      for (let y = y0; y < y1; y++) for (let x = x0; x < x1; x++) { const i = (y * 8 + x) * 4; r += px[i]; g += px[i + 1]; b += px[i + 2]; n++ }
      return hsl(r / n, g / n, b / n)
    }
    // an ambience, not a wallpaper: saturation capped, lightness pinned low
    const tone = ([h, s, l]: [number, number, number]) => lively(`hsl(${Math.round(h)} ${Math.round(Math.min(s, 0.62) * 100)}% ${Math.round(Math.max(0.18, Math.min(l, 0.42)) * 100)}%)`)
    const tones: Tones = [tone(avg(0, 0, 4, 3)), tone(avg(2, 1, 6, 4)), tone(avg(4, 2, 8, 5))]
    ambient.tones = tones
    localStorage.setItem('ambient', JSON.stringify(tones))
  } catch { /* no createImageBitmap or a broken image: the room keeps its last light */ }
}

/** The average color of an image (album art), toned like the room: for a card that takes its cover's light. */
export function averageTone(img: HTMLImageElement): string | null {
  try {
    const c = document.createElement('canvas')
    c.width = c.height = 4
    const ctx = c.getContext('2d', { willReadFrequently: true })!
    ctx.drawImage(img, 0, 0, 4, 4)
    const px = ctx.getImageData(0, 0, 4, 4).data
    let r = 0, g = 0, b = 0
    for (let i = 0; i < px.length; i += 4) { r += px[i]; g += px[i + 1]; b += px[i + 2] }
    const [h, s, l] = hsl(r / 16, g / 16, b / 16)
    return `hsl(${Math.round(h)} ${Math.round(Math.min(s, 0.7) * 100)}% ${Math.round(Math.max(0.3, Math.min(l, 0.55)) * 100)}%)`
  } catch { return null }
}
