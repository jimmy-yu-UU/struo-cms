import { describe, it, expect, vi, beforeEach } from 'vitest'
import { defineComponent, h, nextTick, type Component } from 'vue'
import { mount, flushPromises } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import PermissionMatrix from '../components/rbac/PermissionMatrix.vue'
import { itemsApi } from '../api/itemsApi'
import { rbacApi } from '../api/rbacApi'
import { ApiError } from '../api/apiClient'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import type { FormAction, FormActionContext } from '../lib/extensions'
import en from '../locales/en'

const registry = vi.hoisted(() => ({
  listActions: [] as unknown[], rowActions: [] as unknown[], formActions: [] as unknown[],
}))
vi.mock('@/extensions', () => ({ default: registry }))

const dirtyCompare = vi.hoisted(() => ({ calls: 0 }))
vi.mock('../lib/formDirty', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../lib/formDirty')>()
  return { ...actual, isDirty: (...args: Parameters<typeof actual.isDirty>) => { dirtyCompare.calls += 1; return actual.isDirty(...args) } }
})

vi.mock('../api/usersApi', () => ({
  usersApi: { getAccessTokenInfo: vi.fn().mockResolvedValue({ hasToken: false, createdAt: null, lastUsedAt: null }) },
}))
vi.mock('../api/rbacApi', () => ({
  rbacApi: { getRolePermissions: vi.fn(), putRolePermissions: vi.fn(), getEffectivePermissions: vi.fn() },
}))

let routeParams: Record<string, string> = {}
vi.mock('vue-router', () => ({
  useRoute: () => ({ params: routeParams, name: 'collection-item' }),
  useRouter: () => ({ push: vi.fn(), replace: vi.fn() }),
  onBeforeRouteLeave: () => {},
  onBeforeRouteUpdate: () => {},
}))
const confirmRequire = vi.hoisted(() => vi.fn())
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: confirmRequire }) }))
const toastAdd = vi.hoisted(() => vi.fn())
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

const field = { name: 'status', label: 'Status', interface: 'text', required: true, searchable: false, sortable: false,
  readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
const articleMeta = { name: 'article', label: 'Article', revisions: true, fields: [field], relations: [] }
const roleMeta = { name: 'role', label: 'Role', fields: [{ ...field, name: 'name', label: 'Name' }], relations: [] }
const userMeta = { name: 'user', label: 'User', fields: [{ ...field, name: 'email', label: 'Email' }], relations: [] }

const ItemFormStub = defineComponent({
  name: 'ItemForm',
  props: ['disabled'],
  emits: ['submit'],
  setup: (props, { emit, expose }) => {
    expose({ focusBanner: () => Promise.resolve(), revealErrors: () => Promise.resolve() })
    return () => h('form', { 'data-testid': 'form', 'data-disabled': String(props.disabled), onSubmit: () => emit('submit') })
  },
})
const stubs = {
  ItemForm: ItemFormStub, RevisionHistoryDrawer: true, EffectivePermissionsPanel: true,
  AccessTokenPanel: true, PasswordPanel: true, ChangePasswordDialog: true, teleport: true,
}
const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })

function setup(collection: string, metaForCollection: unknown, opts: { id?: string; permissions?: boolean } = {}) {
  routeParams = opts.id === undefined ? { name: collection } : { name: collection, id: opts.id }
  const auth = useAuthStore()
  auth.user = opts.permissions
    ? { id: 'u1', isSuperAdmin: false, permissions: { [collection]: { read: true, write: true, delete: true }, article: { read: true, write: true, delete: true } } }
    : { id: 'u1', isSuperAdmin: true, permissions: {} }
  const schema = useSchemaStore()
  schema.load = vi.fn().mockResolvedValue(undefined)
  schema.get = vi.fn().mockReturnValue(metaForCollection) as never
  schema.collections = [{ name: 'article', label: 'Article', fields: [], relations: [] }] as never
  const lang = useLanguageStore()
  lang.load = vi.fn().mockResolvedValue(undefined)
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
}

