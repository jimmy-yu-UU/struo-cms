import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import MediaDetailDialog from './MediaDetailDialog.vue'
import { itemsApi } from '../../api/itemsApi'
import { filesApi } from '../../api/filesApi'
import { ApiError } from '../../api/apiClient'
import { useSchemaStore } from '../../stores/schemaStore'
import { useLanguageStore } from '../../stores/languageStore'
import zhTW from '../../locales/zh-TW'
import en from '../../locales/en'

const confirmRequire = vi.fn<(req: unknown) => Promise<boolean>>(() => Promise.resolve(true))
vi.mock('@/composables/useConfirm', () => ({ useConfirm: () => ({ require: confirmRequire }) }))
const toastAdd = vi.fn()
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

const i18n = createI18n({
  legacy: false, locale: 'en', fallbackLocale: 'en',
  messages: { en: { media: {
    detailTitle: 'File details',
    detailDescription: "Review this file's preview and metadata, and edit its title or alt text.",
    fieldTitle: 'Title', fieldAlt: 'Alt text', fileUrl: 'File URL',
    copyUrl: 'Copy URL', urlCopied: 'URL copied', copyFailed: 'Could not copy URL',
    statusPublished: 'Published', statusPublishedHint: 'Anyone with the link', statusDraftHint: 'Writers only', statusUnsaved: 'Not saved yet',
    save: 'Save', saving: 'Saving…', delete: 'Delete file', saveConflict: 'Changed elsewhere', reloadLatest: 'Reload latest', saveFailed: 'Save failed',
    colType: 'Type', colSize: 'Size', colDimensions: 'Dimensions', colUploaded: 'Uploaded',
    folderField: 'Folder', folderUncategorized: 'Uncategorized',
  }, confirm: {
    softDeleteHeader: 'Move to trash', softDeleteMessage: 'Move this item to trash? You can restore it later.',
    hardDeleteHeader: 'Confirm delete', hardDeleteMessage: 'Delete this item? This cannot be undone.',
  }, fields: {
    selectAnItem: 'Select an item', namePairSeparator: ': ',
  } } },
})

function sentTranslations(spy: { mock: { calls: unknown[][] } }, call: number): Record<string, unknown> {
  return (spy.mock.calls[call][2] as { translations: Record<string, unknown> }).translations
}

const fileMeta = {
  name: 'file', label: 'File',
  fields: [
    { name: 'fileName', label: 'File Name', interface: 'text', required: false, searchable: true, sortable: false, readOnly: true, hidden: false, translatable: false, sort: 1, isSystem: false },
    { name: 'contentType', label: 'Content Type', interface: 'text', required: false, searchable: false, sortable: false, readOnly: true, hidden: false, translatable: false, sort: 2, isSystem: false },
    { name: 'size', label: 'Size', interface: 'number', required: false, searchable: false, sortable: false, readOnly: true, hidden: false, translatable: false, sort: 3, isSystem: false },
    { name: 'status', label: 'Status', interface: 'select', required: false, searchable: false, sortable: false, readOnly: false, hidden: false, translatable: false, sort: 6, isSystem: false },
    { name: 'title', label: 'Title', interface: 'text', required: false, searchable: true, sortable: false, readOnly: false, hidden: false, translatable: true, sort: 1, isSystem: false },
    { name: 'alt', label: 'Alt', interface: 'text', required: false, searchable: false, sortable: false, readOnly: false, hidden: false, translatable: true, sort: 2, isSystem: false },
  ],
  // The real `file` collection DOES declare this relation (verified against
  // src/Struo.Infrastructure/Files/File.cs, the metadata scanner, and /api/schema) -- an empty
  // `relations: []` fixture here would make buildItemPayload's relations loop never execute at
  // all, silently hiding the exact bug this dialog's folder-removal introduced: parseItemToForm
  // reads `item[rel.name]` dynamically off `meta.relations`, so with this relation present and no
  // `deep` expansion on the GET, it would populate `model.relations.folder = null` regardless of
  // the removed widget, and buildItemPayload would then emit `folderId: null` on every save.
  relations: [
    { name: 'folder', label: 'Folder', kind: 'manyToOne', targetCollection: 'mediaFolder', interface: 'treeSelect', foreignKey: 'folderId', displayTemplate: null, editable: true, selfReferencing: false },
  ],
}

function seedStores() {
  const schema = useSchemaStore()
  schema.collections = [fileMeta as never]
  schema.loaded = true
  const lang = useLanguageStore()
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }, { code: 'zh-TW', name: '繁中', isDefault: false }]
  lang.loaded = true
}

const item = {
  id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 1024, width: 800, height: 600, status: 'published',
  createdAt: '2026-07-01T00:00:00Z', version: 3,
  translations: { en: { title: 'Hello', alt: 'An image' }, 'zh-TW': { title: '', alt: '' } },
}

type MountFile = { id: string; fileName: string; contentType: string; size: number } | null

function mountDialog(overrides: { file?: MountFile; canWrite?: boolean; canDelete?: boolean } = {}, plugin: typeof i18n = i18n,
  attachTo?: HTMLElement) {
  return mount(MediaDetailDialog, {
    attachTo,
    props: {
      file: { id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 1024 },
      canWrite: true,
      canDelete: true,
      ...overrides,
    },
    global: {
      plugins: [plugin],
      // reka's portal wrapper is itself named Teleport and collides with VTU's stub, dropping the
      // whole dialog body. Nothing here asserts against document.body, so the in-tree render is fine.
      stubs: { teleport: true },
      renderStubDefaultSlot: true,
    },
  })
}

