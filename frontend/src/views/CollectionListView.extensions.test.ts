import { describe, it, expect, vi, beforeEach } from 'vitest'
import { defineComponent, h, reactive, type Component } from 'vue'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import CollectionListView from './CollectionListView.vue'
import { itemsApi } from '../api/itemsApi'
import { loginLocksApi } from '../api/loginLocksApi'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import type { ListAction, RowAction, ListActionContext, RowActionContext } from '../lib/extensions'
import { buildListQuery, type FilterSpec } from '../lib/buildListQuery'
import en from '../locales/en'

const registry = vi.hoisted(() => ({
  listActions: [] as unknown[], rowActions: [] as unknown[], formActions: [] as unknown[],
}))
vi.mock('@/extensions', () => ({ default: registry }))

const DRAFT: FilterSpec = { status: { op: '_eq', value: 'draft' } }
const mockRoute = reactive({ params: { name: 'article' } })
vi.mock('vue-router', () => ({
  useRoute: () => mockRoute,
  useRouter: () => ({ push: vi.fn() }),
}))
vi.mock('../api/itemsApi', () => ({ itemsApi: { list: vi.fn(), remove: vi.fn(), restore: vi.fn() } }))
vi.mock('../api/loginLocksApi', () => ({ loginLocksApi: { query: vi.fn().mockResolvedValue([]), clear: vi.fn() } }))
vi.mock('../api/schemaApi', () => ({ schemaApi: { getAll: vi.fn(), get: vi.fn() } }))
const toastAdd = vi.hoisted(() => vi.fn())
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: vi.fn().mockResolvedValue(true) }) }))

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })

const Icon = defineComponent({ render: () => h('svg') })
const rows = (n: number, from = 1) => Array.from({ length: n }, (_, i) => ({ id: String(from + i), status: 'draft' }))

function deferred() {
  let resolve!: () => void
  const promise = new Promise<void>((r) => { resolve = r })
  return { promise, resolve }
}

function seed(opts: { softDelete?: boolean; write?: boolean } = {}) {
  const schema = useSchemaStore()
  schema.collections = [{
    name: 'article', label: 'Article', defaultDisplayField: 'status', softDelete: opts.softDelete,
    fields: [{ name: 'status', label: 'Status', interface: 'text', required: false, searchable: false,
      sortable: true, readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false }],
    relations: [],
  }]
  schema.loaded = true
  const lang = useLanguageStore()
  lang.load = vi.fn().mockResolvedValue(undefined)
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  useAuthStore().user = opts.write === false
    ? { id: 'u1', isSuperAdmin: false, permissions: { article: { read: true, write: false, delete: false } } }
    : { id: 'u1', isSuperAdmin: true, permissions: {} }
}

async function mountView() {
  const w = mount(CollectionListView, { global: { plugins: [i18n] }, attachTo: document.body })
  await flushPromises()
  return w
}

const listAction = (id: string, extra: Partial<ListAction> = {}): ListAction =>
  ({ id, collections: ['article'], label: id.toUpperCase(), run: vi.fn(), ...extra }) as ListAction
const rowAction = (id: string, extra: Partial<RowAction> = {}): RowAction =>
  ({ id, collections: ['article'], label: id.toUpperCase(), icon: Icon, run: vi.fn(), ...extra }) as RowAction

const extIds = (w: { findAll: (s: string) => { attributes: (n: string) => string | undefined }[] }, scope = '') =>
  w.findAll(`${scope}[data-testid^="ext-"]`).map((e) => e.attributes('data-testid'))

beforeEach(() => {
  setActivePinia(createPinia())
  vi.clearAllMocks()
  mockRoute.params.name = 'article'
  registry.listActions = []; registry.rowActions = []; registry.formActions = []
  vi.mocked(itemsApi.list).mockResolvedValue({ data: rows(2), total: 2 })
})

