// Response data for the mocked admin API. Shapes follow frontend/src/types/schema.ts and the
// modules under frontend/src/api. Collection names start with `probe_`, so a fork's own
// collections and extensions never match them.

export type Json = Record<string, unknown>

export const PRODUCTS = 'probe_products'
export const CATEGORIES = 'probe_category'

export function guid(n: number): string {
  return `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`
}

export const ITEM_ID = guid(1)
export const ROLE_ID = guid(1)
export const USER_ID = guid(1)
export const SELF_ID = guid(900)

const LONG_UNBROKEN = 'verylongunbrokenpath'.repeat(6)
export const LONG_URL = `https://example.com/${LONG_UNBROKEN}`
// One unbroken line, as a minified document is.
const LONG_JSON_TEXT = `${LONG_URL}${LONG_URL}`

function field(name: string, iface: string, extra: Json = {}): Json {
  return {
    name,
    label: `Field ${name}`,
    interface: iface,
    required: false,
    searchable: true,
    sortable: true,
    readOnly: false,
    hidden: false,
    translatable: false,
    sort: 0,
    isSystem: false,
    ...extra,
  }
}

const OPTIONS = ['Alpha option', 'Beta option', 'Gamma option', 'Delta option', 'Epsilon option'].map((label) => ({
  value: label.charAt(0),
  label,
}))

// An option and a category with a label of 130 characters, as a pasted sentence is, for the chips.
export const LONG_CHIP_LABEL = 'A pasted sentence that the chip has to cut short, '.repeat(3).slice(0, 130)
const LONG_OPTION = { value: 'Z', label: LONG_CHIP_LABEL }

function relation(name: string, iface: string, extra: Json = {}): Json {
  return {
    name,
    label: name,
    kind: 'manyToMany',
    targetCollection: CATEGORIES,
    interface: iface,
    editable: true,
    selfReferencing: false,
    displayTemplate: '{name}',
    ...extra,
  }
}

function collection(name: string, fields: Json[], extra: Json = {}): Json {
  return {
    name,
    label: name,
    group: 'Content',
    defaultDisplayField: 'name',
    fields,
    relations: [],
    creatable: true,
    ...extra,
  }
}

// Fourteen text-like fields come first (name, summary, twelve specs). The list shows the first six of
// them, so the long values sit in those; the form carries all of them and the rest.
const productFields: Json[] = [
  field('name', 'text', { translatable: true }),
  field('summary', 'textarea', { translatable: true }),
  ...Array.from({ length: 12 }, (_, i) => field(`spec${i}`, 'text')),
  field('body', 'richText'),
  field('tags', 'tags'),
  field('json', 'json'),
  field('kv', 'keyValue'),
  field('sel', 'select', { options: OPTIONS }),
  field('multi', 'multiSelect', { options: [...OPTIONS, LONG_OPTION] }),
  field('radio', 'radio', { options: OPTIONS }),
  field('cbg', 'checkboxGroup', { options: OPTIONS }),
  field('when', 'dateTime'),
  field('day', 'date'),
  field('num', 'number'),
  field('flag', 'boolean'),
  field('ro', 'text', { readOnly: true }),
  field('img', 'image'),
  field('files', 'files'),
  field('gallery', 'gallery'),
  field('rep', 'repeater', {
    fields: [field('a', 'text'), field('n', 'number'), field('d', 'dateTime'), field('b', 'textarea')],
  }),
]

export const SCHEMA: Json[] = [
  collection(PRODUCTS, productFields, {
    revisions: true,
    softDelete: true,
    relations: [
      relation('cats', 'tagSelect'),
      relation('main', 'dropdown', { kind: 'manyToOne', foreignKey: 'mainId' }),
      relation('tree', 'treeSelect', { kind: 'manyToOne', foreignKey: 'treeId' }),
    ],
  }),
  collection(CATEGORIES, [field('name', 'text')]),
  collection('file', [field('fileName', 'text')], { group: 'System', softDelete: true }),
  collection('mediaFolder', [field('name', 'text')], { group: 'System' }),
  collection('role', [field('name', 'text')], { group: 'System' }),
  collection('user', [field('email', 'text'), field('name', 'text')], {
    group: 'System',
    relations: [relation('roles', 'tagSelect', { targetCollection: 'role' })],
  }),
]

const LONG_SENTENCE = 'A summary that keeps going for a while, the way copied text often does. '.repeat(3)

// The first list columns carry the long values, as a real catalogue's first columns often do.
function specValue(index: number, long: boolean): string {
  return long && index === 0 ? LONG_URL : `Some value ${index}`
}

