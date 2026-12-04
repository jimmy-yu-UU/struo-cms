import { describe, it, expect, vi, beforeEach } from 'vitest'
import { reactive } from 'vue'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import CollectionListView from './CollectionListView.vue'
import { useSchemaStore } from '../stores/schemaStore'
import { useAuthStore } from '../stores/authStore'
import { useLanguageStore } from '../stores/languageStore'
import { itemsApi } from '../api/itemsApi'
import { schemaApi } from '../api/schemaApi'
import type { CollectionMeta } from '../types/schema'

const i18n = createI18n({
  legacy: false, locale: 'en', fallbackLocale: 'en',
  messages: {
    en: {
      collectionList: { notFound: 'Collection not found', noAccess: 'No access', empty: 'No records' },
      common: { loading: 'Loading…', retry: 'Retry', loadFailed: 'Load failed' },
    },
  },
})

const mockRoute = reactive({ params: { name: 'article' } })
vi.mock('vue-router', () => ({ useRoute: () => mockRoute, useRouter: () => ({ push: vi.fn() }) }))
vi.mock('../api/itemsApi', () => ({ itemsApi: { list: vi.fn(), remove: vi.fn(), restore: vi.fn() } }))
vi.mock('../api/loginLocksApi', () => ({ loginLocksApi: { query: vi.fn().mockResolvedValue([]), clear: vi.fn() } }))
vi.mock('../api/schemaApi', () => ({ schemaApi: { getAll: vi.fn(), get: vi.fn() } }))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: vi.fn() }) }))

const article: CollectionMeta = {
  name: 'article', label: 'Article', defaultDisplayField: 'status', fields: [], relations: [],
}

function mountView() {
  return mount(CollectionListView, { global: { plugins: [i18n] } })
}


describe('CollectionListView schema states', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    useAuthStore().user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    const lang = useLanguageStore()
    lang.load = vi.fn().mockResolvedValue(undefined)
    vi.mocked(itemsApi.list).mockResolvedValue({ data: [], total: 0 })
  })

  it('shows loading, not "not found", while the schema is loading', async () => {
    vi.mocked(schemaApi.getAll).mockReturnValue(new Promise(() => {}))
    const w = mountView()
    await flushPromises()
    expect(w.text()).not.toContain('Collection not found')
    expect(w.text()).toContain('Loading…')
  })

  it('shows the load error with a retry, not "not found", when the schema failed to load', async () => {
    vi.mocked(schemaApi.getAll).mockRejectedValueOnce(new Error('boom'))
    const w = mountView()
    await flushPromises()
    expect(w.text()).not.toContain('Collection not found')
    expect(w.text()).toContain('boom')
    vi.mocked(schemaApi.getAll).mockResolvedValueOnce([article])
    await w.find('button.schema-retry').trigger('click')
    await flushPromises()
    expect(w.text()).toContain('Article')
    expect(w.text()).not.toContain('boom')
  })

  it('shows "not found" only for a name the loaded schema does not contain', async () => {
    vi.mocked(schemaApi.getAll).mockResolvedValue([article])
    mockRoute.params.name = 'nope'
    const w = mountView()
    await flushPromises()
    expect(w.text()).toContain('Collection not found')
    mockRoute.params.name = 'article'
  })

  it('loads its rows once when the schema is loaded elsewhere (the sidebar retry) after the view bailed', async () => {
    vi.mocked(schemaApi.getAll).mockRejectedValueOnce(new Error('boom')).mockResolvedValueOnce([article])
    vi.mocked(itemsApi.list).mockResolvedValue({ data: [{ id: '1', status: 'x' }], total: 1 })
    const w = mountView()
    await flushPromises()
    expect(w.text()).toContain('boom')
    expect(itemsApi.list).not.toHaveBeenCalled()
    await useSchemaStore().load()
    await flushPromises()
    expect(itemsApi.list).toHaveBeenCalledTimes(1)
    expect(w.text()).toContain('Article')
    expect(w.text()).not.toContain('boom')
  })

  it('loads its rows exactly once on a normal mount and once after its own retry', async () => {
    vi.mocked(schemaApi.getAll).mockResolvedValue([article])
    mountView()
    await flushPromises()
    expect(itemsApi.list).toHaveBeenCalledTimes(1)

    vi.mocked(itemsApi.list).mockClear()
    setActivePinia(createPinia())
    useAuthStore().user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.mocked(schemaApi.getAll).mockRejectedValueOnce(new Error('boom')).mockResolvedValueOnce([article])
    const w = mountView()
    await flushPromises()
    await w.find('button.schema-retry').trigger('click')
    await flushPromises()
    expect(itemsApi.list).toHaveBeenCalledTimes(1)
  })
})
