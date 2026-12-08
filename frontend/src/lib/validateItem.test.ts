import { describe, it, expect } from 'vitest'
import { validateItem } from './validateItem'
import type { CollectionMeta, FieldMeta, RelationMeta } from '../types/schema'
import type { FormModel } from '../types/itemForm'

function field(name: string, over: Partial<FieldMeta> = {}): FieldMeta {
  return { name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false, ...over }
}
const meta: CollectionMeta = { name: 'article', label: 'Article', fields: [
  field('status', { required: true }),
  field('title', { translatable: true, required: true }),
], relations: [] }

describe('validateItem', () => {
  it('flags empty required shared and default-locale required translatable', () => {
    const model: FormModel = { shared: { status: '' }, translations: { en: { title: '' }, 'zh-TW': { title: '' } }, relations: {} }
    const errs = validateItem(meta, model, 'en')
    expect(errs.status).toMatch(/required/i)
    expect(errs.title).toMatch(/required/i)
  })
  it('does not block on missing non-default locale', () => {
    const model: FormModel = { shared: { status: 'draft' }, translations: { en: { title: 'Hi' }, 'zh-TW': { title: '' } }, relations: {} }
    expect(validateItem(meta, model, 'en')).toEqual({})
  })
  it('rejects over-long shared values and accepts exactly-at-limit', () => {
    const lenMeta: CollectionMeta = { name: 'article', label: 'Article', fields: [
      field('name', { label: 'Name', maxLength: 5 }),
    ], relations: [] }
    const tooLongModel: FormModel = { shared: { name: 'x'.repeat(6) }, translations: {}, relations: {} }
    expect(validateItem(lenMeta, tooLongModel, 'en')).toEqual({ name: 'Name must be at most 5 characters.' })
    const atLimitModel: FormModel = { shared: { name: 'x'.repeat(5) }, translations: {}, relations: {} }
    expect(validateItem(lenMeta, atLimitModel, 'en')).toEqual({})
  })
  it('rejects over-long default-locale translatable values', () => {
    const lenMeta: CollectionMeta = { name: 'article', label: 'Article', fields: [
      field('title', { label: 'Title', translatable: true, maxLength: 5 }),
    ], relations: [] }
    const model: FormModel = { shared: {}, translations: { en: { title: 'x'.repeat(6) } }, relations: {} }
    expect(validateItem(lenMeta, model, 'en')).toEqual({ title: 'Title must be at most 5 characters.' })
  })
})

describe('validateItem junction links', () => {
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

  const base: FormModel = { shared: { status: 'draft' }, translations: {}, relations: {} }
  it('reports the first required/maxLength violation with its row number under the relation name', () => {
    const m = { ...base, relations: { tags: [{ id: 't1', junction: { note: 'ok', weight: 1 } }, { id: 't2', junction: { note: '', weight: 1 } }] } }
    expect(validateItem(articleMeta, m, 'en', resolve)).toEqual({ tags: 'Tags › note is required (row 2).' })
    const long = { ...base, relations: { tags: [{ id: 't1', junction: { note: 'toolong', weight: 1 } }] } }
    expect(validateItem(articleMeta, long, 'en', resolve)).toEqual({ tags: 'Tags › note must be at most 5 characters (row 1).' })
  })
  it('treats a whitespace-only required junction value as missing', () => {
    const m = { ...base, relations: { tags: [{ id: 't1', junction: { note: '   ', weight: 1 } }] } }
    expect(validateItem(articleMeta, m, 'en', resolve)).toEqual({ tags: 'Tags › note is required (row 1).' })
  })
  it('passes valid links and ignores id[] relations and calls without a resolver', () => {
    const ok = { ...base, relations: { tags: [{ id: 't1', junction: { note: 'ok', weight: null } }], roles: ['r1'] } }
    expect(validateItem(articleMeta, ok, 'en', resolve)).toEqual({})
    const bad = { ...base, relations: { tags: [{ id: 't1', junction: { note: '' } }] } }
    expect(validateItem(articleMeta, bad, 'en')).toEqual({})
  })

  describe('canWriteJunction (finding #2: no unsaveable form for a relation the user cannot write)', () => {
    const requiredEmpty = { ...base, relations: { tags: [{ id: 't1', junction: { note: '', weight: 1 } }] } }
    it('skips payload validation for a relation whose junction the caller cannot write', () => {
      expect(validateItem(articleMeta, requiredEmpty, 'en', resolve, () => false)).toEqual({})
    })
    it('still validates a relation the caller can write, unchanged from the no-canWriteJunction case', () => {
      expect(validateItem(articleMeta, requiredEmpty, 'en', resolve, () => true))
        .toEqual({ tags: 'Tags › note is required (row 1).' })
    })
  })
})

