import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import en from '../../locales/en'
import PermissionMatrix from './PermissionMatrix.vue'
import { useSchemaStore } from '../../stores/schemaStore'
import { rbacApi, type RolePermissionEntry } from '../../api/rbacApi'
import { ApiError } from '../../api/apiClient'
import { useAuthStore } from '../../stores/authStore'

vi.mock('../../api/rbacApi', () => ({
  rbacApi: { getRolePermissions: vi.fn(), putRolePermissions: vi.fn() },
}))

const toastAdd = vi.fn()
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

const i18n = createI18n({ legacy: false, locale: 'en', messages: { en } })

function mountMatrix(props: {
  roleId?: string; isSuperAdminRole?: boolean; createMode?: boolean; readonly?: boolean; version?: number
  busy?: boolean
} = {}) {
  return mount(PermissionMatrix, {
    props: {
      roleId: props.roleId ?? 'r1',
      isSuperAdminRole: props.isSuperAdminRole ?? false,
      createMode: props.createMode ?? false,
      readonly: props.readonly ?? false,
      version: props.version,
      busy: props.busy ?? false,
    },
    global: { plugins: [i18n] },
  })
}

function seedSchema() {
  useSchemaStore().collections = [
    { name: 'article', label: 'Article', group: 'Content', fields: [], relations: [] },
    { name: 'user', label: 'User', group: 'System', adminOnly: true, fields: [], relations: [] },
  ] as any
}

describe('PermissionMatrix follows the role state', () => {
  const READ = 'Article \u2014 Read'
  const entry = (collection: string, canRead: boolean) => ({ collection, canRead, canWrite: false, canDelete: false })
  const checkbox = (w: ReturnType<typeof mountMatrix>) => w.find(`[aria-label="${READ}"]`)

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    vi.mocked(rbacApi.getRolePermissions).mockReset()
    vi.mocked(rbacApi.putRolePermissions).mockReset()
    seedSchema()
  })

  function deferred<T>() {
    let resolve!: (v: T) => void
    const promise = new Promise<T>((r) => { resolve = r })
    return { promise, resolve }
  }

  it('is clean again after a box is ticked and unticked, with and without a loaded grant', async () => {
    const dirty = (w: ReturnType<typeof mountMatrix>) => (w.vm as unknown as { dirty: boolean }).dirty
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    const empty = mountMatrix()
    await flushPromises()
    await checkbox(empty).trigger('click')
    expect(dirty(empty)).toBe(true)
    await checkbox(empty).trigger('click')
    expect(dirty(empty)).toBe(false)

    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([entry('article', true)])
    const granted = mountMatrix()
    await flushPromises()
    await checkbox(granted).trigger('click')
    expect(dirty(granted)).toBe(true)
    await checkbox(granted).trigger('click')
    expect(dirty(granted)).toBe(false)
  })

  it('loads the server grants when the role stops being a super-admin role', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([entry('article', true)])
    const w = mountMatrix({ isSuperAdminRole: true })
    await flushPromises()
    expect(rbacApi.getRolePermissions).not.toHaveBeenCalled()
    await w.setProps({ isSuperAdminRole: false })
    await flushPromises()
    expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(1)
    expect(rbacApi.getRolePermissions).toHaveBeenCalledWith('r1')
    expect(checkbox(w).attributes('data-state')).toBe('checked')
    expect((w.vm as unknown as { dirty: boolean }).dirty).toBe(false)
  })

  it('reloads when the role id changes', async () => {
    vi.mocked(rbacApi.getRolePermissions)
      .mockResolvedValueOnce([entry('article', true)])
      .mockResolvedValueOnce([entry('article', false)])
    const w = mountMatrix({ roleId: 'r1' })
    await flushPromises()
    expect(checkbox(w).attributes('data-state')).toBe('checked')
    await w.setProps({ roleId: 'r2' })
    await flushPromises()
    expect(rbacApi.getRolePermissions).toHaveBeenLastCalledWith('r2')
    expect(checkbox(w).attributes('data-state')).toBe('unchecked')
  })

  it('drops its grants and stays clean when the role becomes a super-admin role', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([entry('article', true)])
    const w = mountMatrix()
    await flushPromises()
    ;(w.vm as unknown as { toggle: (n: string, k: string, v: boolean) => void }).toggle('article', 'write', true)
    expect((w.vm as unknown as { dirty: boolean }).dirty).toBe(true)
    await w.setProps({ isSuperAdminRole: true })
    expect((w.vm as unknown as { dirty: boolean }).dirty).toBe(false)
    expect(w.text()).toContain(en.rbac.superAdminAll)
    expect((w.vm as unknown as { currentEntries: () => unknown[] }).currentEntries()).toEqual([])
  })

  it('shows no table and refuses to save while the grants are loading', async () => {
    const w = mountMatrix({ isSuperAdminRole: true })
    await flushPromises()
    const pending = deferred<ReturnType<typeof entry>[]>()
    vi.mocked(rbacApi.getRolePermissions).mockReturnValueOnce(pending.promise)
    await w.setProps({ isSuperAdminRole: false })
    expect(w.find('table').exists()).toBe(false)
    expect(await (w.vm as unknown as { save: () => Promise<boolean> }).save()).toBe(false)
    expect(rbacApi.putRolePermissions).not.toHaveBeenCalled()
    pending.resolve([entry('article', true)])
    await flushPromises()
    expect(w.find('table').exists()).toBe(true)
  })

  it('keeps the newer role\'s grants when an older load answers last', async () => {
    const first = deferred<ReturnType<typeof entry>[]>()
    const second = deferred<ReturnType<typeof entry>[]>()
    vi.mocked(rbacApi.getRolePermissions)
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise)
    const w = mountMatrix({ roleId: 'r1' })
    await w.setProps({ roleId: 'r2' })
    expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(2)
    second.resolve([entry('article', true)])
    await flushPromises()
    first.resolve([entry('article', false)])
    await flushPromises()
    expect(checkbox(w).attributes('data-state')).toBe('checked')
  })

  it('ignores a load that answers after the role became a super-admin role', async () => {
    const pending = deferred<ReturnType<typeof entry>[]>()
    vi.mocked(rbacApi.getRolePermissions).mockReturnValueOnce(pending.promise)
    const w = mountMatrix({ roleId: 'r1' })
    await w.setProps({ isSuperAdminRole: true })
    pending.resolve([entry('article', true)])
    await flushPromises()
    expect(w.text()).toContain(en.rbac.superAdminAll)
    expect((w.vm as unknown as { currentEntries: () => unknown[] }).currentEntries()).toEqual([])
  })

  it('shows the load failure of the latest load only', async () => {
    vi.mocked(rbacApi.getRolePermissions).mockRejectedValueOnce(new Error('boom'))
    const w = mountMatrix({ isSuperAdminRole: true })
    await w.setProps({ isSuperAdminRole: false })
    await flushPromises()
    expect(w.text()).toContain(en.rbac.loadFailed)
  })
})

