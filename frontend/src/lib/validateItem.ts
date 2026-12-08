import type { CollectionMeta, FieldMeta, RelationMeta } from '../types/schema'
import type { FormModel, RelationLink } from '../types/itemForm'
import { isEmpty } from './fieldTypes/types'
import { getFieldType, isBlankRow, isEditableField, isUntouchedWriteOnly, serializeRow } from './fieldTypes/registry'
import { splitFields } from './splitFields'
import { localeIsSent, translationErrorKey } from './translationErrors'
import { isRelationLinks, visiblePayloadFields, type ResolveCollection } from './junctionLinks'
import { isFileFieldUnreadable, isRelationTargetUnreadable, type CanReadCollection } from './unreadableTargets'
import en from '../locales/en'

// Message translator injected by the caller (the UI passes vue-i18n's `t`), so this module stays a
// pure function with no i18n instance of its own.
export type Translate = (key: string, params?: Record<string, string | number>) => string

// Used when no translator is passed: renders the English pack's template with `{name}` params.
const englishTranslate: Translate = (key, params = {}) => {
  const template = key.split('.').reduce<unknown>(
    (node, part) => (node as Record<string, unknown> | undefined)?.[part], en)
  if (typeof template !== 'string') return key
  return template.replace(/\{(\w+)\}/g, (_, name: string) => String(params[name] ?? ''))
}

export type ItemMode = 'create' | 'update'

// What the caller knows beyond the form itself: which collections it can read, and whether the form creates or updates.
export interface ValidateOptions {
  canReadCollection?: CanReadCollection
  mode?: ItemMode
}

function tooLong(f: { maxLength?: number | null }, v: unknown): boolean {
  return typeof v === 'string' && f.maxLength != null && v.length > f.maxLength
}

// One message per relation (ItemForm shows a single FieldError under the relation), first violation
// wins, row numbers are 1-based to match what the user sees.
function firstLinkError(
  rel: RelationMeta,
  links: RelationLink[],
  fields: FieldMeta[],
  t: Translate,
): string | null {
  for (const [i, link] of links.entries()) {
    for (const f of fields) {
      const v = link.junction[f.name]
      const params = { relation: rel.label, label: f.label, max: f.maxLength ?? '', row: i + 1 }
      if (f.required && isEmpty(v, f)) return t('validation.rowRequired', params)
      if (tooLong(f, v)) return t('validation.rowMaxLength', params)
    }
  }
  return null
}

// Interfaces whose backend validator enforces Required as a non-empty collection after cleaning
// (OptionMultiValue, Tags, Files, KeyValue and Repeater field validators). A json field is not among
// them: it accepts an empty array or object.
const COLLECTION_INTERFACES: ReadonlySet<string> = new Set([
  'multiSelect', 'checkboxGroup', 'tags', 'files', 'keyValue', 'repeater',
])

// The collection as it is sent has no element left: blank elements are cleaned away by the field's serializer.
function collectionIsEmpty(v: unknown, f: FieldMeta): boolean {
  const sent = getFieldType(f.interface).serialize(v, f)
  if (Array.isArray(sent)) return sent.length === 0
  return sent === null || typeof sent !== 'object' || Object.keys(sent).length === 0
}

function isMissing(v: unknown, f: FieldMeta): boolean {
  return COLLECTION_INTERFACES.has(f.interface) ? collectionIsEmpty(v, f) : isEmpty(v, f)
}

// The first row of a repeater that the server would refuse, in the order it checks: per sub-field, required and then
// maximum length, over the sub-fields the user can edit (the server accepts a read-only one it fills itself). A row the
// server drops as blank is skipped, and rows are numbered as the user sees them.
function firstRowError(f: FieldMeta, value: unknown, t: Translate): string | null {
  if (f.interface !== 'repeater' || !Array.isArray(value)) return null
  const subs = f.fields ?? []
  for (const [i, row] of value.entries()) {
    if (isBlankRow(row, subs)) continue
    const sent = serializeRow(row, subs)
    for (const sub of subs.filter(isEditableField)) {
      const v = sent[sub.name]
      const params = { relation: f.label, label: sub.label, max: sub.maxLength ?? '', row: i + 1 }
      if (sub.required && (v === undefined || isEmpty(v, sub))) return t('validation.rowRequired', params)
      if (tooLong(sub, v)) return t('validation.rowMaxLength', params)
    }
  }
  return null
}