const LONG_CODE_BLOCK = `<pre><code>${'const value = compute(first, second); '.repeat(5)}</code></pre>`
// Extra collections without a group, so each is a row of its own in the sidebar, also in its folded
// rail; a grouped collection hides in the rail. For a navigation taller than the window.
export function extraCollections(count: number): Json[] {
  return Array.from({ length: count }, (_, i) => collection(`probe_extra_${i + 1}`, [field('name', 'text')], { group: null }))
}

const SIX_COLUMN_TABLE = `<table><tbody><tr>${'<td><p>Specification</p></td>'.repeat(6)}</tr></tbody></table>`

// Headings in cells, one of them next to a long unbroken value.
const HEADING_TABLE = `<table><tbody><tr><td><h2>Measurement</h2></td><td><h3>Specification</h3></td><td><p>${LONG_URL}</p></td></tr></tbody></table>`

function richBody(long: boolean): string {
  if (!long) return '<p>Short text</p>'
  return `<p>${LONG_URL}</p>${SIX_COLUMN_TABLE}${HEADING_TABLE}${LONG_CODE_BLOCK}`
}

export function product(n: number, long: boolean): Json {
  return {
    id: guid(n),
    version: 1,
    name: `Name ${n}`,
    summary: long ? LONG_SENTENCE : 'Summary text',
    ...Object.fromEntries(Array.from({ length: 12 }, (_, i) => [`spec${i}`, specValue(i, long)])),
    body: richBody(long),
    tags: [{ value: 'one-tag' }, { value: 'a much longer tag value here' }],
    json: long ? { text: LONG_JSON_TEXT } : { a: 1 },
    kv: { key: 'v', k2: long ? LONG_URL : 'short' },
    sel: 'A',
    multi: ['A', 'B', 'G', 'D', 'Z'],
    radio: 'A',
    cbg: ['A'],
    when: '2027-01-01T10:00:00Z',
    day: '2027-01-01T00:00:00Z',
    num: 3,
    flag: true,
    ro: long ? LONG_URL : 'read only',
    files: [],
    gallery: [],
    rep: [{ a: 'x', n: 1, d: '2027-01-01T10:00:00Z', b: 'text' }],
    cats: [
      ...[1, 2, 3].map((k) => ({ id: guid(k), name: `Category long name ${k}` })),
      { id: guid(4), name: LONG_CHIP_LABEL },
    ],
    translations: { en: { name: `Name ${n}`, summary: 'Summary text' } },
    deletedAt: null,
  }
}

export const WORD_TYPE = 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
const FILE_TYPES = ['text/plain', 'image/png', 'text/plain', WORD_TYPE]

export function files(long: boolean): Json[] {
  return [1, 2, 3, 4].map((n) => ({
    id: guid(n),
    version: 1,
    fileName: fileName(n, long),
    contentType: FILE_TYPES[n - 1],
    size: 1024 * n,
    width: n === 2 ? 1 : null,
    height: n === 2 ? 1 : null,
    status: 'ready',
    folderId: null,
    createdAt: '2027-01-01T10:00:00Z',
    translations: {},
  }))
}

function fileName(n: number, long: boolean): string {
  if (n === 1) return long ? `${'Long_file_name_'.repeat(8)}.pdf` : 'report.pdf'
  if (n === 4) return 'contract.docx'
  return n === 2 ? 'photo.png' : 'notes.txt'
}

// A folder name without a break, as a pasted path or identifier is.
export const LONG_FOLDER_NAME = 'Long_folder_name_'.repeat(8)

// Fourteen top-level folders and two levels below the first of them.
export function folders(): Json[] {
  const top = Array.from({ length: 14 }, (_, i) => ({
    id: guid(100 + i),
    version: 1,
    name: i === 0 ? LONG_FOLDER_NAME : `Folder with quite a long name ${i + 1}`,
    parentId: null,
    parent: null,
  }))
  const child = { id: guid(120), version: 1, name: 'Nested folder', parentId: top[0].id, parent: { id: top[0].id } }
  const grandchild = { id: guid(121), version: 1, name: 'Nested deeper', parentId: child.id, parent: { id: child.id } }
  return [...top, child, grandchild]
}

export function revisions(): Json[] {
  return Array.from({ length: 12 }, (_, i) => ({
    revisionNumber: 12 - i,
    operation: 'update',
    createdAt: '2027-01-01T10:00:00Z',
    createdBy: 'Some One',
    sourceRevisionNumber: null,
  }))
}

const LANGUAGES = [
  ['en', 'English'],
  ['zh-TW', '繁體中文'],
  ['ja', '日本語'],
  ['de', 'Deutsch'],
  ['fr', 'Français'],
  ['es', 'Español'],
]

export function languages(count: number): Json[] {
  return LANGUAGES.slice(0, count).map(([code, name], i) => ({ code, name, isDefault: i === 0 }))
}
