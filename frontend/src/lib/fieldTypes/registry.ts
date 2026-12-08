import { defineAsyncComponent, type Component } from 'vue'
import type { FieldMeta, TagItem } from '../../types/schema'
import type { FieldInterface, FieldTypeDef } from './types'
import TextField from '../../components/fields/TextField.vue'
import PasswordField from '../../components/fields/PasswordField.vue'
import TextareaField from '../../components/fields/TextareaField.vue'
import NumberField from '../../components/fields/NumberField.vue'
import BooleanField from '../../components/fields/BooleanField.vue'
import DateField from '../../components/fields/DateField.vue'
import SelectField from '../../components/fields/SelectField.vue'
import RadioField from '../../components/fields/RadioField.vue'
import DividerField from '../../components/fields/DividerField.vue'
import FileField from '../../components/fields/FileField.vue'
import ReadonlyField from '../../components/fields/ReadonlyField.vue'
import MultiSelectField from '../../components/fields/MultiSelectField.vue'
import CheckboxGroupField from '../../components/fields/CheckboxGroupField.vue'
import TagsField from '../../components/fields/TagsField.vue'
import JsonField from '../../components/fields/JsonField.vue'
import KeyValueField from '../../components/fields/KeyValueField.vue'
import FilesField from '../../components/fields/FilesField.vue'
import RepeaterField from '../../components/fields/RepeaterField.vue'
import { i18n } from '../../i18n'
import { formatDateTime } from '../formatDateTime'
import { formatDateValue, formatTimeValue } from '../dateFields'
import { toDisplayString } from '../toDisplayString'
import { isBlankMarkup } from '../blankMarkup'
import { isEmpty } from './types'

type ListColumn = FieldTypeDef['listColumn']
const asString: ListColumn = { format: (v) => toDisplayString(v) }
const asYesNo: ListColumn = { format: (v) => i18n.global.t(v ? 'common.yes' : 'common.no') }
const asDate: ListColumn = {
  format: (v) => {
    const s = formatDateTime(toDisplayString(v))
    return s === '—' ? toDisplayString(v) : s
  },
}
const asCalendarDay: ListColumn = { format: (v) => formatDateValue(v) ?? toDisplayString(v) }
const asClockTime: ListColumn = { format: (v) => formatTimeValue(v) ?? toDisplayString(v) }
const asOption: ListColumn = {
  format: (v, f) => { const o = f.options?.find((x) => x.value === String(v)); return o ? o.label : String(v) },
}
const asJoinedOptions: ListColumn = {
  format: (v, f) => (Array.isArray(v)
    ? v.map((x) => f.options?.find((o) => o.value === String(x))?.label ?? String(x)).join(', ')
    : toDisplayString(v)),
}
const asJoinedTags: ListColumn = {
  format: (v) => (Array.isArray(v)
    ? (v as TagItem[]).map((t) => t?.label ?? t?.value ?? '').join(', ')
    : toDisplayString(v)),
}
const asMinifiedJson: ListColumn = {
  format: (v) => (v === null || v === undefined ? '' : JSON.stringify(v)),
}
const asJoinedKeyValue: ListColumn = {
  format: (v) => (v && typeof v === 'object' && !Array.isArray(v)
    ? Object.entries(v as Record<string, unknown>).map(([k, val]) => `${k}: ${toDisplayString(val)}`).join(', ')
    : toDisplayString(v)),
}

const arrParse = (raw: unknown): unknown[] => (Array.isArray(raw) ? raw : [])

function optionMultiDef(component: Component): FieldTypeDef {
  return {
    component,
    defaultValue: () => [],
    parse: arrParse,
    serialize: (v) => {
      if (!Array.isArray(v)) return []
      const seen = new Set<string>()
      const out: string[] = []
      for (const x of v) {
        const s = String(x)
        if (s.trim() === '' || seen.has(s)) continue
        seen.add(s); out.push(s)
      }
      return out
    },
    listColumn: asJoinedOptions,
  }
}

