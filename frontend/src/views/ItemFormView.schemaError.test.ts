import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import { catalogs } from '../locales'

vi.mock('vue-router', () => ({
  useRoute: () => ({ params: { name: 'article' }, name: 'collection-create' }),
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: vi.fn() }) }))

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })

function mountForm(schemaState: { loadError: string }) {
  useAuthStore().user = { id: '1', isSuperAdmin: true, permissions: {} } as never
  const schema = useSchemaStore()
  schema.loadError = schemaState.loadError
  schema.load = vi.fn().mockResolvedValue(undefined)
  useLanguageStore().load = vi.fn().mockResolvedValue(undefined)
  return mount(ItemFormView, { global: { plugins: [i18n], stubs: { teleport: true } } })
}

describe('ItemFormView without a collection meta', () => {
  beforeEach(() => setActivePinia(createPinia()))

  it('names a schema load failure and offers a retry, instead of "Collection not found"', async () => {
    const w = mountForm({ loadError: 'boom' })
    await flushPromises()
    expect(w.text()).not.toContain('Collection not found')
    expect(w.text()).toContain('boom')
    await w.get('button.schema-retry').trigger('click')
    expect(useSchemaStore().load).toHaveBeenCalledTimes(2)
  })

  it('says "Collection not found" when the schema loaded and lacks the name', async () => {
    const w = mountForm({ loadError: '' })
    await flushPromises()
    expect(w.text()).toContain('Collection not found')
  })
})