describe('validateItem per-locale translations', () => {
  const fm = (translations: FormModel['translations']): FormModel => ({ shared: { status: 'draft' }, translations, relations: {} })
  const twoFields: CollectionMeta = { name: 'article', label: 'Article', fields: [
    field('status'),
    field('title', { label: 'Title', translatable: true, required: true }),
    field('body', { label: 'Body', translatable: true, required: true }),
  ], relations: [] }

  it('flags a required field missing in a non-default locale that has content, keyed by locale', () => {
    const errs = validateItem(twoFields, fm({ en: { title: 'a', body: 'b' }, 'zh-TW': { title: '標', body: '' } }), 'en')
    expect(errs).toEqual({ 'zh-TW:body': 'Body is required.' })
  })
  it('does not flag an untouched non-default locale', () => {
    expect(validateItem(twoFields, fm({ en: { title: 'a', body: 'b' }, 'zh-TW': { title: '', body: '' } }), 'en')).toEqual({})
  })
  it('keeps the bare field key for the default locale', () => {
    const errs = validateItem(twoFields, fm({ en: { title: '', body: 'b' }, 'zh-TW': { title: '', body: '' } }), 'en')
    expect(errs).toEqual({ title: 'Title is required.' })
  })
  it('applies maxLength to a non-default locale that has content', () => {
    const lenMeta: CollectionMeta = { name: 'a', label: 'A', fields: [
      field('title', { label: 'Title', translatable: true, maxLength: 3 }),
    ], relations: [] }
    expect(validateItem(lenMeta, fm({ en: { title: 'ok' }, fr: { title: 'toolong' } }), 'en'))
      .toEqual({ 'fr:title': 'Title must be at most 3 characters.' })
  })
})

describe('validateItem password fields', () => {
  const pwMeta: CollectionMeta = { name: 'vault', label: 'Vault', relations: [], fields: [
    field('pin', { label: 'Pin', interface: 'password', required: true }),
    field('phrase', { label: 'Phrase', interface: 'password', required: true, translatable: true }),
  ]}
  const run = (pin: string, phrase: string, mode?: 'create' | 'update') =>
    validateItem(pwMeta, { shared: { pin }, translations: { en: { phrase } }, relations: {} }, 'en',
      undefined, undefined, undefined, { mode })

  it('requires an empty password on create', () => {
    expect(run('', '', 'create')).toEqual({ pin: 'Pin is required.', phrase: 'Phrase is required.' })
    expect(Object.keys(run('', ''))).toEqual(['pin', 'phrase'])
  })
  it('does not require an untouched password on update, shared or translated', () => {
    expect(run('', '', 'update')).toEqual({})
  })
  it('accepts a typed password on update and on create', () => {
    expect(run('1234', 'x', 'update')).toEqual({})
    expect(run('1234', 'x', 'create')).toEqual({})
  })
  it('still requires an empty text field on update', () => {
    const textMeta: CollectionMeta = { name: 'vault', label: 'Vault', relations: [],
      fields: [field('pin', { label: 'Pin', required: true })] }
    const errs = validateItem(textMeta, { shared: { pin: '' }, translations: { en: {} }, relations: {} }, 'en',
      undefined, undefined, undefined, { mode: 'update' })
    expect(errs.pin).toMatch(/required/i)
  })
})

describe('validateItem blank values', () => {
  const m = (over: Partial<FieldMeta>): CollectionMeta => ({ name: 'article', label: 'Article', relations: [],
    fields: [field('f', { label: 'F', ...over })] })
  const run = (meta: CollectionMeta, v: unknown) =>
    validateItem(meta, { shared: { f: v }, translations: { en: {} }, relations: {} }, 'en')

  it('flags a whitespace-only required text value', () => {
    expect(run(m({ required: true }), '   ').f).toMatch(/required/i)
  })
  it('does not flag a whitespace-only optional text value', () => {
    expect(run(m({}), '   ')).toEqual({})
  })
  it.each(['<p></p>', '<p><br></p>', '<p> </p><br/>'])('flags required rich text %s', (v) => {
    expect(run(m({ interface: 'richText', required: true }), v).f).toMatch(/required/i)
  })
  it('accepts required rich text with content', () => {
    expect(run(m({ interface: 'richText', required: true }), '<p>x</p>')).toEqual({})
  })
  it('keeps numbers and booleans, including 0 and false, as filled', () => {
    expect(run(m({ interface: 'number', required: true }), 0)).toEqual({})
    expect(run(m({ interface: 'boolean', required: true }), false)).toEqual({})
  })
  it('a plain text field containing literal paragraph markup is not blank', () => {
    expect(run(m({ required: true }), '<p></p>')).toEqual({})
  })
  it('applies the same rule to a required translatable rich text field', () => {
    const meta = m({ interface: 'richText', required: true, translatable: true })
    const errs = validateItem(meta, { shared: {}, translations: { en: { f: '<p></p>' } }, relations: {} }, 'en')
    expect(errs.f).toMatch(/required/i)
  })
})

