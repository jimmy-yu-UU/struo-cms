import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { nextTick } from 'vue'
import { mount, flushPromises } from '@vue/test-utils'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ItemFormView from './ItemFormView.vue'
import PermissionMatrix from '../components/rbac/PermissionMatrix.vue'
import EffectivePermissionsPanel from '../components/rbac/EffectivePermissionsPanel.vue'
import ChangePasswordDialog from '../components/account/ChangePasswordDialog.vue'
import AccessTokenPanel from '../components/account/AccessTokenPanel.vue'
import PasswordPanel from '../components/account/PasswordPanel.vue'
import JunctionLinksEditor from '../components/fields/JunctionLinksEditor.vue'
import { itemsApi } from '../api/itemsApi'
import { usersApi } from '../api/usersApi'
import { ApiError } from '../api/apiClient'
import { useAuthStore } from '../stores/authStore'
import { useSchemaStore } from '../stores/schemaStore'
import { useLanguageStore } from '../stores/languageStore'
import { languagesApi } from '../api/languagesApi'
import { rbacApi } from '../api/rbacApi'
import type { ConfirmRequest } from '@/composables/useConfirm'
import { catalogs } from '../locales'
import en from '../locales/en'
import zhTW from '../locales/zh-TW'

// PermissionMatrix / EffectivePermissionsPanel are mounted for real (not stubbed)
// so the reload/existence assertions below exercise the actual components; stub only their API.
vi.mock('../api/usersApi', () => ({
  usersApi: { getAccessTokenInfo: vi.fn().mockResolvedValue({ hasToken: false, createdAt: null, lastUsedAt: null }) },
}))
vi.mock('../api/rbacApi', () => ({
  rbacApi: {
    getRolePermissions: vi.fn(),
    putRolePermissions: vi.fn(),
    getEffectivePermissions: vi.fn(),
  },
}))

const push = vi.fn()
const replace = vi.fn()
let routeParams: Record<string, string> = {}
let routeName = 'collection-item'
// Capture the guards registered via onBeforeRouteLeave / onBeforeRouteUpdate so tests can invoke
// them directly.
type RouteLoc = { params: Record<string, string | undefined> }
let leaveGuard: (() => Promise<boolean> | boolean) | null = null
let updateGuard: ((to: RouteLoc, from: RouteLoc) => Promise<boolean> | boolean) | null = null
vi.mock('vue-router', () => ({
  useRoute: () => ({ params: routeParams, name: routeName }),
  useRouter: () => ({ push, replace }),
  onBeforeRouteLeave: (guard: () => Promise<boolean> | boolean) => { leaveGuard = guard },
  onBeforeRouteUpdate: (guard: (to: RouteLoc, from: RouteLoc) => Promise<boolean> | boolean) => { updateGuard = guard },
}))
// The local confirm resolves a Promise instead of taking callbacks, so the mock has to be a
// promise-returning spy whose resolution each test controls. Returning a bare vi.fn() would
// resolve undefined, which reads as "rejected" and would make every accept-path test pass for
// the wrong reason.
const confirmRequire = vi.fn<(req: ConfirmRequest) => Promise<boolean>>(() => Promise.resolve(true))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: confirmRequire }) }))
// Capture toast.add calls so the "grants save failed after create" warning can be
// asserted directly, same way confirm.require is captured above.
const toastAdd = vi.fn()
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