const tagsDef: FieldTypeDef = {
  component: TagsField,
  defaultValue: () => [],
  parse: arrParse,
  serialize: (v) => {
    if (!Array.isArray(v)) return []
    const seen = new Set<string>()
    const out: TagItem[] = []
    for (const t of v as Array<Partial<TagItem>>) {
      const value = (t?.value ?? '').trim()
      if (value === '' || seen.has(value)) continue
      seen.add(value)
      const label = (t?.label ?? '').trim()
      out.push(label ? { value, label } : { value })
    }
    return out
  },
  listColumn: asJoinedTags,
}

function def(opts: {
  component: Component
  empty?: unknown
  serialize?: (v: unknown, f: FieldMeta) => unknown
  listColumn?: ListColumn
  writeOnly?: boolean
}): FieldTypeDef {
  const empty = 'empty' in opts ? opts.empty : ''
  return {
    component: opts.component,
    defaultValue: () => empty,
    parse: opts.writeOnly ? () => empty : (raw) => raw ?? empty,
    serialize: opts.serialize ?? ((v) => v),
    listColumn: opts.listColumn ?? null,
    writeOnly: opts.writeOnly,
  }
}

const fileSerialize = (v: unknown): unknown => (v === '' ? null : v)
// date/time/dateTime: an empty picker value ('' | null | undefined) must serialise to null so the
// backend's DateTime? deserialiser never receives "" (JsonException -> 400). Valid ISO strings pass
// through unchanged. `empty`/`parse`/`defaultValue` stay '' — this only affects the outbound payload.
const dateTimeSerialize = (v: unknown): unknown => (v === '' || v == null ? null : v)
// number/slider/rating (numeric CLR types), boolean/checkbox (bool) and uuid (Guid) all fall back to
// def()'s `empty: ''`, but their backend property is never a string: an unfilled instance (e.g. a
// junction-links-editor row seeded by emptyLink(), spec U2b) must serialise to null, not '', or the
// server's JSON deserialiser throws (JsonException -> 400). Mirrors fileSerialize/dateTimeSerialize
// above — only the outbound payload changes; `empty`/`parse`/`defaultValue` stay ''. Text-like
// interfaces are deliberately excluded: a cleared text field must still send '' so it clears.
const emptyToNull = (v: unknown): unknown => (v === '' ? null : v)
const readonlyDef = def({ component: ReadonlyField })
const uuidDef = def({ component: ReadonlyField, serialize: emptyToNull })

const jsonDef: FieldTypeDef = {
  component: JsonField,
  ownsInput: true,
  defaultValue: () => null,
  parse: (raw) => raw ?? null,
  serialize: (v) => v ?? null,
  listColumn: asMinifiedJson,
}

const keyValueDef: FieldTypeDef = {
  component: KeyValueField,
  defaultValue: () => ({}),
  parse: (raw) => (raw && typeof raw === 'object' && !Array.isArray(raw) ? raw : {}),
  serialize: (v) => {
    if (!v || typeof v !== 'object' || Array.isArray(v)) return {}
    const out: Record<string, string> = {}
    for (const [k, val] of Object.entries(v as Record<string, unknown>)) {
      const key = k.trim()
      if (key === '') continue
      out[key] = toDisplayString(val)
    }
    return out
  },
  listColumn: asJoinedKeyValue,
}

const asItemCount: ListColumn = {
  format: (v) => (Array.isArray(v) ? i18n.global.t('fields.itemCount', v.length) : toDisplayString(v)),
}

export function isBlankRow(row: unknown, subFields: FieldMeta[]): boolean {
  if (!row || typeof row !== 'object') return true
  const r = row as Record<string, unknown>
  return subFields.every((f) => isEmpty(r[f.name], f))
}

// Each sub-field goes through its own serializer; a key whose serialized value is null or absent is left
// out of the row, so an untouched bool, number, date or file sub-field is not sent as '' or null.
export function serializeRow(row: unknown, subFields: FieldMeta[]): Record<string, unknown> {
  const r = row as Record<string, unknown>
  const entries = subFields
    .map((sub) => [sub.name, getFieldType(sub.interface).serialize(r[sub.name], sub)] as const)
    .filter(([, value]) => value !== null && value !== undefined)
  return Object.fromEntries(entries)
}