describe('CollectionListView extension actions', () => {
  it('renders nothing extra when nothing is registered', async () => {
    seed()
    const w = await mountView()
    expect(w.find('[data-testid^="ext-"]').exists()).toBe(false)
  })

  it('puts header actions left of New in declared order', async () => {
    seed()
    registry.listActions = [listAction('a'), listAction('b')]
    const w = await mountView()
    const kids = w.get('.head-actions').element.children
    expect([...kids].map((k) => k.getAttribute('data-testid') ?? k.textContent?.trim()))
      .toEqual(['ext-a', 'ext-b', en.collectionList.new])
  })

  it('puts row actions between edit and delete', async () => {
    seed()
    registry.rowActions = [rowAction('a'), rowAction('b')]
    const w = await mountView()
    const firstRow = w.get('tbody tr').element
    const ids = [...firstRow.querySelectorAll('[data-testid]')].map((e) => e.getAttribute('data-testid'))
    expect(ids.filter((i) => i !== 'lock-none')).toEqual(['row-edit', 'ext-a', 'ext-b', 'row-delete'])
  })

  it('shows only actions for this collection', async () => {
    seed()
    registry.listActions = [listAction('a', { collections: ['other'] })]
    registry.rowActions = [rowAction('b', { collections: ['other'] })]
    const w = await mountView()
    expect(w.find('[data-testid^="ext-"]').exists()).toBe(false)
  })

  it('shows no actions in the trash', async () => {
    seed({ softDelete: true })
    registry.listActions = [listAction('a')]
    registry.rowActions = [rowAction('b')]
    const w = await mountView()
    expect(extIds(w)).toEqual(['ext-a', 'ext-b', 'ext-b'])
    w.vm.setMode('trash')
    await flushPromises()
    expect(w.find('[data-testid^="ext-"]').exists()).toBe(false)
  })

  it('hides an action without visible from a read-only user and honours visible', async () => {
    seed({ write: false })
    registry.listActions = [listAction('a'), listAction('b', { visible: (c: ListActionContext) => c.canRead })]
    registry.rowActions = [rowAction('c'), rowAction('d', { visible: (c: RowActionContext) => c.row.id === '1' })]
    const w = await mountView()
    expect(extIds(w)).toEqual(['ext-b', 'ext-d'])
  })

  it('runs a row action with the row and its id', async () => {
    seed()
    const run = vi.fn()
    registry.rowActions = [rowAction('a', { run })]
    const w = await mountView()
    const vm = w.vm
    vm.onFilterApply(DRAFT)
    await flushPromises()
    await w.findAll('[data-testid="ext-a"]')[1].trigger('click')
    expect(run).toHaveBeenCalledTimes(1)
    const ctx = run.mock.calls[0][0] as RowActionContext
    expect(ctx).toMatchObject({ collection: 'article', id: '2', row: { id: '2' }, canRead: true, canWrite: true, canDelete: true })
    expect(ctx).not.toHaveProperty('query')
    expect(typeof ctx.refresh).toBe('function')
  })

  it('gives a header action the list request parameters without paging', async () => {
    seed()
    const run = vi.fn()
    registry.listActions = [listAction('a', { run })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    await flushPromises()
    expect((run.mock.calls[0][0] as ListActionContext).query.toString()).toBe('locale=en')
    w.vm.onFilterApply(DRAFT)
    w.vm.onTableState({ sort: [{ id: 'status', desc: true }], page: 0, pageSize: 25 })
    await flushPromises()
    await w.get('[data-testid="ext-a"]').trigger('click')
    const query = (run.mock.calls[1][0] as ListActionContext).query
    expect(query).toBeInstanceOf(URLSearchParams)
    expect(query.toString()).toBe('sort=-status&filter%5Bstatus%5D%5B_eq%5D=draft&locale=en')
    const sent = vi.mocked(itemsApi.list).mock.calls.at(-1)![1]
    const { limit, offset, ...ownRequest } = buildListQuery(sent.page, sent.rows, sent)
    expect([limit, offset]).toEqual(['25', '0'])
    expect(Object.fromEntries(query)).toEqual(ownRequest)
  })

  it('runs a row action once on a double click while another row still works', async () => {
    seed()
    const gate = deferred()
    const run = vi.fn((c: RowActionContext) => (c.id === '1' ? gate.promise : Promise.resolve()))
    registry.rowActions = [rowAction('a', { run })]
    const w = await mountView()
    const [first, second] = w.findAll('[data-testid="ext-a"]')
    await first.trigger('click')
    await first.trigger('click')
    expect(run).toHaveBeenCalledTimes(1)
    expect(w.findAll('[data-testid="ext-a"]')[0].attributes('aria-busy')).toBe('true')
    await second.trigger('click')
    expect(run).toHaveBeenCalledTimes(2)
    gate.resolve()
    await flushPromises()
    expect(w.findAll('[data-testid="ext-a"]')[0].attributes('aria-busy')).toBeUndefined()
  })

  it('shows a header action busy while it runs', async () => {
    seed()
    const gate = deferred()
    registry.listActions = [listAction('a', { run: () => gate.promise })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    expect(w.get('[data-testid="ext-a"]').attributes('aria-busy')).toBe('true')
    gate.resolve()
    await flushPromises()
    expect(w.get('[data-testid="ext-a"]').attributes('aria-busy')).toBeUndefined()
  })

  it('refresh keeps the filter, sort and page', async () => {
    seed()
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { run: (c: ListActionContext) => { refresh = c.refresh } })]
    vi.mocked(itemsApi.list).mockResolvedValue({ data: rows(25, 26), total: 60 })
    const w = await mountView()
    const vm = w.vm
    vm.onFilterApply(DRAFT)
    vm.onTableState({ sort: [{ id: 'status', desc: false }], page: 0, pageSize: 25 })
    vm.onPageChange(1)
    await flushPromises()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.list).mockClear()
    await refresh()
    expect(itemsApi.list).toHaveBeenCalledTimes(1)
    expect(itemsApi.list).toHaveBeenCalledWith('article', expect.objectContaining({
      page: 1, rows: 25, sort: 'status', filter: DRAFT,
    }))
  })

  it('refresh lands on the last page that has rows when the current page empties', async () => {
    seed()
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { run: (c: ListActionContext) => { refresh = c.refresh } })]
    vi.mocked(itemsApi.list).mockResolvedValue({ data: rows(25), total: 26 })
    const w = await mountView()
    w.vm.onPageChange(1)
    await flushPromises()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.list).mockClear()
    vi.mocked(itemsApi.list)
      .mockResolvedValueOnce({ data: [], total: 25 })
      .mockResolvedValueOnce({ data: rows(25), total: 25 })
    await refresh()
    expect(vi.mocked(itemsApi.list).mock.calls.map((c) => c[1].page)).toEqual([1, 0])
    expect(w.vm.tableState.page).toBe(0)
  })

  it('refresh sends nothing after the view unmounts', async () => {
    seed()
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { run: (c: ListActionContext) => { refresh = c.refresh } })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    w.unmount()
    vi.mocked(itemsApi.list).mockClear()
    await refresh()
    expect(itemsApi.list).not.toHaveBeenCalled()
  })

  it('opens a dialog with the context and removes it on close', async () => {
    seed()
    const seen: unknown[] = []
    const Dialog: Component = defineComponent({
      props: { open: Boolean, context: { type: Object, required: true } },
      emits: ['update:open'],
      setup: (props, { emit }) => {
        seen.push(props.context)
        return () => h('div', { 'data-testid': 'dlg' }, h('button', { 'data-testid': 'dlg-close', onClick: () => emit('update:open', false) }))
      },
    })
    registry.listActions = [listAction('a', { run: undefined, dialog: () => Promise.resolve({ default: Dialog }) } as Partial<ListAction>)]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    await flushPromises()
    expect(w.find('[data-testid="dlg"]').exists()).toBe(true)
    expect(seen[0]).toMatchObject({ collection: 'article', canWrite: true })
    await w.get('[data-testid="dlg-close"]').trigger('click')
    expect(w.find('[data-testid="dlg"]').exists()).toBe(false)
  })

  it('hands the action a plain copy of the row', async () => {
    seed()
    const rowRun = vi.fn()
    registry.rowActions = [rowAction('r', { run: rowRun })]
    const w = await mountView()
    await w.findAll('[data-testid="ext-r"]')[0].trigger('click')
    const row = (rowRun.mock.calls[0][0] as RowActionContext).row
    expect(() => structuredClone(row)).not.toThrow()
    row.status = 'changed'
    expect(w.vm.rows[0].status).toBe('draft')
  })

  it('refresh resolves and shows the list error when the load fails', async () => {
    seed()
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { run: (c: ListActionContext) => { refresh = c.refresh } })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.list).mockRejectedValue(new Error('boom'))
    await expect(refresh()).resolves.toBeUndefined()
    await flushPromises()
    expect(w.text()).toContain('boom')
  })

  it('skips the last-page fallback when a newer load started during the refresh', async () => {
    seed()
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { run: (c: ListActionContext) => { refresh = c.refresh } })]
    vi.mocked(itemsApi.list).mockResolvedValue({ data: [], total: 25 })
    const w = await mountView()
    const vm = w.vm
    vm.onPageChange(1)
    await flushPromises()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.list).mockClear()
    let resolveFirst!: (v: { data: never[]; total: number }) => void
    vi.mocked(itemsApi.list)
      .mockReturnValueOnce(new Promise((r) => { resolveFirst = r }))
      .mockReturnValue(new Promise(() => {}))
    const refreshing = refresh()
    await flushPromises()
    vm.onPageChange(1)
    resolveFirst({ data: [], total: 25 })
    await refreshing
    await flushPromises()
    expect(vi.mocked(itemsApi.list).mock.calls.map((c) => c[1].page)).toEqual([1, 1])
  })

  it('an unmount during a refresh writes no rows and sends no lock query', async () => {
    mockRoute.params.name = 'user'
    const schema = useSchemaStore()
    schema.collections = [{
      name: 'user', label: 'User', defaultDisplayField: 'email',
      fields: [{ name: 'email', label: 'Email', interface: 'text', required: false, searchable: false,
        sortable: true, readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false }],
      relations: [],
    }]
    schema.loaded = true
    const lang = useLanguageStore()
    lang.load = vi.fn().mockResolvedValue(undefined)
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
    useAuthStore().user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { collections: ['user'], run: (c: ListActionContext) => { refresh = c.refresh } })]
    vi.mocked(itemsApi.list).mockResolvedValue({ data: [], total: 0 })
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    let resolveList!: (v: { data: { id: string; email: string }[]; total: number }) => void
    vi.mocked(itemsApi.list).mockReturnValueOnce(new Promise((r) => { resolveList = r }))
    const rowsRef = w.vm.rows
    const refreshing = refresh()
    await flushPromises()
    w.unmount()
    resolveList({ data: [{ id: '1', email: 'a@b.c' }], total: 1 })
    await refreshing
    await flushPromises()
    expect(rowsRef).toEqual([])
    expect(loginLocksApi.query).not.toHaveBeenCalled()
  })

  it('an unmount during a refresh sends no fallback request', async () => {
    seed()
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { run: (c: ListActionContext) => { refresh = c.refresh } })]
    vi.mocked(itemsApi.list).mockResolvedValue({ data: [], total: 25 })
    const w = await mountView()
    w.vm.onPageChange(1)
    await flushPromises()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.list).mockClear()
    let resolveList!: (v: { data: never[]; total: number }) => void
    vi.mocked(itemsApi.list).mockReturnValueOnce(new Promise((r) => { resolveList = r }))
    const refreshing = refresh()
    await flushPromises()
    w.unmount()
    resolveList({ data: [], total: 25 })
    await refreshing
    expect(itemsApi.list).toHaveBeenCalledTimes(1)
  })

  it('refresh of the language collection reloads the language store', async () => {
    mockRoute.params.name = 'language'
    const schema = useSchemaStore()
    schema.collections = [{
      name: 'language', label: 'Language', defaultDisplayField: 'name',
      fields: [{ name: 'name', label: 'Name', interface: 'text', required: false, searchable: false,
        sortable: true, readOnly: false, hidden: false, translatable: false, sort: 0, isSystem: false }],
      relations: [],
    }]
    schema.loaded = true
    const lang = useLanguageStore()
    lang.load = vi.fn().mockResolvedValue(undefined)
    lang.reload = vi.fn().mockResolvedValue(undefined)
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
    useAuthStore().user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    let refresh!: () => Promise<void>
    registry.listActions = [listAction('a', { collections: ['language'], run: (c: ListActionContext) => { refresh = c.refresh } })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    await refresh()
    expect(lang.reload).toHaveBeenCalledTimes(1)
  })
})