const meta = { name: 'article', label: 'Article', fields: [
  { name: 'status', label: 'Status', interface: 'text', required: true, searchable: false, sortable: false,
    readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false },
], relations: [
  { name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown', foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false },
  { name: 'comments', label: 'Comments', kind: 'oneToMany', targetCollection: 'comment', interface: 'relatedList', foreignKey: 'ArticleId', displayTemplate: '{Body}', editable: false, selfReferencing: false },
]}
// The single app-wide ConfirmHost lives in AppShell, not here, so ConfirmDialog is not part of this
// stub map. renderStubDefaultSlot lets the Save/History Button stubs render their label text so the
// button assertions below can read it.
// teleport: ChangePasswordDialog's vendored Dialog renders through reka's DialogPortal (built on
// Vue's own Teleport) once opened; stubbed the same way UserMenu.test.ts / ChangePasswordDialog.test.ts
// stub it, so a real teleport target absent from this test's jsdom tree never drops dialog content.
// The ItemForm stub exposes focusBanner, which the view calls after a save fails with a server error.
const ItemFormStub = {
  name: 'ItemForm',
  props: ['meta', 'itemId', 'model', 'locales', 'errors', 'serverError', 'disabled', 'relationOptionHint'],
  template: '<div />',
  methods: { focusBanner: () => Promise.resolve(), revealErrors: () => Promise.resolve() },
}
const stubs = { ItemForm: ItemFormStub, Button: true, RevisionHistoryDrawer: true, teleport: true }

const i18n = createI18n({
  legacy: false, locale: 'en', fallbackLocale: 'en',
  messages: { en: { itemForm: {
    loading: 'Loading…', collectionNotFound: 'Collection not found', itemNotFound: 'Item not found',
    itemLoadRejected: 'This item could not be loaded. The address may contain an id that is not valid.',
    noCreatePermission: "You don't have permission to create items here",
    itemLoadRejectedTitle: 'This item cannot be opened', noCreatePermissionTitle: 'No permission to create',
    loadRejectedDetails: 'Details',
    new: 'New {label}', edit: 'Edit {label}', delete: 'Delete', save: 'Save', saving: 'Saving…', back: 'Back to list',
    backToDashboard: 'Back to dashboard',
    translatableBadge: 'Translatable',
    conflictText: 'This item was changed by someone else.', reloadLatest: 'Reload latest',
    savedNotOpened: 'Saved, but the page could not be opened.',
  },
    revisions: { open: 'History', title: 'Revision history', reverted: 'Reverted to {n}',
      revertConflict: 'Revert failed: this item was changed by someone else.' },
    confirm: {
      unsavedHeader: 'Unsaved changes',
      unsavedMessage: 'You have unsaved changes. Leave this page and discard them?',
      softDeleteHeader: 'Move to trash',
      softDeleteMessage: 'Move this item to trash? You can restore it later.',
      hardDeleteHeader: 'Confirm delete',
      hardDeleteMessage: 'Delete this item? This cannot be undone.',
    },
    rbac: {
      matrixTitle: 'Permissions',
      colCollection: 'Collection',
      colRead: 'Read',
      colWrite: 'Write',
      colDelete: 'Delete',
      save: 'Save permissions',
      saved: 'Permissions saved',
      loadFailed: 'Failed to load permissions',
      saveFailed: 'Failed to save permissions',
      superAdminAll: 'This role is a super admin and has full access to everything.',
      adminOnlyWriteHint: 'Writes to this collection always require a super admin',
      effectiveTitle: 'Effective permissions',
      effectiveSuperAdmin: 'This user is a super admin and has full access to everything.',
      effectiveEmpty: 'No permissions',
      effectiveLoadFailed: 'Failed to load effective permissions',
      matrixConflictText: "This role's permissions were changed by someone else.",
      grantsSaveFailedAfterCreate: "The role was created, but saving its permissions failed — retry from the role's edit page.",
    },
    superAdmin: {
      accountHint: 'Super-admin account: only a super-admin can change it.',
      roleHint: 'Super-admin role: only a super-admin can change it.',
      roleOptionHint: 'Only a super-admin can assign a super-admin role.',
      roleUndeletable: 'A super-admin role cannot be deleted.',
      publicRoleHint: 'Public role: only a super-admin can change it.',
      publicRoleUndeletable: 'The public role cannot be deleted.',
    },
    password: { resetTitle: 'Reset password', sectionTitle: 'Password', sectionDescription: 'Set a new password.' },
    accessToken: { title: 'Access token', none: 'No token' },
  } },
})
function mountView(attachTo?: HTMLElement) {
  return mount(ItemFormView, {
    attachTo,
    global: { plugins: [i18n], stubs, renderStubDefaultSlot: true },
  })
}

function setupStores(opts: { superAdmin?: boolean } = {}) {
  const auth = useAuthStore()
  auth.user = { id: '1', isSuperAdmin: opts.superAdmin ?? true, permissions: {} }
  const schema = useSchemaStore()
  schema.load = vi.fn().mockResolvedValue(undefined)
  schema.get = vi.fn().mockReturnValue(meta) as never
  const lang = useLanguageStore()
  lang.load = vi.fn().mockResolvedValue(undefined)
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  return { auth, schema, lang }
}

describe('ItemFormView', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    push.mockReset()
    replace.mockReset()
    confirmRequire.mockReset(); confirmRequire.mockResolvedValue(true)
    toastAdd.mockClear()
    vi.mocked(rbacApi.getRolePermissions).mockClear()
    vi.mocked(rbacApi.putRolePermissions).mockClear()
    vi.mocked(rbacApi.getEffectivePermissions).mockClear()
    vi.restoreAllMocks()
    routeParams = {}
    routeName = 'collection-item'
    leaveGuard = null
    updateGuard = null
  })

  it('edit path loads the item and inflates the model', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const spy = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {} })
    const w = mountView()
    await w.vm.init()
    expect(spy).toHaveBeenCalledWith('article', '5', expect.objectContaining({ deep: ['category'] }))
    expect(spy.mock.calls[0][2]).not.toHaveProperty('locale')
    expect((w.vm as any).model.shared.status).toBe('published')
  })

  it('fetches with deep = editable relation names on edit', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const spy = vi.spyOn(itemsApi, 'get').mockResolvedValue({
      id: '5', status: 'published', translations: {}, category: { id: 'cat-1' },
    })
    const w = mountView()
    await w.vm.init()
    expect(spy).toHaveBeenCalledWith('article', '5', expect.objectContaining({ deep: ['category'] }))
  })

  it('inflates relation current values into the model on edit', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({
      id: '5', status: 'published', translations: {}, category: { id: 'cat-1' },
    })
    const w = mountView()
    await w.vm.init()
    expect((w.vm as any).model.relations.category).toBe('cat-1')
  })

  it('create path builds a blank model and calls create on submit', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    const spy = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    expect(spy).toHaveBeenCalledWith('article', expect.objectContaining({ status: 'draft' }))
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
  })

  it('blocks submit and shows errors when required field empty', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    const spy = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const w = mountView()
    await w.vm.init()
    await (w.vm as any).onSubmit()
    expect(spy).not.toHaveBeenCalled()
    expect((w.vm as any).errors.status).toMatch(/required/i)
  })

  it('maps server validation error.details onto per-field errors', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    const spy = vi.spyOn(itemsApi, 'create').mockRejectedValue(
      new ApiError(400, 'One or more validation errors occurred.', 'VALIDATION', [
        { field: 'status', message: 'Status is already taken.' },
      ]),
    )
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft' // pass client validation
    await (w.vm as any).onSubmit()
    expect(spy).toHaveBeenCalled()
    expect((w.vm as any).errors.status).toBe('Status is already taken.')
    expect((w.vm as any).serverError).toBe('')
  })

  it('splits mixed details: matched field to errors, unknown to serverError banner', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    vi.spyOn(itemsApi, 'create').mockRejectedValue(
      new ApiError(400, 'One or more validation errors occurred.', 'VALIDATION', [
        { field: 'status', message: 'Status is already taken.' },
        { field: '', message: 'Server rejected a hidden field.' },
      ]),
    )
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    expect((w.vm as any).errors.status).toBe('Status is already taken.')
    expect((w.vm as any).serverError).toContain('Server rejected a hidden field.')
  })

  it('joins multiple leftover (unknown-field) messages with "; " in the banner', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    vi.spyOn(itemsApi, 'create').mockRejectedValue(
      new ApiError(400, 'One or more validation errors occurred.', 'VALIDATION', [
        { field: '', message: 'First hidden problem.' },
        { field: '', message: 'Second hidden problem.' },
      ]),
    )
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    expect((w.vm as any).serverError).toBe('First hidden problem.; Second hidden problem.')
  })

  it('words LAST_SUPER_ADMIN on save in the UI locale, never from the server prose', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {} })
    vi.spyOn(itemsApi, 'update').mockRejectedValue(
      new ApiError(409, 'At least one active account must remain in a super-admin role.', 'LAST_SUPER_ADMIN'))
    const zh = createI18n({ legacy: false, locale: 'zh-TW', fallbackLocale: 'en', messages: catalogs as never })
    const w = mount(ItemFormView, { global: { plugins: [zh], stubs, renderStubDefaultSlot: true } })
    await w.vm.init()
    await (w.vm as any).onSubmit()
    expect((w.vm as any).serverError).toBe('至少要保留一個啟用中的超級管理員帳號。')
  })

  it('words LAST_SUPER_ADMIN on delete in the UI locale', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {} })
    vi.spyOn(itemsApi, 'remove').mockRejectedValue(
      new ApiError(409, 'At least one active account must remain in a super-admin role.', 'LAST_SUPER_ADMIN'))
    const zh = createI18n({ legacy: false, locale: 'zh-TW', fallbackLocale: 'en', messages: catalogs as never })
    const w = mount(ItemFormView, { global: { plugins: [zh], stubs, renderStubDefaultSlot: true } })
    await w.vm.init()
    await (w.vm as any).onDelete()
    expect((w.vm as any).serverError).toBe('至少要保留一個啟用中的超級管理員帳號。')
  })

  it('falls back to serverError banner when the error has no details', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    vi.spyOn(itemsApi, 'create').mockRejectedValue(
      new ApiError(400, 'Title is required.', 'BAD_USER_INPUT'),
    )
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    expect((w.vm as any).serverError).toBe('Title is required.')
    expect(Object.keys((w.vm as any).errors)).toHaveLength(0)
  })

  it('marks notFound when the server returns code NOT_FOUND', async () => {
    routeParams = { name: 'article', id: '404' }
    setupStores()
    // A CJK message that a message-text regex would not match — only the NOT_FOUND code branch can pass this.
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(404, '找不到資源', 'NOT_FOUND'))
    const w = mountView()
    await w.vm.init()
    expect((w.vm as any).notFound).toBe(true)
  })

  it.each(['..', '.'])('shows not-found and sends no request when the route id is %j', async (badId) => {
    routeParams = { name: 'article', id: badId }
    setupStores()
    const fetchSpy = vi.fn()
    vi.stubGlobal('fetch', fetchSpy)
    try {
      const w = mountView()
      await w.vm.init()
      await flushPromises()
      expect((w.vm as any).notFound).toBe(true)
      expect(w.text()).toContain('Item not found')
      expect(fetchSpy).not.toHaveBeenCalled()
    } finally {
      vi.unstubAllGlobals()
    }
  })

  describe('a 400 on the item load', () => {
    async function mountRejected(message: string) {
      routeParams = { name: 'article', id: 'abc' }
      setupStores()
      vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(400, message, 'BAD_USER_INPUT'))
      const w = mountView()
      await w.vm.init()
      await flushPromises()
      return w
    }

    it('shows the localized sentence, the server detail folded away and a way back, without the edit header', async () => {
      const w = await mountRejected("Invalid id 'abc' for type 'Guid'.")
      expect((w.vm as any).notFound).toBe(false)
      expect(w.findAll('h1').map((h) => h.text())).toEqual(['This item cannot be opened'])
      expect(w.text()).toContain('This item could not be loaded.')
      const details = w.get('details')
      expect(details.attributes('open')).toBeUndefined()
      expect(details.get('summary').text()).toBe('Details')
      expect(details.text()).toContain("Invalid id 'abc' for type 'Guid'.")
      const outside = w.findAll('p').filter((p) => !details.element.contains(p.element)).map((p) => p.text()).join(' ')
      expect(outside).not.toContain("Invalid id 'abc'")
      expect(w.text()).not.toContain('Item not found')
      expect(w.text()).not.toContain('Edit Article')
      const back = w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Back to list')
      await back!.vm.$emit('click')
      expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
    })

    it('keeps a real defect visible instead of reporting not found', async () => {
      const w = await mountRejected("Unknown relation 'x' on 'role'.")
      expect((w.vm as any).notFound).toBe(false)
      expect(w.text()).toContain("Unknown relation 'x' on 'role'.")
      expect(w.text()).not.toContain('Item not found')
    })

    it('is reset by a re-entrant init that loads', async () => {
      const w = await mountRejected("Invalid id 'abc' for type 'Guid'.")
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'abc', status: 'x', translations: {} })
      await (w.vm as any).init()
      await flushPromises()
      expect(w.text()).not.toContain('This item could not be loaded.')
      expect(w.text()).toContain('Edit Article')
    })
  })

  it.each([403, 500])('shows the server sentence with a retry, not the form, for a %i load error', async (status) => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(status, 'Nope', 'X'))
    const w = mountView()
    await w.vm.init()
    expect((w.vm as any).notFound).toBe(false)
    expect((w.vm as any).itemLoadError).toBe('Nope')
  })

  it('offers a way back to the list from the item-not-found state', async () => {
    routeParams = { name: 'article', id: '404' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(404, 'gone', 'NOT_FOUND'))
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    const back = w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Back to list')
    expect(back).toBeDefined()
    await back!.vm.$emit('click')
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
  })

  it('offers a way back to the dashboard from the collection-not-found state', async () => {
    routeParams = { name: 'nope', id: '5' }
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(undefined)
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    expect(w.text()).toContain('Collection not found')
    const back = w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Back to dashboard')
    expect(back).toBeDefined()
    await back!.vm.$emit('click')
    expect(push).toHaveBeenCalledWith({ name: 'dashboard' })
  })

  it('gives the collection-not-found page one h1', async () => {
    routeParams = { name: 'nope', id: '5' }
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(undefined)
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    expect(w.findAll('h1').map((h) => h.text())).toEqual(['Collection not found'])
  })

  it('gives the item-not-found page one h1', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(404, 'Not found.', 'NOT_FOUND'))
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    expect(w.findAll('h1').map((h) => h.text())).toEqual(['Item not found'])
  })

  it('gives the no-permission-to-create page one h1 and the sentence under it', async () => {
    routeParams = { name: 'article' }
    setupStores({ superAdmin: false })
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    expect(w.findAll('h1').map((h) => h.text())).toEqual(['No permission to create'])
    expect(w.text()).toContain("You don't have permission to create items here")
  })

  it('shows the load error (not notFound) on a non-404 load error', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(500, 'Boom', 'INTERNAL_SERVER_ERROR'))
    const w = mountView()
    await w.vm.init()
    expect((w.vm as any).notFound).toBe(false)
    expect((w.vm as any).itemLoadError).toBe('Boom')
  })

  it('carries the loaded version through to the update payload (version-chain fix)', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 3 })
    const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5' })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited'
    await (w.vm as any).onSubmit()
    expect(upd).toHaveBeenCalledWith('article', '5', expect.objectContaining({ version: 3 }))
  })

  it('saves a text field loaded as null as null until the user types, then as typed or cleared text', async () => {
    routeParams = { name: 'article', id: '5' }
    const { schema } = setupStores()
    const optional = { ...meta, fields: [{ ...meta.fields[0], required: false }] }
    schema.get = vi.fn().mockReturnValue(optional) as never
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: null, translations: {}, version: 1 })
    const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
    const w = mountView()
    await w.vm.init()
    await (w.vm as any).onSubmit()
    expect(upd.mock.calls[0][2]).toHaveProperty('status', null)
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    expect(upd.mock.calls[1][2]).toHaveProperty('status', 'draft')
    ;(w.vm as any).model.shared.status = ''
    await (w.vm as any).onSubmit()
    expect(upd.mock.calls[2][2]).toHaveProperty('status', '')
  })

  describe('a required password field', () => {
    const withPassword = {
      ...meta,
      fields: [{ ...meta.fields[0], required: false },
        { ...meta.fields[0], name: 'secret', label: 'Secret', interface: 'password', required: true, sort: 2 }],
    }

    it('does not block an update the user leaves the field empty in, and leaves it out of the payload', async () => {
      routeParams = { name: 'article', id: '5' }
      const { schema } = setupStores()
      schema.get = vi.fn().mockReturnValue(withPassword) as never
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
      const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
      const w = mountView()
      await w.vm.init()
      ;(w.vm as any).model.shared.status = 'edited'
      await (w.vm as any).onSubmit()
      expect((w.vm as any).errors).toEqual({})
      expect(upd).toHaveBeenCalledTimes(1)
      expect(upd.mock.calls[0][2]).not.toHaveProperty('secret')
      expect(upd.mock.calls[0][2]).toHaveProperty('status', 'edited')
    })

    it('sends a password the user typed on update', async () => {
      routeParams = { name: 'article', id: '5' }
      const { schema } = setupStores()
      schema.get = vi.fn().mockReturnValue(withPassword) as never
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
      const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
      const w = mountView()
      await w.vm.init()
      ;(w.vm as any).model.shared.secret = 'new-secret'
      await (w.vm as any).onSubmit()
      expect(upd.mock.calls[0][2]).toHaveProperty('secret', 'new-secret')
    })

    it('still blocks a create the user leaves the field empty in', async () => {
      routeParams = { name: 'article' }; routeName = 'collection-create'
      const { schema } = setupStores()
      schema.get = vi.fn().mockReturnValue(withPassword) as never
      const spy = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
      const w = mountView()
      await w.vm.init()
      await (w.vm as any).onSubmit()
      expect(spy).not.toHaveBeenCalled()
      expect((w.vm as any).errors.secret).toMatch(/required/i)
    })
  })

  describe('clearing the default locale on update', () => {
    const titleField = { name: 'title', label: 'Title', interface: 'text', required: false, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: true, sort: 2, isSystem: false }
    const loaded = { id: '5', status: 'published', version: 2, translations: { en: { title: 'Hi' } } }

    it('sends the cleared optional translatable fields in the entry, never the default locale as null', async () => {
      routeParams = { name: 'article', id: '5' }
      const { schema } = setupStores()
      schema.get = vi.fn().mockReturnValue({ ...meta, fields: [meta.fields[0], titleField] }) as never
      vi.spyOn(itemsApi, 'get').mockResolvedValue(loaded)
      const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 3 })
      const w = mountView()
      await w.vm.init()
      ;(w.vm as any).model.translations.en.title = ''
      await (w.vm as any).onSubmit()
      expect(upd).toHaveBeenCalledTimes(1)
      expect((upd.mock.calls[0][2] as any).translations).toEqual({ en: { title: '' } })
    })

    it('blocks the save while a required translatable field is cleared', async () => {
      routeParams = { name: 'article', id: '5' }
      const { schema } = setupStores()
      schema.get = vi.fn().mockReturnValue({ ...meta, fields: [meta.fields[0], { ...titleField, required: true }] }) as never
      vi.spyOn(itemsApi, 'get').mockResolvedValue(loaded)
      const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 3 })
      const w = mountView()
      await w.vm.init()
      ;(w.vm as any).model.translations.en.title = '  '
      await (w.vm as any).onSubmit()
      expect(upd).not.toHaveBeenCalled()
      expect((w.vm as any).errors.title).toMatch(/required/i)
    })
  })

  function setupOptionalStatus() {
    const { schema } = setupStores()
    const optional = { ...meta, fields: [{ ...meta.fields[0], required: false }] }
    schema.get = vi.fn().mockReturnValue(optional) as never
  }

  it('Reload latest recomputes the loaded-null set from the server copy', async () => {
    routeParams = { name: 'article', id: '5' }
    setupOptionalStatus()
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: null, translations: {}, version: 1 })
    const upd = vi.spyOn(itemsApi, 'update')
      .mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
      .mockResolvedValue({ id: '5', version: 10 })
    const w = mountView()
    await w.vm.init()
    get.mockResolvedValueOnce({ id: '5', status: 'server-copy', translations: {}, version: 9 })
    await (w.vm as any).onSubmit()
    ;(w.vm as any).reloadLatest()
    ;(w.vm as any).model.shared.status = ''
    await (w.vm as any).onSubmit()
    expect(upd.mock.calls[1][2]).toHaveProperty('status', '')
  })

  it('onReverted recomputes the loaded-null set from the re-fetched item', async () => {
    routeParams = { name: 'article', id: '5' }
    setupOptionalStatus()
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'text', translations: {}, version: 1 })
    const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 3 })
    const w = mountView()
    await w.vm.init()
    get.mockResolvedValueOnce({ id: '5', status: null, translations: {}, version: 2 })
    await (w.vm as any).onReverted()
    await (w.vm as any).onSubmit()
    expect(upd.mock.calls[0][2]).toHaveProperty('status', null)
  })

  it('recovers from 409 VERSION_CONFLICT: refreshes version, flags conflict, preserves edits, then re-saves', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    // Default (steady-state) load returns version 1; init runs via onMounted AND the explicit call.
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    const upd = vi.spyOn(itemsApi, 'update')
      .mockRejectedValueOnce(new ApiError(409, 'The item was modified by someone else.', 'VERSION_CONFLICT'))
      .mockResolvedValueOnce({ id: '5' })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit'
    // The next get call is the post-409 recovery refresh: return the bumped server version.
    get.mockResolvedValueOnce({ id: '5', status: 'published', translations: {}, version: 7 })
    await (w.vm as any).onSubmit() // triggers 409 -> recovery
    expect((w.vm as any).conflict).toBe(true)
    expect((w.vm as any).model.version).toBe(7)
    expect((w.vm as any).model.shared.status).toBe('my-edit') // user edits NOT overwritten
    // re-save now echoes the refreshed version and succeeds
    await (w.vm as any).onSubmit()
    expect(upd).toHaveBeenLastCalledWith('article', '5', expect.objectContaining({ version: 7 }))
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
  })

  it('generic 409 CONFLICT (e.g. duplicate email) shows the banner and does NOT trigger conflict recovery', async () => {
    // Only optimistic-lock clashes carry code VERSION_CONFLICT. Other 409s (delete-restrict,
    // duplicate email) keep the generic CONFLICT code and must NOT arm the "changed by someone else"
    // recovery banner — they fall through to the plain serverError banner with no version refetch.
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update')
      .mockRejectedValueOnce(new ApiError(409, 'Email is already in use.', 'CONFLICT'))
    const w = mountView()
    await w.vm.init() // init runs via onMounted AND this explicit call, so get is already called
    const getCallsAfterLoad = get.mock.calls.length
    ;(w.vm as any).model.shared.status = 'my-edit'
    await (w.vm as any).onSubmit()
    // No conflict recovery: banner not armed, edits not touched, and NO recovery refetch (get unchanged).
    expect((w.vm as any).conflict).toBe(false)
    expect((w.vm as any).serverError).toBe('Email is already in use.')
    expect(get.mock.calls).toHaveLength(getCallsAfterLoad)
  })

  it('Reload latest overwrites the model with the server copy and clears conflict', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit'
    get.mockResolvedValueOnce({ id: '5', status: 'server-copy', translations: {}, version: 9 })
    await (w.vm as any).onSubmit()
    expect((w.vm as any).conflict).toBe(true)
    ;(w.vm as any).reloadLatest()
    expect((w.vm as any).model.shared.status).toBe('server-copy') // full overwrite
    expect((w.vm as any).model.version).toBe(9)
    expect((w.vm as any).conflict).toBe(false)
    expect((w.vm as any).serverError).toBe('')
  })

  it('init clears stale 409-recovery state (conflict + cached server copy) on re-invocation', async () => {
    // Fix 1: a re-entrant init (e.g. route param change) must not carry item A's conflict banner
    // or cached "reload latest" copy into item B.
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit'
    // Post-409 refresh caches item A's server copy in latestFromServer.
    get.mockResolvedValueOnce({ id: '5', status: 'item-A-server', translations: {}, version: 9 })
    await (w.vm as any).onSubmit()
    expect((w.vm as any).conflict).toBe(true)

    // Now init runs again for item B. Steady-state get() returns item B.
    get.mockResolvedValue({ id: '6', status: 'item-B', translations: {}, version: 1 })
    routeParams = { name: 'article', id: '6' }
    await (w.vm as any).init()
    expect((w.vm as any).conflict).toBe(false)
    expect((w.vm as any).model.shared.status).toBe('item-B')

    // The stale cached copy must be gone: reloadLatest is now a no-op, not a write of item A.
    ;(w.vm as any).reloadLatest()
    expect((w.vm as any).model.shared.status).toBe('item-B')
  })

  it('falls back to notFound when the post-409 refresh 404s (item deleted)', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit'
    get.mockRejectedValueOnce(new ApiError(404, '找不到資源', 'NOT_FOUND'))
    await (w.vm as any).onSubmit()
    expect((w.vm as any).notFound).toBe(true)
    expect((w.vm as any).conflict).toBe(false)
  })

  it('delete requires confirmation then removes and routes back', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const rm = vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
    const w = mountView()
    await w.vm.init()
    confirmRequire.mockResolvedValueOnce(true)
    await (w.vm as any).onDelete()
    await flushPromises()
    expect(confirmRequire).toHaveBeenCalled()
    expect(rm).toHaveBeenCalledWith('article', '5')
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
  })

  it('delete on a soft-delete collection uses the move-to-trash confirm', async () => {
    routeParams = { name: 'article', id: '5' }
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue({ ...meta, softDelete: true })
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
    const w = mountView()
    await w.vm.init()
    await (w.vm as any).onDelete()
    await flushPromises()
    expect(confirmRequire.mock.calls[0][0].message).toContain('restore')
  })

  it('delete on a non-soft collection keeps the irreversible confirm', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores() // meta has no softDelete
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
    const w = mountView()
    await w.vm.init()
    await (w.vm as any).onDelete()
    await flushPromises()
    expect(confirmRequire.mock.calls[0][0].message).toContain('cannot be undone')
    // 'danger' is the confirmStore severity vocabulary (primary | danger), not the toast one
    // (success | info | warn | error) — it drives ConfirmHost's destructive accept-button styling.
    expect(confirmRequire.mock.calls[0][0].severity).toBe('danger')
  })

  it('cancelling the delete confirm skips the delete entirely', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const rm = vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
    confirmRequire.mockResolvedValueOnce(false)
    const w = mountView()
    await w.vm.init()
    await (w.vm as any).onDelete()
    await flushPromises()
    expect(rm).not.toHaveBeenCalled()
    expect(push).not.toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'article' } })
  })

  // ---- ui/button migration: every PageHeader button carries its variant/size and a native
  // type="button", so a click inside the form can never fall through to an implicit submit. ----

  it('renders the back/history/delete/save buttons on ui/button with the right variant, size, and type', async () => {
    routeParams = { name: 'article', id: '5' }
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue({ ...meta, revisions: true })
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()

    const buttons = w.findAllComponents({ name: 'Button' })
    expect(buttons).toHaveLength(4) // back, history, delete, save

    const [back, history, del, save] = buttons
    expect(back.props('variant')).toBe('ghost')
    expect(back.props('size')).toBe('icon')
    expect(back.attributes('type')).toBe('button')
    expect(back.attributes('aria-label')).toBe('Back to list')

    expect(history.props('variant')).toBe('ghost')
    expect(history.attributes('type')).toBe('button')
    expect(history.text()).toContain('History')

    expect(del.props('variant')).toBe('destructive')
    expect(del.attributes('type')).toBe('button')

    expect(save.attributes('type')).toBe('button')
  })

  it('Save disables and swaps its label to "Saving…" while a submit is in flight, then reverts', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
    // ui/button has no `loading` prop, so the in-flight state has to be proven through `disabled` +
    // a label swap instead — hold the update pending so both the mid-flight and settled DOM states
    // can be observed.
    let resolveUpdate!: (v: Record<string, unknown>) => void
    vi.spyOn(itemsApi, 'update').mockImplementation(
      () => new Promise((resolve) => { resolveUpdate = resolve }),
    )
    const w = mountView()
    await w.vm.init()
    const saveButton = () =>
      w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Save' || b.text() === 'Saving…')!

    expect(saveButton().text()).toBe('Save')
    expect(saveButton().attributes('disabled')).toBe('false')

    const submitted = (w.vm as any).onSubmit()
    await nextTick()
    expect(saveButton().text()).toBe('Saving…')
    expect(saveButton().attributes('disabled')).toBe('true')

    resolveUpdate({ id: '5' })
    await submitted
    expect(saveButton().text()).toBe('Save')
    expect(saveButton().attributes('disabled')).toBe('false')
  })

  it('a second onSubmit while one is in flight sends no second request (edit)', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
    let resolveUpdate!: (v: Record<string, unknown>) => void
    const update = vi.spyOn(itemsApi, 'update').mockImplementation(
      () => new Promise((resolve) => { resolveUpdate = resolve }),
    )
    const w = mountView()
    await w.vm.init()
    const first = (w.vm as any).onSubmit()
    await nextTick()
    await (w.vm as any).onSubmit()
    expect(update).toHaveBeenCalledTimes(1)
    resolveUpdate({ id: '5' })
    await first
    expect(push).toHaveBeenCalledTimes(1)
  })

  it('a second onSubmit after the save resolved but before the navigation settled sends no second request', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    let settleNavigation!: () => void
    push.mockImplementationOnce(() => new Promise<void>((resolve) => { settleNavigation = resolve }))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    const first = (w.vm as any).onSubmit()
    await flushPromises()
    expect(push).toHaveBeenCalledTimes(1)
    await (w.vm as any).onSubmit()
    expect(create).toHaveBeenCalledTimes(1)
    settleNavigation()
    await first
  })

  describe('after a save, when the navigation does not complete', () => {
    const edit = { name: 'collection-item', params: { name: 'article', id: '9' } }

    async function mountCreate() {
      routeParams = { name: 'article' }; routeName = 'collection-create'
      setupStores()
      const w = mountView()
      await w.vm.init()
      ;(w.vm as any).model.shared.status = 'draft'
      return w
    }

    it('never sends a created item again, and opens its edit page, when the navigation resolves with a failure', async () => {
      const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
      push.mockResolvedValueOnce({ type: 4 })
      const w = await mountCreate()
      await (w.vm as any).onSubmit()
      expect(replace).toHaveBeenCalledExactlyOnceWith(edit)
      expect((w.vm as any).serverError).toBe('')
      expect(create).toHaveBeenCalledTimes(1)
    })

    it('never sends a created item again, and opens its edit page, when the navigation rejects', async () => {
      const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
      push.mockRejectedValueOnce(new Error('navigation failed'))
      const w = await mountCreate()
      await (w.vm as any).onSubmit()
      expect(replace).toHaveBeenCalledExactlyOnceWith(edit)
      expect((w.vm as any).serverError).toBe('')
      expect(create).toHaveBeenCalledTimes(1)
    })

    it('says the item was saved, and keeps Save closed, when the edit page cannot be opened either', async () => {
      const create = vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
      push.mockRejectedValueOnce(new Error('navigation failed'))
      replace.mockRejectedValueOnce(new Error('navigation failed'))
      const w = await mountCreate()
      await (w.vm as any).onSubmit()
      expect((w.vm as any).serverError).toBe('Saved, but the page could not be opened.')
      await (w.vm as any).onSubmit()
      expect(create).toHaveBeenCalledTimes(1)
      expect(w.findComponent({ name: 'ItemForm' }).props('disabled')).toBe(true)
    })

    it.each([
      ['rejects', () => push.mockRejectedValueOnce(new Error('navigation failed'))],
      ['resolves with a failure', () => push.mockResolvedValueOnce({ type: 4 })],
    ])('shows no error after an update whose navigation %s, and saves again with one request', async (_label, arrange) => {
      routeParams = { name: 'article', id: '5' }
      setupStores()
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
      arrange()
      const w = mountView()
      await w.vm.init()
      await (w.vm as any).onSubmit()
      expect((w.vm as any).serverError).toBe('')
      expect(replace).not.toHaveBeenCalled()
      await (w.vm as any).onSubmit()
      expect(update).toHaveBeenCalledTimes(2)
      expect(update.mock.calls[1][2]).toMatchObject({ version: 2 })
      expect(await (w.vm as any).guardLeave()).toBe(true)
    })
  })

  describe('while a save is in flight', () => {
    it('disables the form, and enables it again after a failed save', async () => {
      routeParams = { name: 'article', id: '5' }
      setupStores()
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
      let rejectUpdate!: (e: Error) => void
      vi.spyOn(itemsApi, 'update').mockImplementation(() => new Promise((_, reject) => { rejectUpdate = reject }))
      const w = mountView()
      await w.vm.init()
      const formDisabled = () => w.findComponent({ name: 'ItemForm' }).props('disabled')
      expect(formDisabled()).toBe(false)
      const saving = (w.vm as any).onSubmit()
      await nextTick()
      expect(formDisabled()).toBe(true)
      rejectUpdate(new Error('boom'))
      await saving
      await nextTick()
      expect(formDisabled()).toBe(false)
      expect((w.vm as any).serverError).not.toBe('')
    })

    it('makes the permission matrix busy for the duration', async () => {
      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
      routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
      const { schema } = setupStores()
      ;(schema.get as any).mockReturnValue(roleMeta)
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false })
      let release!: () => void
      vi.spyOn(itemsApi, 'update').mockImplementation(() => new Promise((r) => { release = () => r({ id: 'r1' }) }))
      const w = mountView()
      await w.vm.init()
      await flushPromises()
      expect(w.findComponent(PermissionMatrix).props('busy')).toBe(false)
      const saving = (w.vm as any).onSubmit()
      await nextTick()
      expect(w.findComponent(PermissionMatrix).props('busy')).toBe(true)
      release()
      await saving
    })
  })

  it('a second onSubmit while one is in flight sends no second request (create)', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    let resolveCreate!: (v: Record<string, unknown>) => void
    const create = vi.spyOn(itemsApi, 'create').mockImplementation(
      () => new Promise((resolve) => { resolveCreate = resolve }),
    )
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    const first = (w.vm as any).onSubmit()
    await nextTick()
    await (w.vm as any).onSubmit()
    expect(create).toHaveBeenCalledTimes(1)
    resolveCreate({ id: '9' })
    await first
  })

  it('a second onDelete while one is in flight asks once and removes once', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
    let resolveRemove!: () => void
    const remove = vi.spyOn(itemsApi, 'remove').mockImplementation(
      () => new Promise<void>((resolve) => { resolveRemove = resolve }),
    )
    const w = mountView()
    await w.vm.init()
    const first = (w.vm as any).onDelete()
    await flushPromises()
    await (w.vm as any).onDelete()
    expect(confirmRequire).toHaveBeenCalledTimes(1)
    expect(remove).toHaveBeenCalledTimes(1)
    resolveRemove()
    await first
  })

  it('allows another delete after a failed one', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
    const remove = vi.spyOn(itemsApi, 'remove').mockRejectedValueOnce(new Error('boom')).mockResolvedValue(undefined)
    const w = mountView()
    await w.vm.init()
    await (w.vm as any).onDelete()
    await (w.vm as any).onDelete()
    expect(remove).toHaveBeenCalledTimes(2)
  })

  // ---- dirty-state leave guard --------------------------------------

  it('registers a route-leave guard synchronously on setup', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    mountView()
    expect(typeof leaveGuard).toBe('function')
  })

  it('route-leave guard resolves true without confirming when the form is clean', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('route-leave guard lets an expired session through without confirming, even when dirty', async () => {
    routeParams = { name: 'article', id: '5' }
    const { auth } = setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited'
    auth.sessionExpired = true
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('route-leave guard lets a logout in progress through without confirming, even when dirty', async () => {
    routeParams = { name: 'article', id: '5' }
    const { auth } = setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited'
    auth.loggingOut = true
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('route-leave guard confirms when dirty; accept resolves true, reject resolves false', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited'

    confirmRequire.mockResolvedValueOnce(true)
    const accepted = leaveGuard!()
    expect(confirmRequire).toHaveBeenCalledTimes(1)
    expect(confirmRequire.mock.calls[0][0].header).toBe('Unsaved changes')
    await expect(accepted).resolves.toBe(true)

    confirmRequire.mockResolvedValueOnce(false)
    const rejected = leaveGuard!()
    expect(confirmRequire).toHaveBeenCalledTimes(2)
    await expect(rejected).resolves.toBe(false)
  })

  it('re-baselines after a successful submit so leaving does not prompt', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5' })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited' // now dirty
    await (w.vm as any).onSubmit() // success -> re-baseline before navigate
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('re-baselines after Reload latest so leaving does not prompt', async () => {
    // reloadLatest() overwrites the model with the server copy via setModel(), which re-snaps the
    // baseline. The form is then clean, so the leave guard must resolve true without confirming.
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit' // dirty
    get.mockResolvedValueOnce({ id: '5', status: 'server-copy', translations: {}, version: 9 })
    await (w.vm as any).onSubmit() // 409 -> conflict recovery, still dirty
    ;(w.vm as any).reloadLatest() // full overwrite -> re-baseline -> clean
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('re-baselines after delete-accept so the subsequent navigation does not prompt the guard', async () => {
    // onDelete's accept removes the item then captureBaseline()s before navigating: nothing is left
    // to lose, so the leave guard fired by that navigation must resolve true without confirming.
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit' // dirty before delete
    await (w.vm as any).onDelete() // delete confirm accepted (default mock) -> remove + re-baseline + push
    await flushPromises()
    confirmRequire.mockClear() // ignore the delete confirm; assert only the leave guard below
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  // ---- same-record (params-only) navigation dirty guard -------------

  it('registers a route-update guard synchronously on setup', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    mountView()
    expect(typeof updateGuard).toBe('function')
  })

  it('route-update guard: params (id) change while dirty prompts; reject resolves false', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited' // dirty

    confirmRequire.mockResolvedValueOnce(false)
    const to = { params: { name: 'article', id: '6' } }
    const from = { params: { name: 'article', id: '5' } }
    const p = updateGuard!(to, from)
    expect(confirmRequire).toHaveBeenCalledTimes(1)
    expect(confirmRequire.mock.calls[0][0].header).toBe('Unsaved changes')
    await expect(p).resolves.toBe(false)
  })

  it('route-update guard: params change while clean resolves true without prompting', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init() // clean

    const to = { params: { name: 'article', id: '6' } }
    const from = { params: { name: 'article', id: '5' } }
    await expect(Promise.resolve(updateGuard!(to, from))).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('route-update guard: same id/name (e.g. query-only change) resolves true even when dirty', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited' // dirty

    const to = { params: { name: 'article', id: '5' } }
    const from = { params: { name: 'article', id: '5' } }
    await expect(Promise.resolve(updateGuard!(to, from))).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('adds a beforeunload listener on mount and removes it on unmount', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const addSpy = vi.spyOn(window, 'addEventListener')
    const removeSpy = vi.spyOn(window, 'removeEventListener')
    const w = mountView()
    await w.vm.init()
    expect(addSpy.mock.calls.some((c) => c[0] === 'beforeunload')).toBe(true)
    w.unmount()
    expect(removeSpy.mock.calls.some((c) => c[0] === 'beforeunload')).toBe(true)
  })

  it('beforeunload calls preventDefault only when the form is dirty', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const addSpy = vi.spyOn(window, 'addEventListener')
    const w = mountView()
    await w.vm.init()
    const handler = addSpy.mock.calls.find((c) => c[0] === 'beforeunload')![1] as (e: Event) => void

    const clean = { preventDefault: vi.fn(), returnValue: undefined } as unknown as Event
    handler(clean)
    expect((clean as unknown as { preventDefault: ReturnType<typeof vi.fn> }).preventDefault).not.toHaveBeenCalled()

    ;(w.vm as any).model.shared.status = 'edited'
    const dirty = { preventDefault: vi.fn(), returnValue: undefined } as unknown as Event
    handler(dirty)
    expect((dirty as unknown as { preventDefault: ReturnType<typeof vi.fn> }).preventDefault).toHaveBeenCalled()
    // The deprecated returnValue is left alone: preventDefault alone raises the browser's prompt.
    expect((dirty as unknown as { returnValue?: unknown }).returnValue).toBeUndefined()
  })

  it('renders the page-head title from i18n in edit mode', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    expect(w.get('.page-head h1').text()).toBe('Edit Article')
  })
  it('shows the conflict banner text from i18n when a version conflict is armed', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {}, version: 1 })
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'my-edit'
    get.mockResolvedValueOnce({ id: '5', status: 'x', translations: {}, version: 9 })
    await (w.vm as any).onSubmit()
    expect(w.get('.conflict-banner').text()).toContain('changed by someone else')
    // "Reload latest" also moved onto ui/button — same variant/size/type contract as the header buttons.
    const reloadBtn = w.get('.conflict-banner').findComponent({ name: 'Button' })
    expect(reloadBtn.props('variant')).toBe('outline')
    expect(reloadBtn.props('size')).toBe('sm')
    expect(reloadBtn.attributes('type')).toBe('button')
  })

  // ---- Revision history drawer --------------------------------------

  it('renders the history drawer only for revisioned collections in edit mode', async () => {
    routeParams = { name: 'article', id: '5' }
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue({ ...meta, revisions: true })
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    expect(w.find('revision-history-drawer-stub').exists()).toBe(true)
  })

  it('does not render the history drawer when the collection is not revisioned', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores() // meta has no revisions flag
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    expect(w.find('revision-history-drawer-stub').exists()).toBe(false)
  })

  it('does not render the history drawer in create mode even if revisioned', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue({ ...meta, revisions: true })
    const w = mountView()
    await w.vm.init()
    expect(w.find('revision-history-drawer-stub').exists()).toBe(false)
  })

  it('onReverted re-fetches the full item (translations/relations) instead of trusting the emitted payload, and re-baselines', async () => {
    routeParams = { name: 'article', id: '5' }
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue({ ...meta, revisions: true })
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'published', translations: {}, version: 1 })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'edited' // make dirty first so re-baseline is meaningful
    get.mockResolvedValueOnce({ id: '5', status: 'reverted-status', translations: {}, version: 4 })
    await (w.vm as any).onReverted()
    expect((w.vm as any).model.shared.status).toBe('reverted-status')
    expect((w.vm as any).model.version).toBe(4)
    // re-baselined: leaving must not prompt
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  // ---- every locale is loaded, not just the default ------------------------

  const i18nMeta = { ...meta, fields: [
    ...meta.fields,
    { name: 'title', label: 'Title', interface: 'text', required: false, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: true, sort: 2, isSystem: false },
  ], revisions: true }
  const twoLocales = { en: { title: 'Hello' }, fr: { title: 'Bonjour' } }

  function setupTwoLocales() {
    const stores = setupStores()
    ;(stores.schema.get as any).mockReturnValue(i18nMeta)
    stores.lang.languages = [
      { code: 'en', name: 'English', isDefault: true },
      { code: 'fr', name: 'French', isDefault: false },
    ]
    return stores
  }

  it('initial load fills the non-default locale and requests no locale filter', async () => {
    routeParams = { name: 'article', id: '5' }
    setupTwoLocales()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 1 })
    const w = mountView()
    await w.vm.init()
    expect((w.vm as any).model.translations.fr.title).toBe('Bonjour')
    for (const call of get.mock.calls) expect(call[2]).not.toHaveProperty('locale')
  })

  it('conflict recovery fetches every locale', async () => {
    routeParams = { name: 'article', id: '5' }
    setupTwoLocales()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 1 })
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountView()
    await w.vm.init()
    get.mockClear()
    get.mockResolvedValueOnce({ id: '5', status: 'x', translations: { en: { title: 'H2' }, fr: { title: 'B2' } }, version: 5 })
    await (w.vm as any).onSubmit()
    expect(get.mock.calls[0][2]).not.toHaveProperty('locale')
    ;(w.vm as any).reloadLatest()
    expect((w.vm as any).model.translations.fr.title).toBe('B2')
  })

  it('onReverted fetches every locale', async () => {
    routeParams = { name: 'article', id: '5' }
    setupTwoLocales()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 1 })
    const w = mountView()
    await w.vm.init()
    get.mockClear()
    get.mockResolvedValueOnce({ id: '5', status: 'x', translations: { en: { title: 'R' }, fr: { title: 'RF' } }, version: 4 })
    await (w.vm as any).onReverted()
    expect(get.mock.calls[0][2]).not.toHaveProperty('locale')
    expect((w.vm as any).model.translations.fr.title).toBe('RF')
  })

  // ---- revert carries the loaded version ------------------------------------

  it('passes the loaded version to the history drawer', async () => {
    routeParams = { name: 'article', id: '5' }
    setupTwoLocales()
    vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 3 })
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    expect(w.findComponent({ name: 'RevisionHistoryDrawer' }).attributes('version')).toBe('3')
  })

  describe('revert 409', () => {
    async function mountWithRevertConflict(attachTo?: HTMLElement) {
      routeParams = { name: 'article', id: '5' }
      setupTwoLocales()
      const get = vi.spyOn(itemsApi, 'get')
        .mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 3 })
      const w = mountView(attachTo)
      await w.vm.init()
      await flushPromises()
      ;(w.vm as any).model.shared.status = 'my-edit'
      const getCalls = get.mock.calls.length
      await w.findComponent({ name: 'RevisionHistoryDrawer' }).vm.$emit('conflict')
      await flushPromises()
      return { w, get, getCalls }
    }

    it('leaves version and form untouched and shows only the dedicated notice', async () => {
      const { w, get, getCalls } = await mountWithRevertConflict()
      expect((w.vm as any).model.version).toBe(3)
      expect((w.vm as any).model.shared.status).toBe('my-edit')
      expect((w.vm as any).conflict).toBe(false)
      expect(get.mock.calls).toHaveLength(getCalls)
      expect(w.get('.revert-conflict-banner').text()).toContain('Revert failed')
      expect(w.find('.conflict-banner').exists()).toBe(false)
    })

    it('moves focus to the revert banner once the drawer has closed, not before', async () => {
      const { w } = await mountWithRevertConflict(document.body)
      expect(w.find('.revert-conflict-banner').exists()).toBe(true)
      expect(document.activeElement).not.toBe(w.get('.revert-conflict-banner').element)
      await w.findComponent({ name: 'RevisionHistoryDrawer' }).vm.$emit('conflictClosed')
      await flushPromises()
      expect(document.activeElement).toBe(w.get('.revert-conflict-banner').element)
      w.unmount()
    })

    it('a close announcement with no banner on the page leaves focus where it is', async () => {
      routeParams = { name: 'article', id: '5' }
      setupTwoLocales()
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 3 })
      const w = mountView(document.body)
      await w.vm.init()
      await flushPromises()
      const focused = document.activeElement
      await w.findComponent({ name: 'RevisionHistoryDrawer' }).vm.$emit('conflictClosed')
      await flushPromises()
      expect(w.find('.revert-conflict-banner').exists()).toBe(false)
      expect(document.activeElement).toBe(focused)
      w.unmount()
    })

    it('Reload loads the server copy and clears the notice', async () => {
      const { w, get } = await mountWithRevertConflict()
      get.mockResolvedValueOnce({ id: '5', status: 'server-copy', translations: twoLocales, version: 9 })
      await w.get('.revert-conflict-banner').findComponent({ name: 'Button' }).vm.$emit('click')
      await flushPromises()
      expect((w.vm as any).model.shared.status).toBe('server-copy')
      expect((w.vm as any).model.version).toBe(9)
      expect(w.find('.revert-conflict-banner').exists()).toBe(false)
    })

    it('a save 409 after a revert 409 shows only the save-conflict banner, and its reload clears everything', async () => {
      const { w, get } = await mountWithRevertConflict()
      vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
      get.mockResolvedValueOnce({ id: '5', status: 'x', translations: twoLocales, version: 8 })
      await (w.vm as any).onSubmit()
      await flushPromises()
      expect(w.find('.conflict-banner').exists()).toBe(true)
      expect(w.find('.revert-conflict-banner').exists()).toBe(false)
      ;(w.vm as any).reloadLatest()
      await flushPromises()
      expect(w.find('.conflict-banner').exists()).toBe(false)
      expect(w.find('.revert-conflict-banner').exists()).toBe(false)
    })

    it('saving afterwards still sends the stale version and hits the normal save-conflict flow', async () => {
      const { w, get } = await mountWithRevertConflict()
      const upd = vi.spyOn(itemsApi, 'update')
        .mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
      get.mockResolvedValueOnce({ id: '5', status: 'x', translations: twoLocales, version: 8 })
      await (w.vm as any).onSubmit()
      expect(upd).toHaveBeenCalledWith('article', '5', expect.objectContaining({ version: 3 }))
      expect((w.vm as any).conflict).toBe(true)
      expect((w.vm as any).model.version).toBe(8)
    })
  })

  it('a successful revert after a conflict clears the banner and the cached server copy', async () => {
    routeParams = { name: 'article', id: '5' }
    setupTwoLocales()
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValue({ id: '5', status: 'x', translations: twoLocales, version: 3 })
    const w = mountView()
    await w.vm.init()
    get.mockResolvedValueOnce({ id: '5', status: 'pre-revert-copy', translations: twoLocales, version: 8 })
    await (w.vm as any).recoverFromConflict()
    expect((w.vm as any).conflict).toBe(true)
    get.mockResolvedValueOnce({ id: '5', status: 'reverted', translations: twoLocales, version: 9 })
    await (w.vm as any).onReverted()
    expect((w.vm as any).conflict).toBe(false)
    ;(w.vm as any).reloadLatest()
    expect((w.vm as any).model.shared.status).toBe('reverted')
    expect((w.vm as any).model.version).toBe(9)
  })

  // ---- language list refresh after editing the Language collection -------

  const languageMeta = { name: 'language', label: 'Language', fields: [
    { name: 'code', label: 'Code', interface: 'text', required: true, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false },
  ], relations: [] }

  it('saving a language item reloads the language store', async () => {
    routeParams = { name: 'language' }; routeName = 'collection-create'
    const auth = useAuthStore()
    auth.user = { id: '1', isSuperAdmin: true, permissions: {} }
    const schema = useSchemaStore()
    schema.load = vi.fn().mockResolvedValue(undefined)
    schema.get = vi.fn().mockReturnValue(languageMeta) as never
    // Deliberately do NOT stub languageStore.load here: this test exercises the real load/reload
    // implementation so the refetch-on-save can be observed at the languagesApi boundary.
    vi.spyOn(languagesApi, 'getEnabled').mockResolvedValue([
      { code: 'en', name: 'English', isDefault: true },
    ])
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-lang' })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.code = 'fr'
    const callsBefore = vi.mocked(languagesApi.getEnabled).mock.calls.length
    await (w.vm as any).onSubmit()
    await flushPromises()
    expect(vi.mocked(languagesApi.getEnabled).mock.calls.length).toBeGreaterThan(callsBefore)
  })

  it('does not reload the language store when saving a non-language collection', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: '9' })
    const reloadSpy = vi.spyOn(useLanguageStore(), 'reload')
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    expect(reloadSpy).not.toHaveBeenCalled()
  })

  it('deleting a language item reloads the language store', async () => {
    routeParams = { name: 'language', id: '5' }
    const auth = useAuthStore()
    auth.user = { id: '1', isSuperAdmin: true, permissions: {} }
    const schema = useSchemaStore()
    schema.load = vi.fn().mockResolvedValue(undefined)
    schema.get = vi.fn().mockReturnValue(languageMeta) as never
    vi.spyOn(languagesApi, 'getEnabled').mockResolvedValue([
      { code: 'en', name: 'English', isDefault: true },
    ])
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', code: 'en', translations: {} })
    vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
    const w = mountView()
    await w.vm.init()
    const callsBefore = vi.mocked(languagesApi.getEnabled).mock.calls.length
    await (w.vm as any).onDelete()
    await flushPromises()
    expect(vi.mocked(languagesApi.getEnabled).mock.calls.length).toBeGreaterThan(callsBefore)
  })

  // ---- RBAC editors mounted on the generic form (Role -> matrix, User -> effective) ----

  const roleMeta = { name: 'role', label: 'Role', fields: [
    { name: 'name', label: 'Name', interface: 'text', required: true, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false },
  ], relations: [] }

  const userMeta = { name: 'user', label: 'User', fields: [
    { name: 'email', label: 'Email', interface: 'text', required: true, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false },
  ], relations: [
    { name: 'roles', label: 'Roles', kind: 'manyToMany', targetCollection: 'role', interface: 'tagSelect', foreignKey: null, displayTemplate: '{Name}', editable: true, selfReferencing: false },
  ] }

  it('mounts PermissionMatrix (edit AND create) for a role, read-only without write on role', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])

    routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false })
    const editing = mountView()
    await editing.vm.init()
    await flushPromises()
    expect(editing.findComponent(PermissionMatrix).exists()).toBe(true)

    // Create mode also mounts the matrix now (createMode buffer, no GET) so the user does
    // not have to save-then-reopen to grant permissions.
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const creating = mountView()
    await creating.vm.init()
    await flushPromises()
    const createdMatrix = creating.findComponent(PermissionMatrix)
    expect(createdMatrix.exists()).toBe(true)
    expect(createdMatrix.props('createMode')).toBe(true)

    routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
    const { schema: schemaNonAdmin } = setupStores({ superAdmin: false })
    ;(schemaNonAdmin.get as any).mockReturnValue(roleMeta)
    useAuthStore().user = {
      id: 'u2', isSuperAdmin: false, permissions: { role: { read: true, write: false, delete: false } },
    }
    const nonAdmin = mountView()
    await nonAdmin.vm.init()
    await flushPromises()
    const readOnlyMatrix = nonAdmin.findComponent(PermissionMatrix)
    expect(readOnlyMatrix.exists()).toBe(true)
    expect(readOnlyMatrix.props('readonly')).toBe(true)

    useAuthStore().user = {
      id: 'u2', isSuperAdmin: false, permissions: { role: { read: true, write: true, delete: false } },
    }
    const writer = mountView()
    await writer.vm.init()
    await flushPromises()
    expect(writer.findComponent(PermissionMatrix).props('readonly')).toBe(false)

    useAuthStore().user = { id: 'u2', isSuperAdmin: false, permissions: {} }
    const noGrant = mountView()
    await noGrant.vm.init()
    await flushPromises()
    expect(noGrant.findComponent(PermissionMatrix).exists()).toBe(false)
  })

  describe('permission matrix after the saved role state changes', () => {
    const grant = [{ collection: 'article', canRead: true, canWrite: false, canDelete: false }]

    function seedRole() {
      routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
      const { schema } = setupStores()
      ;(schema.get as any).mockReturnValue({
        ...roleMeta,
        fields: [...roleMeta.fields, { ...roleMeta.fields[0], name: 'isSuperAdmin', interface: 'boolean', required: false, sort: 2 }],
      })
      schema.collections = [{ name: 'article', label: 'Article', fields: [], relations: [] }] as never
      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue(grant)
    }
    const readBox = (w: ReturnType<typeof mountView>) => w.find('[aria-label="Article \u2014 Read"]')

    it('Reload latest after a conflict shows the server grants once the role is no longer a super-admin role', async () => {
      seedRole()
      const get = vi.spyOn(itemsApi, 'get')
        .mockResolvedValueOnce({ id: 'r1', name: 'ops', isSuperAdmin: true, version: 1 })
        .mockResolvedValue({ id: 'r1', name: 'ops', isSuperAdmin: false, version: 2 })
      vi.spyOn(itemsApi, 'update').mockRejectedValue(new ApiError(409, 'conflict', 'VERSION_CONFLICT'))
      const w = mountView()
      await flushPromises()
      expect(rbacApi.getRolePermissions).not.toHaveBeenCalled()
      expect(w.text()).toContain('full access')
      await (w.vm as any).onSubmit()
      await flushPromises()
      expect(get).toHaveBeenCalledTimes(2)
      ;(w.vm as any).reloadLatest()
      await flushPromises()
      expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(1)
      expect(rbacApi.getRolePermissions).toHaveBeenCalledWith('r1')
      expect(readBox(w).attributes('data-state')).toBe('checked')
      expect(w.findComponent(PermissionMatrix).vm.dirty).toBe(false)
    })

    it('reloading after a revert shows the server grants once the role is no longer a super-admin role', async () => {
      seedRole()
      vi.spyOn(itemsApi, 'get')
        .mockResolvedValueOnce({ id: 'r1', name: 'ops', isSuperAdmin: true, version: 1 })
        .mockResolvedValue({ id: 'r1', name: 'ops', isSuperAdmin: false, version: 2 })
      const w = mountView()
      await flushPromises()
      expect(rbacApi.getRolePermissions).not.toHaveBeenCalled()
      await (w.vm as any).onReverted()
      await flushPromises()
      expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(1)
      expect(readBox(w).attributes('data-state')).toBe('checked')
    })

    it('deleting a role with an unsaved permission matrix leaves nothing to confirm on leave', async () => {
      seedRole()
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'ops', isSuperAdmin: false, version: 1 })
      vi.spyOn(itemsApi, 'remove').mockResolvedValue(undefined)
      const w = mountView()
      await flushPromises()
      await readBox(w).trigger('click')
      expect(w.findComponent(PermissionMatrix).vm.dirty).toBe(true)
      await (w.vm as any).onDelete()
      await flushPromises()
      confirmRequire.mockClear()
      expect(await (w.vm as any).guardLeave()).toBe(true)
      expect(confirmRequire).not.toHaveBeenCalled()
    })

    it('a revert that makes the role a super-admin role drops the grants it held', async () => {
      seedRole()
      vi.spyOn(itemsApi, 'get')
        .mockResolvedValueOnce({ id: 'r1', name: 'ops', isSuperAdmin: false, version: 1 })
        .mockResolvedValue({ id: 'r1', name: 'ops', isSuperAdmin: true, version: 2 })
      const w = mountView()
      await flushPromises()
      expect(readBox(w).attributes('data-state')).toBe('checked')
      await (w.vm as any).onReverted()
      await flushPromises()
      expect(w.text()).toContain('full access')
      expect(w.findComponent(PermissionMatrix).vm.dirty).toBe(false)
    })
  })

  it('mounts EffectivePermissionsPanel when editing a user as super-admin, passing the current role selection', async () => {
    vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValue({ isSuperAdmin: false, permissions: {} })

    routeParams = { name: 'user', id: 'u9' }; routeName = 'collection-item'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(userMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({
      id: 'u9', email: 'x@struo.test', translations: {},
      roles: [{ id: 'r1' }, { id: 'r2' }],
    })
    vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'u9' })

    const w = mountView()
    await w.vm.init()
    await flushPromises()
    const panel = w.findComponent(EffectivePermissionsPanel)
    expect(panel.exists()).toBe(true)
    expect(panel.props('roleIds')).toEqual(['r1', 'r2'])
    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledWith('u9', ['r1', 'r2'])
  })

  // ---- admin password-reset action on the User form (super-admin, existing user row only) ----

  it('offers a reset-password action on an existing user row for a super admin', async () => {
    vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValue({ isSuperAdmin: false, permissions: {} })

    routeParams = { name: 'user', id: 'u9' }; routeName = 'collection-item'
    const { schema } = setupStores() // superAdmin: true by default
    ;(schema.get as any).mockReturnValue(userMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'u9', email: 'x@struo.test', translations: {} })
    const w = mountView()
    await w.vm.init()
    await flushPromises()

    const resetBtn = w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Reset password')
    expect(resetBtn).toBeDefined()
    expect(resetBtn!.attributes('type')).toBe('button') // must never fall through to an implicit submit

    const dialog = w.findComponent(ChangePasswordDialog)
    expect(dialog.exists()).toBe(true)
    expect(dialog.props('targetUserId')).toBe('u9')

    const tokenPanel = w.findComponent(AccessTokenPanel)
    expect(tokenPanel.exists()).toBe(true)
    expect(tokenPanel.props('userId')).toBe('u9')
  })

  it('reloads the access-token panel after the password dialog reports a change', async () => {
    vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValue({ isSuperAdmin: false, permissions: {} })
    vi.mocked(usersApi.getAccessTokenInfo).mockClear()

    routeParams = { name: 'user', id: 'u9' }; routeName = 'collection-item'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(userMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'u9', email: 'x@struo.test', translations: {} })
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    expect(usersApi.getAccessTokenInfo).toHaveBeenCalledTimes(1)

    w.findComponent(ChangePasswordDialog).vm.$emit('changed')
    await flushPromises()

    expect(usersApi.getAccessTokenInfo).toHaveBeenCalledTimes(2)
  })

  async function mountUserEdit(
    permissions: Record<string, { read: boolean; write: boolean; delete: boolean }> | null,
    targetIsSuperAdmin = false,
  ) {
    vi.mocked(rbacApi.getEffectivePermissions).mockResolvedValue({ isSuperAdmin: targetIsSuperAdmin, permissions: {} })
    routeParams = { name: 'user', id: 'u9' }; routeName = 'collection-item'
    const { schema } = setupStores({ superAdmin: permissions === null })
    ;(schema.get as any).mockReturnValue(userMeta)
    if (permissions) useAuthStore().user = { id: 'u2', isSuperAdmin: false, permissions }
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'u9', email: 'x@struo.test', translations: {} })
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    return w
  }

  const buttonByText = (w: ReturnType<typeof mountView>, text: string) =>
    w.findAllComponents({ name: 'Button' }).find((b) => b.text() === text)
  const isDisabled = (b: { attributes: (k: string) => string | undefined } | undefined) =>
    !['undefined', 'false'].includes(String(b!.attributes('disabled')))

  it('offers the reset-password action and a manageable token panel to a caller with write on user', async () => {
    const w = await mountUserEdit({ user: { read: true, write: true, delete: false } })

    expect(w.get('.page-head h1').text()).toBe('Edit User')
    expect(isDisabled(buttonByText(w, 'Reset password'))).toBe(false)
    expect(w.findComponent(ChangePasswordDialog).exists()).toBe(true)
    expect(w.findComponent(AccessTokenPanel).props('manageable')).toBe(true)
    expect(isDisabled(buttonByText(w, 'Save'))).toBe(false)
  })

  it('puts the reset-password button in its own Password section, beside the token section, at its natural width', async () => {
    const w = await mountUserEdit({ user: { read: true, write: true, delete: false } })

    const panel = w.findComponent(PasswordPanel)
    expect(panel.exists()).toBe(true)
    expect(panel.get('h2').text()).toBe('Password')
    const button = panel.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Reset password')
    expect(button).toBeDefined()
    expect(button!.classes()).not.toContain('w-full')
    expect(button!.element.parentElement!.classList.contains('inline-flex')).toBe(true)

    // The two credential sections sit side by side under the form, in one wrapper that spaces every panel.
    const sections = Array.from(w.get('.border-t').element.children)
    const names = sections.map((e) => e.className)
    expect(names.findIndex((n) => n.includes('password-panel')) + 1).toBe(names.findIndex((n) => n.includes('access-token')))
  })

  it('keeps the reason note above the form, not between the panels', async () => {
    const w = await mountUserEdit({ user: { read: true, write: true, delete: true } }, true)

    const note = w.get('[role="note"]')
    const form = w.findComponent({ name: 'ItemForm' })
    expect(note.element.compareDocumentPosition(form.element) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(w.get('.border-t').element.contains(note.element)).toBe(false)
  })

  it('shows a read-only caller the token state and the effective permissions but no reset action', async () => {
    const w = await mountUserEdit({ user: { read: true, write: false, delete: false } })

    expect(w.get('.page-head h1').text()).toBe('Edit User')
    expect(buttonByText(w, 'Reset password')).toBeUndefined()
    expect(w.findComponent(ChangePasswordDialog).exists()).toBe(false)
    const token = w.findComponent(AccessTokenPanel)
    expect(token.exists()).toBe(true)
    expect(token.props('manageable')).toBe(false)
    expect(w.findComponent(EffectivePermissionsPanel).exists()).toBe(true)
  })

  it('points no token button at a lock note when the page has none', async () => {
    const w = await mountUserEdit({ user: { read: true, write: false, delete: false } })
    expect(w.find('[role="note"]').exists()).toBe(false)
    const buttons = w.findComponent(AccessTokenPanel).findAllComponents({ name: 'Button' })
    expect(buttons.length).toBeGreaterThan(0)
    for (const b of buttons) expect(b.attributes('aria-describedby')).toBeUndefined()
  })

  // The server drops a relation the caller cannot read from the item, so a caller without read on
  // `role` gets no `roles` back. An empty selection sent as `?roles=` would preview the public floor
  // and report "no permissions" for a user who has roles; the panel reads the saved roles instead.
  it('previews the saved roles, not an empty selection, when the caller cannot read roles', async () => {
    const w = await mountUserEdit({ user: { read: true, write: true, delete: false } })
    expect(w.findComponent(EffectivePermissionsPanel).props('roleIds')).toBeUndefined()
    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledWith('u9')
  })

  it('previews the live role selection when the caller can read roles', async () => {
    const w = await mountUserEdit({
      user: { read: true, write: true, delete: false },
      role: { read: true, write: false, delete: false },
    })
    expect(w.findComponent(EffectivePermissionsPanel).props('roleIds')).toEqual([])
    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledWith('u9', [])
  })

  // `?roles=` is a hypothetical preview and needs write on `user`; a caller who can read roles but
  // cannot write users cannot edit the selection either, so the panel shows the stored roles.
  it('shows the stored roles when the caller can read roles but cannot write users', async () => {
    const w = await mountUserEdit({
      user: { read: true, write: false, delete: false },
      role: { read: true, write: false, delete: false },
    })
    expect(w.findComponent(EffectivePermissionsPanel).props('roleIds')).toBeUndefined()
    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledWith('u9')
  })

  it('locks the form, the actions and the token panel of a super-admin account for another caller', async () => {
    const w = await mountUserEdit({ user: { read: true, write: true, delete: true } }, true)

    expect(rbacApi.getEffectivePermissions).toHaveBeenCalledWith('u9')
    expect(w.text()).toContain('Super-admin account: only a super-admin can change it.')
    expect(w.findComponent({ name: 'ItemForm' }).props('disabled')).toBe(true)
    for (const label of ['Save', 'Delete', 'Reset password']) {
      const button = buttonByText(w, label)
      expect(isDisabled(button), label).toBe(true)
      expect(button!.attributes('title'), label).toContain('super-admin')
    }
    const token = w.findComponent(AccessTokenPanel)
    expect(token.props('manageable')).toBe(false)
    expect(token.props('disabledHint')).toContain('super-admin')
  })

  it('does not lock a super-admin account for a super-admin, and asks nothing extra of the API', async () => {
    const w = await mountUserEdit(null, true)

    expect(rbacApi.getEffectivePermissions).not.toHaveBeenCalledWith('u9')
    expect(w.findComponent({ name: 'ItemForm' }).props('disabled')).toBe(false)
    expect(isDisabled(buttonByText(w, 'Save'))).toBe(false)
    expect(isDisabled(buttonByText(w, 'Reset password'))).toBe(false)
    expect(w.findComponent(AccessTokenPanel).props('manageable')).toBe(true)
  })

  it('disables the super-admin role choices in the Roles field for a caller who is not a super-admin', async () => {
    const other = await mountUserEdit({ user: { read: true, write: true, delete: false } })
    const hint = other.findComponent({ name: 'ItemForm' }).props('relationOptionHint') as
      (relation: string, raw: Record<string, unknown>) => string | null
    expect(hint('roles', { isSuperAdmin: true })).toBe('Only a super-admin can assign a super-admin role.')
    expect(hint('roles', { isSuperAdmin: false })).toBeNull()
    expect(hint('other', { isSuperAdmin: true })).toBeNull()

    const superAdmin = await mountUserEdit(null)
    const open = superAdmin.findComponent({ name: 'ItemForm' }).props('relationOptionHint') as typeof hint
    expect(open('roles', { isSuperAdmin: true })).toBeNull()
  })

  async function mountRoleEditAs(
    permissions: Record<string, { read: boolean; write: boolean; delete: boolean }> | null, isSuperAdminRole: boolean,
    roleName = 'root',
  ) {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
    const { schema } = setupStores({ superAdmin: permissions === null })
    ;(schema.get as any).mockReturnValue({
      ...roleMeta,
      fields: [...roleMeta.fields, { ...roleMeta.fields[0], name: 'isSuperAdmin', label: 'Super admin', interface: 'checkbox', required: false }],
    })
    if (permissions) useAuthStore().user = { id: 'u2', isSuperAdmin: false, permissions }
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: roleName, isSuperAdmin: isSuperAdminRole })
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    return w
  }

  it('locks a super-admin role for a caller who is not a super-admin and never lets it be deleted', async () => {
    const grants = { role: { read: true, write: true, delete: true } }
    const other = await mountRoleEditAs(grants, true)
    expect(other.text()).toContain('Super-admin role: only a super-admin can change it.')
    expect(isDisabled(buttonByText(other, 'Save'))).toBe(true)
    expect(isDisabled(buttonByText(other, 'Delete'))).toBe(true)
    expect(other.findComponent({ name: 'ItemForm' }).props('disabled')).toBe(true)

    const superAdmin = await mountRoleEditAs(null, true)
    expect(isDisabled(buttonByText(superAdmin, 'Save'))).toBe(false)
    const del = buttonByText(superAdmin, 'Delete')
    expect(isDisabled(del)).toBe(true)
    expect(del!.attributes('title')).toBe('A super-admin role cannot be deleted.')

    const ordinary = await mountRoleEditAs(grants, false)
    expect(isDisabled(buttonByText(ordinary, 'Save'))).toBe(false)
    expect(isDisabled(buttonByText(ordinary, 'Delete'))).toBe(false)
  })

  it('locks the public role for a caller who is not a super-admin and never lets it be deleted', async () => {
    const grants = { role: { read: true, write: true, delete: true } }
    const other = await mountRoleEditAs(grants, false, 'public')
    expect(other.text()).toContain('Public role: only a super-admin can change it.')
    expect(isDisabled(buttonByText(other, 'Save'))).toBe(true)
    expect(other.findComponent({ name: 'ItemForm' }).props('disabled')).toBe(true)
    expect(other.findComponent(PermissionMatrix).props('readonly')).toBe(true)
    const otherDelete = buttonByText(other, 'Delete')
    expect(isDisabled(otherDelete)).toBe(true)
    expect(otherDelete!.attributes('title')).toBe('The public role cannot be deleted.')

    const superAdmin = await mountRoleEditAs(null, false, 'public')
    expect(isDisabled(buttonByText(superAdmin, 'Save'))).toBe(false)
    expect(superAdmin.findComponent(PermissionMatrix).props('readonly')).toBe(false)
    const del = buttonByText(superAdmin, 'Delete')
    expect(isDisabled(del)).toBe(true)
    expect(del!.attributes('title')).toBe('The public role cannot be deleted.')
  })

  describe('visible reasons for disabled actions', () => {
    const grants = { role: { read: true, write: true, delete: true } }
    const noteWith = (w: ReturnType<typeof mountView>, text: string) =>
      w.findAll('[role="note"]').filter((n) => n.text() === text)

    it('shows the delete reason as its own note and points the Delete button at it', async () => {
      const w = await mountRoleEditAs(null, true)
      const notes = noteWith(w, 'A super-admin role cannot be deleted.')
      expect(notes).toHaveLength(1)
      expect(buttonByText(w, 'Delete')!.attributes('aria-describedby')).toBe(notes[0].attributes('id'))
      expect(buttonByText(w, 'Save')!.attributes('aria-describedby')).toBeUndefined()
    })

    it('shows the lock reason as a single note and points both disabled buttons at it when the hints are the same sentence', async () => {
      const w = await mountUserEdit({ user: { read: true, write: true, delete: true } }, true)
      const notes = noteWith(w, 'Super-admin account: only a super-admin can change it.')
      expect(notes).toHaveLength(1)
      const id = notes[0].attributes('id')
      expect(id).toBeTruthy()
      expect(buttonByText(w, 'Delete')!.attributes('aria-describedby')).toBe(id)
      expect(buttonByText(w, 'Save')!.attributes('aria-describedby')).toBe(id)
    })

    it('keeps the lock note for Save and the delete note for Delete when they differ', async () => {
      const w = await mountRoleEditAs(grants, true)
      const lock = noteWith(w, 'Super-admin role: only a super-admin can change it.')
      const del = noteWith(w, 'A super-admin role cannot be deleted.')
      expect(lock).toHaveLength(1)
      expect(del).toHaveLength(1)
      expect(buttonByText(w, 'Save')!.attributes('aria-describedby')).toBe(lock[0].attributes('id'))
      expect(buttonByText(w, 'Delete')!.attributes('aria-describedby')).toBe(del[0].attributes('id'))
      expect(lock[0].attributes('id')).not.toBe(del[0].attributes('id'))
    })

    it('adds no description to buttons that are enabled', async () => {
      const w = await mountRoleEditAs(grants, false)
      expect(w.findAll('[role="note"]')).toHaveLength(0)
      expect(buttonByText(w, 'Delete')!.attributes('aria-describedby')).toBeUndefined()
      expect(buttonByText(w, 'Save')!.attributes('aria-describedby')).toBeUndefined()
    })
  })

  it('hides the reset-password action on a non-user collection', async () => {
    routeParams = { name: 'article', id: '5' }; routeName = 'collection-item'
    setupStores() // superAdmin: true, but this is the `article` collection, not `user`
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'x', translations: {} })
    const w = mountView()
    await w.vm.init()
    await flushPromises()

    // Positive anchor: proves the article form actually rendered, so the absence below is the guard
    // excluding non-user collections, not the view stuck in a loading/error state.
    expect(w.get('.page-head h1').text()).toBe('Edit Article')
    expect(w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Reset password')).toBeUndefined()
    expect(w.findComponent(ChangePasswordDialog).exists()).toBe(false)
    expect(w.findComponent(AccessTokenPanel).exists()).toBe(false)
  })

  // ---- unified leave guard + form Save flushes a dirty permission matrix ----

  it('leave guard fires once and covers a dirty matrix (unified guard)', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])

    routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false })
    const w = mountView()
    await w.vm.init()
    await flushPromises()

    // The generic form itself stays clean; only the matrix is dirtied via its own exposed toggle.
    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'write', true)
    expect(matrixVm.dirty).toBe(true)

    confirmRequire.mockResolvedValueOnce(true)
    const p = (w.vm as any).guardLeave()
    expect(confirmRequire).toHaveBeenCalledTimes(1) // ONE dialog, not two
    await expect(p).resolves.toBe(true)
  })

  it('form Save flushes a dirty matrix and blocks navigation when matrix save fails', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])

    routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false })
    vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1' })
    const w = mountView()
    await w.vm.init()
    await flushPromises()

    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'write', true)

    vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(new Error('boom'))
    await (w.vm as any).onSubmit()
    expect(rbacApi.putRolePermissions).toHaveBeenCalled()
    expect(push).not.toHaveBeenCalled() // matrix save failed -> stay on the page
    expect(matrixVm.dirty).toBe(true) // matrix still dirty; its own toast already fired

    vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: [
      { collection: 'article', canRead: false, canWrite: true, canDelete: false },
    ], version: 9 })
    await (w.vm as any).onSubmit()
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'role' } })
  })

  // ---- failed edit-mode matrix flush must not discard the update result --
  // Before the fix, a failing matrix.save() caused onSubmit to `return` BEFORE captureBaseline()
  // and before refreshing model.version from the update response — leaving the FORM's own saved
  // edits marked dirty (bogus unsaved-changes prompt) and a retry echoing the stale version (bogus
  // 409 VERSION_CONFLICT against the user's own prior save).
  it('failed edit-mode matrix flush leaves the form clean and retry does not send a stale version', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])

    routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 1 })
    const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 8 })
    const w = mountView()
    await w.vm.init()
    await flushPromises()

    // Dirty BOTH the generic form and the matrix.
    ;(w.vm as any).model.shared.name = 'Editor Renamed'
    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'write', true)

    vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(new Error('boom'))
    await (w.vm as any).onSubmit()

    // onSubmit returned without navigating — the matrix flush failed.
    expect(push).not.toHaveBeenCalled()
    expect(matrixVm.dirty).toBe(true) // matrix still dirty; its own toast already fired

    // The update DID succeed and must not be discarded: the version token is refreshed...
    expect((w.vm as any).model.version).toBe(8)
    // ...and the FORM itself is re-baselined (clean) even though the matrix is still dirty. Prove
    // this in isolation from the matrix's own dirty flag by clearing it directly, then checking the
    // unified leave guard: if the form baseline had NOT been refreshed, it would still prompt here.
    matrixVm.markFlushed()
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()

    // A retry (matrix flush now succeeding) must echo the REFRESHED version, not the stale
    // pre-save one — otherwise the user's own prior save would bounce off a bogus 409.
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: [
      { collection: 'article', canRead: false, canWrite: true, canDelete: false },
    ], version: 9 })
    await (w.vm as any).onSubmit()
    expect(upd).toHaveBeenLastCalledWith('role', 'r1', expect.objectContaining({ version: 8 }))
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'role' } })
  })

  // ---- create-mode matrix, buffered and saved with the form -------

  it('mounts the permission matrix in role create mode as super-admin', async () => {
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    const w = mountView()
    await w.vm.init()
    await flushPromises()
    const matrixComp = w.findComponent(PermissionMatrix)
    expect(matrixComp.exists()).toBe(true)
    expect(matrixComp.props('createMode')).toBe(true)
    expect(rbacApi.getRolePermissions).not.toHaveBeenCalled() // create mode: no GET
  })

  it('create submit with staged grants PUTs them against the id returned by create', async () => {
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-role-1' })
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [], version: 9 })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.name = 'Editor'

    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'read', true)

    await (w.vm as any).onSubmit()
    expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('new-role-1', [
      { collection: 'article', canRead: true, canWrite: false, canDelete: false },
    ], undefined)
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'role' } })
  })

  it('create submit with an empty matrix buffer never calls putRolePermissions', async () => {
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-role-2' })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.name = 'Editor'

    await (w.vm as any).onSubmit()
    expect(rbacApi.putRolePermissions).not.toHaveBeenCalled()
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'role' } })
  })

  it('create submit: grants PUT rejection warns and routes to the new role edit page instead of the list, with no unhandled rejection', async () => {
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-role-3' })
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(new Error('boom'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.name = 'Editor'

    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'read', true)

    await (w.vm as any).onSubmit() // must not throw / leave an unhandled rejection
    expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('new-role-3', [
      { collection: 'article', canRead: true, canWrite: false, canDelete: false },
    ], undefined)
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({
      severity: 'warn',
      summary: "The role was created, but saving its permissions failed — retry from the role's edit page.",
      life: 6000,
    }))
    expect(push).toHaveBeenCalledWith({ name: 'collection-item', params: { name: 'role', id: 'new-role-3' } })
    expect(push).not.toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'role' } })
  })

  // ---- Matrix baseline must be re-synced after the create-path flush, or the
  // unified leave guard fires a bogus "Unsaved changes" prompt right after a successful/failed
  // create-and-flush, which can trap the user on the create form (risking a duplicate role). ----

  it('after a successful create-path grants flush, the leave guard resolves true without confirming', async () => {
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-role-4' })
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [], version: 9 })
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.name = 'Editor'

    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'read', true)
    expect(matrixVm.dirty).toBe(true)

    await (w.vm as any).onSubmit()
    expect(push).toHaveBeenCalledWith({ name: 'collection-list', params: { name: 'role' } })
    expect(matrixVm.dirty).toBe(false) // re-baselined by markFlushed()

    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  it('after a failed create-path grants flush, the leave guard does not block the edit-route push', async () => {
    routeParams = { name: 'role' }; routeName = 'collection-create'
    const { schema } = setupStores()
    ;(schema.get as any).mockReturnValue(roleMeta)
    vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-role-5' })
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(new Error('boom'))
    const w = mountView()
    await w.vm.init()
    ;(w.vm as any).model.shared.name = 'Editor'

    const matrixVm: any = w.findComponent(PermissionMatrix).vm
    matrixVm.toggle('article', 'read', true)

    await (w.vm as any).onSubmit()
    expect(push).toHaveBeenCalledWith({ name: 'collection-item', params: { name: 'role', id: 'new-role-5' } })
    expect(matrixVm.dirty).toBe(false) // re-baselined by markFlushed() despite the PUT failure

    // The guard must resolve true quietly — it must not block the very navigation the failure
    // path just performed.
    await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
    expect(confirmRequire).not.toHaveBeenCalled()
  })

  describe('role version shared by the form and the matrix', () => {
    const readGrant = [{ collection: 'article', canRead: true, canWrite: false, canDelete: false }]

    beforeEach(() => {
      vi.mocked(rbacApi.getRolePermissions).mockReset()
      vi.mocked(rbacApi.putRolePermissions).mockReset()
      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    })

    function seedRoleEdit() {
      routeParams = { name: 'role', id: 'r1' }; routeName = 'collection-item'
      const { schema } = setupStores()
      ;(schema.get as any).mockReturnValue(roleMeta)
      schema.collections = [{ name: 'article', label: 'Article', fields: [], relations: [] }] as never
    }

    async function mountRole(version = 3, attachTo?: HTMLElement) {
      seedRoleEdit()
      const get = vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version })
      const w = mountView(attachTo)
      await w.vm.init()
      await flushPromises()
      const matrixVm: any = w.findComponent(PermissionMatrix).vm
      return { w, get, matrixVm }
    }

    const conflictError = () => new ApiError(409, 'changed', 'VERSION_CONFLICT')
    const failureToasts = () => toastAdd.mock.calls.filter(([t]) => t.severity === 'error')

    it('the matrix save sends the form version and hands the new version back without dirtying the form', async () => {
      const { w, matrixVm } = await mountRole(3)
      vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: readGrant, version: 4 })
      matrixVm.toggle('article', 'read', true)
      expect(await matrixVm.save()).toBe(true)
      expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('r1', readGrant, 3)
      expect((w.vm as any).model.version).toBe(4)
      await expect(Promise.resolve(leaveGuard!())).resolves.toBe(true)
      expect(confirmRequire).not.toHaveBeenCalled()
    })

    it('a form save hands its new version to the matrix flush, and the flush hands its own back', async () => {
      const { w, matrixVm } = await mountRole(3)
      vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 8 })
      vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: readGrant, version: 9 })
      matrixVm.toggle('article', 'read', true)
      await (w.vm as any).onSubmit()
      expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('r1', readGrant, 8)
      expect((w.vm as any).model.version).toBe(9)
    })

    it('role create flushes the staged grants with the version of the created role', async () => {
      routeParams = { name: 'role' }; routeName = 'collection-create'
      const { schema } = setupStores()
      ;(schema.get as any).mockReturnValue(roleMeta)
      vi.spyOn(itemsApi, 'create').mockResolvedValue({ id: 'new-role-9', version: 1 })
      vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: readGrant, version: 2 })
      const w = mountView()
      await w.vm.init()
      ;(w.vm as any).model.shared.name = 'Editor'
      ;(w.findComponent(PermissionMatrix).vm as any).toggle('article', 'read', true)
      await (w.vm as any).onSubmit()
      expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('new-role-9', readGrant, 1)
    })

    const matrixBanner = (w: ReturnType<typeof mountView>) => w.find('.matrix-conflict-banner')

    it('a conflict on the matrix own Save of an unedited form shows the permission banner, not the item banner, and no failure toast', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(conflictError())
      matrixVm.toggle('article', 'read', true)
      expect(await matrixVm.save()).toBe(false)
      await flushPromises()
      expect((w.vm as any).conflict).toBe(false)
      expect(w.text()).not.toContain('This item was changed by someone else.')
      expect(matrixBanner(w).text()).toContain("This role's permissions were changed by someone else.")
      expect(matrixBanner(w).attributes('role')).toBe('alert')
      expect((w.vm as any).model.version).toBe(5)
      expect(failureToasts()).toHaveLength(0)
      expect(matrixVm.dirty).toBe(true)
    })

    it('a conflict on the matrix flush of a form save shows the banner, no failure toast, and stays on the page', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 5 })
      vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 4 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(conflictError())
      matrixVm.toggle('article', 'read', true)
      await (w.vm as any).onSubmit()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(false)
      expect(matrixBanner(w).exists()).toBe(true)
      expect(failureToasts()).toHaveLength(0)
      expect(push).not.toHaveBeenCalled()
      expect((w.vm as any).model.version).toBe(5)
    })

    it('Reload latest on a dirty form reloads the role fields and the grants, and leaves the matrix clean', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'renamed on server', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(conflictError())
      ;(w.vm as any).model.shared.name = 'my edit'
      matrixVm.toggle('article', 'write', true)
      await matrixVm.save()
      await flushPromises()
      expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(1)
      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue(readGrant)
      ;(w.vm as any).reloadLatest()
      await flushPromises()
      expect((w.vm as any).model.shared.name).toBe('renamed on server')
      expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(2)
      expect(w.find('[aria-label="Article — Read"]').attributes('data-state')).toBe('checked')
      expect(w.find('[aria-label="Article — Write"]').attributes('data-state')).toBe('unchecked')
      expect(matrixVm.dirty).toBe(false)
      expect((w.vm as any).conflict).toBe(false)
    })

    it('saving again after the banner sends the latest version with the grants on screen', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()

      vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 6 })
      expect(await matrixVm.save()).toBe(true)
      expect(rbacApi.putRolePermissions).toHaveBeenLastCalledWith('r1', readGrant, 5)
      expect((w.vm as any).model.version).toBe(6)
    })

    it('a form Save while the matrix save is in flight waits for it and sends the version it handed back', async () => {
      const { w, matrixVm } = await mountRole(3)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 5 })
      let release!: () => void
      vi.mocked(rbacApi.putRolePermissions).mockImplementation(
        () => new Promise((r) => { release = () => r({ entries: readGrant, version: 4 }) }))
      matrixVm.toggle('article', 'read', true)
      const matrixSave = matrixVm.save()
      await flushPromises()
      const formSave = (w.vm as any).onSubmit()
      await flushPromises()
      expect(update).not.toHaveBeenCalled()
      release()
      await matrixSave
      await formSave
      await flushPromises()
      expect(update).toHaveBeenCalledTimes(1)
      expect(update).toHaveBeenCalledWith('role', 'r1', expect.objectContaining({ version: 4 }))
      expect(rbacApi.putRolePermissions).toHaveBeenCalledTimes(1)
      expect((w.vm as any).conflict).toBe(false)
      expect(failureToasts()).toHaveLength(0)
      expect((w.vm as any).model.version).toBe(5)
    })

    it('a form Save does not send the item update when the matrix save it waited for failed', async () => {
      const { w, matrixVm } = await mountRole(3)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 5 })
      let fail!: () => void
      vi.mocked(rbacApi.putRolePermissions).mockImplementation(
        () => new Promise((_, reject) => { fail = () => reject(new Error('boom')) }))
      matrixVm.toggle('article', 'read', true)
      const matrixSave = matrixVm.save()
      await flushPromises()
      const formSave = (w.vm as any).onSubmit()
      await flushPromises()
      fail()
      await matrixSave
      await formSave
      expect(update).not.toHaveBeenCalled()
      expect(push).not.toHaveBeenCalled()
    })

    const formSaveButton = (w: ReturnType<typeof mountView>) =>
      w.findAllComponents({ name: 'Button' }).find((b) => b.text() === 'Save' || b.text() === 'Saving…')!

    it('the form Save is disabled while the matrix saves, and the matrix is busy while the form saves', async () => {
      const { w, matrixVm } = await mountRole(3)
      vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 5 })
      let release!: () => void
      vi.mocked(rbacApi.putRolePermissions).mockImplementation(
        () => new Promise((r) => { release = () => r({ entries: readGrant, version: 4 }) }))
      expect(formSaveButton(w).attributes('disabled')).toBe('false')
      matrixVm.toggle('article', 'read', true)
      const matrixSave = matrixVm.save()
      await flushPromises()
      expect(formSaveButton(w).attributes('disabled')).toBe('true')
      expect(w.findComponent(PermissionMatrix).props('busy')).toBe(false)
      release()
      await matrixSave
      await flushPromises()
      expect(formSaveButton(w).attributes('disabled')).toBe('false')

      let releaseForm!: () => void
      vi.spyOn(itemsApi, 'update').mockImplementation(() => new Promise((r) => { releaseForm = () => r({ id: 'r1', version: 6 }) }))
      const formSave = (w.vm as any).onSubmit()
      await flushPromises()
      expect(w.findComponent(PermissionMatrix).props('busy')).toBe(true)
      releaseForm()
      await formSave
    })

    it('a matrix save while a matrix conflict is open on a dirty form keeps the banner, and Reload latest then shows the other administrator fields and grants', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
      ;(w.vm as any).model.shared.name = 'my edit'
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(true)

      vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 6 })
      expect(await matrixVm.save()).toBe(true)
      await flushPromises()
      expect((w.vm as any).conflict).toBe(true)
      expect(w.text()).toContain('This item was changed by someone else.')
      expect((w.vm as any).model.version).toBe(6)

      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue(readGrant)
      ;(w.vm as any).reloadLatest()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(false)
      expect((w.vm as any).model.shared.name).toBe('renamed by B')
      expect((w.vm as any).model.version).toBe(6)
      expect(w.find('[aria-label="Article — Read"]').attributes('data-state')).toBe('checked')
      expect(matrixVm.dirty).toBe(false)

      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 7 })
      await (w.vm as any).onSubmit()
      expect(update).toHaveBeenCalledWith('role', 'r1', expect.objectContaining({ version: 6 }))
      expect((w.vm as any).conflict).toBe(false)
    })

    it('a matrix-only save while a form conflict is open keeps the banner, and a form save after Reload latest sends the matrix save version', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
      const update = vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictError())
      await (w.vm as any).onSubmit()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(true)

      vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 6 })
      matrixVm.toggle('article', 'read', true)
      expect(await matrixVm.save()).toBe(true)
      await flushPromises()
      expect((w.vm as any).conflict).toBe(true)
      expect(rbacApi.putRolePermissions).toHaveBeenLastCalledWith('r1', readGrant, 5)

      ;(w.vm as any).reloadLatest()
      await flushPromises()
      expect((w.vm as any).model.shared.name).toBe('renamed by B')
      expect((w.vm as any).model.version).toBe(6)

      update.mockResolvedValueOnce({ id: 'r1', version: 7 })
      await (w.vm as any).onSubmit()
      expect(update).toHaveBeenLastCalledWith('role', 'r1', expect.objectContaining({ version: 6 }))
      expect((w.vm as any).conflict).toBe(false)
    })

    it('a form save while a conflict is open is the warned overwrite and clears it', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
      ;(w.vm as any).model.shared.name = 'my edit'
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(true)

      vi.spyOn(itemsApi, 'update').mockResolvedValueOnce({ id: 'r1', version: 6 })
      vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 7 })
      await (w.vm as any).onSubmit()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(false)
      ;(w.vm as any).reloadLatest()
      expect((w.vm as any).model.version).toBe(7)
    })

    it('with no conflict open a matrix save hands the version to the form and shows no banner', async () => {
      const { w, matrixVm } = await mountRole(3)
      vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 4 })
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(false)
      expect(w.text()).not.toContain('This item was changed by someone else.')
      expect((w.vm as any).model.version).toBe(4)
    })

    it('a form Save that waited on a matrix save which got a 409 sends no item update and shows the permission banner', async () => {
      const { w, get, matrixVm } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 5 })
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 6 })
      let reject!: () => void
      vi.mocked(rbacApi.putRolePermissions).mockImplementation(
        () => new Promise((_, rej) => { reject = () => rej(conflictError()) }))
      matrixVm.toggle('article', 'read', true)
      const matrixSave = matrixVm.save()
      await flushPromises()
      const formSave = (w.vm as any).onSubmit()
      await flushPromises()
      reject()
      await matrixSave
      await formSave
      await flushPromises()
      expect(update).not.toHaveBeenCalled()
      expect((w.vm as any).conflict).toBe(false)
      expect(matrixBanner(w).exists()).toBe(true)
      expect((w.vm as any).model.version).toBe(5)
      expect(failureToasts()).toHaveLength(0)
      expect(push).not.toHaveBeenCalled()
    })

    it('a successful form save after a conflict clears the banner and the cached server copy', async () => {
      const { w, get } = await mountRole(3)
      get.mockResolvedValue({ id: 'r1', name: 'cached copy', isSuperAdmin: false, version: 5 })
      const update = vi.spyOn(itemsApi, 'update')
        .mockRejectedValueOnce(conflictError())
        .mockResolvedValueOnce({ id: 'r1', version: 6 })
      await (w.vm as any).onSubmit()
      await flushPromises()
      expect((w.vm as any).conflict).toBe(true)

      await (w.vm as any).onSubmit()
      await flushPromises()
      expect(update).toHaveBeenLastCalledWith('role', 'r1', expect.objectContaining({ version: 5 }))
      expect((w.vm as any).conflict).toBe(false)

      ;(w.vm as any).reloadLatest()
      await flushPromises()
      expect((w.vm as any).model.version).toBe(6)
      expect((w.vm as any).model.shared.name).toBe('editor')
    })

    describe('permission conflict on an unedited form', () => {
      async function openMatrixConflict() {
        const ctx = await mountRole(3)
        ctx.get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
        vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
        ctx.matrixVm.toggle('article', 'read', true)
        await ctx.matrixVm.save()
        await flushPromises()
        return ctx
      }

      it('applies the latest item to the form and keeps the ticked grants', async () => {
        const { w, matrixVm } = await openMatrixConflict()
        expect((w.vm as any).model.shared.name).toBe('renamed by B')
        expect((w.vm as any).model.version).toBe(5)
        expect(matrixVm.dirty).toBe(true)
        expect(w.text()).not.toContain('This item was changed by someone else.')
      })

      it('a second matrix save carries the refreshed version', async () => {
        const { w, matrixVm } = await openMatrixConflict()
        vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 6 })
        expect(await matrixVm.save()).toBe(true)
        expect(rbacApi.putRolePermissions).toHaveBeenLastCalledWith('r1', readGrant, 5)
        await flushPromises()
        expect((w.vm as any).model.version).toBe(6)
      })

      it('is cleared when the matrix saves', async () => {
        const { w, matrixVm } = await openMatrixConflict()
        expect(matrixBanner(w).exists()).toBe(true)
        vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 6 })
        await matrixVm.save()
        await flushPromises()
        expect(matrixBanner(w).exists()).toBe(false)
      })

      it('its Reload latest button re-reads the grants and clears it', async () => {
        const { w, matrixVm } = await openMatrixConflict()
        vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
        const before = vi.mocked(rbacApi.getRolePermissions).mock.calls.length
        await matrixBanner(w).findComponent({ name: 'Button' }).vm.$emit('click')
        await flushPromises()
        expect(matrixBanner(w).exists()).toBe(false)
        expect(vi.mocked(rbacApi.getRolePermissions).mock.calls).toHaveLength(before + 1)
        expect(matrixVm.dirty).toBe(false)
      })

      it('is cleared by a re-entrant init', async () => {
        const { w } = await openMatrixConflict()
        await (w.vm as any).init()
        await flushPromises()
        expect(matrixBanner(w).exists()).toBe(false)
      })

      it('falls back to the existing error state when the latest item cannot be fetched', async () => {
        const { w, get, matrixVm } = await mountRole(3)
        get.mockRejectedValue(new ApiError(404, 'gone', 'NOT_FOUND'))
        vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
        matrixVm.toggle('article', 'read', true)
        await matrixVm.save()
        await flushPromises()
        expect((w.vm as any).notFound).toBe(true)
        expect(matrixBanner(w).exists()).toBe(false)
      })
    })

    describe('focus after a conflict', () => {
      afterEach(() => { document.body.innerHTML = '' })

      it('moves to the permission banner after a matrix 409', async () => {
        const { w, get, matrixVm } = await mountRole(3, document.body)
        get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
        vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
        matrixVm.toggle('article', 'read', true)
        await matrixVm.save()
        await flushPromises()
        expect(document.activeElement).toBe(w.get('.matrix-conflict-banner').element)
        expect(w.get('.matrix-conflict-banner').attributes('tabindex')).toBe('-1')
      })

      it('moves to the item banner after a form save 409', async () => {
        const { w, get } = await mountRole(3, document.body)
        get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
        vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictError())
        await (w.vm as any).onSubmit()
        await flushPromises()
        expect(document.activeElement).toBe(w.get('.conflict-banner').element)
      })

      it('moves to the item banner after a matrix 409 on a form with unsaved edits', async () => {
        const { w, get, matrixVm } = await mountRole(3, document.body)
        get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
        ;(w.vm as any).model.shared.name = 'my edit'
        vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
        matrixVm.toggle('article', 'read', true)
        await matrixVm.save()
        await flushPromises()
        expect(document.activeElement).toBe(w.get('.conflict-banner').element)
      })
    })

    describe('permission conflict on a form with unsaved edits', () => {
      it('shows the item banner and keeps it open after the matrix then saves', async () => {
        const { w, get, matrixVm } = await mountRole(3)
        get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
        ;(w.vm as any).model.shared.name = 'my edit'
        vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(conflictError())
        matrixVm.toggle('article', 'read', true)
        await matrixVm.save()
        await flushPromises()
        expect((w.vm as any).conflict).toBe(true)
        expect(matrixBanner(w).exists()).toBe(false)
        expect((w.vm as any).model.shared.name).toBe('my edit')

        vi.mocked(rbacApi.putRolePermissions).mockResolvedValueOnce({ entries: readGrant, version: 6 })
        await matrixVm.save()
        await flushPromises()
        expect((w.vm as any).conflict).toBe(true)
      })
    })

    describe('the conflict recovery fetch', () => {
      type Item = { id: string; name: string; isSuperAdmin: boolean; version: number }
      function deferred() {
        let resolve: (v: Item) => void = () => {}
        const promise = new Promise<Item>((r) => { resolve = r })
        return { promise, resolve }
      }
      const emitConflict = (w: ReturnType<typeof mountView>) => w.findComponent(PermissionMatrix).vm.$emit('conflict')
      const item = (name: string, version: number, isSuperAdmin = false): Item => ({ id: 'r1', name, isSuperAdmin, version })

      it('drops a result that arrives after the view moved on to another load', async () => {
        const { w, get } = await mountRole(3)
        const late = deferred()
        get.mockReturnValueOnce(late.promise as never)
        void emitConflict(w)
        await flushPromises()
        get.mockResolvedValueOnce(item('other role', 8) as never)
        await (w.vm as any).init()
        await flushPromises()
        late.resolve(item('stale', 9))
        await flushPromises()
        expect((w.vm as any).model.shared.name).toBe('other role')
        expect((w.vm as any).model.version).toBe(8)
        expect(matrixBanner(w).exists()).toBe(false)
        expect((w.vm as any).conflict).toBe(false)
      })

      it('applies only the latest of two conflicts in flight', async () => {
        const { w, get } = await mountRole(3, document.body)
        const first = deferred()
        const second = deferred()
        get.mockReturnValueOnce(first.promise as never).mockReturnValueOnce(second.promise as never)
        void emitConflict(w)
        void emitConflict(w)
        await flushPromises()
        second.resolve(item('second', 5))
        await flushPromises()
        first.resolve(item('first', 4))
        await flushPromises()
        expect((w.vm as any).model.shared.name).toBe('second')
        expect((w.vm as any).model.version).toBe(5)
        expect(matrixBanner(w).exists()).toBe(true)
        w.unmount()
        document.body.innerHTML = ''
      })

      it('keeps an edit typed while the fetch is pending and shows the item banner', async () => {
        const { w, get } = await mountRole(3)
        const pending = deferred()
        get.mockReturnValueOnce(pending.promise as never)
        void emitConflict(w)
        await flushPromises()
        ;(w.vm as any).model.shared.name = 'my edit'
        pending.resolve(item('renamed by B', 5))
        await flushPromises()
        expect((w.vm as any).model.shared.name).toBe('my edit')
        expect((w.vm as any).model.version).toBe(5)
        expect((w.vm as any).conflict).toBe(true)
        expect(matrixBanner(w).exists()).toBe(false)
        ;(w.vm as any).reloadLatest()
        expect((w.vm as any).model.shared.name).toBe('renamed by B')
      })

      it('arms no permission banner when the latest copy is a super-admin role', async () => {
        seedRoleEdit()
        vi.mocked(useSchemaStore().get).mockReturnValue({
          ...roleMeta,
          fields: [...roleMeta.fields, { ...roleMeta.fields[0], name: 'isSuperAdmin', label: 'Super admin', interface: 'checkbox', required: false }],
        } as never)
        const get = vi.spyOn(itemsApi, 'get').mockResolvedValue(item('editor', 3) as never)
        const w = mountView()
        await (w.vm as any).init()
        await flushPromises()
        get.mockResolvedValue(item('editor', 5, true) as never)
        await emitConflict(w)
        await flushPromises()
        expect((w.vm as any).model.version).toBe(5)
        expect(matrixBanner(w).exists()).toBe(false)
      })
    })

    describe('the permission banner is cleared by every other outcome', () => {
      async function openBanner() {
        const ctx = await mountRole(3)
        ctx.get.mockResolvedValue({ id: 'r1', name: 'renamed by B', isSuperAdmin: false, version: 5 })
        await ctx.w.findComponent(PermissionMatrix).vm.$emit('conflict')
        await flushPromises()
        expect(matrixBanner(ctx.w).exists()).toBe(true)
        return ctx
      }

      it('a revert reload, which re-reads the grants the banner offered to reload', async () => {
        const { w } = await openBanner()
        vi.mocked(rbacApi.getRolePermissions).mockClear()
        await (w.vm as any).onReverted()
        await flushPromises()
        expect(matrixBanner(w).exists()).toBe(false)
        expect(rbacApi.getRolePermissions).toHaveBeenCalledWith('r1')
      })

      it('a later item conflict, so the two banners never show together', async () => {
        const { w } = await openBanner()
        ;(w.vm as any).model.shared.name = 'my edit'
        vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictError())
        await (w.vm as any).onSubmit()
        await flushPromises()
        expect(w.find('.conflict-banner').exists()).toBe(true)
        expect(matrixBanner(w).exists()).toBe(false)
      })

      it('a successful form save', async () => {
        const { w, matrixVm } = await openBanner()
        matrixVm.markFlushed()
        vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'r1', version: 6 })
        await (w.vm as any).onSubmit()
        await flushPromises()
        expect(matrixBanner(w).exists()).toBe(false)
      })
    })

    it('any other matrix failure keeps the failure toast and arms no conflict banner', async () => {
      const { w, matrixVm } = await mountRole(3)
      vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(new Error('boom'))
      matrixVm.toggle('article', 'read', true)
      await matrixVm.save()
      await flushPromises()
      expect(failureToasts()).toHaveLength(1)
      expect((w.vm as any).conflict).toBe(false)
    })

    it('beforeunload still reacts to a dirty matrix only, also after a version hand-back', async () => {
      seedRoleEdit()
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: 'r1', name: 'editor', isSuperAdmin: false, version: 3 })
      const listener = vi.spyOn(window, 'addEventListener')
      const w = mountView()
      await w.vm.init()
      await flushPromises()
      const onUnload = listener.mock.calls.find(([type]) => type === 'beforeunload')![1] as (e: BeforeUnloadEvent) => void
      const matrixVm: any = w.findComponent(PermissionMatrix).vm
      const event = () => ({ preventDefault: vi.fn() }) as unknown as BeforeUnloadEvent

      const clean = event()
      onUnload(clean)
      expect(clean.preventDefault).not.toHaveBeenCalled()

      matrixVm.toggle('article', 'read', true)
      const dirty = event()
      onUnload(dirty)
      expect(dirty.preventDefault).toHaveBeenCalled()

      vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: readGrant, version: 4 })
      await matrixVm.save()
      const saved = event()
      onUnload(saved)
      expect(saved.preventDefault).not.toHaveBeenCalled()
      w.unmount()
    })
  })

  it('loads a payload-bearing relation into JunctionLinksEditor and submits {id, ...payload} objects', async () => {
    routeParams = { name: 'article', id: 'a1' }
    const noteField = { name: 'note', label: 'Note', interface: 'text', required: false, searchable: false,
      sortable: false, readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
    const nameField = { name: 'name', label: 'Name', interface: 'text', required: false, searchable: false,
      sortable: false, readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
    const tagsRel = {
      name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect',
      foreignKey: null, displayTemplate: null, editable: true, selfReferencing: false,
      junctionCollection: 'articleTag', junctionPayloadFields: ['note'], sortField: 'sort',
    }
    const articleMeta = { name: 'article', label: 'Article', fields: [], relations: [tagsRel] }
    const articleTagMeta = { name: 'articleTag', label: 'Article tag', hidden: true, fields: [noteField], relations: [] }
    const tagMeta = { name: 'tag', label: 'Tag', defaultDisplayField: 'name', fields: [nameField], relations: [] }

    const auth = useAuthStore()
    auth.user = {
      id: '1', isSuperAdmin: false, permissions: {
        article: { read: true, write: true, delete: false },
        articleTag: { read: true, write: true, delete: false },
        tag: { read: true, write: true, delete: false },
      },
    }
    const schema = useSchemaStore()
    schema.load = vi.fn().mockResolvedValue(undefined)
    schema.get = vi.fn((n: string) =>
      (n === 'article' ? articleMeta : n === 'articleTag' ? articleTagMeta : n === 'tag' ? tagMeta : undefined)) as never
    const lang = useLanguageStore()
    lang.load = vi.fn().mockResolvedValue(undefined)
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }]

    vi.spyOn(itemsApi, 'get').mockResolvedValue({
      id: 'a1', version: 1, tags: [{ id: 't1', name: 'One', _junction: { note: 'hi' } }],
    })
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 't1', name: 'One' }], total: 1 })

    const w = mount(ItemFormView, {
      global: { plugins: [i18n], stubs: { Combobox: true, RevisionHistoryDrawer: true, teleport: true, Button: true } },
    })
    await w.vm.init()
    await flushPromises()

    const editor = w.findComponent(JunctionLinksEditor)
    expect(editor.exists()).toBe(true)
    expect((editor.find('.junction-link input').element as HTMLInputElement).value).toBe('hi')
    await editor.find('.junction-link input').setValue('bye')

    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'a1', version: 2 })
    await w.find('form').trigger('submit')
    await flushPromises()
    expect(update.mock.calls[0][2].tags).toEqual([{ id: 't1', note: 'bye' }])
  })

  it('without junction write grant, a required-but-blank payload field does not block submit and bare ids are sent (spec finding #2)', async () => {
    routeParams = { name: 'article', id: 'a1' }
    const noteField = { name: 'note', label: 'Note', interface: 'text', required: true, searchable: false,
      sortable: false, readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
    const nameField = { name: 'name', label: 'Name', interface: 'text', required: false, searchable: false,
      sortable: false, readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false }
    const tagsRel = {
      name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tagSelect',
      foreignKey: null, displayTemplate: null, editable: true, selfReferencing: false,
      junctionCollection: 'articleTag', junctionPayloadFields: ['note'], sortField: 'sort',
    }
    const articleMeta = { name: 'article', label: 'Article', fields: [], relations: [tagsRel] }
    const articleTagMeta = { name: 'articleTag', label: 'Article tag', hidden: true, fields: [noteField], relations: [] }
    const tagMeta = { name: 'tag', label: 'Tag', defaultDisplayField: 'name', fields: [nameField], relations: [] }

    const auth = useAuthStore()
    auth.user = {
      id: '1', isSuperAdmin: false, permissions: {
        article: { read: true, write: true, delete: false },
        articleTag: { read: true, write: false, delete: false },
        tag: { read: true, write: true, delete: false },
      },
    }
    const schema = useSchemaStore()
    schema.load = vi.fn().mockResolvedValue(undefined)
    schema.get = vi.fn((n: string) =>
      (n === 'article' ? articleMeta : n === 'articleTag' ? articleTagMeta : n === 'tag' ? tagMeta : undefined)) as never
    const lang = useLanguageStore()
    lang.load = vi.fn().mockResolvedValue(undefined)
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }]

    vi.spyOn(itemsApi, 'get').mockResolvedValue({
      id: 'a1', version: 1, tags: [{ id: 't1', name: 'One', _junction: { note: '' } }],
    })
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [{ id: 't1', name: 'One' }], total: 1 })

    const w = mount(ItemFormView, {
      global: { plugins: [i18n], stubs: { Combobox: true, RevisionHistoryDrawer: true, teleport: true, Button: true } },
    })
    await w.vm.init()
    await flushPromises()

    const editor = w.findComponent(JunctionLinksEditor)
    expect(editor.exists()).toBe(true)
    expect((editor.find('.junction-link input').element as HTMLInputElement).disabled).toBe(true)

    const update2 = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: 'a1', version: 2 })
    await w.find('form').trigger('submit')
    await flushPromises()
    expect((w.vm as any).errors.tags).toBeUndefined()
    expect(update2.mock.calls[0][2].tags).toEqual(['t1'])
  })
})

