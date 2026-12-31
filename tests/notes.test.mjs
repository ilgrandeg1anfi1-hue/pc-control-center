// Self-check of how the notes of a version are read. Usage: node tests/notes.test.mjs
import assert from 'node:assert/strict'
import { notes } from '../web/src/lib/notes.ts'

const md = '- **Fast.** Now `quick`\r\n- Two\r\n\r\n## Italiano\r\n### Novità\r\n- **Veloce.** Ora\r\n\r\n### Download\r\n- **Installer:** run it'
const flat = lang => notes(md, lang).map(b => b.kind + ':' + b.pieces.map(p => (p.bold ? `<${p.text}>` : p.text)).join(''))
assert.deepEqual(flat('en'), ['point:<Fast.> Now quick', 'point:Two'])
assert.deepEqual(flat('it'), ['title:Novità', 'point:<Veloce.> Ora'])
assert.deepEqual(notes('**Bold** first\n- [a link](https://x)', 'it').map(b => b.kind + b.pieces[0].text), ['textBold', 'pointa link'], 'no Italian part: the English one')
console.log('ok   notes')