describe('PermissionMatrix while a save is in flight', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    vi.mocked(rbacApi.getRolePermissions).mockReset()
    vi.mocked(rbacApi.putRolePermissions).mockReset()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    seedSchema()
  })

  async function startSave() {
    const w = mountMatrix()
    await flushPromises()
    const vm = w.vm as unknown as {
      toggle: (n: string, k: string, v: boolean) => void
      save: () => Promise<boolean>
      currentEntries: () => unknown[]
      dirty: boolean
    }
    vm.toggle('article', 'read', true)
    let release!: (entries: unknown[]) => void
    vi.mocked(rbacApi.putRolePermissions).mockImplementation(
      () => new Promise((r) => { release = (entries) => r({ entries, version: 2 } as never) }))
    const saving = vm.save()
    await flushPromises()
    return { w, vm, saving, release: (entries: unknown[]) => release(entries) }
  }

  it('disables every grant checkbox, and keeps the default cursor', async () => {
    const { w, release, saving } = await startSave()
    const boxes = w.findAll('[data-slot="checkbox"]')
    expect(boxes.length).toBeGreaterThan(0)
    expect(boxes.every((b) => b.attributes('disabled') !== undefined)).toBe(true)
    expect(boxes.some((b) => b.classes().includes('disabled:cursor-not-allowed'))).toBe(false)
    expect(boxes.every((b) => b.classes().includes('disabled:cursor-default'))).toBe(true)
    release([])
    await saving
    await flushPromises()
    expect(w.findAll('[data-slot="checkbox"]')[0].attributes('disabled')).toBeUndefined()
  })

  it('ignores toggle() until the save has settled, so a grant cannot be lost to the response', async () => {
    const { vm, release, saving } = await startSave()
    vm.toggle('article', 'write', true)
    expect(vm.currentEntries()).toEqual([{ collection: 'article', canRead: true, canWrite: false, canDelete: false }])
    release([{ collection: 'article', canRead: true, canWrite: false, canDelete: false }])
    expect(await saving).toBe(true)
    expect(vm.currentEntries()).toEqual([{ collection: 'article', canRead: true, canWrite: false, canDelete: false }])
    expect(vm.dirty).toBe(false)
    vm.toggle('article', 'write', true)
    expect(vm.dirty).toBe(true)
  })

  it('a form save that joins the in-flight save reports the grants that were sent', async () => {
    const { vm, release, saving } = await startSave()
    const joined = vm.save()
    release([{ collection: 'article', canRead: true, canWrite: false, canDelete: false }])
    expect(await saving).toBe(true)
    expect(await joined).toBe(true)
    expect(rbacApi.putRolePermissions).toHaveBeenCalledTimes(1)
    expect(vm.dirty).toBe(false)
  })
})