function sentTranslations(spy: { mock: { calls: unknown[][] } }, call: number): Record<string, unknown> {
  return (spy.mock.calls[call][2] as { translations: Record<string, unknown> }).translations
}

describe('ItemFormView cleared locale', () => {
  const trMeta = { name: 'article', label: 'Article', relations: [], fields: [
    { name: 'status', label: 'Status', interface: 'text', required: false, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: false, sort: 1, isSystem: false },
    { name: 'title', label: 'Title', interface: 'text', required: false, searchable: false, sortable: false,
      readOnly: false, hidden: false, translatable: true, sort: 2, isSystem: false },
  ] }

  async function loadWithZhContent() {
    setActivePinia(createPinia())
    routeParams = { name: 'article', id: '5' }
    const { schema, lang } = setupStores()
    schema.get = vi.fn().mockReturnValue(trMeta) as never
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }, { code: 'zh-TW', name: 'zh', isDefault: false }]
    vi.spyOn(itemsApi, 'get').mockResolvedValue({
      id: '5', status: 'published', version: 1,
      translations: { en: { title: 'Hi' }, 'zh-TW': { title: 'zh' } },
    })
    const upd = vi.spyOn(itemsApi, 'update').mockResolvedValue({ id: '5', version: 2 })
    const w = mountView()
    await w.vm.init()
    return { w, upd }
  }

  it('sends null once for a non-default locale cleared since load, not again after the save', async () => {
    const { w, upd } = await loadWithZhContent()
    ;(w.vm as any).model.translations['zh-TW'].title = ''
    await (w.vm as any).onSubmit()
    expect(sentTranslations(upd, 0)['zh-TW']).toBeNull()
    await (w.vm as any).onSubmit()
    expect(sentTranslations(upd, 1)).not.toHaveProperty('zh-TW')
  })
})

