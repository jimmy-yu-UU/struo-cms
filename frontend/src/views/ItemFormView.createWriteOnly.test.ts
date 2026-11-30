import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import { itemsApi } from '../api/itemsApi'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import type { ConfirmRequest } from '@/composables/useConfirm'
import { catalogs } from '../locales'

// A caller who may write a collection but not read it cannot be sent to its list: the created item stays out of
// sight there. The create form stays, empty, with a status. The real Button, ItemForm and PageHeader are mounted.
const push = vi.fn()
const replace = vi.fn()
vi.mock('vue-router', () => ({
  useRoute: () => ({ params: { name: 'article' }, name: 'collection-create' }),
  useRouter: () => ({ push, replace }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
const confirmRequire = vi.fn<(req: ConfirmRequest) => Promise<boolean>>(() => Promise.resolve(true))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: confirmRequire }) }))
const toastAdd = vi.fn()
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

function field(name: string) {
  return { name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
}
const articleMeta = { name: 'article', label: 'Article', fields: [field('title')], relations: [] }
const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })
type Vm = { onSubmit: () => Promise<void>; guardLeave: () => Promise<boolean>; model: { shared: Record<string, unknown> } }
type Wrapper = VueWrapper<InstanceType<typeof ItemFormView>>
const created = () => expect.objectContaining({
  severity: 'success', summary: (catalogs.en as { itemForm: { createdBlank: string } }).itemForm.createdBlank,
})

async function mountCreate(read: boolean): Promise<Wrapper> {
  useAuthStore().user = { id: '2', isSuperAdmin: false, permissions: { article: { read, write: true, delete: false } } } as never
  const schema = useSchemaStore()
  schema.load = vi.fn().mockResolvedValue(undefined)
  schema.get = vi.fn().mockReturnValue(articleMeta) as never
  const lang = useLanguageStore()
  lang.load = vi.fn().mockResolvedValue(undefined)
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  const w = mount(ItemFormView, {
    attachTo: document.body, global: { plugins: [i18n], stubs: { teleport: true } },
  }) as Wrapper
  await flushPromises()
  return w
}
const vmOf = (w: Wrapper) => w.vm as unknown as Vm

describe('ItemFormView create without read on the collection', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    push.mockReset(); replace.mockReset(); toastAdd.mockReset()
    confirmRequire.mockReset(); confirmRequire.mockResolvedValue(true)
    document.body.focus()
  })

  it('stays on the create form and says the item was created', async () => {
    const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = await mountCreate(false)
    vmOf(w).model.shared.title = 'First'
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(create).toHaveBeenCalledTimes(1)
    expect(push).not.toHaveBeenCalled()
    expect(replace).not.toHaveBeenCalled()
    expect(toastAdd).toHaveBeenCalledTimes(1)
    expect(toastAdd).toHaveBeenCalledWith(created())
    expect(w.get('h1').text()).toBe('New Article')
    w.unmount()
  })

  it('empties the form, so what was sent is not sent again', async () => {
    const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = await mountCreate(false)
    const blank = vmOf(w).model.shared.title
    vmOf(w).model.shared.title = 'First'
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(vmOf(w).model.shared.title).toBe(blank)
    expect((w.get('input').element as HTMLInputElement).value).toBe('')
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(create).toHaveBeenCalledTimes(2)
    expect(JSON.stringify(create.mock.calls[1][1])).not.toContain('First')
    w.unmount()
  })

  it('leaving the emptied form raises no unsaved-changes prompt', async () => {
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = await mountCreate(false)
    vmOf(w).model.shared.title = 'First'
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(await vmOf(w).guardLeave()).toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
    w.unmount()
  })

  it('moves focus to the page title once the status is announced', async () => {
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = await mountCreate(false)
    vmOf(w).model.shared.title = 'First'
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(document.activeElement).toBe(w.get('h1').element)
    w.unmount()
  })

  it('a failed create keeps the form as typed and announces nothing', async () => {
    vi.spyOn(itemsApi, 'create').mockRejectedValue(new Error('down'))
    const w = await mountCreate(false)
    vmOf(w).model.shared.title = 'First'
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(vmOf(w).model.shared.title).toBe('First')
    expect(toastAdd).not.toHaveBeenCalled()
    w.unmount()
  })

  it('with read on the collection the list opens, without a status', async () => {
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = await mountCreate(true)
    vmOf(w).model.shared.title = 'First'
    await vmOf(w).onSubmit()
    await flushPromises()
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
    expect(toastAdd).not.toHaveBeenCalled()
    w.unmount()
  })
})
