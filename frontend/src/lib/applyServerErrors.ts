import type { ValidationDetail } from '../api/apiClient'
import { translationErrorKey } from './translationErrors'

export type ServerErrorLocales = {
  defaultLocale: string
  locales: ReadonlySet<string>
}

export type ServerErrorOptions = {
  // Lower-case name -> display name of schema fields the form renders no input for. A missing-value detail
  // (`kind: 'required'`) naming one is reported in `withoutInput` (by display name, once); any other detail
  // naming one stays in `leftover` with the server's message.
  withoutInput?: ReadonlyMap<string, string>
  // Lower-cased foreign-key name -> relation name, for relations the form renders an input for. A detail naming
  // one becomes an error under the relation's name.
  relationKeys?: ReadonlyMap<string, string>
  // Names of every relation of the collection. A detail naming one that no other rule maps stays in `leftover`
  // with the server's message: the form submits relations, so such an error is not a missing field.
  relationNames?: Iterable<string>
  // The caller's own message for such a relation left blank when it is required.
  blankRelationMessage?: (relation: string) => string | undefined
  // The caller's own message for a detail whose field was submitted blank and is required; it replaces the
  // server's text. Receives the canonical field name and the detail's locale (known locales only).
  blankMessage?: (field: string, locale: string | undefined) => string | undefined
}

type Target =
  | { kind: 'relation'; relation: string }
  | { kind: 'withoutInput'; label: string; key: string }
  | { kind: 'field'; field: string; locale: string | undefined }
  | { kind: 'leftover' }

type Lookups = { canonicalByLower: Map<string, string>; localeByLower: Map<string, string> }

function lowerMap(names: Iterable<string>): Map<string, string> {
  return new Map([...names].map((name) => [name.toLowerCase(), name]))
}

// Where one detail goes: a relation input, the banner as a field without an input, a field input, or the banner.
// A missing-value detail (`kind: 'required'`) naming a field the form and schema do not list (a Hidden field is not
// in the schema) counts as a field without an input, labelled with the name the server gave. Any other detail naming
// such a field is a refused value, not a missing one, and goes to the banner with the server's message.
function resolveTarget(
  d: ValidationDetail,
  lookups: Lookups,
  localeInfo: ServerErrorLocales | undefined,
  options: ServerErrorOptions,
  relationNames: ReadonlySet<string>,
): Target {
  const lowerField = (d.field ?? '').toLowerCase()
  const canonical = lookups.canonicalByLower.get(lowerField)
  if (canonical === undefined) {
    const relation = options.relationKeys?.get(lowerField)
    if (relation !== undefined) return { kind: 'relation', relation }
    if (d.kind !== 'required') return { kind: 'leftover' }
    const unlisted = relationNames.has(lowerField) ? undefined : d.field || undefined
    const label = options.withoutInput?.get(lowerField) ?? unlisted
    return label !== undefined ? { kind: 'withoutInput', label, key: lowerField } : { kind: 'leftover' }
  }
  if (!d.locale || !localeInfo) return { kind: 'field', field: canonical, locale: undefined }
  const locale = lookups.localeByLower.get(d.locale.toLowerCase())
  return locale === undefined ? { kind: 'leftover' } : { kind: 'field', field: canonical, locale }
}

// The error key and message of a detail that lands on an input.
function inputError(
  d: ValidationDetail,
  target: Target,
  localeInfo: ServerErrorLocales | undefined,
  options: ServerErrorOptions,
): [string, string] | null {
  if (target.kind === 'relation') return [target.relation, options.blankRelationMessage?.(target.relation) ?? d.message]
  if (target.kind !== 'field') return null
  const key = target.locale !== undefined && localeInfo
    ? translationErrorKey(target.locale, target.field, localeInfo.defaultLocale)
    : target.field
  return [key, options.blankMessage?.(target.field, target.locale) ?? d.message]
}

/**
 * Splits server-side validation `error.details` into per-field errors and
 * leftovers. A detail whose `field` matches a known field (case-insensitive —
 * ASP.NET ModelState keys do not preserve declared casing) is written to
 * `fieldErrors` under the meta's canonical name. A detail naming another field is reported once in
 * `withoutInput` when its `kind` is `'required'` (the server requires a value the form cannot supply); any other
 * such detail, and a detail without a field, falls through to `leftover` for the form's error banner.
 *
 * A detail carrying a `locale` is keyed by that locale's translation error key (see
 * `translationErrorKey`); a locale that is not in `localeInfo.locales` falls through to `leftover`.
 * Without `localeInfo` a locale on a detail is ignored.
 *
 * Only the first message per key is kept, matching `validateItem`'s
 * one-message-per-field convention.
 */
export function splitServerErrors(
  details: ValidationDetail[] | undefined,
  knownFields: ReadonlySet<string>,
  localeInfo?: ServerErrorLocales,
  options: ServerErrorOptions = {},
): { fieldErrors: Record<string, string>; leftover: string[]; withoutInput: string[] } {
  const fieldErrors: Record<string, string> = {}
  const leftover: string[] = []
  const withoutInput: string[] = []
  const reported = new Set<string>()
  const relationNames = new Set([...(options.relationNames ?? [])].map((n) => n.toLowerCase()))
  const lookups = { canonicalByLower: lowerMap(knownFields), localeByLower: lowerMap(localeInfo?.locales ?? []) }

  for (const d of details ?? []) {
    const target = resolveTarget(d, lookups, localeInfo, options, relationNames)
    if (target.kind === 'leftover') leftover.push(d.message)
    else if (target.kind === 'withoutInput') {
      if (!reported.has(target.key)) {
        reported.add(target.key)
        withoutInput.push(target.label)
      }
    } else {
      const [key, message] = inputError(d, target, localeInfo, options)!
      if (!Object.hasOwn(fieldErrors, key)) fieldErrors[key] = message
    }
  }
  return { fieldErrors, leftover, withoutInput }
}
