// The icons a routine or an action can wear, as a screen reader says them.
import { t } from './i18n'
const names: Record<string, string> = {
  play: t('Play'), game: t('Controller'), book: t('Book'), briefcase: t('Briefcase'), moon: t('Moon'), power: t('Power'), apps: t('Apps'), trash: t('Bin'), mute: t('Muted speaker'), volume: t('Speaker'),
  music: t('Note'), globe: t('Globe'), bolt: t('Lightning'), shield: t('Shield'), clock: t('Clock'), tools: t('Wrench'), folder: t('Folder'), terminal: t('Terminal'),
}
export const iconName = (id: string) => names[id] ?? id
