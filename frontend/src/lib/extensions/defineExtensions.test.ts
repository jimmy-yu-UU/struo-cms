import { describe, it, expect } from 'vitest'
import { defineComponent } from 'vue'
import { defineExtensions } from './defineExtensions'
import type { ExtensionAction, FormAction, ListAction, RowAction } from './types'

const Icon = defineComponent({ render: () => null })
const loader = () => Promise.resolve({ default: Icon })

const row = (over: Record<string, unknown> = {}): RowAction =>
  ({ id: 'a', collections: ['posts'], label: 'A', icon: Icon, run: () => {}, ...over }) as RowAction

describe('defineExtensions', () => {
  it('fills the three arrays when nothing is registered', () => {
    expect(defineExtensions({})).toEqual({ listActions: [], rowActions: [], formActions: [] })
  })

  it('keeps registered actions in declared order', () => {
    const actions = [row({ id: 'x' }), row({ id: 'y' })]
    expect(defineExtensions({ rowActions: actions }).rowActions.map((a) => a.id)).toEqual(['x', 'y'])
  })

  it('rejects a duplicate id inside one array, naming the array and the id', () => {
    expect(() => defineExtensions({ rowActions: [row({ id: 'dup' }), row({ id: 'dup' })] }))
      .toThrow(/rowActions.*dup/)
  })

  it('allows the same id in two different arrays', () => {
    const list = { id: 'same', collections: ['posts'], label: 'L', run: () => {} } as ListAction
    expect(() => defineExtensions({ listActions: [list], rowActions: [row({ id: 'same' })] })).not.toThrow()
  })

  it('rejects empty collections', () => {
    expect(() => defineExtensions({ rowActions: [row({ id: 'e', collections: [] })] })).toThrow(/rowActions.*e.*collections/)
  })

  it('rejects a row action without an icon', () => {
    expect(() => defineExtensions({ rowActions: [row({ id: 'noicon', icon: undefined })] })).toThrow(/rowActions.*noicon.*icon/)
  })

  it('rejects an action with neither dialog nor run', () => {
    expect(() => defineExtensions({ formActions: [{ id: 'n', collections: ['p'], label: 'N' } as unknown as FormAction] }))
      .toThrow(/formActions.*n.*dialog.*run/)
  })

  it('rejects an action with both dialog and run', () => {
    const both = { id: 'b', collections: ['p'], label: 'B', run: () => {}, dialog: loader } as unknown as ListAction
    expect(() => defineExtensions({ listActions: [both] })).toThrow(/listActions.*b.*dialog.*run/)
  })

  it('rejects an empty id, naming the array and the index', () => {
    expect(() => defineExtensions({ rowActions: [row({ id: 'ok' }), row({ id: '' })] })).toThrow(/rowActions\[1\]/)
  })

  it('does not alias the caller arrays', () => {
    const actions = [row()]
    const result = defineExtensions({ rowActions: actions })
    expect(result.rowActions).not.toBe(actions)
  })
})

describe('defineExtensions typing', () => {
  it('infers each context without annotations', () => {
    const seen: string[] = []
    const result = defineExtensions({
      listActions: [{
        id: 'l', collections: ['posts'], label: 'L',
        run: ({ query, collection }) => { seen.push(collection, String(query.sort)) },
        visible: ({ canDelete }) => canDelete,
      }],
      rowActions: [{
        id: 'r', collections: ['posts'], label: { en: 'R', 'zh-TW': '列' }, icon: Icon,
        run: ({ row: data, id }) => { seen.push(id, String(data.title)) },
      }],
      formActions: [{
        id: 'f', collections: ['posts'], label: 'F', dialog: loader,
        visible: ({ version }) => version !== undefined,
      }],
    })
    expect(result.rowActions).toHaveLength(1)
    expect(seen).toEqual([])
  })

  it('rejects an action that carries both behaviours at compile time', () => {
    const action: ExtensionAction<{ collection: string; canRead: boolean; canWrite: boolean; canDelete: boolean; refresh: () => Promise<void> }> = {
      id: 'ok', collections: ['p'], label: 'x', run: () => {},
    }
    expect(action.id).toBe('ok')
    // @ts-expect-error dialog and run are mutually exclusive
    const bad: ListAction = { id: 'bad', collections: ['p'], label: 'x', run: () => {}, dialog: loader }
    expect(bad.id).toBe('bad')
  })

  it('requires an icon on a row action at compile time', () => {
    // @ts-expect-error a row action needs an icon
    const noIcon: RowAction = { id: 'n', collections: ['p'], label: 'x', run: () => {} }
    expect(noIcon.id).toBe('n')
  })
})
