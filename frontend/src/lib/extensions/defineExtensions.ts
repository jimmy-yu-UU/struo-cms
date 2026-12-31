import type { Extensions } from './types'

const ARRAY_NAMES = ['listActions', 'rowActions', 'formActions'] as const

function checkAction(arrayName: string, index: number, action: Record<string, unknown>, seen: Set<string>): void {
  const id = typeof action.id === 'string' ? action.id : ''
  const where = id === '' ? `${arrayName}[${index}]` : `${arrayName} "${id}"`
  if (id === '') throw new Error(`${where}: id must be a non-empty string.`)
  if (seen.has(id)) throw new Error(`${where}: duplicate id within ${arrayName}.`)
  seen.add(id)
  if (!Array.isArray(action.collections) || action.collections.length === 0) {
    throw new Error(`${where}: collections must list at least one collection.`)
  }
  if (arrayName === 'rowActions' && !action.icon) throw new Error(`${where}: a row action needs an icon.`)
  if ((action.dialog === undefined) === (action.run === undefined)) {
    throw new Error(`${where}: give exactly one of dialog and run.`)
  }
}

/** Validates the registrations and returns the full registry; the fork-owned registry file calls it. */
export function defineExtensions(input: Partial<Extensions>): Extensions {
  const result = {
    listActions: [...(input.listActions ?? [])],
    rowActions: [...(input.rowActions ?? [])],
    formActions: [...(input.formActions ?? [])],
  }
  for (const name of ARRAY_NAMES) {
    const seen = new Set<string>()
    result[name].forEach((action, index) => checkAction(name, index, action as Record<string, unknown>, seen))
  }
  return result
}