describe('validateItem required collection fields', () => {
  const required = (iface: string, value: unknown, extra: Partial<FieldMeta> = {}): Record<string, string> => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('f', { interface: iface as FieldMeta['interface'], required: true, ...extra }),
    ] }
    return validateItem(m, { shared: { f: value }, translations: {}, relations: {} }, 'en')
  }

  it.each([
    ['tags', []],
    ['tags', [{ value: '  ' }]],
    ['multiSelect', []],
    ['multiSelect', ['', ' ']],
    ['checkboxGroup', []],
    ['files', []],
    ['files', ['']],
    ['files', ['00000000-0000-0000-0000-000000000000']],
    ['keyValue', {}],
    ['keyValue', { ' ': 'x' }],
    ['repeater', []],
    ['repeater', [{ q: '' }, { q: '  ' }]],
  ])('requires a non-empty %s collection: %j fails', (iface, value) => {
    expect(required(iface, value, { fields: [field('q')] }).f).toMatch(/required/i)
  })

  it.each([
    ['tags', [{ value: 'a' }]],
    ['multiSelect', ['a']],
    ['checkboxGroup', ['a']],
    ['files', ['id-1']],
    ['keyValue', { k: '' }],
    ['repeater', [{ q: 'x' }]],
  ])('accepts a filled %s collection', (iface, value) => {
    expect(required(iface, value, { fields: [field('q')] })).toEqual({})
  })

  it.each([[[]], [{}]])('accepts %j for a required json field', (value) => {
    expect(required('json', value)).toEqual({})
  })

  it('still requires a json field that holds nothing', () => {
    expect(required('json', null).f).toMatch(/required/i)
  })
})

describe('validateItem fields the user cannot edit', () => {
  it('does not require a ReadOnly required field', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('code', { required: true, readOnly: true }),
    ] }
    expect(validateItem(m, { shared: { code: '' }, translations: {}, relations: {} }, 'en')).toEqual({})
  })
  it.each(['hidden', 'uuid'])('does not require a %s field, which the form renders without an input', (iface) => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('ref', { interface: iface as FieldMeta['interface'], required: true }),
    ] }
    expect(validateItem(m, { shared: { ref: '' }, translations: {}, relations: {} }, 'en')).toEqual({})
  })
  it('does not check the length of a ReadOnly field', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('code', { readOnly: true, maxLength: 2 }),
    ] }
    expect(validateItem(m, { shared: { code: 'abc' }, translations: {}, relations: {} }, 'en')).toEqual({})
  })
  it('does not require a divider', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('sep', { interface: 'divider', required: true }),
    ] }
    expect(validateItem(m, { shared: { sep: '' }, translations: {}, relations: {} }, 'en')).toEqual({})
  })
  it('still requires an editable field next to a ReadOnly one', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('code', { required: true, readOnly: true }),
      field('name', { required: true }),
    ] }
    const errs = validateItem(m, { shared: { code: '', name: '' }, translations: {}, relations: {} }, 'en')
    expect(Object.keys(errs)).toEqual(['name'])
  })
})

describe('validateItem with an unreadable target collection', () => {
  const none = () => false
  it('does not require a file field whose collection the caller cannot read', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('hero', { interface: 'image', required: true, label: 'Hero' }),
    ] }
    const model: FormModel = { shared: { hero: null }, translations: {}, relations: {} }
    expect(validateItem(m, model, 'en')).toHaveProperty('hero')
    expect(validateItem(m, model, 'en', undefined, undefined, undefined, { canReadCollection: none })).toEqual({})
  })
  it('does not require a translatable file field whose collection the caller cannot read', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('cover', { interface: 'image', required: true, translatable: true }),
    ] }
    const model: FormModel = { shared: {}, translations: { en: { cover: null } }, relations: {} }
    expect(validateItem(m, model, 'en')).toHaveProperty('cover')
    expect(validateItem(m, model, 'en', undefined, undefined, undefined, { canReadCollection: none })).toEqual({})
  })
  it('still requires the other translatable fields of a locale', () => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('cover', { interface: 'image', required: true, translatable: true }),
      field('title', { required: true, translatable: true }),
    ] }
    const model: FormModel = { shared: {}, translations: { en: { cover: null, title: '' } }, relations: {} }
    expect(Object.keys(validateItem(m, model, 'en', undefined, undefined, undefined, { canReadCollection: none }))).toEqual(['title'])
  })
  it('does not validate the payload rows of links whose target the caller cannot read', () => {
    const rel: RelationMeta = { name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect',
      foreignKey: null, displayTemplate: '{Name}', editable: true, selfReferencing: false,
      junctionCollection: 'articleTag', junctionPayloadFields: ['note'], sortField: null }
    const m: CollectionMeta = { name: 'article', label: 'Article', fields: [], relations: [rel] }
    const resolve = (n: string): CollectionMeta | undefined => (n === 'articleTag'
      ? { name: 'articleTag', label: 'Tag link', relations: [], fields: [field('note', { required: true })] }
      : undefined)
    const model: FormModel = { shared: {}, translations: {}, relations: { tags: [{ id: 't1', junction: { note: '' } }] } }
    expect(validateItem(m, model, 'en', resolve)).toHaveProperty('tags')
    expect(validateItem(m, model, 'en', resolve, undefined, undefined, { canReadCollection: none })).toEqual({})
  })
})

