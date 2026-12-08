import { describe, it, expect } from 'vitest'
import { buildItemPayload } from './buildItemPayload'
import { emptyLink, visiblePayloadFields } from './junctionLinks'
import type { CollectionMeta, FieldMeta, RelationMeta, LanguageInfo } from '../types/schema'
import type { FormModel } from '../types/itemForm'

function field(name: string, over: Partial<FieldMeta> = {}): FieldMeta {
  return { name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, ...over }
}
const meta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
  field('id', { isSystem: true }),
  field('status'),
  field('title', { translatable: true }),
]}
const locales: LanguageInfo[] = [
  { code: 'en', name: 'English', isDefault: true },
  { code: 'zh-TW', name: '繁中', isDefault: false },
]

describe('buildItemPayload (create)', () => {
  it('puts shared at top level and always includes default locale; omits empty non-default', () => {
    const model: FormModel = { shared: { status: 'draft' }, translations: { en: { title: 'Hi' }, 'zh-TW': { title: '' } }, relations: {} }
    const p = buildItemPayload(meta, model, locales, 'create')
    expect(p.status).toBe('draft')
    expect(p.translations).toEqual({ en: { title: 'Hi' } })
  })
  it('includes a non-default locale when it has content', () => {
    const model: FormModel = { shared: { status: 'draft' }, translations: { en: { title: 'Hi' }, 'zh-TW': { title: '嗨' } }, relations: {} }
    const p = buildItemPayload(meta, model, locales, 'create')
    expect(p.translations).toEqual({ en: { title: 'Hi' }, 'zh-TW': { title: '嗨' } })
  })
  it('omits empty optional shared fields on create', () => {
    const model: FormModel = { shared: { status: '' }, translations: { en: { title: 'Hi' }, 'zh-TW': { title: '' } }, relations: {} }
    const p = buildItemPayload(meta, model, locales, 'create')
    expect('status' in p).toBe(false)
  })
})

describe('buildItemPayload (update)', () => {
  it('keeps shared keys (partial) and only touched locales', () => {
    const model: FormModel = { shared: { status: 'published' }, translations: { en: { title: 'Hi' }, 'zh-TW': { title: '' } }, relations: {} }
    const p = buildItemPayload(meta, model, locales, 'update')
    expect(p.status).toBe('published')
    expect(p.translations).toEqual({ en: { title: 'Hi' } })
  })
})

describe('buildItemPayload password fields', () => {
  const pwMeta: CollectionMeta = { name: 'vault', label: 'Vault', relations: [], fields: [
    field('id', { isSystem: true }),
    field('name'),
    field('apiKey', { interface: 'password' }),
    field('phrase', { interface: 'password', translatable: true }),
  ]}
  const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]
  const model = (apiKey: string, phrase: string): FormModel =>
    ({ shared: { name: 'v', apiKey }, translations: { en: { phrase } }, relations: {} })

  it('leaves out an empty password on update, so the stored value is kept', () => {
    const p = buildItemPayload(pwMeta, model('', ''), langs, 'update')
    expect('apiKey' in p).toBe(false)
    expect(p.translations).toBeUndefined()
    expect(p.name).toBe('v')
  })
  it('leaves an empty translated password out of a locale entry that carries other fields', () => {
    const withTitle: CollectionMeta = { ...pwMeta, fields: [...pwMeta.fields, field('title', { translatable: true })] }
    const m: FormModel = { shared: { name: 'v', apiKey: '' }, translations: { en: { phrase: '', title: 'T' } }, relations: {} }
    expect(buildItemPayload(withTitle, m, langs, 'update').translations).toEqual({ en: { title: 'T' } })
  })
  it('sends a password the user typed on update, shared and translated', () => {
    const p = buildItemPayload(pwMeta, model('k2', 'p2'), langs, 'update')
    expect(p.apiKey).toBe('k2')
    expect(p.translations).toEqual({ en: { phrase: 'p2' } })
  })
  it('sends a whitespace-only password on update, as typed', () => {
    expect(buildItemPayload(pwMeta, model('  ', ''), langs, 'update').apiKey).toBe('  ')
  })
  it('on create omits an empty shared password and sends a typed one, as for any text field', () => {
    expect('apiKey' in buildItemPayload(pwMeta, model('', ''), langs, 'create')).toBe(false)
    expect(buildItemPayload(pwMeta, model('k1', ''), langs, 'create').apiKey).toBe('k1')
  })
  it('on create sends the empty translated password of the default locale, as it does for any text field', () => {
    expect(buildItemPayload(pwMeta, model('', ''), langs, 'create').translations).toEqual({ en: { phrase: '' } })
  })
  it('still sends an empty text field on update', () => {
    const textMeta: CollectionMeta = { ...pwMeta, fields: [field('id', { isSystem: true }), field('apiKey')] }
    expect(buildItemPayload(textMeta, { shared: { apiKey: '' }, translations: {}, relations: {} }, langs, 'update').apiKey).toBe('')
  })
})