describe('PermissionMatrix save re-entry', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    toastAdd.mockClear()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
  })

  it('a second save while one is in flight sends no second PUT and shares the outcome', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    let release!: () => void
    vi.mocked(rbacApi.putRolePermissions).mockImplementation(() => new Promise((r) => { release = () => r({ entries: [], version: 2 }) }))
    const save = (w.vm as unknown as { save: () => Promise<boolean> }).save
    const first = save()
    const second = save()
    expect(rbacApi.putRolePermissions).toHaveBeenCalledTimes(1)
    release()
    expect(await first).toBe(true)
    expect(await second).toBe(true)
  })

  it('saves again once the previous save has settled', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [], version: 2 })
    const save = (w.vm as unknown as { save: () => Promise<boolean> }).save
    await save()
    await save()
    expect(rbacApi.putRolePermissions).toHaveBeenCalledTimes(2)
  })
})

describe('PermissionMatrix', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    toastAdd.mockClear()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([
      { collection: 'article', canRead: true, canWrite: false, canDelete: false },
    ])
  })

  it('renders one row per collection with grants from the API', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    expect(w.text()).toContain('Article')
    expect(w.text()).toContain('User')
    expect(rbacApi.getRolePermissions).toHaveBeenCalledWith('r1')
  })

  it('renders one vendored checkbox per collection-permission cell', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    // Two collections x read/write/delete.
    expect(w.findAll('[data-slot="checkbox"]')).toHaveLength(6)
  })

  it('labels every checkbox with its collection and column, so a screen reader hears a distinct name', async () => {
    // Rows sort by group then label: article (Content) first, user (System) second.
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    const boxes = w.findAll('[data-slot="checkbox"]')
    expect(boxes[0].attributes('aria-label')).toBe('Article — Read')
    expect(boxes[1].attributes('aria-label')).toBe('Article — Write')
    expect(boxes[2].attributes('aria-label')).toBe('Article — Delete')
    expect(boxes[3].attributes('aria-label')).toBe('User — Read')
    expect(boxes[4].attributes('aria-label')).toBe('User — Write')
    expect(boxes[5].attributes('aria-label')).toBe('User — Delete')
  })

  it('reflects the loaded grants, including a reload after mount', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    const articleRead = () => w.findAll('[data-slot="checkbox"]')[0]
    // beforeEach seeds article read=true.
    expect(articleRead().attributes('data-state')).toBe('checked')
    expect(articleRead().attributes('aria-checked')).toBe('true')
    // ItemFormView's create-then-flush path and a plain reload both replace the whole grants
    // record.
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([
      { collection: 'article', canRead: false, canWrite: true, canDelete: false },
    ])
    await (w.vm as unknown as { load: () => Promise<void> }).load()
    await flushPromises()
    expect(articleRead().attributes('data-state')).toBe('unchecked')
    expect(w.findAll('[data-slot="checkbox"]')[1].attributes('data-state')).toBe('checked')
  })

  // `load()` toggles the `loading` flag around the whole table, which unmounts and remounts every
  // row (the table sits behind `v-else-if="!loading"`) — a fresh mount re-seeds an uncontrolled
  // control from its current `default-value`, so the test above cannot tell a controlled checkbox
  // from an uncontrolled one. `toggle()` is the exact handler wired to each checkbox's own
  // `@update:model-value`, and it mutates `grants` alone (never `loading`), so calling it directly
  // changes the prop feeding an ALREADY-MOUNTED checkbox without remounting anything. `save()`
  // reassigns `grants` from the PUT response the same way — no `loading` toggle either — so this is
  // also the only thing that would catch a server-normalised grant leaving a cell stale.
  // All three columns are driven, not just read: `write` and `delete` sit behind an identical
  // `:model-value` binding and are equally capable of silently going uncontrolled on their own.
  it('every column stays governed by the grants record after mount, not just at its initial render', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    const cell = (i: number) => () => w.findAll('[data-slot="checkbox"]')[i]
    const [articleRead, articleWrite, articleDelete] = [cell(0), cell(1), cell(2)]
    expect(articleRead().attributes('data-state')).toBe('checked') // beforeEach seeds read=true
    expect(articleWrite().attributes('data-state')).toBe('unchecked')
    expect(articleDelete().attributes('data-state')).toBe('unchecked')

    const vm = w.vm as unknown as { toggle: (c: string, k: string, v: boolean) => void }
    vm.toggle('article', 'read', false)
    vm.toggle('article', 'write', true)
    vm.toggle('article', 'delete', true)
    await flushPromises()

    expect(articleRead().attributes('data-state')).toBe('unchecked')
    expect(articleRead().attributes('aria-checked')).toBe('false')
    expect(articleWrite().attributes('data-state')).toBe('checked')
    expect(articleWrite().attributes('aria-checked')).toBe('true')
    expect(articleDelete().attributes('data-state')).toBe('checked')
    expect(articleDelete().attributes('aria-checked')).toBe('true')
  })

  it('stores a grant emitted by the real Checkbox child on a real click', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    // reka's CheckboxRoot toggles on a real click, so drive that rather than emitting from the
    // child — a real click also proves the control is reachable and not pointer-events-none.
    await w.findAll('[data-slot="checkbox"]')[2].trigger('click')
    await flushPromises()
    expect(w.findAll('[data-slot="checkbox"]')[2].attributes('data-state')).toBe('checked')
    expect((w.vm as unknown as { dirty: boolean }).dirty).toBe(true)
  })

  it('disables write and delete on an adminOnly collection but keeps read grantable', async () => {
    seedSchema()
    const w = mountMatrix()
    await flushPromises()
    const boxes = w.findAll('[data-slot="checkbox"]')
    expect(boxes[3].attributes('disabled')).toBeUndefined()
    expect(boxes[4].attributes('disabled')).toBeDefined()
    expect(boxes[5].attributes('disabled')).toBeDefined()
  })

  it('super-admin role shows a notice instead of the matrix', async () => {
    seedSchema()
    const w = mountMatrix({ isSuperAdminRole: true })
    await flushPromises()
    expect(w.find('table').exists()).toBe(false)
    expect(w.text()).toContain('super admin')
    expect(rbacApi.getRolePermissions).not.toHaveBeenCalled()
  })

  it('save PUTs only rows with at least one grant and resets dirty', async () => {
    seedSchema()
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [
      { collection: 'article', canRead: true, canWrite: true, canDelete: false },
    ], version: 2 })
    const w = mountMatrix()
    await flushPromises()
    const vm: any = w.vm
    vm.toggle('article', 'write', true)
    vm.toggle('user', 'read', false) // stays all-false -> must not be sent
    await vm.save()
    expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('r1', [
      { collection: 'article', canRead: true, canWrite: true, canDelete: false },
    ], undefined)
    expect(vm.dirty).toBe(false)
  })

  // PermissionMatrix does not own a route-leave guard — ItemFormView owns the ONE guard
  // and folds in this component's `dirty` state instead. save() must report success/failure so the
  // parent form's Save can flush the matrix and know whether to keep the user on the page. The
  // toast composable is the vendored/sonner one, mocked at module level.
  it('save resolves true on success and false on failure, and toasts success/failure accordingly', async () => {
    seedSchema()
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [], version: 2 })
    const w = mountMatrix()
    await flushPromises()
    const vm: any = w.vm
    vm.toggle('article', 'write', true)
    await expect(vm.save()).resolves.toBe(true)
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'success' }))
    toastAdd.mockClear()
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(new Error('boom'))
    vm.toggle('article', 'delete', true)
    await expect(vm.save()).resolves.toBe(false)
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error' }))
  })

  it('save adds the trace id to the failure toast of a server fault', async () => {
    seedSchema()
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(new ApiError(500, 'x', 'INTERNAL_SERVER_ERROR', undefined, undefined, 'abc123'))
    const w = mountMatrix()
    await flushPromises()
    const vm: any = w.vm
    vm.toggle('article', 'write', true)
    await expect(vm.save()).resolves.toBe(false)
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', detail: 'Trace ID: abc123' }))
  })

  it('the save button carries the vendored identity, a native type="button", :disabled tracking dirty/saving, and a saving label swap', async () => {
    seedSchema()
    let resolvePut!: (v: { entries: RolePermissionEntry[]; version: number }) => void
    vi.mocked(rbacApi.putRolePermissions).mockImplementation(
      () => new Promise((resolve) => { resolvePut = resolve }),
    )
    const w = mountMatrix()
    await flushPromises()
    const btn = () => w.get('[data-slot="button"]')

    expect(btn().attributes('type')).toBe('button')
    expect(btn().text()).toBe('Save permissions')
    expect(btn().attributes('disabled')).toBeDefined() // clean -> disabled

    await w.findAll('[data-slot="checkbox"]')[1].trigger('click') // dirty the matrix
    expect(btn().attributes('disabled')).toBeUndefined() // dirty -> enabled

    await btn().trigger('click')
    expect(btn().text()).toBe('Saving permissions…')
    expect(btn().attributes('disabled')).toBeDefined() // saving -> disabled even though dirty

    resolvePut({ entries: [{ collection: 'article', canRead: true, canWrite: true, canDelete: false }], version: 2 })
    await flushPromises()
    expect(btn().text()).toBe('Save permissions')
  })

  // ---- create-mode buffer (no GET, no own Save button, currentEntries()) ----

  it('createMode renders the table without a GET and without the save button', async () => {
    seedSchema()
    const w = mountMatrix({ createMode: true })
    await flushPromises()
    expect(w.find('table').exists()).toBe(true)
    expect(rbacApi.getRolePermissions).not.toHaveBeenCalled()
    expect(w.find('[data-slot="button"]').exists()).toBe(false)
  })

  it('currentEntries() returns only non-all-false rows after toggles, in create mode', async () => {
    seedSchema()
    const w = mountMatrix({ createMode: true })
    await flushPromises()
    const vm: any = w.vm
    vm.toggle('article', 'read', true)
    vm.toggle('article', 'write', true)
    vm.toggle('user', 'read', false) // stays all-false -> must not be included
    expect(vm.currentEntries()).toEqual([
      { collection: 'article', canRead: true, canWrite: true, canDelete: false },
    ])
  })

  it('gives the hidden junctions no row: they follow the grant of the collection that owns them', async () => {
    useSchemaStore().collections = [
      { name: 'user', label: 'User', group: 'System', fields: [], relations: [] },
      { name: 'userRole', label: 'UserRole', group: 'System', hidden: true, fields: [], relations: [] },
      { name: 'permission', label: 'Permission', group: 'System', hidden: true, fields: [], relations: [] },
      { name: 'file', label: 'File', group: 'System', hidden: true, fields: [], relations: [] },
    ] as any
    const w = mountMatrix()
    await flushPromises()
    const labels = w.findAll('td.col-name').map((c) => c.text())
    expect(labels).toEqual(['File', 'User'])
  })

  it('leaves user and role grantable for every right when they are not adminOnly', async () => {
    useSchemaStore().collections = [
      { name: 'user', label: 'User', group: 'System', fields: [], relations: [] },
    ] as any
    const w = mountMatrix()
    await flushPromises()
    const boxes = w.findAll('[data-slot="checkbox"]')
    expect(boxes).toHaveLength(3)
    expect(boxes.every((b) => b.attributes('disabled') === undefined)).toBe(true)
  })

  it('in read-only mode disables every checkbox and offers no Save', async () => {
    seedSchema()
    const w = mountMatrix({ readonly: true })
    await flushPromises()
    const boxes = w.findAll('[data-slot="checkbox"]')
    expect(boxes).toHaveLength(6)
    expect(boxes.every((b) => b.attributes('disabled') !== undefined)).toBe(true)
    expect(w.text()).not.toContain('Save permissions')
  })
})

