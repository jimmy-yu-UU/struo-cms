import { describe, it, expect } from 'vitest'
import { splitServerErrors } from './applyServerErrors'

const known: ReadonlySet<string> = new Set(['title', 'status'])

describe('splitServerErrors', () => {
  it('maps a matching field detail into fieldErrors', () => {
    const r = splitServerErrors([{ field: 'title', message: 'dup' }], known)
    expect(r.fieldErrors).toEqual({ title: 'dup' })
    expect(r.leftover).toEqual([])
  })

  it('matches case-insensitively but writes back the canonical field name', () => {
    // ASP.NET ModelState keys do not preserve declared casing; the field error
    // must key on the meta's canonical name so the form can render it.
    const r = splitServerErrors([{ field: 'Title', message: 'dup' }], known)
    expect(r.fieldErrors).toEqual({ title: 'dup' })
    expect(r.leftover).toEqual([])
  })

  it('routes a detail without a field to leftover', () => {
    const r = splitServerErrors([{ field: '', message: 'nope' }], known)
    expect(r.fieldErrors).toEqual({})
    expect(r.leftover).toEqual(['nope'])
    expect(r.withoutInput).toEqual([])
  })

  it('splits a mix of known fields and details without a field', () => {
    const r = splitServerErrors(
      [{ field: 'status', message: 'bad' }, { field: '', message: 'nope' }],
      known,
    )
    expect(r.fieldErrors).toEqual({ status: 'bad' })
    expect(r.leftover).toEqual(['nope'])
  })

  it('keeps only the first message when a field repeats (one-message-per-field)', () => {
    const r = splitServerErrors(
      [{ field: 'title', message: 'first' }, { field: 'Title', message: 'second' }],
      known,
    )
    expect(r.fieldErrors).toEqual({ title: 'first' })
    expect(r.leftover).toEqual([])
  })

  it('handles a field canonically named like an Object.prototype key', () => {
    // Guards against `canonical in fieldErrors` consulting the prototype chain: a field named
    // 'constructor' would otherwise be seen as already-present and silently dropped.
    const r = splitServerErrors(
      [{ field: 'constructor', message: 'reserved-name error' }],
      new Set(['constructor']),
    )
    expect(r.fieldErrors).toEqual({ constructor: 'reserved-name error' })
    expect(r.leftover).toEqual([])
  })

  it('returns empty results for undefined details', () => {
    const r = splitServerErrors(undefined, known)
    expect(r.fieldErrors).toEqual({})
    expect(r.leftover).toEqual([])
  })

  it('returns empty results for empty details', () => {
    const r = splitServerErrors([], known)
    expect(r.fieldErrors).toEqual({})
    expect(r.leftover).toEqual([])
  })
})

describe('splitServerErrors with locale', () => {
  it('maps a detail carrying a locale to that locale key', () => {
    const r = splitServerErrors([{ field: 'title', message: 'req', locale: 'zh-TW' }], known,
      { defaultLocale: 'en', locales: new Set(['en', 'zh-TW']) })
    expect(r.fieldErrors).toEqual({ 'zh-TW:title': 'req' })
    expect(r.leftover).toEqual([])
  })
  it('maps a default-locale detail to the bare field key', () => {
    const r = splitServerErrors([{ field: 'Title', message: 'req', locale: 'en' }], known,
      { defaultLocale: 'en', locales: new Set(['en', 'zh-TW']) })
    expect(r.fieldErrors).toEqual({ title: 'req' })
  })
  it('keeps one message per locale and field, separate across locales', () => {
    const r = splitServerErrors([
      { field: 'title', message: 'a', locale: 'fr' }, { field: 'title', message: 'b', locale: 'fr' },
      { field: 'title', message: 'c', locale: 'de' },
    ], known, { defaultLocale: 'en', locales: new Set(['en', 'fr', 'de']) })
    expect(r.fieldErrors).toEqual({ 'fr:title': 'a', 'de:title': 'c' })
  })
  it('routes a detail for an unknown locale to leftover', () => {
    const r = splitServerErrors([{ field: 'title', message: 'req', locale: 'xx' }], known,
      { defaultLocale: 'en', locales: new Set(['en']) })
    expect(r.fieldErrors).toEqual({})
    expect(r.leftover).toEqual(['req'])
  })
  it('leaves details without a locale on the bare key', () => {
    const r = splitServerErrors([{ field: 'title', message: 'dup' }], known,
      { defaultLocale: 'en', locales: new Set(['en', 'zh-TW']) })
    expect(r.fieldErrors).toEqual({ title: 'dup' })
  })
})

