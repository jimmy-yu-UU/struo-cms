import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { reactive } from 'vue'
import AppShell from './AppShell.vue'
import { useSchemaStore } from '../stores/schemaStore'
import { i18n } from '../i18n'

// The real Toaster and useToast: a toast raised before the Toaster has subscribed is never replayed.
vi.mock('vue-router', () => ({
  useRoute: () => reactive({ path: '/', name: 'dashboard', params: {} }),
  useRouter: () => ({ push: vi.fn() }),
}))
vi.mock('@/extensions', () => ({
  default: {
    listActions: [{ id: 'export', collections: ['ghost'], label: 'x', run: () => {} }],
    rowActions: [],
    formActions: [],
  },
}))

const stubs = {
  TheTopbar: true, TheSidebar: true, AppBreadcrumb: true, ConfirmHost: true, RouterView: true,
}

describe('AppShell unknown-collection toast with a preloaded schema', () => {
  beforeEach(() => { setActivePinia(createPinia()) })

  it('is visible in the toaster when the schema was already loaded at setup', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => {})
    const schema = useSchemaStore()
    schema.raw = [{ name: 'posts' }] as typeof schema.raw
    schema.loaded = true
    const w = mount(AppShell, { global: { plugins: [i18n], stubs }, attachTo: document.body })
    await flushPromises()
    expect(document.body.textContent).toContain('export → ghost')
    w.unmount()
  })
})