describe('buildItemPayload file/image fields', () => {
  const fileMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('id', { isSystem: true }),
    field('heroImageId', { interface: 'file' }),
  ]}
  const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]

  it('serializes an empty file/image value as null (not "") on update, to avoid a backend Guid.Parse("") 500', () => {
    const model: FormModel = { shared: { heroImageId: '' }, translations: {}, relations: {} }
    const p = buildItemPayload(fileMeta, model, langs, 'update')
    expect(p.heroImageId).toBeNull()
  })

  it('round-trips a set file/image value unchanged on update', () => {
    const model: FormModel = { shared: { heroImageId: 'file-123' }, translations: {}, relations: {} }
    const p = buildItemPayload(fileMeta, model, langs, 'update')
    expect(p.heroImageId).toBe('file-123')
  })
})

describe('buildItemPayload date/time/dateTime fields', () => {
  const dtMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('id', { isSystem: true }),
    field('publishedAt', { interface: 'dateTime' }),
  ]}
  const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]

  it('serializes an empty dateTime value as null (not "") on update, to avoid a backend DateTime? parse 400', () => {
    const model: FormModel = { shared: { publishedAt: '' }, translations: {}, relations: {} }
    const p = buildItemPayload(dtMeta, model, langs, 'update')
    expect('publishedAt' in p).toBe(true)
    expect(p.publishedAt).toBeNull()
  })

  it('round-trips a set dateTime value unchanged on update', () => {
    const model: FormModel = { shared: { publishedAt: '2026-01-02T03:04:05Z' }, translations: {}, relations: {} }
    const p = buildItemPayload(dtMeta, model, langs, 'update')
    expect(p.publishedAt).toBe('2026-01-02T03:04:05Z')
  })
})

