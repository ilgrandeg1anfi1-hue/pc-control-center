/** The text of a file as Windows wrote it: UTF-8, UTF-16 with its mark, or the old one byte per letter of programs from before.
 *  It may stop in the middle of a letter: the last one, cut short, does not count. */
export function decode(bytes: Uint8Array): string {
  const mark = bytes[0] === 0xff && bytes[1] === 0xfe ? 'utf-16le' : bytes[0] === 0xfe && bytes[1] === 0xff ? 'utf-16be' : 'utf-8'
  try { return new TextDecoder(mark, { fatal: true }).decode(bytes, { stream: true }) } catch { return new TextDecoder('windows-1252').decode(bytes) }
}