async function mountView() {
  const w = mount(ItemFormView, { global: { plugins: [i18n], stubs }, attachTo: document.body })
  await flushPromises()
  return w
}
type Vm = { model: { shared: Record<string, unknown>; version?: number }; onSubmit: () => Promise<void>; guardLeave: () => Promise<boolean> }
const vmOf = (w: { vm: unknown }) => w.vm as Vm

const action = (id: string, extra: Record<string, unknown> = {}, collections = ['article']): FormAction =>
  ({ id, collections, label: id.toUpperCase(), run: vi.fn(), ...extra }) as FormAction

function deferred<T = void>() {
  let resolve!: (v: T) => void
  const promise = new Promise<T>((r) => { resolve = r })
  return { promise, resolve }
}

beforeEach(() => {
  setActivePinia(createPinia())
  vi.clearAllMocks()
  document.body.innerHTML = ''
  dirtyCompare.calls = 0
  registry.listActions = []; registry.rowActions = []; registry.formActions = []
  confirmRequire.mockResolvedValue(true)
  vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'saved', translations: {}, version: 1 })
})

describe('ItemFormView extension actions', () => {
  it('shows nothing extra and runs no dirty compare for the buttons when nothing is registered', async () => {
    setup('article', articleMeta, { id: '5' })
    const w = await mountView()
    expect(w.find('[data-testid^="ext-"]').exists()).toBe(false)
    expect(dirtyCompare.calls).toBe(0)
  })

  it('runs the dirty compare once an action is shown', async () => {
    setup('article', articleMeta, { id: '5' })
    registry.formActions = [action('a')]
    await mountView()
    expect(dirtyCompare.calls).toBeGreaterThan(0)
  })

  it('puts the actions left of History in declared order', async () => {
    setup('article', articleMeta, { id: '5' })
    registry.formActions = [action('a'), action('b')]
    const w = await mountView()
    const kids = [...w.get('.head-actions').element.children]
    expect(kids.slice(0, 3).map((k) => k.getAttribute('data-testid') ?? k.textContent?.trim()))
      .toEqual(['ext-a', 'ext-b', en.revisions.open])
  })

  it('shows no action on the create page or for another collection', async () => {
    setup('article', articleMeta)
    registry.formActions = [action('a')]
    expect((await mountView()).find('[data-testid^="ext-"]').exists()).toBe(false)
    setup('article', articleMeta, { id: '5' })
    registry.formActions = [action('a', {}, ['other'])]
    expect((await mountView()).find('[data-testid^="ext-"]').exists()).toBe(false)
  })

  it('disables with the save-first hint on an unsaved edit and enables again when it is reverted', async () => {
    setup('article', articleMeta, { id: '5' })
    registry.formActions = [action('a')]
    const w = await mountView()
    expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeUndefined()
    vmOf(w).model.shared.status = 'edited'
    await nextTick()
    expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeDefined()
    expect(w.get('.head-actions span.inline-flex').attributes('title')).toBe(en.extensions.saveFirst)
    expect(w.get('[data-testid="ext-a"]').attributes('aria-describedby')).toBeTruthy()
    vmOf(w).model.shared.status = 'saved'
    await nextTick()
    expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeUndefined()
  })

  it('disables with the hint while the permission matrix has unsaved ticks', async () => {
    setup('role', roleMeta, { id: 'r1' })
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    vi.mocked(itemsApi.get).mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 1 })
    registry.formActions = [action('a', {}, ['role'])]
    const w = await mountView()
    expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeUndefined()
    const matrix = w.findComponent(PermissionMatrix).vm as unknown as { toggle: (c: string, k: string, v: boolean) => void }
    matrix.toggle('article', 'write', true)
    await flushPromises()
    expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeDefined()
    expect(w.get('.head-actions span.inline-flex').attributes('title')).toBe(en.extensions.saveFirst)
  })

  it('locks the form while an action runs and blocks Save, Enter, Delete and History', async () => {
    setup('article', articleMeta, { id: '5' })
    const gate = deferred()
    registry.formActions = [action('a', { run: () => gate.promise }), action('b')]
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    expect(w.get('[data-testid="form"]').attributes('data-disabled')).toBe('true')
    expect(w.get('[data-testid="ext-a"]').attributes('aria-busy')).toBe('true')
    expect(w.get('[data-testid="ext-b"]').attributes('aria-busy')).toBe('true')
    const buttons = w.findAll('.head-actions button')
    const byText = (text: string) => buttons.find((b) => b.text() === text)!
    expect(byText(en.itemForm.save).attributes('disabled')).toBeDefined()
    expect(byText(en.itemForm.delete).attributes('disabled')).toBeDefined()
    expect(byText(en.revisions.open).attributes('disabled')).toBeDefined()
    await vmOf(w).onSubmit()
    await w.get('[data-testid="form"]').trigger('submit')
    await flushPromises()
    expect(update).not.toHaveBeenCalled()
    gate.resolve()
    await flushPromises()
    expect(w.get('[data-testid="form"]').attributes('data-disabled')).toBe('false')
    expect(byText(en.itemForm.save).attributes('disabled')).toBeUndefined()
  })

  it('does not start a delete while an action runs', async () => {
    setup('article', articleMeta, { id: '5' })
    registry.formActions = [action('a', { run: () => new Promise(() => {}) })]
    const remove = vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined as never)
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    await (w.vm as unknown as { onDelete: () => Promise<void> }).onDelete()
    expect(confirmRequire).not.toHaveBeenCalled()
    expect(remove).not.toHaveBeenCalled()
  })

  it('refresh shows the server value, leaves the form clean and carries the new version into the next save', async () => {
    setup('article', articleMeta, { id: '5' })
    registry.formActions = [action('a', { run: (c: FormActionContext) => c.refresh() })]
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 5 })
    const w = await mountView()
    vi.mocked(itemsApi.get).mockResolvedValue({ id: '5', status: 'from-server', translations: {}, version: 4 })
    await w.get('[data-testid="ext-a"]').trigger('click')
    await flushPromises()
    expect(vmOf(w).model.shared.status).toBe('from-server')
    expect(vmOf(w).model.version).toBe(4)
    await expect(vmOf(w).guardLeave()).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
    await vmOf(w).onSubmit()
    expect(update).toHaveBeenCalledWith('article', '5', expect.objectContaining({ version: 4 }))
  })

  it('refresh of a role re-reads its grants', async () => {
    setup('role', roleMeta, { id: 'r1' })
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    vi.mocked(itemsApi.get).mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 1 })
    registry.formActions = [action('a', { run: (c: FormActionContext) => c.refresh() }, ['role'])]
    const w = await mountView()
    expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(1)
    await w.get('[data-testid="ext-a"]').trigger('click')
    await flushPromises()
    expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(2)
  })

  it('refresh of a user captures the saved super-admin state again', async () => {
    setup('user', userMeta, { id: 'u9', permissions: true })
    vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValue({ isSuperAdmin: false } as never)
    vi.mocked(itemsApi.get).mockResolvedValue({ id: 'u9', email: 'a@b.c', version: 1 })
    registry.formActions = [action('a', { run: (c: FormActionContext) => c.refresh() }, ['user'])]
    const w = await mountView()
    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledTimes(1)
    await w.get('[data-testid="ext-a"]').trigger('click')
    await flushPromises()
    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledTimes(2)
  })

  it('a refresh that finishes after unmount writes nothing and raises nothing', async () => {
    setup('article', articleMeta, { id: '5' })
    let refreshed!: Promise<void>
    registry.formActions = [action('a', { run: (c: FormActionContext) => { refreshed = c.refresh() } })]
    const w = await mountView()
    const gate = deferred<Record<string, unknown>>()
    vi.mocked(itemsApi.get).mockReturnValue(gate.promise as never)
    const model = vmOf(w).model
    await w.get('[data-testid="ext-a"]').trigger('click')
    w.unmount()
    gate.resolve({ id: '5', status: 'late', translations: {}, version: 9 })
    await expect(refreshed).resolves.toBeUndefined()
    await flushPromises()
    expect(model.shared.status).toBe('saved')
    expect(toastAdd).not.toHaveBeenCalled()
  })

  it('gives the action the id, the version and the caller permissions', async () => {
    setup('article', articleMeta, { id: '5' })
    const run = vi.fn()
    registry.formActions = [action('a', { run })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    expect(run.mock.calls[0][0]).toMatchObject({
      collection: 'article', id: '5', version: 1, canRead: true, canWrite: true, canDelete: true,
    })
  })

  it('reports no write or delete permission for a super-admin account the caller cannot change', async () => {
    setup('user', userMeta, { id: 'u9', permissions: true })
    vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValue({ isSuperAdmin: true } as never)
    vi.mocked(itemsApi.get).mockResolvedValue({ id: 'u9', email: 'a@b.c', version: 1 })
    const run = vi.fn()
    registry.formActions = [action('a', { run, visible: () => true }, ['user'])]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    expect(run.mock.calls[0][0]).toMatchObject({ canRead: true, canWrite: false, canDelete: false })
  })

  it('opens a dialog and removes it on close', async () => {
    setup('article', articleMeta, { id: '5' })
    const Dialog: Component = defineComponent({
      props: { open: Boolean, context: { type: Object, required: true } },
      emits: ['update:open'],
      setup: (_p, { emit }) => () => h('div', { 'data-testid': 'dlg' }, h('button', { 'data-testid': 'dlg-close', onClick: () => emit('update:open', false) })),
    })
    registry.formActions = [action('a', { run: undefined, dialog: () => Promise.resolve({ default: Dialog }) })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    await flushPromises()
    expect(w.find('[data-testid="dlg"]').exists()).toBe(true)
    await w.get('[data-testid="dlg-close"]').trigger('click')
    expect(w.find('[data-testid="dlg"]').exists()).toBe(false)
  })

  describe('a refresh the action does not await', () => {
    async function mountWithDetachedRefresh() {
      setup('article', articleMeta, { id: '5' })
      let refreshed!: Promise<void>
      registry.formActions = [action('a', { run: (c: FormActionContext) => { refreshed = c.refresh() } })]
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
      const w = await mountView()
      const gate = deferred<Record<string, unknown>>()
      vi.mocked(itemsApi.get).mockReturnValueOnce(gate.promise as never)
      await w.get('[data-testid="ext-a"]').trigger('click')
      await flushPromises()
      return { w, gate, update, refreshed: () => refreshed }
    }

    it('locks the form, Save, Delete, History and the other actions until it ends', async () => {
      const { w, gate, update } = await mountWithDetachedRefresh()
      expect(w.get('[data-testid="form"]').attributes('data-disabled')).toBe('true')
      const byText = (text: string) => w.findAll('.head-actions button').find((b) => b.text() === text)!
      for (const label of [en.itemForm.save, en.itemForm.delete, en.revisions.open]) {
        expect(byText(label).attributes('disabled')).toBeDefined()
      }
      await vmOf(w).onSubmit()
      await (w.vm as unknown as { onDelete: () => Promise<void> }).onDelete()
      expect(update).not.toHaveBeenCalled()
      expect(confirmRequire).not.toHaveBeenCalled()
      gate.resolve({ id: '5', status: 'fresh', translations: {}, version: 3 })
      await flushPromises()
      expect(w.get('[data-testid="form"]').attributes('data-disabled')).toBe('false')
      expect(byText(en.itemForm.save).attributes('disabled')).toBeUndefined()
      expect(vmOf(w).model.shared.status).toBe('fresh')
    })

    it('keeps the opener focusable and busy instead of disabled', async () => {
      const { w } = await mountWithDetachedRefresh()
      const opener = w.get('[data-testid="ext-a"]')
      expect(opener.attributes('disabled')).toBeUndefined()
      expect(opener.attributes('aria-busy')).toBe('true')
      ;(opener.element as HTMLElement).focus()
      expect(document.activeElement).toBe(opener.element)
      await opener.trigger('click')
      expect(w.findAll('[data-testid="ext-a"]')).toHaveLength(1)
    })

    it('keeps edits typed meanwhile, shows the conflict notice and sends the new version on save', async () => {
      const { w, gate, update } = await mountWithDetachedRefresh()
      vmOf(w).model.shared.status = 'typed'
      gate.resolve({ id: '5', status: 'from-server', translations: {}, version: 4 })
      await flushPromises()
      expect(vmOf(w).model.shared.status).toBe('typed')
      expect(vmOf(w).model.version).toBe(4)
      expect(w.find('.conflict-banner').exists()).toBe(true)
      await vmOf(w).onSubmit()
      expect(update).toHaveBeenCalledWith('article', '5', expect.objectContaining({ status: 'typed', version: 4 }))
    })

    it('drops its result when a newer committed state arrived meanwhile', async () => {
      const { w, gate } = await mountWithDetachedRefresh()
      vi.mocked(itemsApi.get).mockResolvedValue({ id: '5', status: 'newer', translations: {}, version: 7 })
      await (w.vm as unknown as { init: () => Promise<void> }).init()
      gate.resolve({ id: '5', status: 'older', translations: {}, version: 2 })
      await flushPromises()
      expect(vmOf(w).model.shared.status).toBe('newer')
      expect(vmOf(w).model.version).toBe(7)
    })
  })

  it('refresh never rejects: a failed read shows the error banner state', async () => {
    setup('article', articleMeta, { id: '5' })
    let refresh!: () => Promise<void>
    registry.formActions = [action('a', { run: (c: FormActionContext) => { refresh = c.refresh } })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.get).mockRejectedValue(new Error('read failed'))
    await expect(refresh()).resolves.toBeUndefined()
    expect((w.vm as unknown as { serverError: string }).serverError).toBe('read failed')
  })

  it('refresh sends no request after unmount, and a failure arriving after it is dropped', async () => {
    setup('article', articleMeta, { id: '5' })
    let refresh!: () => Promise<void>
    registry.formActions = [action('a', { run: (c: FormActionContext) => { refresh = c.refresh } })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    const vm = w.vm as unknown as { serverError: string }
    let reject!: (e: unknown) => void
    vi.mocked(itemsApi.get).mockReturnValueOnce(new Promise((_, r) => { reject = r }) as never)
    const inFlight = refresh()
    w.unmount()
    reject(new Error('late failure'))
    await expect(inFlight).resolves.toBeUndefined()
    expect(vm.serverError).toBe('')
    vi.mocked(itemsApi.get).mockClear()
    await expect(refresh()).resolves.toBeUndefined()
    expect(itemsApi.get).not.toHaveBeenCalled()
  })

  describe('a locked super-admin account', () => {
    async function mountLocked(refreshEffective: () => Promise<{ isSuperAdmin: boolean }>) {
      setup('user', userMeta, { id: 'u9', permissions: true })
      vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValueOnce({ isSuperAdmin: true } as never)
      vi.mocked(itemsApi.get).mockResolvedValue({ id: 'u9', email: 'a@b.c', version: 1 })
      let refresh!: () => Promise<void>
      registry.formActions = [action('a', { run: (c: FormActionContext) => { refresh = c.refresh }, visible: () => true }, ['user'])]
      const w = await mountView()
      expect(w.find('#item-locked-note').exists()).toBe(true)
      await w.get('[data-testid="ext-a"]').trigger('click')
      vi.mocked(rbacApi.getEffectivePermissions).mockImplementationOnce(refreshEffective as never)
      return { w, refresh }
    }

    it('stays locked while a refresh waits for the account state', async () => {
      const gate = deferred<{ isSuperAdmin: boolean }>()
      const { w, refresh } = await mountLocked(() => gate.promise)
      const inFlight = refresh()
      await flushPromises()
      expect(w.find('#item-locked-note').exists()).toBe(true)
      gate.resolve({ isSuperAdmin: true })
      await inFlight
      expect(w.find('#item-locked-note').exists()).toBe(true)
    })

    it('stays locked when the account state cannot be read on refresh', async () => {
      const { w, refresh } = await mountLocked(() => Promise.reject(new Error('down')))
      await refresh()
      await flushPromises()
      expect(w.find('#item-locked-note').exists()).toBe(true)
    })
  })

  describe('an action is disabled without a hint while', () => {
    const hintOf = (w: { find: (s: string) => { exists: () => boolean } }) => w.find('.head-actions span.inline-flex').exists()

    it('the form is saving', async () => {
      setup('article', articleMeta, { id: '5' })
      registry.formActions = [action('a')]
      const gate = deferred<Record<string, unknown>>()
      vi.spyOn(itemsApi, 'update').mockReturnValue(gate.promise as never)
      const w = await mountView()
      const saving = vmOf(w).onSubmit()
      await nextTick()
      expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeDefined()
      expect(hintOf(w)).toBe(false)
      gate.resolve({ id: '5', version: 2 })
      await saving
    })

    it('the permission matrix is saving', async () => {
      setup('role', roleMeta, { id: 'r1' })
      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
      vi.mocked(itemsApi.get).mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 1 })
      const gate = deferred<unknown>()
      vi.mocked(rbacApi.putRolePermissions).mockReturnValue(gate.promise as never)
      registry.formActions = [action('a', {}, ['role'])]
      const w = await mountView()
      const matrix = w.findComponent(PermissionMatrix).vm as unknown as {
        toggle: (c: string, k: string, v: boolean) => void; save: (v?: number) => Promise<boolean> }
      matrix.toggle('article', 'write', true)
      const saving = matrix.save(1)
      await flushPromises()
      expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeDefined()
      expect(hintOf(w)).toBe(false)
      gate.resolve({ version: 2 })
      await saving
    })

    it('a delete runs', async () => {
      setup('article', articleMeta, { id: '5' })
      registry.formActions = [action('a')]
      const gate = deferred<void>()
      vi.spyOn(itemsApi, 'remove').mockReturnValue(gate.promise as never)
      const w = await mountView()
      const deleting = (w.vm as unknown as { onDelete: () => Promise<void> }).onDelete()
      await flushPromises()
      expect(w.get('[data-testid="ext-a"]').attributes('disabled')).toBeDefined()
      expect(hintOf(w)).toBe(false)
      gate.resolve()
      await deleting
    })
  })

  it('keeps unsaved matrix ticks and skips the grants re-read when a late refresh arrives', async () => {
    setup('role', roleMeta, { id: 'r1' })
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    vi.mocked(itemsApi.get).mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 1 })
    let refresh!: () => Promise<void>
    registry.formActions = [action('a', { run: (c: FormActionContext) => { refresh = c.refresh } }, ['role'])]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    const gate = deferred<Record<string, unknown>>()
    vi.mocked(itemsApi.get).mockReturnValueOnce(gate.promise as never)
    const inFlight = refresh()
    const matrix = w.findComponent(PermissionMatrix).vm as unknown as {
      toggle: (c: string, k: string, v: boolean) => void; dirty: boolean }
    matrix.toggle('article', 'write', true)
    gate.resolve({ id: 'r1', name: 'server', isSuperAdmin: false, version: 6 })
    await inFlight
    expect(matrix.dirty).toBe(true)
    expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(1)
    expect(vmOf(w).model.shared.name).toBe('editor')
    expect(vmOf(w).model.version).toBe(6)
  })

  it('shows the not-found page when the refresh read answers NOT_FOUND', async () => {
    setup('article', articleMeta, { id: '5' })
    let refresh!: () => Promise<void>
    registry.formActions = [action('a', { run: (c: FormActionContext) => { refresh = c.refresh } })]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    vi.mocked(itemsApi.get).mockRejectedValue(new ApiError(404, 'gone', 'NOT_FOUND'))
    await refresh()
    await flushPromises()
    expect(w.text()).toContain(en.itemForm.itemNotFound)
    expect(w.find('[data-testid="form"]').exists()).toBe(false)
  })

  it('refresh of the language collection reloads the language store', async () => {
    const languageMeta = { name: 'language', label: 'Language', fields: [{ ...field, name: 'name' }], relations: [] }
    setup('language', languageMeta, { id: 'l1' })
    vi.mocked(itemsApi.get).mockResolvedValue({ id: 'l1', name: 'English', version: 1 })
    const lang = useLanguageStore()
    lang.reload = vi.fn().mockResolvedValue(undefined)
    let refresh!: () => Promise<void>
    registry.formActions = [action('a', { run: (c: FormActionContext) => { refresh = c.refresh } }, ['language'])]
    const w = await mountView()
    await w.get('[data-testid="ext-a"]').trigger('click')
    await refresh()
    expect(lang.reload).toHaveBeenCalledTimes(1)
  })
})
