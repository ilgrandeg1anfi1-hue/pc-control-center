// Interface language. The English text is both what is shown by default and the key (gettext style): another language is
// one file in ./locales mapping English → translation; a missing entry falls back to English. Messages from the PC's API are
// English too and go through t() where they are shown, so they follow the chosen language wherever the dictionary has them.
// loaded only for the language in use: English needs none
const dicts: Record<string, () => Promise<{ default: Record<string, string> }>> = { it: () => import('./locales/it.json') }
export const languages: [string, string][] = [['en', 'English'], ['it', 'Italiano']]

function pick(): string {
  const saved = globalThis.localStorage?.getItem('lang') // absent when tests import this outside a browser
  return saved === 'en' || (saved && saved in dicts) ? saved : 'en'
}

export const lang = pick()
/** BCP 47 tag for dates and numbers in the chosen language. */
export const locale = lang === 'it' ? 'it-IT' : 'en-US'
const dict: Record<string, string> = {}
/** Settles when the dictionary is in: main.ts waits for it before loading the interface, so every t() finds it. */
export const ready: Promise<void> = lang in dicts ? dicts[lang]().then(m => { Object.assign(dict, m.default) }, () => {}) : Promise.resolve()
if (globalThis.document) document.documentElement.lang = lang

/** Translates `s`; `{name}` placeholders take their value from `vars` (after translating, so word order may change). */
export function t(s: string, vars?: Record<string, string | number>): string {
  const r = dict[s] ?? s
  return vars ? r.replace(/\{(\w+)\}/g, (m, k: string) => (k in vars ? String(vars[k]) : m)) : r
}

/** A message of the PC's list: `parts` is its sentence with {0}, {1}… and then the values that go there, so that the sentence can be translated. */
export const say = (e: { message: string; parts?: string[] | null }): string => (e.parts ? t(e.parts[0], Object.fromEntries(e.parts.slice(1).entries())) : t(e.message))

/** t() for an error of the PC, which comes as one string: a sentence with {0}, {1}… in the dictionary fits it whatever its values are. */
export function told(s: string, vars?: Record<string, string | number>): string {
  if (s in dict) return t(s, vars)
  // the longest first: "A folder named {0} already exists" also fits "{0} already exists"
  for (const k of Object.keys(dict).filter(k => k.includes('{0}')).sort((a, b) => b.length - a.length)) {
    const m = new RegExp(`^${k.split(/\{\d+\}/).map(p => p.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')).join('([^]+?)')}$`).exec(s)
    if (m) return t(k, Object.fromEntries(m.slice(1).entries()))
  }
  return t(s, vars)
}

/** t() for a word whose translation depends on where it is ("Pause" the button, "Pause" the routine step): the dictionary
 *  may hold "context|English" for it; without one, the plain key is used. */
export function tc(context: string, s: string, vars?: Record<string, string | number>): string {
  const k = `${context}|${s}`
  return t(k in dict ? k : s, vars)
}

/** A number with `digits` decimals, with the chosen language's decimal separator. */
export const dec = (v: number, digits: number) => (lang === 'it' ? v.toFixed(digits).replace('.', ',') : v.toFixed(digits))

/** Switching reloads the page: every text is picked once, at load, so nothing has to react to the language. */
export function setLang(l: string) {
  localStorage.setItem('lang', l)
  location.reload()
}
