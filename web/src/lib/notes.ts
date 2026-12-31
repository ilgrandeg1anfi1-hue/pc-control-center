// What is new in a version, from the text of its release: the part in this language, as titles, points and paragraphs.
export type Piece = { text: string; bold: boolean }
export type Block = { kind: 'title' | 'point' | 'text'; pieces: Piece[] }

/** The release is in English, then "## Italiano" with the same in Italian, then the downloads: those are for who reads it on GitHub. */
export function notes(md: string, lang: string): Block[] {
  const [english, italian] = md.replace(/\r/g, '').split(/^### Download\b.*$/m)[0].split(/^## Italiano\s*$/m)
  return ((lang === 'it' && italian) || english).split('\n').map(l => l.trim()).filter(Boolean).map(l => {
    const [, mark, rest] = l.match(/^(#+|[-*](?=\s))?\s*(.*)$/)!
    const pieces = rest.replace(/`([^`]*)`/g, '$1').replace(/\[([^\]]*)\]\([^)]*\)/g, '$1').split('**')
      .map((text, i) => ({ text, bold: i % 2 === 1 })).filter(p => p.text)
    return { kind: !mark ? 'text' : mark[0] === '#' ? 'title' : 'point', pieces }
  })
}