describe('buildItemPayload relations', () => {
  it('writes M2O FK (camelCased) and M2M id array; omits relatedList and untouched relations', () => {
    const model: FormModel = {
      shared: {}, translations: {},
      relations: { category: 'cat-1', tags: ['t1', 't2'] }, // comments untouched
    }
    const meta: CollectionMeta = {
      name: 'article', label: 'Article', fields: [], defaultDisplayField: null,
      relations: [
        { name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown', foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false },
        { name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect', foreignKey: null, displayTemplate: '{Name}', editable: true, selfReferencing: false },
        { name: 'comments', label: 'Comments', kind: 'oneToMany', targetCollection: 'comment', interface: 'relatedList', foreignKey: 'ArticleId', displayTemplate: '{Body}', editable: false, selfReferencing: false },
      ],
    }
    const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]
    const payload = buildItemPayload(meta, model, langs, 'update')
    expect(payload.categoryId).toBe('cat-1')
    expect(payload.tags).toEqual(['t1', 't2'])
    expect(payload).not.toHaveProperty('comments')
  })
  it('echoes version on update but not on create', () => {
    const model: FormModel = { shared: { status: 'draft' }, translations: {}, relations: {}, version: 3 }
    const upd = buildItemPayload(meta, model, locales, 'update')
    expect(upd.version).toBe(3)
    const created = buildItemPayload(meta, model, locales, 'create')
    expect(created).not.toHaveProperty('version')
  })
  it('omits version on update when the model has none', () => {
    const model: FormModel = { shared: { status: 'draft' }, translations: {}, relations: {} }
    const upd = buildItemPayload(meta, model, locales, 'update')
    expect(upd).not.toHaveProperty('version')
  })
  it('sends empty M2M array to clear, and null FK to clear', () => {
    const meta: CollectionMeta = {
      name: 'article', label: 'Article', fields: [], defaultDisplayField: null,
      relations: [
        { name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown', foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false },
        { name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect', foreignKey: null, displayTemplate: '{Name}', editable: true, selfReferencing: false },
      ],
    }
    const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]
    const model: FormModel = { shared: {}, translations: {}, relations: { category: null, tags: [] } }
    const payload = buildItemPayload(meta, model, langs, 'update')
    expect(payload.categoryId).toBeNull()
    expect(payload.tags).toEqual([])
  })
})

describe('buildItemPayload blank many-to-one', () => {
  const rel = (iface: string): RelationMeta => ({ name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category',
    interface: iface, foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false })
  const metaFor = (iface: string): CollectionMeta => ({ name: 'article', label: 'Article', fields: [], defaultDisplayField: null, relations: [rel(iface)] })
  const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]
  const model = (value: string | null): FormModel => ({ shared: {}, translations: {}, relations: { category: value } })

  it.each(['dropdown', 'treeSelect'])('leaves a blank %s many-to-one out of a create payload', (iface) => {
    expect(buildItemPayload(metaFor(iface), model(null), langs, 'create')).not.toHaveProperty('categoryId')
  })
  it('sends a chosen many-to-one on create', () => {
    expect(buildItemPayload(metaFor('dropdown'), model('c1'), langs, 'create').categoryId).toBe('c1')
  })
  it('still sends null for a cleared many-to-one on update', () => {
    expect(buildItemPayload(metaFor('dropdown'), model(null), langs, 'update').categoryId).toBeNull()
  })
})

describe('buildItemPayload junction links', () => {
  const tagsRel: RelationMeta = { name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect',
    foreignKey: null, displayTemplate: '{Name}', editable: true, selfReferencing: false,
    junctionCollection: 'articleTag', junctionPayloadFields: ['note', 'weight', 'secret'], sortField: 'sort' }
  const rolesRel: RelationMeta = { ...tagsRel, name: 'roles', label: 'Roles', targetCollection: 'role',
    junctionCollection: 'userRole', junctionPayloadFields: null, sortField: null }
  const articleMeta: CollectionMeta = { name: 'article', label: 'Article', fields: [field('status')], relations: [tagsRel, rolesRel] }
  const junctionMeta: CollectionMeta = { name: 'articleTag', label: 'Article tag', relations: [], fields: [
    field('articleId', { interface: 'uuid' }), field('tagId', { interface: 'uuid' }),
    field('note', { sort: 1, maxLength: 5, required: true }), field('weight', { interface: 'number', sort: 2 }),
    field('secret', { hidden: true }), field('sort', { interface: 'number' }),
  ] }
  const resolve = (n: string) => (n === 'articleTag' ? junctionMeta : undefined)
  const junctionLocales: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]

  const model: FormModel = { shared: { status: 'draft' }, translations: {}, version: 3,
    relations: { tags: [{ id: 't1', junction: { note: 'x', weight: 2 } }, { id: 't2', junction: { note: '', weight: null } }], roles: ['r1'] } }
  it('sends {id, ...payload} objects in order when the junction is writable', () => {
    const p = buildItemPayload(articleMeta, model, junctionLocales, 'update', { resolveCollection: resolve, canWriteJunction: () => true })
    expect(p.tags).toEqual([{ id: 't1', note: 'x', weight: 2 }, { id: 't2', note: '', weight: null }])
    expect(p.roles).toEqual(['r1'])
  })
  it('sends bare ids when the junction is not writable, and without options', () => {
    expect(buildItemPayload(articleMeta, model, junctionLocales, 'update', { resolveCollection: resolve, canWriteJunction: () => false }).tags).toEqual(['t1', 't2'])
    expect(buildItemPayload(articleMeta, model, junctionLocales, 'update').tags).toEqual(['t1', 't2'])
  })
  it('sends bare ids for a sortField-only relation even when writable (the server rejects objects there)', () => {
    const sortOnly: CollectionMeta = { ...articleMeta, relations: [{ ...tagsRel, junctionPayloadFields: null }] }
    const m: FormModel = { ...model, relations: { tags: [{ id: 't2', junction: {} }, { id: 't1', junction: {} }] } }
    expect(buildItemPayload(sortOnly, m, junctionLocales, 'update', { resolveCollection: resolve, canWriteJunction: () => true }).tags).toEqual(['t2', 't1'])
  })
  it('a freshly-added link (emptyLink defaults) serializes its numeric field as null, not "" (spec finding #1: '
    + 'a blank number would otherwise 400 the whole save)', () => {
    const link = emptyLink('t3', visiblePayloadFields(tagsRel, resolve))
    expect(link.junction).toEqual({ note: '', weight: '' }) // registry default, pre-serialize
    const m: FormModel = { ...model, relations: { tags: [link], roles: [] } }
    const p = buildItemPayload(articleMeta, m, junctionLocales, 'update', { resolveCollection: resolve, canWriteJunction: () => true })
    expect(p.tags).toEqual([{ id: 't3', note: '', weight: null }])
  })
})

