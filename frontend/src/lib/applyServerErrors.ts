import type { ValidationDetail } from '../api/apiClient'
import { translationErrorKey } from './translationErrors'

export type ServerErrorLocales = {
  defaultLocale: string
  locales: ReadonlySet<string>
}

export type ServerErrorOptions = {
  // Lower-cased name -> display name of schema fields the form renders no input for. A detail naming one is
  // reported in `withoutInput` (by display name, once) instead of becoming a field error.
  withoutInput?: ReadonlyMap<string, string>
  // The caller's own message for a detail whose field was submitted blank and is required; it replaces the
  // server's text. Receives the canonical field name and the detail's locale (known locales only).
  blankMessage?: (field: string, locale: string | undefined) => string | undefined
}

/**
 * Splits server-side validation `error.details` into per-field errors and
 * leftovers. A detail whose `field` matches a known field (case-insensitive —
 * ASP.NET ModelState keys do not preserve declared casing) is written to
 * `fieldErrors` under the meta's canonical name; everything else falls through
 * to `leftover` for the form's error banner.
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
  if (!details || details.length === 0) return { fieldErrors, leftover, withoutInput }

  const canonicalByLower = new Map<string, string>()
  for (const name of knownFields) canonicalByLower.set(name.toLowerCase(), name)
  const localeByLower = new Map<string, string>()
  for (const code of localeInfo?.locales ?? []) localeByLower.set(code.toLowerCase(), code)

  for (const d of details) {
    const lowerField = (d.field ?? '').toLowerCase()
    const canonical = canonicalByLower.get(lowerField)
    const inputless = canonical === undefined ? options.withoutInput?.get(lowerField) : undefined
    if (inputless !== undefined) {
      if (!withoutInput.includes(inputless)) withoutInput.push(inputless)
      continue
    }
    const locale = d.locale && localeInfo ? localeByLower.get(d.locale.toLowerCase()) : undefined
    const unknownLocale = Boolean(d.locale && localeInfo && locale === undefined)
    if (canonical === undefined || unknownLocale) {
      leftover.push(d.message)
      continue
    }
    const key = locale !== undefined && localeInfo
      ? translationErrorKey(locale, canonical, localeInfo.defaultLocale)
      : canonical
    if (!Object.hasOwn(fieldErrors, key)) fieldErrors[key] = options.blankMessage?.(canonical, locale) ?? d.message
  }
  return { fieldErrors, leftover, withoutInput }
}
