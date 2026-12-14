#!/usr/bin/env node
// Generates ready-to-shoot TikTok automation bundles (PowerShell demo runner, edge-tts voiceover commands,
// ASS high-retention subtitle templates, and posting sheet) from scripts/tiktok/scenarios.json.
// Usage: node scripts/tiktok/generate-hook-pack.mjs [--out <dir>]

import { mkdirSync, readFileSync, writeFileSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const args = process.argv.slice(2)
const outIdx = args.indexOf('--out')
const outDir = resolve(outIdx >= 0 && args[outIdx + 1] ? args[outIdx + 1] : join(here, 'generated'))
const config = JSON.parse(readFileSync(join(here, 'scenarios.json'), 'utf8'))

mkdirSync(outDir, { recursive: true })

function fmtAssTime(sec) {
  const h = Math.floor(sec / 3600)
  const m = Math.floor((sec % 3600) / 60)
  const s = Math.floor(sec % 60)
  const cs = Math.round((sec - Math.floor(sec)) * 100)
  return `${h}:${String(m).padStart(2, '0')}:${String(s).padStart(2, '0')}.${String(cs).padStart(2, '0')}`
}

function buildAss(scenario) {
  const header = `[Script Info]
ScriptType: v4.00+
PlayResX: 1080
PlayResY: 1920
WrapStyle: 2

[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Hook,Segoe UI,74,&H00FFFFFF,&H0000D7FF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,1,5,2,5,80,80,380,1
Style: Body,Segoe UI,64,&H00FFFFFF,&H0000D7FF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,1,4,2,2,90,90,460,1

[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
`
  const lines = scenario.voiceover.map((seg, i) => {
    const start = seg.t
    const end = scenario.voiceover[i + 1]?.t ?? start + 4.0
    const style = i === 0 ? 'Hook' : 'Body'
    const text = seg.text.replace(/\r?\n/g, ' ')
    return `Dialogue: 0,${fmtAssTime(start)},${fmtAssTime(end)},${style},,0,0,0,,${text}`
  })
  return header + lines.join('\n') + '\n'
}

const summary = ['# TikTok High-Retention Production Pack', '']

for (const sc of config.scenarios) {
  const dir = join(outDir, sc.id)
  mkdirSync(dir, { recursive: true })

  const fullText = sc.voiceover.map(v => v.text).join(' ')
  writeFileSync(join(dir, 'voiceover.txt'), fullText + '\n', 'utf8')
  writeFileSync(join(dir, 'subtitles.ass'), buildAss(sc), 'utf8')
  writeFileSync(join(dir, 'caption.txt'), `${sc.caption}\n\nPinned comment:\n${sc.ctaComment}\n`, 'utf8')

  const ps1 = [
    '# Auto-generated live demo runner for scenario: ' + sc.id,
    '# Prerequisite: PC Control Center running + `pcc token create tiktok --scopes read,control --save`',
    '$ErrorActionPreference = "Continue"',
    ...sc.pccSequence.flatMap(cmd => [
      `Write-Host ">> ${cmd}" -ForegroundColor Cyan`,
      cmd,
      'Start-Sleep -Milliseconds 1200',
    ]),
    '',
    '# Generate conversational voiceover (requires: pip install edge-tts)',
    `# edge-tts --voice "${config.defaults.voice}" --rate "${config.defaults.rate}" --file "${join(dir, 'voiceover.txt')}" --write-media "${join(dir, 'voice.mp3')}"`,
    '',
    '# Burn safe-zone subtitles + mix voiceover onto recorded 9:16 clip (raw.mp4):',
    `# ffmpeg -y -i raw.mp4 -i "${join(dir, 'voice.mp3')}" -vf "scale=1080:1920:force_original_aspect_ratio=increase,crop=1080:1920,ass='${join(dir, 'subtitles.ass').replace(/\\/g, '/').replace(':', '\\:')}'" -map 0:v:0 -map 1:a:0 -c:v libx264 -pix_fmt yuv420p -r 60 -c:a aac -b:a 192k -shortest "${join(dir, 'final.mp4')}"`,
    '',
  ].join('\n')
  writeFileSync(join(dir, 'run-demo.ps1'), ps1, 'utf8')

  summary.push(`## ${sc.id} — ${sc.angle}`)
  summary.push(`- **Hook (0–2 s):** ${sc.hook}`)
  summary.push(`- **Comment CTA:** ${sc.ctaComment}`)
  summary.push(`- **Demo CLI steps:** \`${sc.pccSequence.join('` -> `')}\``)
  summary.push('')
}

writeFileSync(join(outDir, 'PLAN.md'), summary.join('\n'), 'utf8')
console.log(`Generated ${config.scenarios.length} TikTok production packs in ${outDir}`)