describe('validateItem repeater rows', () => {
  const sub = (name: string, iface: string, over: Partial<FieldMeta> = {}) =>
    field(name, { interface: iface as FieldMeta['interface'], label: name.toUpperCase(), ...over })
  const check = (rows: unknown, subs: FieldMeta[], over: Partial<FieldMeta> = {}): Record<string, string> => {
    const m: CollectionMeta = { name: 'article', label: 'Article', relations: [], fields: [
      field('faqs', { interface: 'repeater', label: 'FAQs', fields: subs, ...over }),
    ] }
    return validateItem(m, { shared: { faqs: rows }, translations: {}, relations: {} }, 'en')
  }

  it.each([
    ['boolean', ''],
    ['checkbox', ''],
    ['number', ''],
    ['date', ''],
    ['time', ''],
    ['text', ''],
    ['text', '   '],
    ['select', ''],
  ])('reports an untouched required %s sub-field (%j) with the row number and label', (iface, untouched) => {
    const errs = check([{ q: 'kept', x: untouched }], [sub('q', 'text'), sub('x', iface, { required: true })])
    expect(errs.faqs).toBe('FAQs › X is required (row 1).')
  })

  it.each([
    ['boolean', false], ['checkbox', true], ['number', 0], ['date', '2026-01-02'],
    ['time', '10:30'], ['text', 'a'], ['select', 'k'],
  ])('accepts a filled required %s sub-field (%j)', (iface, value) => {
    expect(check([{ q: 'kept', x: value }], [sub('q', 'text'), sub('x', iface, { required: true })])).toEqual({})
  })

  it('numbers the row as the user sees it, counting a dropped blank row', () => {
    const rows = [{ q: '', x: '' }, { q: 'kept', x: '' }]
    const errs = check(rows, [sub('q', 'text'), sub('x', 'number', { required: true })])
    expect(errs.faqs).toBe('FAQs › X is required (row 2).')
  })

  it('does not report a fully blank row', () => {
    const rows = [{ q: ' ', x: '' }, { q: 'kept', x: 3 }]
    expect(check(rows, [sub('q', 'text', { required: true }), sub('x', 'number', { required: true })])).toEqual({})
  })

  it('accepts untouched optional sub-fields', () => {
    expect(check([{ q: 'kept', x: '', y: '' }], [sub('q', 'text'), sub('x', 'number'), sub('y', 'date')])).toEqual({})
  })

  it('rejects a sub-field longer than its maximum length', () => {
    const errs = check([{ q: 'abcd' }], [sub('q', 'text', { maxLength: 3 })])
    expect(errs.faqs).toBe('FAQs › Q must be at most 3 characters (row 1).')
  })

  it('keeps the field-level required message when no row is left', () => {
    expect(check([], [sub('q', 'text')], { required: true }).faqs).toMatch(/required/i)
  })

  it('does not require or measure a read-only sub-field, and still checks an editable one in the same row', () => {
    const subs = [sub('q', 'text'), sub('calc', 'text', { required: true, readOnly: true, maxLength: 2 }), sub('y', 'number', { required: true })]
    expect(check([{ q: 'kept', calc: '', y: 1 }], subs)).toEqual({})
    expect(check([{ q: 'kept', calc: 'long', y: 1 }], subs)).toEqual({})
    expect(check([{ q: 'kept', calc: '', y: '' }], subs).faqs).toBe('FAQs › Y is required (row 1).')
  })

  it('does not look at the rows of a repeater the user cannot edit', () => {
    expect(check([{ q: 'kept', x: '' }], [sub('q', 'text'), sub('x', 'number', { required: true })], { readOnly: true })).toEqual({})
  })
})