describe('PermissionMatrix role version', () => {
  const article = (canRead: boolean) => ({ collection: 'article', canRead, canWrite: false, canDelete: false })

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    toastAdd.mockClear()
    vi.mocked(rbacApi.getRolePermissions).mockReset()
    vi.mocked(rbacApi.putRolePermissions).mockReset()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    seedSchema()
  })

  async function mountDirty(version?: number) {
    const w = mountMatrix({ version })
    await flushPromises()
    const vm = w.vm as unknown as {
      toggle: (n: string, k: string, v: boolean) => void
      save: (version?: number) => Promise<boolean>
      dirty: boolean
    }
    vm.toggle('article', 'read', true)
    return { w, vm }
  }

  it('sends the version it is given by the form', async () => {
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [article(true)], version: 4 })
    const { vm } = await mountDirty(3)
    await vm.save()
    expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('r1', [article(true)], 3)
  })

  it('an explicit version of save() takes precedence over the prop, which updates a render later', async () => {
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [article(true)], version: 8 })
    const { vm } = await mountDirty(3)
    await vm.save(7)
    expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('r1', [article(true)], 7)
  })

  it('hands the new version to the form after a successful save', async () => {
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [article(true)], version: 4 })
    const { w, vm } = await mountDirty(3)
    expect(await vm.save()).toBe(true)
    expect(w.emitted('saved')).toEqual([[4]])
    expect(vm.dirty).toBe(false)
  })

  it('hands over nothing when the response carries no version', async () => {
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [article(true)], version: undefined })
    const { w, vm } = await mountDirty(3)
    expect(await vm.save()).toBe(true)
    expect(w.emitted('saved')).toBeUndefined()
  })

  it('a VERSION_CONFLICT emits conflict, shows no failure toast and keeps the matrix dirty', async () => {
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValue(new ApiError(409, 'm', 'VERSION_CONFLICT'))
    const { w, vm } = await mountDirty(3)
    expect(await vm.save()).toBe(false)
    expect(w.emitted('conflict')).toHaveLength(1)
    expect(w.emitted('saved')).toBeUndefined()
    expect(toastAdd).not.toHaveBeenCalled()
    expect(vm.dirty).toBe(true)
  })

  it('another 409 and any other error keep the failure toast and emit no conflict', async () => {
    const { w, vm } = await mountDirty(3)
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(new ApiError(409, 'm', 'CONFLICT'))
    expect(await vm.save()).toBe(false)
    vi.mocked(rbacApi.putRolePermissions).mockRejectedValueOnce(new Error('boom'))
    expect(await vm.save()).toBe(false)
    expect(toastAdd).toHaveBeenCalledTimes(2)
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error' }))
    expect(w.emitted('conflict')).toBeUndefined()
  })

  it('the Save button saves with the version prop', async () => {
    vi.mocked(rbacApi.putRolePermissions).mockResolvedValue({ entries: [article(true)], version: 4 })
    const { w } = await mountDirty(3)
    await w.get('[data-slot="button"]').trigger('click')
    await flushPromises()
    expect(rbacApi.putRolePermissions).toHaveBeenCalledWith('r1', [article(true)], 3)
  })

  it('reload() re-reads the grants and drops unsaved ticks', async () => {
    const { w, vm } = await mountDirty(3)
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([article(false)])
    ;(w.vm as unknown as { reload: () => void }).reload()
    await flushPromises()
    expect(rbacApi.getRolePermissions).toHaveBeenCalledTimes(2)
    expect(vm.dirty).toBe(false)
    expect(w.find('[aria-label="Article — Read"]').attributes('data-state')).toBe('unchecked')
  })
})