describe('buildItemPayload fields loaded as null', () => {
  const loadedNulls = { shared: ['status'], translations: { en: ['title'] } }
  const base = (over: Partial<FormModel>): FormModel =>
    ({ shared: { status: '' }, translations: { en: { title: '' }, 'zh-TW': { title: '' } }, relations: {}, ...over })

  it('sends a shared field loaded as null and still empty as null', () => {
    const p = buildItemPayload(meta, base({ loadedNulls }), locales, 'update')
    expect(p.status).toBeNull()
  })
  it('sends a shared field the user cleared (loaded non-null) as an empty string', () => {
    const p = buildItemPayload(meta, base({ loadedNulls: { shared: [], translations: {} } }), locales, 'update')
    expect(p.status).toBe('')
  })
  it('keeps a typed value for a field loaded as null', () => {
    const p = buildItemPayload(meta, base({ shared: { status: 'draft' }, loadedNulls }), locales, 'update')
    expect(p.status).toBe('draft')
  })
  it('leaves a new item unchanged', () => {
    const p = buildItemPayload(meta, base({ shared: { status: '' }, loadedNulls }), locales, 'create')
    expect('status' in p).toBe(false)
  })
  it('sends a translation field loaded as null and still empty as null; a cleared one stays empty', () => {
    const multi: CollectionMeta = { ...meta, fields: [...meta.fields, field('summary', { translatable: true, sort: 5 })] }
    const model = base({
      translations: { en: { title: '', summary: '' }, 'zh-TW': { title: '' } },
      loadedNulls: { shared: [], translations: { en: ['title'] } },
    })
    // a sibling with content makes the locale sent; `title` was null, `summary` was cleared by the user
    const withContent = { ...model, translations: { ...model.translations, en: { title: '', summary: 'x' } } }
    const p = buildItemPayload(multi, withContent, locales, 'update')
    expect(p.translations).toEqual({ en: { title: null, summary: 'x' } })
    const cleared = { ...withContent, loadedNulls: { shared: [], translations: {} } }
    const q = buildItemPayload(multi, cleared, locales, 'update')
    expect(q.translations).toEqual({ en: { title: '', summary: 'x' } })
  })
})

describe('buildItemPayload (update, default locale cleared)', () => {
  const optMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('id', { isSystem: true }),
    field('title', { translatable: true }),
    field('summary', { translatable: true }),
  ]}
  const baselineTranslations = { en: { title: 'Hi', summary: 'S' }, 'zh-TW': { title: '嗨', summary: '' } }

  it('sends the same per-field values as a partial clear when the default locale is emptied, never the locale itself as null', () => {
    const model: FormModel = { shared: {}, translations: { en: { title: '', summary: '' }, 'zh-TW': { title: '嗨', summary: '' } }, relations: {} }
    const p = buildItemPayload(optMeta, model, locales, 'update', { baselineTranslations })
    expect(p.translations).toEqual({
      en: { title: '', summary: '' },
      'zh-TW': { title: '嗨', summary: '' },
    })
  })
  it('keeps a field loaded as null as null when the default locale is emptied', () => {
    const model: FormModel = { shared: {}, translations: { en: { title: '', summary: '' }, 'zh-TW': { title: '嗨', summary: '' } }, relations: {},
      loadedNulls: { shared: [], translations: { en: ['summary'] } } }
    const p = buildItemPayload(optMeta, model, locales, 'update', { baselineTranslations })
    expect((p.translations as any).en).toEqual({ title: '', summary: null })
  })
  it('sends no entry for the default locale when it was empty at baseline and still is', () => {
    const model: FormModel = { shared: {}, translations: { en: { title: '', summary: '' } }, relations: {} }
    const p = buildItemPayload(optMeta, model, locales, 'update', { baselineTranslations: { en: { title: '', summary: '' } } })
    expect(p.translations).toBeUndefined()
  })
  it('leaves an untouched default locale payload unchanged', () => {
    const model: FormModel = { shared: {}, translations: { en: { title: 'Hi', summary: 'S' }, 'zh-TW': { title: '嗨', summary: '' } }, relations: {} }
    const p = buildItemPayload(optMeta, model, locales, 'update', { baselineTranslations })
    expect(p.translations).toEqual({ en: { title: 'Hi', summary: 'S' }, 'zh-TW': { title: '嗨', summary: '' } })
  })
  it('still sends a non-default locale emptied since baseline as null', () => {
    const model: FormModel = { shared: {}, translations: { en: { title: 'Hi', summary: 'S' }, 'zh-TW': { title: '', summary: '' } }, relations: {} }
    const p = buildItemPayload(optMeta, model, locales, 'update', { baselineTranslations })
    expect(p.translations).toEqual({ en: { title: 'Hi', summary: 'S' }, 'zh-TW': null })
  })
  it('create mode keeps sending the default locale with its serialized values', () => {
    const model: FormModel = { shared: {}, translations: { en: { title: '', summary: '' } }, relations: {} }
    const p = buildItemPayload(optMeta, model, locales, 'create')
    expect(p.translations).toEqual({ en: { title: '', summary: '' } })
  })
})