const repeaterDef: FieldTypeDef = {
  component: RepeaterField,
  defaultValue: () => [],
  parse: (raw) => (Array.isArray(raw) ? raw : []),
  serialize: (v, f) => {
    if (!Array.isArray(v)) return []
    const subs = f.fields ?? []
    return v.filter((row) => !isBlankRow(row, subs)).map((row) => serializeRow(row, subs))
  },
  listColumn: asItemCount,
}

// The all-zero Guid is no file; the server drops it as well.
const EMPTY_GUID = '00000000-0000-0000-0000-000000000000'

const filesDef: FieldTypeDef = {
  component: FilesField,
  defaultValue: () => [],
  parse: (raw) => (Array.isArray(raw) ? raw.map(String) : []),
  serialize: (v) => {
    if (!Array.isArray(v)) return []
    const seen = new Set<string>()
    const out: string[] = []
    for (const x of v) {
      const s = String(x)
      if (s.trim() === '' || s === EMPTY_GUID || seen.has(s)) continue
      seen.add(s)
      out.push(s)
    }
    return out
  },
  listColumn: null,
}

export const registry: Record<FieldInterface, FieldTypeDef> = {
  text: def({ component: TextField, listColumn: asString }),
  slug: def({ component: TextField, listColumn: asString }),
  email: def({ component: TextField, listColumn: asString }),
  url: def({ component: TextField, listColumn: asString }),
  color: def({ component: TextField, listColumn: asString }),
  phone: def({ component: TextField, listColumn: asString }),
  password: def({ component: PasswordField, writeOnly: true }),
  textarea: def({ component: TextareaField, listColumn: asString }),
  markdown: def({ component: TextareaField }),
  code: def({ component: TextareaField }),
  // richText is the only field whose component pulls in TipTap/ProseMirror, the
  // largest dependency in the SPA, so it alone is loaded on demand.
  richText: def({
    component: defineAsyncComponent(() => import('../../components/fields/RichTextField.vue')),
    serialize: (v) => (v == null || (typeof v === 'string' && isBlankMarkup(v)) ? null : v),
  }),
  number: def({ component: NumberField, serialize: emptyToNull, listColumn: asString }),
  slider: def({ component: NumberField, serialize: emptyToNull, listColumn: asString }),
  rating: def({ component: NumberField, serialize: emptyToNull, listColumn: asString }),
  boolean: def({ component: BooleanField, serialize: emptyToNull, listColumn: asYesNo }),
  checkbox: def({ component: BooleanField, serialize: emptyToNull, listColumn: asYesNo }),
  date: def({ component: DateField, serialize: dateTimeSerialize, listColumn: asCalendarDay }),
  time: def({ component: DateField, serialize: dateTimeSerialize, listColumn: asClockTime }),
  dateTime: def({ component: DateField, serialize: dateTimeSerialize, listColumn: asDate }),
  select: def({ component: SelectField, listColumn: asOption }),
  radio: def({ component: RadioField, listColumn: asOption }),
  divider: def({ component: DividerField }),
  file: def({ component: FileField, empty: null, serialize: fileSerialize }),
  image: def({ component: FileField, empty: null, serialize: fileSerialize }),
  multiSelect: optionMultiDef(MultiSelectField),
  checkboxGroup: optionMultiDef(CheckboxGroupField),
  tags: tagsDef,
  json: jsonDef,
  keyValue: keyValueDef,
  repeater: repeaterDef,
  files: filesDef,
  hidden: readonlyDef,
  uuid: uuidDef,
}

// A field the form renders with an input the user can change: not read-only, not a layout divider, and not one of the
// interfaces shown as plain text (hidden, uuid).
export function isEditableField(f: FieldMeta): boolean {
  const component = getFieldType(f.interface).component
  return !f.readOnly && component !== ReadonlyField && component !== DividerField
}

// A write-only field the user left empty on an update: the server keeps the stored value, so the field is neither
// sent nor required.
export function isUntouchedWriteOnly(f: FieldMeta, value: unknown): boolean {
  return getFieldType(f.interface).writeOnly === true && (value === undefined || value === null || value === '')
}

export function getFieldType(iface: string): FieldTypeDef {
  return registry[iface as FieldInterface] ?? readonlyDef
}
