import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import { itemsApi } from '../api/itemsApi'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import { catalogs } from '../locales'

// Below 768px the Save button is pinned to the bottom of the screen in a bar of its own. It is the
// one Save button of the page (a wrapper in the header's actions, positioned by CSS), so these tests
// look at the DOM the bar is made of. The real Button, ItemForm and PageHeader are mounted.
const routeState = { params: { name: 'article' } as Record<string, string> }
vi.mock('vue-router', () => ({
  useRoute: () => routeState,
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: vi.fn() }) }))
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: vi.fn() }) }))

function field(name: string) {
  return { name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
}
const articleMeta = { name: 'article', label: 'Article', fields: [field('title')], relations: [] }
const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })
type Wrapper = VueWrapper<InstanceType<typeof ItemFormView>>

async function mountForm(opts: { write: boolean; editing?: boolean; known?: boolean }): Promise<Wrapper> {
  routeState.params = opts.editing ? { name: 'article', id: '7' } : { name: 'article' }
  useAuthStore().user = { id: '2', isSuperAdmin: false, permissions: { article: { read: true, write: opts.write, delete: false } } } as never
  const schema = useSchemaStore()
  schema.load = vi.fn().mockResolvedValue(undefined)
  schema.get = vi.fn().mockReturnValue(opts.known === false ? undefined : articleMeta) as never
  const lang = useLanguageStore()
  lang.load = vi.fn().mockResolvedValue(undefined)
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '7', version: 1, title: 'Hello' } as never)
  const w = mount(ItemFormView, { attachTo: document.body, global: { plugins: [i18n], stubs: { teleport: true } } }) as Wrapper
  await flushPromises()
  return w
}

const saves = (w: Wrapper) => w.findAll('button').filter((b) => /^(Save|Saving…)$/.test(b.text()))
const bar = (w: Wrapper) => w.find('[data-save-bar]')

describe('ItemFormView Save bar', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
  })

  it.each([['create', false], ['edit', true]])('the %s page has exactly one Save button, inside the bar', async (_n, editing) => {
    const w = await mountForm({ write: true, editing })
    expect(saves(w)).toHaveLength(1)
    expect(bar(w).exists()).toBe(true)
    expect(bar(w).findAll('button')).toHaveLength(1)
    expect(bar(w).get('button').text()).toBe('Save')
    w.unmount()
  })

  it('the bar is part of the page header, so Save keeps its place in the tab order', async () => {
    const w = await mountForm({ write: true, editing: true })
    expect(w.get('header').find('[data-save-bar]').exists()).toBe(true)
    w.unmount()
  })

  it('the bar switches to the header layout from 768px and pins itself below', async () => {
    const w = await mountForm({ write: true })
    const classes = bar(w).classes()
    for (const c of ['max-md:fixed', 'max-md:inset-x-0', 'max-md:bottom-0', 'max-md:z-20', 'md:contents', 'max-md:bg-card', 'max-md:border-t']) {
      expect(classes, c).toContain(c)
    }
    w.unmount()
  })

  it('pads the bar by the bottom safe area', async () => {
    const w = await mountForm({ write: true })
    expect(bar(w).classes().join(' ')).toContain('env(safe-area-inset-bottom)')
    w.unmount()
  })

  it('has no landmark or role of its own', async () => {
    const w = await mountForm({ write: true })
    expect(bar(w).element.tagName).toBe('DIV')
    expect(bar(w).attributes('role')).toBeUndefined()
    expect(bar(w).attributes('aria-label')).toBeUndefined()
    w.unmount()
  })

  it('Save is the last button of the header actions', async () => {
    const w = await mountForm({ write: true, editing: true })
    const buttons = w.get('header .head-actions').findAll('button')
    expect(buttons.at(-1)!.text()).toBe('Save')
    w.unmount()
  })

  it.each([['create', false], ['edit', true]])('without write permission the %s page has no Save and no bar', async (_n, editing) => {
    const w = await mountForm({ write: false, editing })
    expect(saves(w)).toHaveLength(0)
    expect(bar(w).exists()).toBe(false)
    expect(document.querySelector('[data-save-bar]')).toBeNull()
    w.unmount()
  })

  it('an unknown collection shows no bar', async () => {
    const w = await mountForm({ write: true, known: false })
    expect(bar(w).exists()).toBe(false)
    w.unmount()
  })

  it('an item that cannot be loaded shows no bar', async () => {
    const w = await mountForm({ write: true, editing: true })
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new Error('boom'))
    await (w.vm as unknown as { init: () => Promise<void> }).init()
    await flushPromises()
    expect(bar(w).exists()).toBe(false)
    w.unmount()
  })
})
