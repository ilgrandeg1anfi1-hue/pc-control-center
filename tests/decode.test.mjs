// Self-check of how the text files are read. Usage: node tests/decode.test.mjs
import assert from 'node:assert/strict'
import { decode } from '../web/src/lib/decode.ts'

const said = 'Perché è così: 5 €'
assert.equal(decode(Buffer.from(said)), said)
assert.equal(decode(Buffer.from('\ufeff' + said)), said, 'the mark is not a letter')
assert.equal(decode(Buffer.from('\ufeff' + said, 'utf16le')), said)
assert.equal(decode(Buffer.from([0x50, 0x65, 0x72, 0x63, 0x68, 0xe9, 0x20, 0x80])), 'Perché €', 'Windows-1252')
assert.equal(decode(Buffer.from('perché').subarray(0, -1)), 'perch', 'cut in the middle of a letter')
console.log('ok   decode')