// The real ItemForm, attached to the document so focus is observable.
describe('ItemFormView banner focus', () => {
  const realStubs = { Button: true, RevisionHistoryDrawer: true, teleport: true }
  let outside: HTMLButtonElement

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    confirmRequire.mockReset(); confirmRequire.mockResolvedValue(true)
    routeParams = {}
    routeName = 'collection-item'
    vi.spyOn(itemsApi, 'list').mockResolvedValue({ data: [], total: 0 })
    outside = document.createElement('button')
    document.body.appendChild(outside)
    outside.focus()
  })
  afterEach(() => { outside.remove() })

  function mountReal() {
    return mount(ItemFormView, {
      attachTo: document.body,
      global: { plugins: [i18n], stubs: realStubs, renderStubDefaultSlot: true },
    })
  }
  const bannerOf = (w: ReturnType<typeof mountReal>) => w.get('form [role="alert"]').element

  it('focuses the banner after a save that fails with a server error only', async () => {
    routeParams = { name: 'article' }; routeName = 'collection-create'
    setupStores()
    vi.spyOn(itemsApi, 'create').mockRejectedValue(new ApiError(500, 'Boom', 'INTERNAL_SERVER_ERROR'))
    const w = mountReal()
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    await (w.vm as any).onSubmit()
    await flushPromises()
    expect(document.activeElement).toBe(bannerOf(w))
    w.unmount()
  })

  it('focuses the banner when the conflict recovery re-fetch fails', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get')
      .mockResolvedValueOnce({ id: '5', status: 'draft', translations: {}, version: 1 })
      .mockRejectedValueOnce(new ApiError(500, 'Boom', 'INTERNAL_SERVER_ERROR'))
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(new ApiError(409, 'Conflict', 'VERSION_CONFLICT'))
    const w = mountReal() // onMounted runs init
    await flushPromises()
    outside.focus()
    await (w.vm as any).onSubmit()
    await flushPromises()
    expect((w.vm as any).serverError).toBe('Boom')
    expect(document.activeElement).toBe(bannerOf(w))
    w.unmount()
  })

  it('leaves focus alone when the item fails to load', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockRejectedValue(new ApiError(500, 'Boom', 'INTERNAL_SERVER_ERROR'))
    const w = mountReal()
    await w.vm.init()
    await flushPromises()
    expect((w.vm as any).itemLoadError).toBe('Boom')
    expect(document.activeElement).toBe(outside)
    w.unmount()
  })

  it('leaves focus alone when a delete fails', async () => {
    routeParams = { name: 'article', id: '5' }
    setupStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ id: '5', status: 'draft', translations: {} })
    vi.spyOn(itemsApi, 'remove').mockRejectedValue(new ApiError(500, 'Boom', 'INTERNAL_SERVER_ERROR'))
    const w = mountReal()
    await w.vm.init()
    await flushPromises()
    outside.focus()
    await (w.vm as any).onDelete()
    await flushPromises()
    expect((w.vm as any).serverError).toBe('Boom')
    expect(document.activeElement).toBe(outside)
    w.unmount()
  })
})