describe('PermissionMatrix while the form saves or while its own save runs', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    vi.mocked(rbacApi.getRolePermissions).mockReset()
    vi.mocked(rbacApi.putRolePermissions).mockReset()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([])
    seedSchema()
  })

  it('busy greys every checkbox and the Save button, keeps the default cursor, and ignores toggle()', async () => {
    const w = mountMatrix({ busy: true })
    await flushPromises()
    const boxes = w.findAll('[data-slot="checkbox"]')
    expect(boxes.length).toBeGreaterThan(0)
    expect(boxes.every((b) => b.attributes('disabled') !== undefined)).toBe(true)
    expect(boxes.every((b) => b.classes().includes('disabled:cursor-default'))).toBe(true)
    const vm = w.vm as unknown as { toggle: (n: string, k: string, v: boolean) => void; dirty: boolean }
    vm.toggle('article', 'read', true)
    expect(vm.dirty).toBe(false)
    const save = w.get('[data-slot="button"]')
    expect(save.attributes('disabled')).toBeDefined()
    expect(save.classes().join(' ')).not.toContain('not-allowed')
  })

  it('the Save button of a dirty matrix is disabled only while busy', async () => {
    const w = mountMatrix()
    await flushPromises()
    ;(w.vm as unknown as { toggle: (n: string, k: string, v: boolean) => void }).toggle('article', 'read', true)
    await flushPromises()
    expect(w.get('[data-slot="button"]').attributes('disabled')).toBeUndefined()
    await w.setProps({ busy: true })
    expect(w.get('[data-slot="button"]').attributes('disabled')).toBeDefined()
  })

  it('exposes whether it is saving, and whenSaved() waits for the save in flight', async () => {
    const w = mountMatrix({ version: 3 })
    await flushPromises()
    const vm = w.vm as unknown as {
      toggle: (n: string, k: string, v: boolean) => void
      save: () => Promise<boolean>
      whenSaved: () => Promise<boolean>
      saving: boolean
    }
    expect(vm.saving).toBe(false)
    expect(await vm.whenSaved()).toBe(true)
    vm.toggle('article', 'read', true)
    let release!: () => void
    vi.mocked(rbacApi.putRolePermissions).mockImplementation(
      () => new Promise((r) => { release = () => r({ entries: [], version: 4 }) }))
    const saving = vm.save()
    await flushPromises()
    expect(vm.saving).toBe(true)
    const waited = vm.whenSaved()
    release()
    expect(await saving).toBe(true)
    expect(await waited).toBe(true)
    expect(vm.saving).toBe(false)
  })

  it('whenSaved() reports a failed save in flight as false', async () => {
    const w = mountMatrix({ version: 3 })
    await flushPromises()
    const vm = w.vm as unknown as {
      toggle: (n: string, k: string, v: boolean) => void
      save: () => Promise<boolean>
      whenSaved: () => Promise<boolean>
    }
    vm.toggle('article', 'read', true)
    let fail!: () => void
    vi.mocked(rbacApi.putRolePermissions).mockImplementation(
      () => new Promise((_, reject) => { fail = () => reject(new Error('boom')) }))
    const saving = vm.save()
    await flushPromises()
    const waited = vm.whenSaved()
    fail()
    expect(await saving).toBe(false)
    expect(await waited).toBe(false)
  })
})