describe('MediaDetailDialog', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    confirmRequire.mockReset(); confirmRequire.mockResolvedValue(true)
    toastAdd.mockClear()
    seedStores()
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: vi.fn().mockResolvedValue(undefined) },
      configurable: true,
    })
  })

  it('loads the item and exposes a per-locale model', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    // This dialog does not edit folder assignment, so it has no reason to request the `deep:
    // ['folder']` expansion -- a regression that brings that param back would be a sign
    // dead folder-reading code crept back in alongside it.
    expect(itemsApi.get).toHaveBeenCalledWith('file', 'f1')
    const vm = w.vm as unknown as { model: { translations: Record<string, Record<string, unknown>>; version?: number } }
    expect(vm.model.translations.en.title).toBe('Hello')
    expect(vm.model.version).toBe(3)
  })

  it('lists the content type beside the other file facts, cut with an ellipsis and carrying a title', async () => {
    const long = 'application/vnd.openxmlformats-officedocument.wordprocessingml.document'
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ ...item, contentType: long } as never)
    const w = mountDialog()
    await flushPromises()
    const facts = w.findAll('.md-kv').filter((row) => row.text().startsWith('Type'))
    expect(facts).toHaveLength(1)
    const value = facts[0].get('b')
    expect(value.text()).toBe(long)
    expect(value.attributes('title')).toBe(long)
    expect(value.classes()).toContain('md-kv-value')
    const rows = w.findAll('.md-kv').map((row) => row.get('span').text())
    expect(rows.slice(0, 4)).toEqual(['Type', 'Dimensions', 'Size', 'Uploaded'])
  })

  it('saves via itemsApi.update with a payload including version, then emits saved', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
    const w = mountDialog()
    await flushPromises()
    await (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    expect(update).toHaveBeenCalledWith('file', 'f1', expect.objectContaining({ version: 3 }))
    expect(w.emitted('saved')).toBeTruthy()
  })

  it('shows a conflict message on 409 VERSION_CONFLICT and does not emit saved', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    vi.spyOn(itemsApi, 'update').mockRejectedValue(new ApiError(409, 'conflict', 'VERSION_CONFLICT'))
    const w = mountDialog()
    await flushPromises()
    await (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    expect((w.vm as unknown as { conflict: boolean }).conflict).toBe(true)
    expect(w.emitted('saved')).toBeFalsy()
  })

  it('preserves per-locale edits when switching locales, then saves both in the payload', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
    const w = mountDialog()
    await flushPromises()
    const vm = w.vm as unknown as {
      setField: (n: string, v: string) => void
      activeLocale: string
      model: { translations: Record<string, Record<string, unknown>> }
      onSave: () => Promise<void>
    }

    vm.activeLocale = 'en'
    await w.vm.$nextTick()
    vm.setField('title', 'Hello EN')
    await w.vm.$nextTick()

    vm.activeLocale = 'zh-TW'
    await w.vm.$nextTick()
    vm.setField('title', '哈囉')
    await w.vm.$nextTick()

    expect(vm.model.translations.en.title).toBe('Hello EN')
    expect(vm.model.translations['zh-TW'].title).toBe('哈囉')

    await vm.onSave()
    await flushPromises()

    expect(update).toHaveBeenCalledWith('file', 'f1', expect.objectContaining({
      translations: expect.objectContaining({
        en: expect.objectContaining({ title: 'Hello EN' }),
        'zh-TW': expect.objectContaining({ title: '哈囉' }),
      }),
    }))
  })

  it('recovers from 409 by refreshing the version while preserving edits, so a second save succeeds', async () => {
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValueOnce(item as never) // initial load
      .mockResolvedValueOnce({ ...item, version: 5 } as never) // recovery refetch
    const update = vi.spyOn(itemsApi, 'update')
      .mockRejectedValueOnce(new ApiError(409, 'conflict', 'VERSION_CONFLICT'))
      .mockResolvedValueOnce({} as never)
    const w = mountDialog()
    await flushPromises()
    const vm = w.vm as unknown as {
      setField: (n: string, v: string) => void
      activeLocale: string
      model: { version?: number; translations: Record<string, Record<string, unknown>> }
      onSave: () => Promise<void>
      conflict: boolean
    }

    vm.activeLocale = 'en'
    await w.vm.$nextTick()
    vm.setField('title', 'Edited Title')
    await w.vm.$nextTick()

    await vm.onSave()
    await flushPromises()

    // conflict recovery: version refreshed, edits preserved, no data loss
    expect(vm.conflict).toBe(true)
    expect(vm.model.version).toBe(5)
    expect(vm.model.translations.en.title).toBe('Edited Title')
    expect(get).toHaveBeenCalledTimes(2)

    // a subsequent save now sends the fresh version and succeeds
    await vm.onSave()
    await flushPromises()

    expect(update).toHaveBeenLastCalledWith('file', 'f1', expect.objectContaining({
      version: 5,
      translations: expect.objectContaining({ en: expect.objectContaining({ title: 'Edited Title' }) }),
    }))
    expect(w.emitted('saved')).toBeTruthy()
  })

  it('copies the file URL and shows a success toast', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    await (w.vm as unknown as { onCopyUrl: () => Promise<void> }).onCopyUrl()
    expect(navigator.clipboard.writeText).toHaveBeenCalledWith(expect.stringContaining('f1'))
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'success', summary: 'URL copied' }))
  })

  it('shows a failure toast when the clipboard write rejects, instead of failing silently', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValue(new Error('denied'))
    const w = mountDialog()
    await flushPromises()
    await (w.vm as unknown as { onCopyUrl: () => Promise<void> }).onCopyUrl()
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: 'Could not copy URL' }))
  })

  it('disables the Title/Alt inputs while loading, not just when read-only', async () => {
    let resolveGet!: (v: unknown) => void
    vi.spyOn(itemsApi, 'get').mockReturnValue(new Promise((r) => (resolveGet = r)) as never)
    const w = mountDialog()
    // Synchronous portion of load() (up to its first await) has already run as part of mount, so
    // the initial render reflects loading === true before we resolve the pending itemsApi.get.
    const inputs = w.findAll('input[data-slot="input"]')
    // The two per-locale text inputs (title, alt) are the first two vendored Input instances
    // rendered. Vue renders a `true` boolean attribute as the empty string (`disabled=""`), so
    // assert presence rather than truthiness.
    expect(inputs[0].attributes('disabled')).toBe('')
    resolveGet(item)
    await flushPromises()
    expect(w.findAll('input[data-slot="input"]')[0].attributes('disabled')).toBeFalsy()
  })

  it('renders the vendored dialog and inputs', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    // MediaLibraryView mounts this dialog unconditionally with :file="selected", and `selected`
    // starts null -- taking that same null-then-real transition here (instead of a prop that is
    // already non-null at setup) matches the real initial-mount path.
    const w = mountDialog({ file: null })
    await flushPromises()
    await w.setProps({ file: { id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 1024 } })
    await flushPromises()
    expect(w.find('[data-slot="dialog-title"]').exists()).toBe(true)
    // Title, Alt and the read-only File URL.
    const inputs = () => w.findAll('[data-slot="input"]')
    expect(inputs()).toHaveLength(3)
    const fileUrlInput = () => inputs()[2].element as HTMLInputElement
    expect(fileUrlInput().value).toContain('f1')
    expect(inputs()[2].attributes('readonly')).toBe('')

    // The dialog stays open across this second file (both props.file values are non-null, so
    // reka's Presence never unmounts/remounts DialogScrollContent) -- a `defaultValue`-only
    // binding would leave the URL box showing 'f1' forever once the user switches files without
    // closing the dialog in between.
    await w.setProps({ file: { id: 'f2', fileName: 'b.png', contentType: 'image/png', size: 2048 } })
    await flushPromises()
    expect(fileUrlInput().value).toContain('f2')
  })

  it('switches locale through a ToggleGroup and ignores its deselect emit', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    expect(w.find('[data-slot="toggle-group"]').exists()).toBe(true)
    const items = () => w.findAll('[data-slot="toggle-group-item"]')
    // 'en' is the default locale, so it starts pressed; 'zh-TW' does not.
    expect(items()[0].attributes('data-state')).toBe('on')
    expect(items()[1].attributes('data-state')).toBe('off')

    const vm = w.vm as unknown as { activeLocale: string; onLocaleToggle: (v: unknown) => void }
    vm.onLocaleToggle('zh-TW')
    await flushPromises()
    expect(vm.activeLocale).toBe('zh-TW')
    // The ToggleGroup's :model-value must actually be wired to activeLocale, not just the exposed
    // ref changing underneath a control that stopped tracking it.
    expect(items()[0].attributes('data-state')).toBe('off')
    expect(items()[1].attributes('data-state')).toBe('on')

    // reka's single-type ToggleGroup emits undefined when the pressed item is clicked again, and a
    // locale switcher has no "no locale" state to fall into.
    vm.onLocaleToggle(undefined)
    await flushPromises()
    expect(vm.activeLocale).toBe('zh-TW')
    expect(items()[1].attributes('data-state')).toBe('on')
  })

  it('reflects the stored Title and Alt, including a model replacement after mount', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    const titleInput = () => w.findAll('input[data-slot="input"]')[0].element as HTMLInputElement
    const altInput = () => w.findAll('input[data-slot="input"]')[1].element as HTMLInputElement
    expect(titleInput().value).toBe('Hello')
    expect(altInput().value).toBe('An image')
    // ItemFormView-style recovery replaces the whole model; an uncontrolled input would keep its
    // own stale state through that and the next save would write the stale value.
    const vm = w.vm as unknown as { setField: (n: 'title' | 'alt', v: string) => void }
    vm.setField('title', 'Replaced')
    vm.setField('alt', 'Replaced alt')
    await flushPromises()
    expect(titleInput().value).toBe('Replaced')
    expect(altInput().value).toBe('Replaced alt')
  })

  it('swaps the Save label while saving, since ui/button has no loading prop, and disables the button too', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    const saveButton = () => w.findAll('button').find((b) => b.text() === 'Save' || b.text() === 'Saving…')
    expect((w.vm as unknown as { saveLabel: string }).saveLabel).toBe('Save')
    expect(saveButton()?.attributes('disabled')).toBeFalsy()
    let release!: () => void
    vi.spyOn(itemsApi, 'update').mockReturnValue(new Promise((r) => { release = () => r(item as never) }) as never)
    const pending = (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    expect((w.vm as unknown as { saveLabel: string }).saveLabel).toBe('Saving…')
    // ui/button has no `loading` prop, so double-submit protection on this versioned write comes
    // entirely from :disabled -- without it a second click re-enters onSave with the same version
    // and produces a spurious conflict.
    expect(saveButton()?.attributes('disabled')).toBe('')
    release()
    await pending
  })

  it('a second onSave while one is in flight sends no second update', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    let release!: () => void
    const update = vi.spyOn(itemsApi, 'update').mockReturnValue(new Promise((r) => { release = () => r(item as never) }) as never)
    const onSave = (w.vm as unknown as { onSave: () => Promise<void> }).onSave
    const first = onSave()
    await flushPromises()
    await onSave()
    expect(update).toHaveBeenCalledTimes(1)
    release()
    await first
  })

  it('gives every dialog button an explicit type="button"', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    const buttons = w.findAll('button')
    expect(buttons.length).toBeGreaterThan(0)
    buttons.forEach((b) => expect(b.attributes('type')).toBe('button'))
  })

  it('labels the file URL input by for/id, with the copy button outside the label', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    const input = w.get('input[readonly]')
    const label = w.get(`label[for="${input.attributes('id')}"]`)
    expect(label.text()).toBe('File URL')
    expect(label.findAll('button, input')).toHaveLength(0)
    const copy = w.findAll('button').find((b) => b.attributes('aria-label') === 'Copy URL')!
    expect(copy.element.closest('label')).toBeNull()
  })

  it('renders distinct lucide icons for delete and copy-url, not swapped', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    const buttons = w.findAll('button')
    const deleteButton = buttons.find((b) => b.text().includes('Delete file'))
    const copyButton = buttons.find((b) => b.attributes('aria-label') === 'Copy URL')
    expect(deleteButton?.find('.lucide-trash-2').exists()).toBe(true)
    expect(deleteButton?.find('.lucide-copy').exists()).toBe(false)
    expect(copyButton?.find('.lucide-copy').exists()).toBe(true)
    expect(copyButton?.find('.lucide-trash-2').exists()).toBe(false)
  })

  it('deletes only when the confirmation resolves true', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const remove = vi.spyOn(filesApi, 'remove').mockResolvedValue(undefined as never)
    confirmRequire.mockResolvedValueOnce(false)
    const w = mountDialog()
    await flushPromises()
    await (w.vm as unknown as { onDelete: () => Promise<void> }).onDelete()
    expect(remove).not.toHaveBeenCalled()
    confirmRequire.mockResolvedValueOnce(true)
    await (w.vm as unknown as { onDelete: () => Promise<void> }).onDelete()
    await flushPromises()
    expect(remove).toHaveBeenCalledWith('f1')
    expect(w.emitted('deleted')).toBeTruthy()
  })

  it('requests the soft-delete confirm copy before trashing', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    vi.spyOn(filesApi, 'remove').mockResolvedValue(undefined as never)
    const w = mountDialog()
    await flushPromises()
    await (w.vm as unknown as { onDelete: () => Promise<void> }).onDelete()
    await flushPromises()
    // The dialog's delete action trashes (filesApi.remove defaults to soft-delete), so its confirm
    // copy must match -- not the hard-delete "cannot be undone" copy.
    expect(confirmRequire).toHaveBeenCalledWith(expect.objectContaining({
      header: 'Move to trash',
      message: 'Move this item to trash? You can restore it later.',
    }))
  })

  it('mounts no local confirmation dialog', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    // The store-backed host in AppShell is the only confirmation host in the app, so this
    // component must not mount its own: a second host bound to that same store renders one
    // confirmation twice, and any other local dialog is a second confirmation surface.
    expect(w.findComponent({ name: 'AlertDialog' }).exists()).toBe(false)
  })

  // Folder assignment lives in the media library's drag-and-drop / "Move to…" context menu / batch
  // move -- this dialog renders no folder picker and never reads or writes folderId.
  it('renders no folder picker of any kind', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    expect(w.findComponent({ name: 'TreeSelect' }).exists()).toBe(false)
    // Asserted against the picker specifically (the exact remaining field labels), not a blanket
    // "'Folder' appears nowhere in the dialog" check -- that would also fail on unrelated future
    // copy that happens to contain the word.
    const fieldLabels = w.findAll('.md-field > span, .md-field > label').map((s) => s.text())
    expect(fieldLabels).toEqual(['Title', 'Alt text', 'File URL'])
  })

  it('never calls itemsApi.list (no mediafolder fetch left to drive a picker that no longer exists)', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    // Rejects immediately instead of falling through to a real API layer -- a regression that
    // reintroduces a list() call should fail loudly here, not silently succeed against whatever
    // itemsApi.list happens to resolve to when unmocked.
    const list = vi.spyOn(itemsApi, 'list')
      .mockImplementation(() => Promise.reject(new Error('itemsApi.list should not be called by MediaDetailDialog')))
    mountDialog()
    await flushPromises()
    expect(list).not.toHaveBeenCalled()
  })

  // THE regression this dialog's folder-picker removal must not reintroduce: the items API never
  // returns a flat `folderId` column outside `deep` expansion, so if a save payload ever included
  // `folderId` again (even as `null`) it would silently unfile the item on every save from this
  // dialog. Asserting the key is entirely ABSENT -- not merely falsy -- is what actually catches a
  // `folderId: null` regression; `expect(payload.folderId).toBeFalsy()` would pass right through it.
  //
  // This is only a meaningful guard because `fileMeta.relations` above declares the REAL `folder`
  // relation (matching the live schema) -- an empty `relations: []` fixture would make
  // buildItemPayload's relations loop never execute, making this assertion pass vacuously
  // regardless of whether the dialog's own `relations: {}` override is present.
  it('sends no folderId key at all in the update payload', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
    const w = mountDialog()
    await flushPromises()
    const vm = w.vm as unknown as { onSave: () => Promise<void> }
    await vm.onSave()
    await flushPromises()
    expect(update).toHaveBeenCalledTimes(1)
    const payload = update.mock.calls[0][2] as Record<string, unknown>
    expect('folderId' in payload).toBe(false)
  })

  // Restores the data-loss regression guard the pre-removal dialog carried (there under the name
  // "preserves a filed file's folder on save") in the form that now fits: even if the GET response
  // happens to carry a `folder` object (e.g. some other change reintroduces `deep` without
  // reintroducing this dialog's own folder-editing UI), `relations: {}` must still neutralise it --
  // the dialog has no UI path to express a folder choice, so it must never derive one.
  it('sends no folderId even when the GET response happens to include folder data (data-loss regression guard)', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue({ ...item, folder: { id: 'b', name: 'Child B' } } as never)
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
    const w = mountDialog()
    await flushPromises()
    const vm = w.vm as unknown as { onSave: () => Promise<void> }
    await vm.onSave()
    await flushPromises()
    const payload = update.mock.calls[0][2] as Record<string, unknown>
    expect('folderId' in payload).toBe(false)
  })

  it('describes the preview with the file alt text, or the file name when it has none', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const w = mountDialog()
    await flushPromises()
    expect(w.get('.md-preview img').attributes('alt')).toBe('An image')

    vi.spyOn(itemsApi, 'get').mockResolvedValue({ ...item, translations: { en: { title: 'Hello', alt: '' }, 'zh-TW': { title: '', alt: '' } } } as never)
    const empty = mountDialog()
    await flushPromises()
    expect(empty.get('.md-preview img').attributes('alt')).toBe('a.png')
  })

  // reka points DialogContent's aria-describedby at a DialogDescription id whether or not one is
  // rendered, and warns on mount when nothing in the document carries that id -- so the warning is
  // not cosmetic: without a description, assistive tech follows a dangling reference.
  //
  // Mounted attached, unlike every other test in this file, and that is load-bearing: reka resolves
  // the id with document.getElementById, which cannot see a detached wrapper. Mounted the usual way
  // this assertion fails whether or not the description exists, so it would prove nothing.
  it('renders a description, so reka does not warn about a dangling aria-describedby', async () => {
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    const container = document.body.appendChild(document.createElement('div'))
    const w: VueWrapper = mount(MediaDetailDialog, {
      props: { file: { id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 1024 }, canWrite: true, canDelete: true },
      global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
      attachTo: container,
    })
    await flushPromises()
    const messages = warn.mock.calls.map((c) => c.map(String).join(' '))
    expect(messages.filter((m) => m.includes('Missing `Description`'))).toEqual([])
    w.unmount()
    container.remove()
  })

  describe('visibility switch', () => {
    const findSwitch = (w: VueWrapper) => w.find('[role="switch"]')

    it('reflects the loaded status', async () => {
      vi.spyOn(itemsApi, 'get').mockResolvedValue({ ...item, status: 'draft' } as never)
      const w = mountDialog()
      await flushPromises()
      expect(findSwitch(w).attributes('aria-checked')).toBe('false')
    })

    it('sends the new status with the version on Save and reflects it', async () => {
      vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
      const w = mountDialog()
      await flushPromises()
      expect(findSwitch(w).attributes('aria-checked')).toBe('true')
      expect(w.text()).not.toContain('Not saved yet')
      await findSwitch(w).trigger('click')
      await flushPromises()
      expect(findSwitch(w).attributes('aria-checked')).toBe('false')
      expect(w.text()).toContain('Not saved yet')
      await w.findAll('button').find((b) => b.text() === 'Save')!.trigger('click')
      await flushPromises()
      expect(update).toHaveBeenCalledWith('file', 'f1', expect.objectContaining({ status: 'draft', version: 3 }))
    })

    it('is disabled for a read-only user', async () => {
      vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
      const w = mountDialog({ canWrite: false })
      await flushPromises()
      expect(findSwitch(w).attributes('disabled')).toBeDefined()
      expect(w.findAll('button').some((b) => b.text() === 'Save')).toBe(false)
    })
  })

  describe('out-of-order loads', () => {
    function deferred<T>() {
      let resolve!: (v: T) => void
      let reject!: (e: unknown) => void
      const promise = new Promise<T>((res, rej) => { resolve = res; reject = rej })
      return { promise, resolve, reject }
    }
    const fileB = { id: 'f2', fileName: 'b.png', contentType: 'image/png', size: 2048 }
    const itemB = { ...item, id: 'f2', fileName: 'b.png', version: 7, translations: { en: { title: 'Bee', alt: 'B image' }, 'zh-TW': { title: '', alt: '' } } }
    type Vm = {
      model: { version?: number; translations: Record<string, Record<string, unknown>> }
      onSave: () => Promise<void>
      canSave: boolean
      conflict: boolean
    }

    it('shows the newer file when the earlier load resolves last, and saves onto it', async () => {
      const a = deferred<typeof item>()
      const b = deferred<typeof itemB>()
      vi.spyOn(itemsApi, 'get').mockImplementation((_c: string, id: string) => (id === 'f1' ? a.promise : b.promise) as never)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
      const w = mountDialog()
      await flushPromises()
      await w.setProps({ file: fileB })
      await flushPromises()
      b.resolve(itemB)
      await flushPromises()
      a.resolve(item)
      await flushPromises()
      const vm = w.vm as unknown as Vm
      expect(vm.model.translations.en.title).toBe('Bee')
      expect(vm.model.version).toBe(7)
      await vm.onSave()
      await flushPromises()
      expect(update).toHaveBeenCalledTimes(1)
      expect(update).toHaveBeenCalledWith('file', 'f2', expect.objectContaining({ version: 7 }))
    })

    it('clears the previous file and refuses to save while the next one is loading', async () => {
      const b = deferred<typeof itemB>()
      vi.spyOn(itemsApi, 'get').mockImplementation((_c: string, id: string) => (id === 'f1' ? Promise.resolve(item) : b.promise) as never)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
      const w = mountDialog()
      await flushPromises()
      const vm = w.vm as unknown as Vm
      expect(vm.canSave).toBe(true)
      await w.setProps({ file: fileB })
      await flushPromises()
      expect(vm.model.translations.en).toBeUndefined()
      expect(vm.canSave).toBe(false)
      expect(w.findAll('button').find((x) => x.text() === 'Save')!.attributes('disabled')).toBeDefined()
      await vm.onSave()
      expect(update).not.toHaveBeenCalled()
      b.resolve(itemB)
      await flushPromises()
      expect(vm.canSave).toBe(true)
    })

    it('does not touch the new file when a conflict recovery resolves after a file switch', async () => {
      const recovery = deferred<typeof item>()
      let getCallsForF1 = 0
      vi.spyOn(itemsApi, 'get').mockImplementation(((_c: string, id: string) => {
        if (id === 'f2') return Promise.resolve(itemB)
        return getCallsForF1++ === 0 ? Promise.resolve(item) : recovery.promise
      }) as never)
      vi.spyOn(itemsApi, 'update').mockRejectedValue(new ApiError(409, 'conflict', 'VERSION_CONFLICT'))
      const w = mountDialog()
      await flushPromises()
      const vm = w.vm as unknown as Vm
      void vm.onSave()
      await flushPromises()
      await w.setProps({ file: fileB })
      await flushPromises()
      expect(vm.model.version).toBe(7)
      recovery.resolve({ ...item, version: 99 })
      await flushPromises()
      expect(vm.model.version).toBe(7)
      expect(vm.model.translations.en.title).toBe('Bee')
    })

    it('refreshes the list but keeps the dialog open when a save finishes after a file switch', async () => {
      const upd = deferred<unknown>()
      vi.spyOn(itemsApi, 'get').mockImplementation(((_c: string, id: string) => Promise.resolve(id === 'f1' ? item : itemB)) as never)
      vi.spyOn(itemsApi, 'update').mockReturnValue(upd.promise as never)
      const w = mountDialog()
      await flushPromises()
      void (w.vm as unknown as Vm).onSave()
      await flushPromises()
      await w.setProps({ file: fileB })
      await flushPromises()
      upd.resolve({})
      await flushPromises()
      expect(w.emitted('saved')).toBeTruthy()
      expect(w.emitted('close')).toBeFalsy()
    })
  })

  describe('cleared locale', () => {
    const withZh = { ...item, translations: { en: { title: 'Hello', alt: 'An image' }, 'zh-TW': { title: 'zh', alt: '' } } }
    async function open() {
      vi.spyOn(itemsApi, 'get').mockResolvedValue(withZh as never)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
      const w = mountDialog()
      await flushPromises()
      const vm = w.vm as unknown as { setField: (n: string, v: string) => void; activeLocale: string; onSave: () => Promise<void> }
      return { update, vm, w }
    }

    it('sends null for a non-default locale cleared since load', async () => {
      const { update, vm, w } = await open()
      vm.activeLocale = 'zh-TW'
      await w.vm.$nextTick()
      vm.setField('title', '')
      await vm.onSave()
      expect(sentTranslations(update, 0)['zh-TW']).toBeNull()
    })

    it('sends an emptied default locale as an entry with its serialized values, never as null', async () => {
      const { update, vm, w } = await open()
      vm.activeLocale = 'en'
      await w.vm.$nextTick()
      vm.setField('title', '')
      vm.setField('alt', '')
      await vm.onSave()
      expect(sentTranslations(update, 0).en).toEqual({ title: '', alt: '' })
      expect(sentTranslations(update, 0)['zh-TW']).not.toBeNull()
    })
  })
})