describe('splitServerErrors with fields that have no input', () => {
  const withoutInput: ReadonlyMap<string, string> = new Map([['secret', 'Secret']])

  it('reports a detail naming a field without an input by its label, not as a field error or leftover', () => {
    const r = splitServerErrors(
      [{ field: 'SECRET', message: 'x', kind: 'required' }, { field: 'secret', message: 'y', kind: 'required' }, { field: 'mystery', message: 'z', kind: 'required' }],
      known, undefined, { withoutInput })
    expect(r.withoutInput).toEqual(['Secret', 'mystery'])
    expect(r.fieldErrors).toEqual({})
    expect(r.leftover).toEqual([])
  })

  it('replaces the server message of a blank required field with the one the caller supplies', () => {
    const r = splitServerErrors([{ field: 'title', message: 'server English' }], known, undefined,
      { blankMessage: (field) => (field === 'title' ? 'Title is required.' : undefined) })
    expect(r.fieldErrors).toEqual({ title: 'Title is required.' })
  })

  it('asks for the blank message with the detail locale and keys the error by it', () => {
    const seen: Array<[string, string | undefined]> = []
    const r = splitServerErrors([{ field: 'title', locale: 'zh-TW', message: 'm' }], known,
      { defaultLocale: 'en', locales: new Set(['en', 'zh-TW']) },
      { blankMessage: (field, locale) => { seen.push([field, locale]); return 'blank' } })
    expect(seen).toEqual([['title', 'zh-TW']])
    expect(r.fieldErrors).toEqual({ 'zh-TW:title': 'blank' })
  })
})

describe('splitServerErrors with a relation foreign key', () => {
  const relationKeys: ReadonlyMap<string, string> = new Map([['categoryid', 'category']])
  const withoutInput: ReadonlyMap<string, string> = new Map([['categoryid', 'CategoryId']])

  it('maps a detail naming the foreign key, in any casing, to an error under the relation name', () => {
    const r = splitServerErrors([{ field: 'CategoryId', message: 'bad key' }], known, undefined, { relationKeys, withoutInput })
    expect(r.fieldErrors).toEqual({ category: 'bad key' })
    expect(r.withoutInput).toEqual([])
    expect(r.leftover).toEqual([])
  })

  it('uses the caller message for a blank required relation', () => {
    const r = splitServerErrors([{ field: 'categoryId', message: 'server' }], known, undefined,
      { relationKeys, blankRelationMessage: (rel) => (rel === 'category' ? 'Category is required.' : undefined) })
    expect(r.fieldErrors).toEqual({ category: 'Category is required.' })
  })

  it('sends a foreign key of a relation the form does not render to the banner', () => {
    const r = splitServerErrors([{ field: 'otherId', message: 'x', kind: 'required' }], known, undefined, { relationKeys, withoutInput: new Map([['otherid', 'OtherId']]) })
    expect(r.withoutInput).toEqual(['OtherId'])
    expect(r.fieldErrors).toEqual({})
  })
})