// Shared per-field precedence (required first, then maxLength), used for both the shared and the
// translatable field loops in validateItem. An update does not require a write-only field left empty: the server
// keeps its stored value.
function validateFields(
  fields: FieldMeta[],
  values: Record<string, unknown>,
  errors: Record<string, string>,
  t: Translate,
  mode: ItemMode,
  keyOf: (name: string) => string = (name) => name,
): void {
  for (const f of fields.filter(isEditableField)) {
    const rowError = firstRowError(f, values[f.name], t)
    const keepsStored = mode === 'update' && isUntouchedWriteOnly(f, values[f.name])
    if (f.required && !keepsStored && isMissing(values[f.name], f)) errors[keyOf(f.name)] = t('validation.required', { label: f.label })
    else if (rowError) errors[keyOf(f.name)] = rowError
    else if (tooLong(f, values[f.name])) {
      errors[keyOf(f.name)] = t('validation.maxLength', { label: f.label, max: f.maxLength ?? '' })
    }
  }
}

// The default locale is always validated; every other locale only when it carries content, i.e. when
// buildItemPayload would send it.
// A file field the caller cannot read is not sent in any locale, so it cannot be required there; it still
// counts as content when a locale is judged, as it does in buildItemPayload.
function validateTranslations(
  translatable: FieldMeta[],
  model: FormModel,
  defaultCode: string,
  errors: Record<string, string>,
  t: Translate,
  mode: ItemMode,
  canReadCollection?: CanReadCollection,
): void {
  const sendable = translatable.filter((f) => !isFileFieldUnreadable(f, canReadCollection))
  validateFields(sendable, model.translations[defaultCode] ?? {}, errors, t, mode)
  for (const [code, values] of Object.entries(model.translations)) {
    if (code === defaultCode || !localeIsSent(translatable, values)) continue
    validateFields(sendable, values, errors, t, mode, (name) => translationErrorKey(code, name, defaultCode))
  }
}

function validateLinks(
  meta: CollectionMeta,
  model: FormModel,
  resolveCollection: ResolveCollection,
  canWriteJunction: ((rel: RelationMeta) => boolean) | undefined,
  errors: Record<string, string>,
  t: Translate,
  canReadCollection?: CanReadCollection,
): void {
  for (const rel of meta.relations ?? []) {
    const v = model.relations[rel.name]
    if (!isRelationLinks(v)) continue
    // Links to a target the caller cannot read are not sent, so their rows are not validated.
    if (isRelationTargetUnreadable(rel, canReadCollection)) continue
    // A relation whose junction the caller cannot write sends bare ids regardless of what the
    // (possibly disabled/hidden) payload inputs currently hold — validating that unsent payload
    // would block a save the user has no way to fix. Without `canWriteJunction`, behaviour is
    // unchanged: every relation is validated (existing callers/tests).
    if (canWriteJunction && !canWriteJunction(rel)) continue
    const err = firstLinkError(rel, v, visiblePayloadFields(rel, resolveCollection), t)
    if (err) errors[rel.name] = err
  }
}

export function validateItem(
  meta: CollectionMeta,
  model: FormModel,
  defaultCode: string,
  resolveCollection?: ResolveCollection,
  canWriteJunction?: (rel: RelationMeta) => boolean,
  t: Translate = englishTranslate,
  options: ValidateOptions = {},
): Record<string, string> {
  const { canReadCollection, mode = 'create' } = options
  const { shared, translatable } = splitFields(meta)
  const errors: Record<string, string> = {}
  // A file field the caller cannot read is not sent, so it cannot be required.
  validateFields(shared.filter((f) => !isFileFieldUnreadable(f, canReadCollection)), model.shared, errors, t, mode)
  validateTranslations(translatable, model, defaultCode, errors, t, mode, canReadCollection)
  if (resolveCollection) validateLinks(meta, model, resolveCollection, canWriteJunction, errors, t, canReadCollection)
  return errors
}