describe('ItemFormView server details for fields without an input', () => {
  const fld = (name: string, over: Record<string, unknown> = {}) => ({ name, label: name[0].toUpperCase() + name.slice(1),
    interface: 'text', required: false, searchable: false, sortable: false, readOnly: false, hidden: false,
    translatable: false, sort: 1, isSystem: false, ...over })
  const detailMeta = { name: 'article', label: 'Article', relations: [], fields: [
    fld('status', { required: true }),
    fld('token', { interface: 'hidden', required: true, label: 'Token' }),
    fld('nolabel', { interface: 'hidden', label: '' }),
    fld('title', { required: true, translatable: true, sort: 2 }),
  ] }
  const real = () => createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: catalogs as never })

  async function submitWith(details: Array<{ field: string; message: string; locale?: string; kind?: string }>, useMeta: unknown = detailMeta,
    relations: Record<string, unknown> = {}) {
    setActivePinia(createPinia())
    routeParams = { name: 'article' }; routeName = 'collection-create'
    const { schema, lang } = setupStores()
    schema.get = vi.fn().mockReturnValue(useMeta) as never
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }, { code: 'zh-TW', name: 'zh', isDefault: false }]
    vi.spyOn(itemsApi, 'create').mockRejectedValue(new ApiError(400, 'bad', 'VALIDATION', details))
    const w = mount(ItemFormView, { global: { plugins: [real()], stubs, renderStubDefaultSlot: true } })
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    ;(w.vm as any).model.translations.en = { title: 'T' }
    ;(w.vm as any).model.relations = { ...(w.vm as any).model.relations, ...relations }
    await (w.vm as any).onSubmit()
    return w.vm as any
  }

  it('shows a localized sentence naming a field the form has no input for, never the server text', async () => {
    const vm = await submitWith([{ field: 'token', message: 'The Token field is required.', kind: 'required' }])
    expect(vm.errors).toEqual({})
    expect(vm.serverError).toContain('Token')
    expect(vm.serverError).toBe(en.itemForm.fieldWithoutInput.replace('{field}', 'Token'))
    expect(vm.serverError).not.toContain('is required.')
  })

  it('words a field the schema does not list through the same sentence, once, in en', async () => {
    const vm = await submitWith([
      { field: 'hiddenCount', message: "Field 'hiddenCount' is required.", kind: 'required' },
      { field: 'hiddenCount', message: 'again', kind: 'required' },
    ])
    expect(vm.errors).toEqual({})
    expect(vm.serverError).toBe(en.itemForm.fieldWithoutInput.replace('{field}', 'hiddenCount'))
    expect(vm.serverError).not.toContain('is required.')
  })

  it('words a field the schema does not list in zh-TW', async () => {
    setActivePinia(createPinia())
    routeParams = { name: 'article' }; routeName = 'collection-create'
    const { schema, lang } = setupStores()
    schema.get = vi.fn().mockReturnValue(detailMeta) as never
    lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
    vi.spyOn(itemsApi, 'create').mockRejectedValue(new ApiError(400, 'bad', 'VALIDATION',
      [{ field: 'hiddenCount', message: "Field 'hiddenCount' is required.", kind: 'required' }]))
    const i18n = createI18n({ legacy: false, locale: 'zh-TW', fallbackLocale: 'en', messages: catalogs as never })
    const w = mount(ItemFormView, { global: { plugins: [i18n], stubs, renderStubDefaultSlot: true } })
    await w.vm.init()
    ;(w.vm as any).model.shared.status = 'draft'
    ;(w.vm as any).model.translations.en = { title: 'T' }
    await (w.vm as any).onSubmit()
    const vm = w.vm as any
    expect(vm.serverError).toBe(zhTW.itemForm.fieldWithoutInput.replace('{field}', 'hiddenCount'))
    expect(vm.serverError).not.toContain('is required.')
  })

  it('keeps the field error and words the unlisted field in the banner for a mixed set', async () => {
    const vm = await submitWith([
      { field: 'status', message: 'Status is already taken.' },
      { field: 'hiddenCount', message: "Field 'hiddenCount' is required.", kind: 'required' },
    ])
    expect(vm.errors.status).toBe('Status is already taken.')
    expect(vm.serverError).toBe(en.itemForm.fieldWithoutInput.replace('{field}', 'hiddenCount'))
  })

  it('keeps a detail naming a relation without a foreign key as the server text', async () => {
    const withM2m = { ...detailMeta,
      relations: [{ name: 'tags', label: 'Tags', kind: 'manyToMany', targetCollection: 'tag', interface: 'tags',
        displayTemplate: '{Name}', editable: true, selfReferencing: false }] }
    const vm = await submitWith([{ field: 'Tags', message: 'Unknown id 7.' }], withM2m)
    expect(vm.errors).toEqual({})
    expect(vm.serverError).toBe('Unknown id 7.')
  })

  it('keeps the server text of a refused value for a field the schema does not list', async () => {
    const vm = await submitWith([{ field: 'hiddenCount', message: "Field 'hiddenCount' is out of range." }])
    expect(vm.errors).toEqual({})
    expect(vm.serverError).toBe("Field 'hiddenCount' is out of range.")
  })

  it('keeps the server text of a refused value for a field the form has no input for', async () => {
    const vm = await submitWith([{ field: 'token', message: 'Token is too long.' }])
    expect(vm.serverError).toBe('Token is too long.')
  })

  it('keeps a detail without a field as the server text', async () => {
    const vm = await submitWith([{ field: '', message: 'Whole item rejected.' }])
    expect(vm.serverError).toBe('Whole item rejected.')
  })

  it('names the field by its name when the schema gives it no label', async () => {
    const vm = await submitWith([{ field: 'nolabel', message: 'm', kind: 'required' }])
    expect(vm.serverError).toBe(en.itemForm.fieldWithoutInput.replace('{field}', 'nolabel'))
  })

  it('puts a detail naming a relation foreign key on the relation input, not in the banner', async () => {
    const withRel = { ...detailMeta,
      fields: [...detailMeta.fields, fld('categoryId', { interface: 'uuid', required: true, label: 'CategoryId' })],
      relations: [{ name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown',
        foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false }] }
    const vm = await submitWith([{ field: 'categoryId', message: 'The CategoryId field is required.' }], withRel)
    expect(vm.errors).toEqual({ category: 'Category is required.' })
    expect(vm.serverError).toBe('')
  })

  it('keeps the server message when the relation was chosen', async () => {
    const withRel = { ...detailMeta,
      fields: [...detailMeta.fields, fld('categoryId', { interface: 'uuid', label: 'CategoryId' })],
      relations: [{ name: 'category', label: 'Category', kind: 'manyToOne', targetCollection: 'category', interface: 'dropdown',
        foreignKey: 'CategoryId', displayTemplate: '{Name}', editable: true, selfReferencing: false }] }
    const vm = await submitWith([{ field: 'categoryId', message: 'Unknown category.' }], withRel, { category: 'c1' })
    expect(vm.errors).toEqual({ category: 'Unknown category.' })
    expect(vm.serverError).toBe('')
  })

  it('keeps a detail on a field with an input as a field error', async () => {
    const vm = await submitWith([{ field: 'status', message: 'Status is already taken.' }])
    expect(vm.errors.status).toBe('Status is already taken.')
    expect(vm.serverError).toBe('')
  })

  it('words a blank required field with the admin message instead of the server text', async () => {
    const vm = await submitWith([{ field: 'title', locale: 'zh-TW', message: 'The Title field is required.' }])
    expect(vm.errors['zh-TW:title']).toBe('Title is required.')
  })
})