describe('splitServerErrors with a field the schema does not list', () => {
  it('reports it under the field name as the server gave it, once per field', () => {
    const r = splitServerErrors(
      [{ field: 'hiddenCount', message: "Field 'hiddenCount' is required.", kind: 'required' }, { field: 'HIDDENCOUNT', message: 'again', kind: 'required' }],
      known)
    expect(r.withoutInput).toEqual(['hiddenCount'])
    expect(r.fieldErrors).toEqual({})
    expect(r.leftover).toEqual([])
  })

  it('keeps a field with an input as a field error beside one the schema does not list', () => {
    const r = splitServerErrors(
      [{ field: 'title', message: 'dup' }, { field: 'hiddenCount', message: 'm', kind: 'required' }], known)
    expect(r.fieldErrors).toEqual({ title: 'dup' })
    expect(r.withoutInput).toEqual(['hiddenCount'])
  })

  it('keeps a relation key on its relation and a mapped field on its label', () => {
    const r = splitServerErrors(
      [{ field: 'categoryId', message: 'bad' }, { field: 'secret', message: 'x', kind: 'required' }, { field: 'hiddenCount', message: 'y', kind: 'required' }],
      known, undefined,
      { relationKeys: new Map([['categoryid', 'category']]), withoutInput: new Map([['secret', 'Secret']]) })
    expect(r.fieldErrors).toEqual({ category: 'bad' })
    expect(r.withoutInput).toEqual(['Secret', 'hiddenCount'])
    expect(r.leftover).toEqual([])
  })

  it('keeps a detail naming a relation in leftover with the server message, whatever its casing', () => {
    const r = splitServerErrors(
      [{ field: 'tags', message: 'Unknown id 7.' }, { field: 'Author', message: 'Unknown id 8.' }],
      known, undefined, { relationNames: ['Tags', 'author'] })
    expect(r.leftover).toEqual(['Unknown id 7.', 'Unknown id 8.'])
    expect(r.withoutInput).toEqual([])
    expect(r.fieldErrors).toEqual({})
  })

  it('lets the foreign-key and without-input rules map a relation-named detail as they do', () => {
    const r = splitServerErrors(
      [{ field: 'category', message: 'a' }, { field: 'secret', message: 'b', kind: 'required' }],
      known, undefined,
      { relationNames: ['category', 'secret'], relationKeys: new Map([['category', 'category']]),
        withoutInput: new Map([['secret', 'Secret']]) })
    expect(r.fieldErrors).toEqual({ category: 'a' })
    expect(r.withoutInput).toEqual(['Secret'])
    expect(r.leftover).toEqual([])
  })

  it('keeps a detail with an unknown locale on a known field in leftover', () => {
    const r = splitServerErrors([{ field: 'title', message: 'req', locale: 'xx' }], known,
      { defaultLocale: 'en', locales: new Set(['en']) })
    expect(r.leftover).toEqual(['req'])
    expect(r.withoutInput).toEqual([])
  })
})

describe('splitServerErrors with a detail that is not a missing value', () => {
  it('keeps the server message of a refused value for a field the schema does not list', () => {
    const r = splitServerErrors([{ field: 'hiddenCount', message: "Field 'hiddenCount' is out of range." }], known)
    expect(r.leftover).toEqual(["Field 'hiddenCount' is out of range."])
    expect(r.withoutInput).toEqual([])
    expect(r.fieldErrors).toEqual({})
  })

  it('keeps the server message of a bad format for a field that is not a field at all', () => {
    const r = splitServerErrors([{ field: 'notAField', message: "Field 'notAField' has an invalid format." }], known)
    expect(r.leftover).toEqual(["Field 'notAField' has an invalid format."])
    expect(r.withoutInput).toEqual([])
  })

  it('keeps the server message for a schema field listed without an input unless the detail is a missing value', () => {
    const withoutInput: ReadonlyMap<string, string> = new Map([['secret', 'Secret']])
    const refused = splitServerErrors([{ field: 'secret', message: 'Too long.' }], known, undefined, { withoutInput })
    expect(refused.leftover).toEqual(['Too long.'])
    expect(refused.withoutInput).toEqual([])
    const missing = splitServerErrors(
      [{ field: 'secret', message: 'Required.', kind: 'required' }], known, undefined, { withoutInput })
    expect(missing.withoutInput).toEqual(['Secret'])
    expect(missing.leftover).toEqual([])
  })

  it('reports a missing value once and keeps a refused value of the same field in leftover', () => {
    const r = splitServerErrors([
      { field: 'hiddenCount', message: 'm', kind: 'required' },
      { field: 'hiddenCount', message: 'Out of range.' },
    ], known)
    expect(r.withoutInput).toEqual(['hiddenCount'])
    expect(r.leftover).toEqual(['Out of range.'])
  })
})