describe('PermissionMatrix when a re-read of the grants fails', () => {
  const article = (canRead: boolean) => ({ collection: 'article', canRead, canWrite: false, canDelete: false })
  type Vm = {
    toggle: (n: string, k: string, v: boolean) => void
    save: (version?: number) => Promise<boolean>
    reload: () => Promise<boolean>
    sync: () => Promise<boolean>
    focusFailure: () => Promise<void>
    dirty: boolean
  }

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    toastAdd.mockClear()
    vi.mocked(rbacApi.getRolePermissions).mockReset()
    vi.mocked(rbacApi.putRolePermissions).mockReset()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([article(false)])
    seedSchema()
  })

  async function mountTicked() {
    const w = mountMatrix({ version: 3 })
    await flushPromises()
    const vm = w.vm as unknown as Vm
    vm.toggle('article', 'read', true)
    expect(vm.dirty).toBe(true)
    return { w, vm }
  }

  it('reload resolves true once the grants are read', async () => {
    const { vm } = await mountTicked()
    expect(await vm.reload()).toBe(true)
    expect(vm.dirty).toBe(false)
  })

  it('reload resolves false, and the unsaved ticks fall back to the server state', async () => {
    const { w, vm } = await mountTicked()
    vi.mocked(rbacApi.getRolePermissions).mockRejectedValueOnce(new Error('boom'))
    expect(await vm.reload()).toBe(false)
    expect(vm.dirty).toBe(false)
    expect(w.text()).toContain(en.rbac.loadFailed)
  })

  it('a save asked for after the failed re-read sends nothing', async () => {
    const { vm } = await mountTicked()
    vi.mocked(rbacApi.getRolePermissions).mockRejectedValueOnce(new Error('boom'))
    await vm.reload()
    expect(await vm.save(3)).toBe(false)
    expect(rbacApi.putRolePermissions).not.toHaveBeenCalled()
  })

  it('the failure sentence is an alert that can take focus', async () => {
    const w = mountMatrix({ version: 3 })
    vi.mocked(rbacApi.getRolePermissions).mockReset().mockRejectedValueOnce(new Error('boom'))
    const vm = w.vm as unknown as Vm
    await vm.reload()
    await flushPromises()
    const sentence = w.get('[role="alert"]')
    expect(sentence.text()).toContain(en.rbac.loadFailed)
    expect(sentence.attributes('tabindex')).toBe('-1')
    const host = document.body.appendChild(document.createElement('div'))
    host.appendChild(w.element)
    await vm.focusFailure()
    expect(document.activeElement).toBe(sentence.element)
    host.remove()
  })

  it('a Retry button re-reads the grants and brings the table back', async () => {
    const w = mountMatrix({ version: 3 })
    vi.mocked(rbacApi.getRolePermissions).mockReset().mockRejectedValueOnce(new Error('boom'))
    await (w.vm as unknown as Vm).reload()
    await flushPromises()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([article(true)])
    const retry = w.findAll('button').find((b) => b.text() === en.common.retry)!
    expect(retry).toBeTruthy()
    await retry.trigger('click')
    await flushPromises()
    expect(w.find('table').exists()).toBe(true)
    expect(w.find('[role="alert"]').exists()).toBe(false)
    expect(w.find('[aria-label="Article — Read"]').attributes('data-state')).toBe('checked')
  })

  it('Retry hands the focus its button dropped to the matrix title, or to the new failure sentence', async () => {
    const w = mountMatrix({ version: 3 })
    const host = document.body.appendChild(document.createElement('div'))
    host.appendChild(w.element)
    try {
      vi.mocked(rbacApi.getRolePermissions).mockReset().mockRejectedValue(new Error('boom'))
      await (w.vm as unknown as Vm).reload()
      await flushPromises()
      const retry = () => w.findAll('button').find((b) => b.text() === en.common.retry)!

      ;(document.activeElement as HTMLElement | null)?.blur()
      await retry().trigger('click')
      await flushPromises()
      expect(document.activeElement).toBe(w.get('[role="alert"]').element)

      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([article(true)])
      ;(document.activeElement as HTMLElement | null)?.blur()
      await retry().trigger('click')
      await flushPromises()
      expect(w.find('table').exists()).toBe(true)
      expect(document.activeElement).toBe(w.get('h2.matrix-title').element)
    } finally {
      host.remove()
    }
  })

  it('Retry leaves a focus the user moved meanwhile where it is', async () => {
    const w = mountMatrix({ version: 3 })
    const host = document.body.appendChild(document.createElement('div'))
    host.appendChild(w.element)
    const elsewhere = host.appendChild(document.createElement('input'))
    try {
      vi.mocked(rbacApi.getRolePermissions).mockReset().mockRejectedValueOnce(new Error('boom'))
      await (w.vm as unknown as Vm).reload()
      await flushPromises()
      vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([article(true)])
      await w.findAll('button').find((b) => b.text() === en.common.retry)!.trigger('click')
      elsewhere.focus()
      await flushPromises()
      expect(w.find('table').exists()).toBe(true)
      expect(document.activeElement).toBe(elsewhere)
    } finally {
      host.remove()
    }
  })

  it('sync resolves true in create mode and for a super-admin role', async () => {
    const created = mountMatrix({ createMode: true })
    expect(await (created.vm as unknown as Vm).sync()).toBe(true)
    const admin = mountMatrix({ isSuperAdminRole: true })
    expect(await (admin.vm as unknown as Vm).sync()).toBe(true)
  })
})

