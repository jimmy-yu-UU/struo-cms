import { describe, it, expect, vi, afterEach } from 'vitest'
import { actionsFor, resolveLabel, unknownCollections } from './actions'
import type { Extensions, RowAction, RowActionContext } from './types'

const base: RowActionContext = {
  collection: 'posts', canRead: true, canWrite: true, canDelete: true,
  refresh: () => Promise.resolve(), id: '1', row: {},
}
const make = (id: string, over: Record<string, unknown> = {}): RowAction =>
  ({ id, collections: ['posts'], label: id, icon: {}, run: () => {}, ...over }) as RowAction

afterEach(() => { vi.restoreAllMocks() })

describe('actionsFor', () => {
  it('keeps declared order and matches the collection exactly', () => {
    const actions = [make('a'), make('b', { collections: ['pages'] }), make('c', { collections: ['posts', 'pages'] }), make('d', { collections: ['post'] })]
    expect(actionsFor(actions, base).map((a) => a.id)).toEqual(['a', 'c'])
  })

  it('without visible keeps an action only for a writer', () => {
    const actions = [make('a')]
    expect(actionsFor(actions, base)).toHaveLength(1)
    expect(actionsFor(actions, { ...base, canWrite: false })).toHaveLength(0)
  })

  it('with visible uses its result alone', () => {
    const actions = [make('open', { visible: () => true }), make('shut', { visible: () => false })]
    expect(actionsFor(actions, { ...base, canWrite: false }).map((a) => a.id)).toEqual(['open'])
    expect(actionsFor(actions, base).map((a) => a.id)).toEqual(['open'])
  })

  it('passes the context to visible', () => {
    const visible = vi.fn(() => true)
    actionsFor([make('a', { visible })], base)
    expect(visible).toHaveBeenCalledWith(base)
  })

  it('drops an action whose visible throws, keeps the rest and logs the id', () => {
    const spy = vi.spyOn(console, 'error').mockImplementation(() => {})
    const actions = [make('good'), make('boom', { visible: () => { throw new Error('x') } }), make('also')]
    expect(actionsFor(actions, base).map((a) => a.id)).toEqual(['good', 'also'])
    expect(spy).toHaveBeenCalledTimes(1)
    expect(spy.mock.calls[0].slice(0, 2)).toEqual(['Extension action "%s": visible() threw; the action is hidden.', 'boom'])
  })
})

describe('resolveLabel', () => {
  it('returns a plain string as is', () => {
    expect(resolveLabel('Export', 'zh-TW')).toBe('Export')
  })

  it('uses the current locale when present', () => {
    expect(resolveLabel({ en: 'Export', 'zh-TW': '匯出' }, 'zh-TW')).toBe('匯出')
  })

  it('falls back to en when neither the locale nor the default has text', () => {
    expect(resolveLabel({ en: 'Export' }, 'fr')).toBe('Export')
  })

  it('falls back to the default locale before en', async () => {
    vi.resetModules()
    vi.doMock('../../i18n/uiLocaleConfig', () => ({ DEFAULT_UI_LOCALE: 'zh-TW' }))
    const fresh = await import('./actions')
    expect(fresh.resolveLabel({ en: 'Export', 'zh-TW': '匯出' }, 'fr')).toBe('匯出')
    vi.doUnmock('../../i18n/uiLocaleConfig')
  })
})

describe('unknownCollections', () => {
  it('lists every unknown id/collection pair across the three arrays', () => {
    const ext = {
      listActions: [{ id: 'l', collections: ['posts', 'ghost'], label: 'l', run: () => {} }],
      rowActions: [make('r', { collections: ['nope'] })],
      formActions: [{ id: 'f', collections: ['posts'], label: 'f', run: () => {} }],
    } as unknown as Extensions
    expect(unknownCollections(ext, ['posts'])).toEqual([
      { id: 'l', collection: 'ghost' },
      { id: 'r', collection: 'nope' },
    ])
  })

  it('is empty when every collection exists', () => {
    expect(unknownCollections({ listActions: [], rowActions: [make('r')], formActions: [] }, ['posts'])).toEqual([])
  })
})