describe('buildItemPayload empty rich text', () => {
  const rtMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('id', { isSystem: true }),
    field('notes', { interface: 'richText' }),
    field('body', { interface: 'richText', translatable: true }),
  ]}
  it('serializes empty rich text markup as null on update, shared and translatable', () => {
    const model: FormModel = { shared: { notes: '<p></p>' }, translations: { en: { body: '<p><br></p>' } }, relations: {} }
    const p = buildItemPayload(rtMeta, model, locales, 'update', { baselineTranslations: { en: { body: '<p>x</p>' } } })
    expect(p.notes).toBeNull()
    expect(p.translations).toEqual({ en: { body: null } })
  })
  it('create still sends a whitespace-only optional shared value', () => {
    const withStatus: CollectionMeta = { ...rtMeta, fields: [...rtMeta.fields, field('status')] }
    const model: FormModel = { shared: { notes: '', status: '  ' }, translations: { en: { body: 'x' } }, relations: {} }
    const p = buildItemPayload(withStatus, model, locales, 'create')
    expect(p.status).toBe('  ')
  })
  it('omits empty rich text markup on create and keeps real markup unchanged', () => {
    const model: FormModel = { shared: { notes: '<p></p>' }, translations: { en: { body: '<p>x</p>' } }, relations: {} }
    const p = buildItemPayload(rtMeta, model, locales, 'create')
    expect('notes' in p).toBe(false)
    expect(p.translations).toEqual({ en: { body: '<p>x</p>' } })
  })
  it('sends null for an empty translatable rich text on create for the default locale', () => {
    const model: FormModel = { shared: {}, translations: { en: { body: '<p></p>' } }, relations: {} }
    const p = buildItemPayload(rtMeta, model, locales, 'create')
    expect(p.translations).toEqual({ en: { body: null } })
  })
})

describe('buildItemPayload non-default locale holding markup-like plain text', () => {
  it('counts a plain text value such as <TBD> as content and sends it on create and update', () => {
    const model: FormModel = { shared: { status: 'x' }, translations: { en: { title: 'Hi' }, 'zh-TW': { title: '<TBD>' } }, relations: {} }
    expect((buildItemPayload(meta, model, locales, 'create').translations as any)['zh-TW']).toEqual({ title: '<TBD>' })
    const p = buildItemPayload(meta, model, locales, 'update', { baselineTranslations: { en: { title: 'Hi' }, 'zh-TW': { title: '<TBD>' } } })
    expect((p.translations as any)['zh-TW']).toEqual({ title: '<TBD>' })
  })
})

describe('buildItemPayload non-default locale left with only blank collection elements', () => {
  const faqMeta: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
    field('id', { isSystem: true }),
    field('tags', { interface: 'multiSelect', translatable: true }),
    field('props', { interface: 'keyValue', translatable: true }),
    field('faqs', { interface: 'repeater', translatable: true, fields: [field('q'), field('a')] }),
    field('docs', { interface: 'files', translatable: true }),
  ]}
  const baseline = { en: { tags: ['x'] }, 'zh-TW': { tags: ['x'], props: { a: 'b' }, faqs: [{ q: 'q', a: 'a' }], docs: ['id-1'] } }
  const blank = { tags: [''], props: { '': 'x' }, faqs: [{ q: '', a: '' }], docs: [''] }

  it('sends null for the locale instead of an entry of empty collections', () => {
    const model: FormModel = { shared: {}, translations: { en: { tags: ['x'], props: {}, faqs: [], docs: [] }, 'zh-TW': blank }, relations: {} }
    const p = buildItemPayload(faqMeta, model, locales, 'update', { baselineTranslations: baseline })
    expect((p.translations as any)['zh-TW']).toBeNull()
  })
  it('sends nothing for a locale that was empty at baseline and holds only blank elements', () => {
    const model: FormModel = { shared: {}, translations: { en: { tags: ['x'], props: {}, faqs: [], docs: [] }, 'zh-TW': blank }, relations: {} }
    const p = buildItemPayload(faqMeta, model, locales, 'update', { baselineTranslations: { en: baseline.en, 'zh-TW': blank } })
    expect((p.translations as any)['zh-TW']).toBeUndefined()
  })
  it('omits the locale on create', () => {
    const model: FormModel = { shared: {}, translations: { en: { tags: ['x'], props: {}, faqs: [], docs: [] }, 'zh-TW': blank }, relations: {} }
    const p = buildItemPayload(faqMeta, model, locales, 'create')
    expect((p.translations as any)['zh-TW']).toBeUndefined()
  })
})

