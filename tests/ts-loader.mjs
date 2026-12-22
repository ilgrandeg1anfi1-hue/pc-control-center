import { registerHooks } from 'node:module'
import fs from 'node:fs'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'

const origSetInterval = globalThis.setInterval
globalThis.setInterval = (...args) => {
  const h = origSetInterval(...args)
  if (h && typeof h.unref === 'function') h.unref()
  return h
}

const require = createRequire(import.meta.url)
const ts = require('../web/node_modules/typescript/lib/typescript.js')

registerHooks({
  resolve(specifier, context, nextResolve) {
    if ((specifier.startsWith('./') || specifier.startsWith('../')) && !/\.[a-z0-9]+$/i.test(specifier)) {
      const candidate = new URL(specifier + '.ts', context.parentURL)
      if (fs.existsSync(fileURLToPath(candidate))) {
        return { url: candidate.href, shortCircuit: true }
      }
    }
    if (specifier.endsWith('.svelte') && (specifier.startsWith('./') || specifier.startsWith('../'))) {
      const candidate = new URL(specifier + '.ts', context.parentURL)
      if (fs.existsSync(fileURLToPath(candidate))) {
        return { url: candidate.href, shortCircuit: true }
      }
    }
    return nextResolve(specifier, context)
  },
  load(url, context, nextLoad) {
    if (url.endsWith('.ts') && url.startsWith('file:')) {
      const source = fs.readFileSync(fileURLToPath(url), 'utf8')
      const out = ts.transpileModule(source, {
        fileName: url,
        compilerOptions: {
          module: ts.ModuleKind.ESNext,
          target: ts.ScriptTarget.ESNext,
          verbatimModuleSyntax: false,
        },
      })
      return { format: 'module', source: out.outputText, shortCircuit: true }
    }
    return nextLoad(url, context)
  },
})
