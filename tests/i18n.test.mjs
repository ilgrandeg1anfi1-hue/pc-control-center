// Self-check of the interface's translations. Usage: node tests/i18n.test.mjs
// 1. every literal t('…') key in web/src has an entry in every dictionary of web/src/lib/locales (or the page would mix languages);
// 2. no Italian is left in the sources outside the dictionaries (the interface is English by default).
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

const missing = Object.entries(locales).flatMap(([l, d]) => [...keys].filter(k => !(k in d)).map(k => `${l}: ${k}`))
console.log(`${keys.size} keys, ${Object.keys(locales).length} dictionaries, ${files.length} files`)
assert.deepEqual(missing, [], `keys without a translation:\n${missing.join('\n')}`)
assert.deepEqual(leftovers, [], `Italian left in the sources:\n${leftovers.join('\n')}`)
console.log('ok   i18n')
