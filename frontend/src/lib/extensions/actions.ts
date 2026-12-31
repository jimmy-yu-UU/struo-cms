import { DEFAULT_UI_LOCALE } from '../../i18n/uiLocaleConfig'
import type { ActionContext, ExtensionAction, ExtensionLabel, Extensions } from './types'

/** The actions that apply to the context's collection and are visible, in declared order. */
export function actionsFor<C extends ActionContext, A extends ExtensionAction<C>>(
  actions: readonly A[],
  context: C,
): A[] {
  return actions.filter((action) => {
    if (!action.collections.includes(context.collection)) return false
    if (action.visible === undefined) return context.canWrite
    try {
      return action.visible(context)
    } catch (e) {
      console.error('Extension action "%s": visible() threw; the action is hidden.', action.id, e)
      return false
    }
  })
}

/** The label for `locale`, else for the default UI locale, else English. */
export function resolveLabel(label: ExtensionLabel, locale: string): string {
  if (typeof label === 'string') return label
  const byLocale: Record<string, string | undefined> = label
  return byLocale[locale] ?? byLocale[DEFAULT_UI_LOCALE] ?? label.en
}

/** Every registered `id`/`collection` pair whose collection is not in `known`. */
export function unknownCollections(
  extensions: Extensions,
  known: readonly string[],
): { id: string; collection: string }[] {
  const all: readonly ExtensionAction<never>[] = [
    ...extensions.listActions,
    ...extensions.rowActions,
    ...extensions.formActions,
  ]
  return all.flatMap((a) => a.collections.filter((c) => !known.includes(c)).map((collection) => ({ id: a.id, collection })))
}
