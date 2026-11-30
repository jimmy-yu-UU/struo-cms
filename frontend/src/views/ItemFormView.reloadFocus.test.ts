import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import PermissionMatrix from '../components/rbac/PermissionMatrix.vue'
import { itemsApi } from '../api/itemsApi'
import { ApiError } from '../api/apiClient'
import { rbacApi } from '../api/rbacApi'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import type { ConfirmRequest } from '@/composables/useConfirm'
import { catalogs } from '../locales'

// A banner's Reload latest button leaves the page with its banner, which drops focus to <body>. The page title
// takes it then, and only then. The real Button, ItemForm and PageHeader are mounted.
vi.mock('../api/usersApi', () => ({
  usersApi: { getAccessTokenInfo: vi.fn().mockResolvedValue({ hasToken: false, createdAt: null, lastUsedAt: null }) },
}))
vi.mock('../api/rbacApi', () => ({
  rbacApi: { getRolePermissions: vi.fn(), putRolePermissions: vi.fn(), getEffectivePermissions: vi.fn() },
}))
const push = vi.fn()
let routeParams: Record<string, string> = {}
vi.mock('vue-router', () => ({
  useRoute: () => ({ params: routeParams, name: 'collection-item' }),
  useRouter: () => ({ push, replace: vi.fn() }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
const confirmRequire = vi.fn<(req: ConfirmRequest) => Promise<boolean>>(() => Promise.resolve(true))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: confirmRequire }) }))
const toastAdd = vi.fn()
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

function field(name: string, over: Record<string, unknown> = {}) {
  return { name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false, ...over }
}
const articleMeta = { name: 'article', label: 'Article', fields: [field('status')], relations: [], revisions: true }
const roleMeta = { name: 'role', label: 'Role', fields: [field('name', { required: true })], relations: [] }

const latestLoaded = () => expect.objectContaining({
  severity: 'success', summary: (catalogs.en as { itemForm: { latestLoaded: string } }).itemForm.latestLoaded,
})
const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })
type Wrapper = VueWrapper<InstanceType<typeof ItemFormView>>
type Vm = { onSubmit: () => Promise<void>; onReverted: () => Promise<void>; model: { shared: Record<string, unknown> } }

const conflictError = () => new ApiError(409, 'changed', 'VERSION_CONFLICT')
const served = (over: Record<string, unknown> = {}) => ({ id: '5', status: 'x', translations: {}, version: 3, ...over })

async function mountView(formMeta: typeof articleMeta | typeof roleMeta, id: string): Promise<Wrapper> {
  routeParams = { name: formMeta.name, id }
  const auth = useAuthStore()
  auth.user = { id: '1', isSuperAdmin: true, permissions: {} }
  const schema = useSchemaStore()
  schema.load = vi.fn().mockResolvedValue(undefined)
  schema.get = vi.fn().mockReturnValue(formMeta) as never
  schema.collections = [{ name: 'article', label: 'Article', fields: [], relations: [] }] as never
  const lang = useLanguageStore()
  lang.load = vi.fn().mockResolvedValue(undefined)
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  const w = mount(ItemFormView, {
    attachTo: document.body,
    global: { plugins: [i18n], stubs: { RevisionHistoryDrawer: true, teleport: true }, renderStubDefaultSlot: true },
  }) as Wrapper
  await flushPromises()
  return w
}

const vmOf = (w: Wrapper) => w.vm as unknown as Vm
const h1 = (w: Wrapper) => w.get('h1').element
function reloadButton(w: Wrapper, banner: string) {
  return w.get(banner).findAll('button').find((b) => b.text() === 'Reload latest')!
}
// A real click focuses the button, which then leaves with its banner: <body> is what is left.
async function clickReload(w: Wrapper, banner: string): Promise<void> {
  ;(document.activeElement as HTMLElement | null)?.blur()
  await reloadButton(w, banner).trigger('click')
  await flushPromises()
}

async function armSaveConflict(): Promise<{ w: Wrapper; get: ReturnType<typeof vi.spyOn> }> {
  const get = vi.spyOn(itemsApi, 'get').mockResolvedValue(served())
  vi.spyOn(itemsApi, 'update').mockRejectedValue(conflictError())
  const w = await mountView(articleMeta, '5')
  vmOf(w).model.shared.status = 'my-edit'
  get.mockResolvedValueOnce(served({ status: 'server', version: 7 }))
  await vmOf(w).onSubmit()
  await flushPromises()
  expect(w.find('.conflict-banner').exists()).toBe(true)
  return { w, get: get as never }
}

async function armRevertConflict(): Promise<{ w: Wrapper; get: ReturnType<typeof vi.spyOn> }> {
  const get = vi.spyOn(itemsApi, 'get').mockResolvedValue(served())
  const w = await mountView(articleMeta, '5')
  await w.findComponent({ name: 'RevisionHistoryDrawer' }).vm.$emit('conflict')
  await flushPromises()
  expect(w.find('.revert-conflict-banner').exists()).toBe(true)
  return { w, get: get as never }
}

