import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import { schemaApi } from '../api/schemaApi'
import { itemsApi } from '../api/itemsApi'
import { catalogs } from '../locales'
import type { CollectionMeta } from '../types/schema'

let routeParams: Record<string, string> = {}
vi.mock('vue-router', () => ({
  useRoute: () => ({ params: routeParams, name: 'collection-item' }),
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: vi.fn() }) }))
vi.mock('../api/schemaApi', () => ({ schemaApi: { getAll: vi.fn(), get: vi.fn() } }))

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })

const article: CollectionMeta = {
  name: 'article', label: 'Article', relations: [],
  fields: [{ name: 'title', label: 'Title', interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }],
}

function mountForm() {
  routeParams = { name: 'article', id: '5' }
  useAuthStore().user = { id: '1', isSuperAdmin: true, permissions: {} } as never
  useLanguageStore().load = vi.fn().mockResolvedValue(undefined)
  return mount(ItemFormView, { global: { plugins: [i18n], stubs: { teleport: true } } })
}

describe('ItemFormView without a collection meta', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('names a schema load failure instead of "Collection not found"', async () => {
    vi.mocked(schemaApi.getAll).mockRejectedValue(new Error('boom'))
    const w = mountForm()
    await flushPromises()
    expect(w.text()).not.toContain('Collection not found')
    expect(w.text()).toContain('boom')
  })

  it('its retry runs the real store load, clears the error and renders the loaded item', async () => {
    vi.mocked(schemaApi.getAll).mockRejectedValueOnce(new Error('boom')).mockResolvedValueOnce([article])
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', version: 2, title: 'Hello', translations: {} })
    const w = mountForm()
    await flushPromises()
    expect(get).not.toHaveBeenCalled()
    await w.get('button.schema-retry').trigger('click')
    await flushPromises()
    expect(useSchemaStore().loadError).toBe('')
    expect(w.text()).not.toContain('boom')
    expect(get).toHaveBeenCalledTimes(1)
    expect((w.get('input').element as HTMLInputElement).value).toBe('Hello')
  })

  it('loads its item once when the schema is loaded elsewhere (the sidebar retry) after the view bailed', async () => {
    vi.mocked(schemaApi.getAll).mockRejectedValueOnce(new Error('boom')).mockResolvedValueOnce([article])
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', version: 2, title: 'Hello', translations: {} })
    const w = mountForm()
    await flushPromises()
    expect(w.text()).toContain('boom')
    await useSchemaStore().load()
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(1)
    expect((w.get('input').element as HTMLInputElement).value).toBe('Hello')
  })

  it('a normal mount loads its item exactly once', async () => {
    vi.mocked(schemaApi.getAll).mockResolvedValue([article])
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', version: 2, title: 'Hello', translations: {} })
    mountForm()
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(1)
  })

  it('says "Collection not found" when the schema loaded and lacks the name', async () => {
    vi.mocked(schemaApi.getAll).mockResolvedValue([])
    const w = mountForm()
    await flushPromises()
    expect(w.text()).toContain('Collection not found')
  })
})
