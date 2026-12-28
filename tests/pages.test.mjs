// Which page is above which, and where "back" leads. Usage: node tests/pages.test.mjs
import assert from 'node:assert/strict'
import { above, backFrom, depth, filesAt, folderOf, pageOf } from '../web/src/lib/pages.ts'

const dir = p => filesAt(p)
assert.equal(above('/'), null)
assert.equal(above('/files'), null)
assert.equal(above('/monitor/gpu0'), '/')
assert.equal(above('/settings'), '/more')
assert.equal(above('/settings/updates'), '/settings')
assert.equal(above('/desktop/webcam'), '/devices')
assert.equal(above('/desktop'), '/')
// folders: up to the drive, which keeps its backslash, then the list of drives
assert.equal(above(dir('C:\\Users\\x')), dir('C:\\Users'))
assert.equal(above(dir('C:\\Users')), dir('C:\\'))
assert.equal(above(dir('C:\\')), '/files')
assert.equal(folderOf(dir('C:\\100% mine\\a b')), 'C:\\100% mine\\a b')
assert.equal(folderOf('/files/%E0%A4%A'), '') // damaged address
assert.ok(depth(dir('C:\\Users\\x')) > depth(dir('C:\\Users')))
// the tabs of Monitor stay one page, a folder is a page of its own
assert.equal(pageOf('/monitor/cpu'), pageOf('/monitor/ram'))
assert.notEqual(pageOf(dir('C:\\')), pageOf('/files'))
// back: where it was opened from, unless that is not higher up
assert.equal(backFrom('/settings', '/'), '/')
assert.equal(backFrom('/settings', '/power'), '/more')
assert.equal(backFrom('/monitor/ram', '/monitor/cpu'), '/')
assert.equal(backFrom(dir('C:\\Users\\x\\Desktop'), '/files'), '/files')
assert.equal(backFrom(dir('C:\\Users'), dir('C:\\Users\\x')), dir('C:\\'))
assert.equal(backFrom('/'), null)
console.log('ok   pages: what is above, and where back leads')