describe('buildItemPayload with an unreadable target collection', () => {
  const langs: LanguageInfo[] = [{ code: 'en', name: 'English', isDefault: true }]
  const rel = (over: Partial<RelationMeta>): RelationMeta => ({
    name: 'x', label: 'X', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown',
    foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false, ...over,
  })
  const m: CollectionMeta = {
    name: 'article', label: 'Article', defaultDisplayField: null,
    fields: [
      field('status'),
      field('hero', { interface: 'image' }),
      field('gallery', { interface: 'files' }),
      field('attachment', { interface: 'file' }),
      field('cover', { interface: 'image', translatable: true }),
    ],
    relations: [
      rel({ name: 'category', targetCollection: 'category' }),
      rel({ name: 'parent', targetCollection: 'article', foreignKey: 'ParentId', interface: 'treeSelect', selfReferencing: true }),
      rel({ name: 'tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect', foreignKey: null }),
    ],
  }
  const model: FormModel = {
    shared: { status: 'draft', hero: 'f1', gallery: ['f2'], attachment: null },
    translations: { en: { cover: 'f3' } },
    relations: { category: 'c1', parent: null, tags: [] },
  }
  const denying = (...names: string[]) => ({ canReadCollection: (n: string) => !names.includes(n) })

  for (const mode of ['create', 'update'] as const) {
    it(`omits a many-to-one foreign key and a many-to-many array on ${mode}`, () => {
      const p = buildItemPayload(m, model, langs, mode, denying('category', 'tag', 'article'))
      expect(p).not.toHaveProperty('categoryId')
      expect(p).not.toHaveProperty('parentId')
      expect(p).not.toHaveProperty('tags')
      expect(p.status).toBe('draft')
    })
    it(`omits shared file, image and files fields on ${mode}`, () => {
      const p = buildItemPayload(m, model, langs, mode, denying('file'))
      expect(p).not.toHaveProperty('hero')
      expect(p).not.toHaveProperty('gallery')
      expect(p).not.toHaveProperty('attachment')
      expect(p.status).toBe('draft')
      expect(p.categoryId).toBe('c1')
      expect(p.tags).toEqual([])
    })
    it(`leaves a translatable file field out of every locale entry on ${mode}`, () => {
      const p = buildItemPayload(m, model, langs, mode, denying('file'))
      expect(p.translations).toEqual({ en: {} })
    })
    it(`is identical to the payload without the option when every collection is readable on ${mode}`, () => {
      const without = buildItemPayload(m, model, langs, mode)
      expect(buildItemPayload(m, model, langs, mode, { canReadCollection: () => true })).toEqual(without)
    })
  }
  it('still counts the loaded value of an unreadable translatable file field as locale content', () => {
    const two: LanguageInfo[] = [...langs, { code: 'fr', name: 'French', isDefault: false }]
    const imageOnly: FormModel = { ...model, translations: { en: { cover: 'f3' }, fr: { cover: 'f4' } } }
    const p = buildItemPayload(m, imageOnly, two, 'update', {
      ...denying('file'), baselineTranslations: { en: { cover: 'f3' }, fr: { cover: 'f4' } },
    })
    expect(p.translations).toEqual({ en: {}, fr: {} })
  })
  it('sends the file keys and relation keys on update when the option is absent', () => {
    const p = buildItemPayload(m, model, langs, 'update')
    expect(p).toMatchObject({ hero: 'f1', gallery: ['f2'], attachment: null, categoryId: 'c1', parentId: null, tags: [] })
  })
})