describe('MediaDetailDialog save conflict', () => {
  type ConflictVm = {
    model: { version?: number; translations: Record<string, Record<string, unknown>> }
    conflict: boolean
    loading: boolean
    onSave: () => Promise<void>
    setField: (n: string, v: string) => void
  }
  function deferred<T>() {
    let resolve!: (v: T) => void
    const promise = new Promise<T>((res) => { resolve = res })
    return { promise, resolve }
  }
  const fileB = { id: 'f2', fileName: 'b.png', contentType: 'image/png', size: 2048 }
  const itemB = { ...item, id: 'f2', fileName: 'b.png', version: 7, translations: { en: { title: 'Bee', alt: 'B image' }, 'zh-TW': { title: '', alt: '' } } }
  const conflictErr = () => new ApiError(409, 'conflict', 'VERSION_CONFLICT')
  const realI18n = (locale: 'en' | 'zh-TW') => createI18n({
    legacy: false, locale, fallbackLocale: 'en', messages: { en, 'zh-TW': zhTW } as never,
  }) as unknown as typeof i18n

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    seedStores()
  })

  async function mountConflicted(plugin: typeof i18n = i18n) {
    const get = vi.spyOn(itemsApi, 'get')
      .mockResolvedValueOnce(item as never)
      .mockResolvedValue({ ...item, version: 5, translations: { en: { title: 'Server', alt: 'S' }, 'zh-TW': { title: '', alt: '' } } } as never)
    const update = vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictErr()).mockResolvedValue({} as never)
    const w = mountDialog({}, plugin)
    await flushPromises()
    const vm = w.vm as unknown as ConflictVm
    vm.setField('title', 'Mine')
    await vm.onSave()
    await flushPromises()
    return { w, vm, get, update }
  }

  it('moves focus to the conflict notice, inside the dialog, after a 409', async () => {
    const container = document.body.appendChild(document.createElement('div'))
    const get = vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
    vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictErr())
    const w = mountDialog({}, i18n, container)
    await flushPromises()
    const vm = w.vm as unknown as ConflictVm
    vm.setField('title', 'Mine')
    await vm.onSave()
    await flushPromises()
    const notice = w.get('.md-conflict')
    expect(notice.attributes('tabindex')).toBe('-1')
    expect(document.activeElement).toBe(notice.element)
    expect(get).toHaveBeenCalled()
    w.unmount()
    container.remove()
  })

  it('shows the overwrite notice (zh-TW) with a reload button after a 409', async () => {
    const { w } = await mountConflicted(realI18n('zh-TW'))
    const notice = w.get('.md-conflict')
    expect(notice.text()).toContain(zhTW.media.saveConflict)
    expect(zhTW.media.saveConflict).toContain('覆寫')
    expect(notice.get('button').text()).toBe(zhTW.media.reloadLatest)
  })

  it('states the overwrite and the reload option in English', async () => {
    const { w } = await mountConflicted(realI18n('en'))
    const notice = w.get('.md-conflict')
    expect(notice.text()).toContain(en.media.saveConflict)
    expect(notice.text()).toMatch(/overwrite/i)
    expect(notice.text()).toMatch(/reload/i)
    expect(notice.get('button').text()).toBe(en.media.reloadLatest)
  })

  it('Reload latest discards the draft, adopts the refetched copy and clears conflict and dirty state', async () => {
    const { w, vm, get, update } = await mountConflicted()
    expect(vm.conflict).toBe(true)
    expect(vm.model.translations.en.title).toBe('Mine')
    await w.get('.md-conflict button').trigger('click')
    await flushPromises()
    expect(get).toHaveBeenCalledTimes(3)
    expect(vm.conflict).toBe(false)
    expect(vm.model.translations.en.title).toBe('Server')
    expect(vm.model.version).toBe(5)
    expect(w.find('.md-conflict').exists()).toBe(false)
    // clean again: a save sends the server copy unchanged at the refetched version
    await vm.onSave()
    await flushPromises()
    expect(update).toHaveBeenLastCalledWith('file', 'f1', expect.objectContaining({ version: 5 }))
    expect(sentTranslations(update, 1).en).toEqual({ title: 'Server', alt: 'S' })
  })

  it('keeps the draft and the form populated while the reload is in flight', async () => {
    const { w, vm, get } = await mountConflicted()
    const pending = deferred<typeof item>()
    get.mockReturnValue(pending.promise as never)
    await w.get('.md-conflict button').trigger('click')
    await flushPromises()
    expect(vm.loading).toBe(true)
    expect(vm.model.translations.en.title).toBe('Mine')
    expect((w.get('input').element as HTMLInputElement).value).toBe('Mine')
    expect(w.find('.md-conflict').exists()).toBe(true)
    pending.resolve({ ...item, version: 8, translations: { en: { title: 'Fresh', alt: 'F' }, 'zh-TW': { title: '', alt: '' } } })
    await flushPromises()
    expect(vm.model.translations.en.title).toBe('Fresh')
    expect(vm.model.version).toBe(8)
    expect(vm.conflict).toBe(false)
  })

  it('keeps the draft, the conflict notice and a retry when the reload fails, and a retry restores the form', async () => {
    const { w, vm, get } = await mountConflicted()
    get.mockRejectedValueOnce(new Error('network down'))
    await w.get('.md-conflict button').trigger('click')
    await flushPromises()
    expect(w.get('.md-error').text()).toContain('network down')
    expect(vm.model.translations.en.title).toBe('Mine')
    expect(vm.conflict).toBe(true)
    const retry = w.get('.md-conflict button')
    expect(retry.text()).toBe('Reload latest')
    get.mockResolvedValue({ ...item, version: 6, translations: { en: { title: 'Again', alt: 'A' }, 'zh-TW': { title: '', alt: '' } } } as never)
    await retry.trigger('click')
    await flushPromises()
    expect(w.find('.md-error').exists()).toBe(false)
    expect(w.find('.md-conflict').exists()).toBe(false)
    expect(vm.model.translations.en.title).toBe('Again')
    expect(vm.model.version).toBe(6)
  })

  describe('focus', () => {
    // A real click focuses the button, which is disabled while the reload runs: the browser then drops focus
    // to <body>. jsdom does not, so the test puts focus where the click leaves it and checks where it ends up.
    async function mountAttached() {
      const container = document.body.appendChild(document.createElement('div'))
      const get = vi.spyOn(itemsApi, 'get')
        .mockResolvedValueOnce(item as never)
        .mockResolvedValue({ ...item, version: 5 } as never)
      vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictErr())
      const w = mountDialog({}, i18n, container)
      await flushPromises()
      const vm = w.vm as unknown as ConflictVm
      vm.setField('title', 'Mine')
      await vm.onSave()
      await flushPromises()
      return { w, get, container }
    }
    const reloadButton = (w: Awaited<ReturnType<typeof mountAttached>>['w']) => w.get('.md-conflict button')

    it('is on the conflict notice while the reload runs, not on <body>', async () => {
      const { w, get, container } = await mountAttached()
      const pending = deferred<typeof item>()
      get.mockReturnValue(pending.promise as never)
      ;(reloadButton(w).element as HTMLElement).focus()
      await reloadButton(w).trigger('click')
      expect(document.activeElement).toBe(w.get('.md-conflict').element)
      pending.resolve({ ...item, version: 8 })
      await flushPromises()
      w.unmount()
      container.remove()
    })

    it('is on the error block when the reload fails', async () => {
      const { w, get, container } = await mountAttached()
      get.mockRejectedValueOnce(new Error('network down'))
      ;(reloadButton(w).element as HTMLElement).focus()
      await reloadButton(w).trigger('click')
      await flushPromises()
      const block = w.get('.md-error')
      expect(block.attributes('tabindex')).toBe('-1')
      expect(document.activeElement).toBe(block.element)
      w.unmount()
      container.remove()
    })

    it('is on the conflict notice as soon as a 409 shows it, before the latest copy is fetched', async () => {
      const container = document.body.appendChild(document.createElement('div'))
      const get = vi.spyOn(itemsApi, 'get').mockResolvedValueOnce(item as never)
      vi.spyOn(itemsApi, 'update').mockRejectedValueOnce(conflictErr())
      const w = mountDialog({}, i18n, container)
      await flushPromises()
      const vm = w.vm as unknown as ConflictVm
      vm.setField('title', 'Mine')
      const pending = deferred<typeof item>()
      get.mockReturnValue(pending.promise as never)
      const saving = vm.onSave()
      await flushPromises()
      expect(get).toHaveBeenCalledTimes(2)
      expect(document.activeElement).toBe(w.get('.md-conflict').element)
      pending.resolve({ ...item, version: 5 })
      await saving
      await flushPromises()
      expect(document.activeElement).toBe(w.get('.md-conflict').element)
      w.unmount()
      container.remove()
    })
  })

  it('switching to another file still clears the form before the new file arrives', async () => {
    const { w, vm } = await mountConflicted()
    const pending = deferred<typeof itemB>()
    vi.spyOn(itemsApi, 'get').mockReturnValue(pending.promise as never)
    await w.setProps({ file: fileB })
    await flushPromises()
    expect(vm.model.translations).toEqual({})
    expect(vm.conflict).toBe(false)
    pending.resolve({ ...itemB })
    await flushPromises()
    expect(vm.model.translations.en.title).toBe('Bee')
  })

  it('a reload that resolves after the file switched does not touch the new file', async () => {
    const reload = deferred<typeof item>()
    const { w, vm } = await mountConflicted()
    vi.spyOn(itemsApi, 'get').mockImplementation(((_c: string, id: string) =>
      id === 'f2' ? Promise.resolve({ ...itemB }) : reload.promise) as never)
    void w.get('.md-conflict button').trigger('click')
    await flushPromises()
    await w.setProps({ file: fileB })
    await flushPromises()
    reload.resolve({ ...item, version: 99 })
    await flushPromises()
    expect(vm.model.version).toBe(7)
    expect(vm.model.translations.en.title).toBe('Bee')
  })

  it('saving again after a 409 without reloading still overwrites with the adopted version', async () => {
    const { vm, update } = await mountConflicted()
    await vm.onSave()
    await flushPromises()
    expect(update).toHaveBeenLastCalledWith('file', 'f1', expect.objectContaining({
      version: 5,
      translations: expect.objectContaining({ en: expect.objectContaining({ title: 'Mine' }) }),
    }))
  })
})
