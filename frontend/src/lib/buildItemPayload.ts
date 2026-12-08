import type { CollectionMeta, LanguageInfo, RelationMeta } from '../types/schema'
import type { FormModel, RelationLink } from '../types/itemForm'
import { splitFields } from './splitFields'
import { relationInputKind } from './relationInputKind'
import { getFieldType, isUntouchedWriteOnly } from './fieldTypes/registry'
import { localeIsSent } from './translationErrors'
import { anyHasContent } from './hasContent'
import { isRelationLinks, visiblePayloadFields, type ResolveCollection } from './junctionLinks'
import { isFileFieldUnreadable, isRelationTargetUnreadable, type CanReadCollection } from './unreadableTargets'

// Create omits a value that is unset or '' only; a whitespace-only value is still the user's input.
function isUnset(v: unknown): boolean {
  return v === undefined || v === null || v === ''
}

function camel(s: string): string {
  return s.length ? s[0].toLowerCase() + s.slice(1) : s
}

export type BuildItemPayloadOptions = {
  resolveCollection?: ResolveCollection
  canWriteJunction?: (rel: RelationMeta) => boolean
  // A relation or file field (shared or in a locale) whose target collection this denies is left out of the payload
  // (the server refuses a write to it). Without it every target counts as readable.
  canReadCollection?: CanReadCollection
  // Translations as of the form's baseline (see formDirty.baselineTranslations). On update, a
  // non-default locale with content there and none now is sent as null so the server deletes it; the
  // default locale in that state is sent as an entry of its serialized field values, since the server
  // never deletes it.
  baselineTranslations?: Record<string, Record<string, unknown>>
}

// Mixed-array write shape: an object element `{id, ...payload}` merges the named payload fields
// into the junction row and needs the junction collection's write grant; a bare id only manages
// membership/order. Bare ids are therefore the fallback whenever payload cannot or need not be
// sent — no grant, no visible payload fields (a sortField-only relation has no payload and the
// server rejects object elements on it), or a caller that passed no options.
function serializeLinks(rel: RelationMeta, links: RelationLink[], options: BuildItemPayloadOptions): unknown[] {
  const resolve = options.resolveCollection
  const fields = resolve ? visiblePayloadFields(rel, resolve) : []
  const writable = options.canWriteJunction?.(rel) === true
  if (!writable || fields.length === 0) return links.map((l) => l.id)
  return links.map((l) => {
    const out: Record<string, unknown> = { id: l.id }
    for (const f of fields) out[f.name] = getFieldType(f.interface).serialize(l.junction[f.name], f)
    return out
  })
}

// A text-like field the server holds as null and the form still shows as '' goes back as null.
function nullIfLoadedNull(value: unknown, loadedNullNames: string[] | undefined, fieldName: string): unknown {
  return value === '' && loadedNullNames?.includes(fieldName) ? null : value
}

export function buildItemPayload(
  meta: CollectionMeta,
  model: FormModel,
  locales: LanguageInfo[],
  mode: 'create' | 'update',
  options: BuildItemPayloadOptions = {},
): Record<string, unknown> {
  const { shared, translatable } = splitFields(meta)
  const payload: Record<string, unknown> = {}

  for (const f of shared) {
    if (isFileFieldUnreadable(f, options.canReadCollection)) continue
    if (mode === 'update' && isUntouchedWriteOnly(f, model.shared[f.name])) continue
    // The registry's serialize owns per-type coercion — e.g. file/image '' -> null so a
    // nullable Guid FK never serialises "" (Postgres 22P02 -> 500). See fieldTypes/registry.ts.
    let v = getFieldType(f.interface).serialize(model.shared[f.name], f)
    if (mode === 'update') v = nullIfLoadedNull(v, model.loadedNulls?.shared, f.name)
    if (mode === 'update' || !isUnset(v)) payload[f.name] = v
  }

  const defaultCode = locales.find((l) => l.isDefault)?.code
  const translations: Record<string, Record<string, unknown> | null> = {}
  for (const loc of locales) {
    const values = model.translations[loc.code] ?? {}
    const hasContent = localeIsSent(translatable, values)
    const isDefault = loc.code === defaultCode
    // create: always send default locale; else only when it has content.
    // update: send locales the user filled; a non-default locale the user emptied goes as null, and an
    // emptied default locale goes as an entry (never null) so its optional fields are cleared.
    if (mode === 'create' && !isDefault && !hasContent) continue
    if (mode === 'update' && !hasContent) {
      const hadContent = anyHasContent(translatable, options.baselineTranslations?.[loc.code] ?? {})
      if (!hadContent) continue
      if (!isDefault) {
        translations[loc.code] = null
        continue
      }
    }
    const entry: Record<string, unknown> = {}
    const nulls = mode === 'update' ? model.loadedNulls?.translations[loc.code] : undefined
    for (const f of translatable) {
      if (isFileFieldUnreadable(f, options.canReadCollection)) continue
      if (mode === 'update' && isUntouchedWriteOnly(f, values[f.name])) continue
      entry[f.name] = nullIfLoadedNull(getFieldType(f.interface).serialize(values[f.name], f), nulls, f.name)
    }
    translations[loc.code] = entry
  }
  const relations = model.relations ?? {}
  for (const rel of meta.relations ?? []) {
    if (!(rel.name in relations)) continue // untouched -> partial update
    if (isRelationTargetUnreadable(rel, options.canReadCollection)) continue
    const kind = relationInputKind(rel.interface)
    if (kind === 'dropdown' || kind === 'treeSelect') {
      // A blank key on create is left out so the server applies the key's default; an explicit null is refused.
      if (rel.foreignKey && !(mode === 'create' && isUnset(relations[rel.name]))) {
        payload[camel(rel.foreignKey)] = relations[rel.name] ?? null
      }
    } else if (kind === 'tagSelect') {
      const v = relations[rel.name]
      payload[rel.name] = isRelationLinks(v) ? serializeLinks(rel, v, options) : (v ?? [])
    }
    // relatedList / readonly: never written
  }

  if (Object.keys(translations).length > 0) payload.translations = translations

  // Echo the concurrency token on update so the server can reject a stale write with 409.
  if (mode === 'update' && typeof model.version === 'number') payload.version = model.version

  return payload
}