describe('ItemFormView focus after Reload latest', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    push.mockReset()
    toastAdd.mockReset()
    confirmRequire.mockReset(); confirmRequire.mockResolvedValue(true)
    vi.mocked(rbacApi.getRolePermissions).mockReset().mockResolvedValue([])
    vi.mocked(rbacApi.putRolePermissions).mockReset()
    document.body.focus()
  })

  describe('save-conflict banner', () => {
    it('moves focus to the page title once the server copy is loaded', async () => {
      const { w } = await armSaveConflict()
      await clickReload(w, '.conflict-banner')
      expect(w.find('.conflict-banner').exists()).toBe(false)
      expect(document.activeElement).toBe(h1(w))
      expect(toastAdd).toHaveBeenCalledTimes(1)
      expect(toastAdd).toHaveBeenCalledWith(latestLoaded())
    })

    it('leaves focus alone when there is no cached server copy and the banner stays', async () => {
      vi.spyOn(itemsApi, 'get').mockResolvedValue(served())
      const w = await mountView(articleMeta, '5')
      ;(w.vm as unknown as { conflict: boolean }).conflict = true
      await flushPromises()
      await clickReload(w, '.conflict-banner')
      expect(w.find('.conflict-banner').exists()).toBe(true)
      expect(document.activeElement).not.toBe(h1(w))
      expect(toastAdd).not.toHaveBeenCalled()
    })
  })

  describe('revert-conflict banner', () => {
    it('moves focus to the page title once the latest copy is loaded', async () => {
      const { w, get } = await armRevertConflict()
      get.mockResolvedValueOnce(served({ status: 'server', version: 9 }))
      await clickReload(w, '.revert-conflict-banner')
      expect(w.find('.revert-conflict-banner').exists()).toBe(false)
      expect(document.activeElement).toBe(h1(w))
      expect(toastAdd).toHaveBeenCalledTimes(1)
      expect(toastAdd).toHaveBeenCalledWith(latestLoaded())
    })

    it('does not move focus when the reload fails and the banner stays', async () => {
      const { w, get } = await armRevertConflict()
      get.mockRejectedValueOnce(new Error('offline'))
      await clickReload(w, '.revert-conflict-banner')
      expect(w.find('.revert-conflict-banner').exists()).toBe(true)
      expect(document.activeElement).not.toBe(h1(w))
      expect(toastAdd).not.toHaveBeenCalled()
    })

    it('does not take focus that moved elsewhere while the reload was running', async () => {
      const { w, get } = await armRevertConflict()
      let release!: () => void
      get.mockImplementationOnce(() => new Promise((r) => { release = () => r(served({ version: 9 })) }))
      ;(document.activeElement as HTMLElement | null)?.blur()
      await reloadButton(w, '.revert-conflict-banner').trigger('click')
      const elsewhere = document.createElement('input')
      document.body.appendChild(elsewhere)
      try {
        elsewhere.focus()
        release()
        await flushPromises()
        expect(w.find('.revert-conflict-banner').exists()).toBe(false)
        expect(document.activeElement).toBe(elsewhere)
      } finally {
        elsewhere.remove()
      }
    })

    it('a revert the drawer reports as successful leaves focus to the drawer', async () => {
      const { w } = await armRevertConflict()
      ;(document.activeElement as HTMLElement | null)?.blur()
      await w.findComponent({ name: 'RevisionHistoryDrawer' }).vm.$emit('reverted')
      await flushPromises()
      expect(w.find('.revert-conflict-banner').exists()).toBe(false)
      expect(document.activeElement).not.toBe(h1(w))
      expect(document.activeElement).toBe(document.body)
    })
  })

  describe('permission-matrix banner', () => {
    it('moves focus to the page title once the grants are re-read', async () => {
      const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 3 })
      const w = await mountView(roleMeta, 'r1')
      get.mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(conflictError())
      const matrixVm = w.findComponent(PermissionMatrix).vm as unknown as {
        toggle: (c: string, a: string, v: boolean) => void; save: () => Promise<boolean>
      }
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()
      expect(w.find('.matrix-conflict-banner').exists()).toBe(true)
      await clickReload(w, '.matrix-conflict-banner')
      expect(w.find('.matrix-conflict-banner').exists()).toBe(false)
      expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(2)
      expect(document.activeElement).toBe(h1(w))
      expect(toastAdd).toHaveBeenCalledTimes(1)
      expect(toastAdd).toHaveBeenCalledWith(latestLoaded())
    })

    async function armMatrixConflict(): Promise<Wrapper> {
      const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 3 })
      const w = await mountView(roleMeta, 'r1')
      get.mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(conflictError())
      const matrixVm = w.findComponent(PermissionMatrix).vm as unknown as {
        toggle: (c: string, a: string, v: boolean) => void; save: () => Promise<boolean>
      }
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()
      expect(w.find('.matrix-conflict-banner').exists()).toBe(true)
      toastAdd.mockReset()
      return w
    }

    it('when the grants cannot be re-read the failure sentence takes focus and no status is announced', async () => {
      const w = await armMatrixConflict()
      vi.mocked(rbacApi.getRolePermissions).mockRejectedValue(new Error('offline'))
      await clickReload(w, '.matrix-conflict-banner')
      const sentence = w.get('.permission-matrix [role="alert"]')
      expect(document.activeElement).toBe(sentence.element)
      expect(document.activeElement).not.toBe(h1(w))
      expect(toastAdd).not.toHaveBeenCalled()
    })

    it('a failed re-read leaves the form Save with no permissions to send', async () => {
      const w = await armMatrixConflict()
      vi.mocked(rbacApi.getRolePermissions).mockRejectedValue(new Error('offline'))
      await clickReload(w, '.matrix-conflict-banner')
      vi.mocked(rbacApi.putRolePermissions).mockReset()
      vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 6 })
      await vmOf(w).onSubmit()
      await flushPromises()
      expect(rbacApi.putRolePermissions).not.toHaveBeenCalled()
    })

    it('the retry button in the failure sentence restores the table', async () => {
      const w = await armMatrixConflict()
      vi.mocked(rbacApi.getRolePermissions).mockRejectedValueOnce(new Error('offline'))
      await clickReload(w, '.matrix-conflict-banner')
      await w.get('.permission-matrix .load-failure button').trigger('click')
      await flushPromises()
      expect(w.find('.permission-matrix table').exists()).toBe(true)
    })
  })
})
