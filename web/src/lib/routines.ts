// What every place that starts a routine or shows its steps has to say.
import { confirm } from './confirm.svelte'
import { t, told } from './i18n'

type Step = { kind: string; id?: string | number; action?: string }

/** The question before one that turns the PC off, or closes and deletes: it says what will happen. */
export async function confirmRun(r: { name: string; hasDanger?: boolean; steps?: Step[] }): Promise<boolean> {
  if (!r.hasDanger) return true
  const steps = r.steps ?? [], has = (...kinds: string[]) => steps.some(s => kinds.includes(s.kind))
  const off = steps.filter(s => s.kind === 'power' && s.action !== 'lock').at(-1)?.action
  const says = [
    has('close_app', 'close_heavy') && t('It closes programs on the PC: what was not saved is lost.'),
    steps.some(s => s.kind === 'cleanup' && s.id === 'recycle') && t('It empties the Recycle Bin.'),
    has('components') && t('It removes the old versions of the Windows updates.'),
    off === 'sleep' && t('At the end the PC goes to sleep.'),
    off === 'hibernate' && t('At the end the PC hibernates.'),
    off === 'restart' && t('At the end the PC restarts.'),
    off === 'shutdown' && t('At the end the PC shuts down.'),
  ].filter(Boolean)
  return confirm(t('Run "{name}"?', { name: r.name }), says.join(' '), t('Run'), true)
}

/** A step as the PC writes it in its log (Describe in Routines.cs), in the chosen language. */
export function stepName(s: string): string {
  const clean = /^Cleanup: (.+)$/.exec(s)
  return clean ? t('Cleanup: {name}', { name: t(clean[1]) }) : told(s)
}
/** The log of a routine: what the PC itself wrote, line by line. The output of the programs it started stays as it is. */
export const routineLog = (s: string) => s.replace(/^(\d+\. )(.+?)( — skipped because an earlier step failed)?$/gm, (_, n, what, skipped) => n + stepName(what) + (skipped ? ' — ' + t('skipped because an earlier step failed') : ''))
  .replace(/^( {3}✗ )(.+)$/gm, (_, x, why) => x + told(why))
  .replace(/^Routine (?:completed|stopped on error)\b.*$/gm, x => told(x))