describe('PermissionMatrix grant ceiling', () => {
  const none = { read: false, write: false, delete: false }
  const own = (permissions: Record<string, typeof none>, isSuperAdmin = false) => {
    useAuthStore().user = { id: 'u1', isSuperAdmin, permissions }
  }
  const boxes = (w: ReturnType<typeof mountMatrix>) => w.findAll('[data-slot="checkbox"]')
  // Rows: article read/write/delete are boxes 0-2; user (adminOnly) read/write/delete are 3-5.

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    vi.mocked(rbacApi.getRolePermissions).mockReset()
    vi.mocked(rbacApi.getRolePermissions).mockResolvedValue([
      { collection: 'article', canRead: false, canWrite: true, canDelete: false },
    ])
    seedSchema()
  })

  it('disables an off box whose flag the editor does not hold, and keeps held and on boxes enabled', async () => {
    own({ article: { ...none, read: true }, user: { ...none, read: true } })
    const w = mountMatrix()
    await flushPromises()
    expect(boxes(w)[0].attributes('disabled')).toBeUndefined() // held read
    expect(boxes(w)[1].attributes('disabled')).toBeUndefined() // on already, may be turned off
    expect(boxes(w)[2].attributes('disabled')).toBeDefined() // delete not held
    expect(boxes(w)[3].attributes('disabled')).toBeUndefined() // user read held
  })

  it('keeps a box the editor turned off enabled until saved, so the click can be undone', async () => {
    own({})
    const w = mountMatrix()
    await flushPromises()
    await boxes(w)[1].trigger('click')
    expect(boxes(w)[1].attributes('data-state')).toBe('unchecked')
    expect(boxes(w)[1].attributes('disabled')).toBeUndefined()
    await boxes(w)[1].trigger('click')
    expect(boxes(w)[1].attributes('data-state')).toBe('checked')
  })

  it('explains a disabled box accessibly and keeps the default cursor', async () => {
    own({})
    const w = mountMatrix()
    await flushPromises()
    const box = boxes(w)[0]
    expect(box.attributes('disabled')).toBeDefined()
    expect(box.classes().includes('disabled:cursor-default')).toBe(true)
    expect(box.classes().some((c) => c.includes('not-allowed'))).toBe(false)
    const id = box.attributes('aria-describedby')!
    expect(id).toBeTruthy()
    expect(w.get(`#${id}`).text()).toBe(en.rbac.grantCeilingHint)
  })

  it('leaves a super-admin editor unrestricted', async () => {
    own({}, true)
    const w = mountMatrix()
    await flushPromises()
    expect(boxes(w).filter((b) => b.attributes('disabled') !== undefined)).toHaveLength(2) // adminOnly write+delete
    expect(w.find(`[aria-describedby]`).exists()).toBe(false)
  })

  it('in create mode every box the editor does not hold is disabled', async () => {
    own({ article: { ...none, delete: true } })
    const w = mountMatrix({ createMode: true })
    await flushPromises()
    expect(boxes(w)[0].attributes('disabled')).toBeDefined()
    expect(boxes(w)[2].attributes('disabled')).toBeUndefined()
  })
})
