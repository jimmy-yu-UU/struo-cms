import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import { itemsApi } from '../api/itemsApi'
import { ApiError } from '../api/apiClient'
import { catalogs } from '../locales'
import type { CollectionMeta } from '../types/schema'

let routeParams: Record<string, string> = {}
let routeName = 'collection-item'
vi.mock('vue-router', () => ({
  useRoute: () => ({ params: routeParams, name: routeName }),
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: vi.fn() }) }))

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })
const en = catalogs.en

const article: CollectionMeta = {
  name: 'article', label: 'Article', relations: [],
  fields: [{ name: 'title', label: 'Title', interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }],
}
const item = { id: '5', version: 2, title: 'Hello', translations: {} }
const saveButton = (w: ReturnType<typeof mountForm>) => w.findAll('button').find((b) => b.text() === en.itemForm.save)

function mountForm(create = false) {
  routeParams = create ? { name: 'article' } : { name: 'article', id: '5' }
  routeName = create ? 'collection-create' : 'collection-item'
  useAuthStore().user = { id: '1', isSuperAdmin: true, permissions: {} } as never
  const schema = useSchemaStore()
  schema.load = vi.fn().mockResolvedValue(undefined)
  schema.collections = [article]
  schema.loaded = true
  useLanguageStore().load = vi.fn().mockResolvedValue(undefined)
  return mount(ItemFormView, { global: { plugins: [i18n], stubs: { teleport: true } } })
}

describe('ItemFormView when the item cannot be loaded', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('shows the error and Retry, with no form and no Save, after a 500', async () => {
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(500, 'server exploded', 'INTERNAL'))
    const w = mountForm()
    await flushPromises()
    expect(w.find('input').exists()).toBe(false)
    expect(saveButton(w)).toBeUndefined()
    expect(w.get('[role="alert"]').text()).toContain('server exploded')
    expect(w.findAll('button').some((b) => b.text() === en.common.retry)).toBe(true)
  })

  it('Retry with a succeeding GET renders the fetched item', async () => {
    const get = vi.spyOn(itemsApi, 'get').mockRejectedValueOnce(new Error('offline')).mockResolvedValueOnce(item)
    const w = mountForm()
    await flushPromises()
    await w.get('button.item-retry').trigger('click')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(2)
    expect((w.get('input').element as HTMLInputElement).value).toBe('Hello')
    expect(w.text()).not.toContain('offline')
    expect(saveButton(w)).toBeDefined()
  })

  it('refuses to save an item that was never loaded', async () => {
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new Error('offline'))
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 3 })
    const w = mountForm()
    await flushPromises()
    await (w.vm as unknown as { onSubmit: () => Promise<void> }).onSubmit()
    expect(update).not.toHaveBeenCalled()
  })

  it('keeps the not-found page for NOT_FOUND and the rejected page for a 400', async () => {
    vi.spyOn(itemsApi, 'get').mockRejectedValueOnce(new ApiError(404, 'x', 'NOT_FOUND'))
    const missing = mountForm()
    await flushPromises()
    expect(missing.text()).toContain(en.itemForm.itemNotFound)
    expect(missing.find('button.item-retry').exists()).toBe(false)

    vi.spyOn(itemsApi, 'get').mockRejectedValueOnce(new ApiError(400, 'bad id', 'BAD_USER_INPUT'))
    const rejected = mountForm()
    await flushPromises()
    expect(rejected.text()).toContain(en.itemForm.itemLoadRejectedTitle)
    expect(rejected.find('button.item-retry').exists()).toBe(false)
  })

  it('leaves the create form alone and saveable', async () => {
    const get = vi.spyOn(itemsApi, 'get')
    const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = mountForm(true)
    await flushPromises()
    expect(get).not.toHaveBeenCalled()
    expect(w.find('input').exists()).toBe(true)
    await (w.vm as unknown as { onSubmit: () => Promise<void> }).onSubmit()
    expect(create).toHaveBeenCalledTimes(1)
  })
})
