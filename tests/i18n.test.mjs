// Self-check of the interface's translations. Usage: node tests/i18n.test.mjs
// 1. every literal t('…') key in web/src has an entry in every dictionary of web/src/lib/locales (or the page would mix languages);
// 2. no Italian is left in the sources outside the dictionaries (the interface is English by default);
// 3. so does every sentence the PC puts in its notifications (events.Add in src/Pcc) and in its checks for remote power-on (Add in Wake.cs), with {0}, {1}… for its values;
// 4. and every error it answers with (error = "…", ArgumentException).
import assert from 'node:assert/strict'
import { readFileSync, readdirSync, statSync } from 'node:fs'
import { join, relative } from 'node:path'
import { fileURLToPath } from 'node:url'

const root = fileURLToPath(new URL('../web/', import.meta.url))
const files = []
const walk = d => { for (const f of readdirSync(d)) { const p = join(d, f); if (statSync(p).isDirectory()) { if (f !== 'locales') walk(p) } else if (/\.(svelte|ts|js|html|webmanifest)$/.test(f)) files.push(p) } }
walk(join(root, 'src')); walk(join(root, 'public')); files.push(join(root, 'index.html'))

const locales = Object.fromEntries(readdirSync(join(root, 'src/lib/locales')).map(f => [f.replace('.json', ''), JSON.parse(readFileSync(join(root, 'src/lib/locales', f), 'utf8'))]))
// t('key') or t("key"), the key a plain string literal (JS escapes \' and \" undone)
const call = /\bt\(\s*(?:'((?:[^'\\\n]|\\.)*)'|"((?:[^"\\\n]|\\.)*)")/g
// Italian that is not also English: accented words and common function words, outside comments
const italian = /[àèéìòùÀÈÉÌÒÙ]|\b(il|lo|gli|della|delle|degli|nella|nelle|sul|sulla|alla|alle|dal|dalla|non|per|con|una|uno|sono|anche|questo|questa|già|più|ancora|nessun[oa]?|errore|impossibile|chiudi|annulla|salva|apri|esci|accesso|riprova|attendi)\b/i
const strip = s => s.replace(/<!--[\s\S]*?-->/g, '').replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:'"`\\])\/\/.*$/gm, '$1')
const keys = new Set(), leftovers = []

for (const f of files) {
  const src = readFileSync(f, 'utf8')
  for (const m of src.matchAll(call)) keys.add((m[1] ?? m[2]).replace(/\\(['"\\])/g, '$1'))
  for (const m of src.matchAll(/\btc\(\s*'([^']+)',\s*'((?:[^'\\\n]|\\.)*)'/g)) keys.add(m[2]) // tc(): the plain key is the fallback
  const code = strip(src.replace(/<style[\s\S]*?<\/style>/g, ''))
  code.split('\n').forEach((line, i) => {
    // string literals and markup text only: identifiers such as "con" or "per" in code are not text
    const texts = [...line.matchAll(/'((?:[^'\\]|\\.)*)'|"((?:[^"\\]|\\.)*)"|`((?:[^`\\]|\\.)*)`|>([^<>{}]+)</g)].map(m => m[1] ?? m[2] ?? m[3] ?? m[4])
    const hit = texts.find(s => s && italian.test(s) && !/^[\w./:-]+$/.test(s))
    if (hit) leftovers.push(`${relative(root, f)}:${i + 1}: ${hit.trim().slice(0, 90)}`)
  })
}

// a C# string from its opening quote: [its text, with {0}, {1}… for what it interpolates, and where it ends]
function literal(src, i) {
  let out = '', holes = 0
  const interpolated = src[i] === '$'
  for (i += interpolated ? 2 : 1; src[i] !== '"'; i++) {
    if (src[i] === '\\') out += JSON.parse(`"${src[i]}${src[++i]}"`)
    else if (interpolated && src[i] === '{') { out += `{${holes++}}`; i = close(src, i + 1) - 1 }
    else out += src[i]
  }
  return [out, i + 1, holes]
}
// where the bracket opened just before `i` closes; `found` gets each string on the way that is not inside another one
function close(src, i, found = () => {}) {
  for (let depth = 1; depth;) {
    if (src[i] === '"' || (src[i] === '$' && src[i + 1] === '"')) { const [text, end, holes] = literal(src, i); found(text, holes); i = end; continue }
    if (src[i] === "'") { i = src.indexOf("'", i + 2) + 1; continue } // a char: ',' or '\''
    if ('([{'.includes(src[i])) depth++
    else if (')]}'.includes(src[i])) depth--
    i++
  }
  return i
}
const server = [], lost = []
const cs = d => { for (const f of readdirSync(d)) { const p = join(d, f); if (statSync(p).isDirectory()) { if (!/^(bin|obj)$/.test(f)) cs(p) } else if (f.endsWith('.cs')) server.push(p) } }
cs(fileURLToPath(new URL('../src/Pcc/', import.meta.url)))
let events = 0, errors = 0
for (const f of server) {
  const src = readFileSync(f, 'utf8').replace(/^\s*\/\/.*$/gm, '')
  for (const m of src.matchAll(f.endsWith('Wake.cs') ? /\b(?:events\.)?Add\(/g : /\b(?:events\.Add|Fire|Eval)\(/g)) {
    const sentences = []
    const end = close(src, m.index + m[0].length, (text, holes) => { if (text.includes(' ')) sentences.push([text, holes]) })
    for (const [text] of sentences) { events++; keys.add(text) }
    // "a ? $"…{x}" : $"…"" is a plain string for the compiler: its values would no longer be apart
    if (sentences.length > 1 && sentences.some(s => s[1]) && !src.slice(m.index, end).includes('(EventText)')) lost.push(`${relative(root, f)}: ${sentences[0][0]}`)
  }
}
for (const f of server) {
  const src = readFileSync(f, 'utf8').replace(/^\s*\/\/.*$/gm, '')
  for (const m of src.matchAll(/(?:\berror = |\bnew ArgumentException\()(?=\$?")/g)) {
    const [text, end] = literal(src, m.index + m[0].length)
    if (!/^[A-Z{].* /.test(text) || f.endsWith('H264Decoder.cs')) continue // a code ("confirm"), or for whoever writes the code
    errors++; keys.add(/: $/.test(text) && /^\s*\+/.test(src.slice(end)) ? text + '{0}' : text)
  }
}
assert.ok(errors > 50, `only ${errors} errors found in src/Pcc: the search is broken`)
assert.ok(events > 50, `only ${events} sentences found in src/Pcc: the search is broken`)
assert.deepEqual(lost, [], `these need an (EventText) cast:\n${lost.join('\n')}`)

const missing = Object.entries(locales).flatMap(([l, d]) => [...keys].filter(k => !(k in d)).map(k => `${l}: ${k}`))
console.log(`${keys.size} keys, ${Object.keys(locales).length} dictionaries, ${files.length} files`)
assert.deepEqual(missing, [], `keys without a translation:\n${missing.join('\n')}`)
assert.deepEqual(leftovers, [], `Italian left in the sources:\n${leftovers.join('\n')}`)
console.log('ok   i18n')
