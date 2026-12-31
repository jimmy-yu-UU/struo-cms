import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import MediaDetailDialog from './MediaDetailDialog.vue'
import { itemsApi } from '../../api/itemsApi'
import { filesApi, type ReplacedFile } from '../../api/filesApi'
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
  messages: { en, 'zh-TW': zhTW } as never,
})

const textField = (name: string, translatable: boolean, readOnly = false) => ({
  name, label: name, interface: 'text', required: false, searchable: false, sortable: false,
  readOnly, hidden: false, translatable, sort: 1, isSystem: false,
})
const fileMeta = {
  name: 'file', label: 'File',
  fields: [
    textField('fileName', false, true), textField('contentType', false, true),
    { ...textField('size', false, true), interface: 'number' },
    { ...textField('status', false), interface: 'select' },
    textField('title', true), textField('alt', true),
  ],
  relations: [
    { name: 'folder', label: 'Folder', kind: 'manyToOne', targetCollection: 'mediaFolder', interface: 'treeSelect', foreignKey: 'folderId', displayTemplate: null, editable: true, selfReferencing: false },
  ],
}

function seedStores() {
  const schema = useSchemaStore()
  schema.collections = [fileMeta as never]
  schema.loaded = true
  const lang = useLanguageStore()
  lang.languages = [{ code: 'en', name: 'English', isDefault: true }]
  lang.loaded = true
}

const item = {
  id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 1024, width: 800, height: 600, status: 'published',
  createdAt: '2026-07-01T00:00:00Z', version: 3, translations: { en: { title: 'Hello', alt: 'An image' } },
}
const replaced: ReplacedFile = {
  id: 'f1', fileName: 'new.png', contentType: 'image/png', size: 4096, width: 2, height: 2,
  status: 'published', folderId: null, version: 4,
}
const rowOf = (over: Record<string, unknown> = {}) =>
  ({ id: 'f1', fileName: 'a.png', contentType: 'image/png', size: 1024, version: 3, ...over })

const containers: HTMLElement[] = []
function mountDialog(over: { file?: unknown; canWrite?: boolean; attach?: boolean } = {}) {
  // Focus is only observable in an attached tree.
  const container = over.attach ? document.body.appendChild(document.createElement('div')) : undefined
  if (container) containers.push(container)
  return mount(MediaDetailDialog, {
    attachTo: container,
    props: { file: (over.file ?? rowOf()) as never, canWrite: over.canWrite ?? true, canDelete: true },
    global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
  })
}
type Wrapper = ReturnType<typeof mountDialog>

const replaceButton = (w: Wrapper) => w.findAll('button').find((b) => /^Replac(e file|ing)/.test(b.text()))
const saveButton = (w: Wrapper) => w.findAll('button').find((b) => b.text() === 'Save' || b.text() === 'Saving…')!
const deleteButton = (w: Wrapper) => w.findAll('button').find((b) => b.text() === 'Delete file')!
const reloadButton = (w: Wrapper) => w.findAll('button').find((b) => b.text() === 'Reload latest')
const titleInput = (w: Wrapper) => w.findAll('input[data-slot="input"]')[0]

function deferred<T>() {
  let resolve!: (v: T) => void
  let reject!: (e: unknown) => void
  const promise = new Promise<T>((res, rej) => { resolve = res; reject = rej })
  return { promise, resolve, reject }
}

async function pick(w: Wrapper, file: File): Promise<void> {
  const input = w.find('input[type="file"]').element as HTMLInputElement
  Object.defineProperty(input, 'files', { value: [file], configurable: true })
  Object.defineProperty(input, 'value', { value: `C:\\fakepath\\${file.name}`, writable: true, configurable: true })
  await w.find('input[type="file"]').trigger('change')
  await flushPromises()
}
const png = (name = 'new.png', type = 'image/png') => new File([new Uint8Array([1, 2])], name, { type })

describe('MediaDetailDialog replace file', () => {
  afterEach(() => { containers.splice(0).forEach((c) => c.remove()) })

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    confirmRequire.mockReset(); confirmRequire.mockResolvedValue(true)
    toastAdd.mockClear()
    seedStores()
    vi.spyOn(itemsApi, 'get').mockResolvedValue(item as never)
  })

  it('offers no button and no file input without canWrite', async () => {
    const w = mountDialog({ canWrite: false })
    await flushPromises()
    expect(replaceButton(w)).toBeUndefined()
    expect(w.find('input[type="file"]').exists()).toBe(false)
  })

  it('hides the file input with display:none and gives it the button name', async () => {
    const w = mountDialog()
    await flushPromises()
    const input = w.find('input[type="file"]')
    expect(input.classes()).toContain('hidden')
    expect(input.attributes('aria-label')).toBe('Replace file')
    expect(input.attributes('aria-hidden')).toBeUndefined()
    expect(input.attributes('tabindex')).toBeUndefined()
  })

  it('limits the picker to the original extension and type, leaving out octet-stream', async () => {
    const w = mountDialog()
    await flushPromises()
    expect(w.find('input[type="file"]').attributes('accept')).toBe('.png,image/png')
    vi.mocked(itemsApi.get).mockResolvedValue({ ...item, fileName: 'x.bin', contentType: 'application/octet-stream' } as never)
    await w.setProps({ file: rowOf({ id: 'f2', fileName: 'x.bin', contentType: 'application/octet-stream' }) as never })
    await flushPromises()
    expect(w.find('input[type="file"]').attributes('accept')).toBe('.bin')
  })

  it('is disabled while the item loads', async () => {
    const d = deferred<unknown>()
    vi.mocked(itemsApi.get).mockReturnValue(d.promise as never)
    const w = mountDialog()
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeDefined()
    d.resolve(item)
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeUndefined()
  })

  it('is disabled while a save runs', async () => {
    const d = deferred<unknown>()
    vi.spyOn(itemsApi, 'update').mockReturnValue(d.promise as never)
    const w = mountDialog()
    await flushPromises()
    void (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeDefined()
    d.resolve({})
    await flushPromises()
  })

  it('disables Save, Delete and Replace while a replace runs, clears an earlier conflict notice, and leaves the text fields editable', async () => {
    const d = deferred<ReplacedFile>()
    vi.spyOn(filesApi, 'replaceContent')
      .mockRejectedValueOnce(new ApiError(409, 'x', 'VERSION_CONFLICT'))
      .mockReturnValue(d.promise)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    expect(w.find('.md-conflict').exists()).toBe(true)
    await pick(w, png())
    expect(w.find('.md-conflict').exists()).toBe(false)
    expect(replaceButton(w)!.text()).toBe('Replacing…')
    expect(replaceButton(w)!.attributes('disabled')).toBeDefined()
    expect(saveButton(w).attributes('disabled')).toBeDefined()
    expect(deleteButton(w).attributes('disabled')).toBeDefined()
    expect(titleInput(w).attributes('disabled')).toBeUndefined()
    d.resolve(replaced)
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeUndefined()
    expect(saveButton(w).attributes('disabled')).toBeUndefined()
  })

  it('refuses a different kind of file with the short labels, asking nothing and sending nothing', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent')
    vi.mocked(itemsApi.get).mockResolvedValue({ ...item, fileName: 'a.jpg', contentType: 'image/jpeg' } as never)
    const w = mountDialog({ file: rowOf({ fileName: 'a.jpg', contentType: 'image/jpeg' }) })
    await flushPromises()
    await pick(w, png('b.webp', 'image/webp'))
    expect(w.find('.md-error').text()).toBe('The replacement must be the same kind of file. This file is JPG; the selected file is WEBP.')
    expect(confirmRequire).not.toHaveBeenCalled()
    expect(send).not.toHaveBeenCalled()
  })

  it('shows no earlier error behind a confirmation that is declined', async () => {
    confirmRequire.mockResolvedValue(false)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png('b.webp', 'image/webp'))
    expect(w.find('.md-error').exists()).toBe(true)
    await pick(w, png())
    expect(confirmRequire).toHaveBeenCalledTimes(1)
    expect(w.find('.md-error').exists()).toBe(false)
  })

  it('accepts the same extension when the browser reports another or an empty type', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent').mockResolvedValue({ ...replaced, fileName: 'b.ZIP' })
    vi.mocked(itemsApi.get).mockResolvedValue({ ...item, fileName: 'a.zip', contentType: 'application/zip' } as never)
    const w = mountDialog({ file: rowOf({ fileName: 'a.zip', contentType: 'application/zip' }) })
    await flushPromises()
    await pick(w, png('b.ZIP', ''))
    expect(confirmRequire).toHaveBeenCalledTimes(1)
    expect(send).toHaveBeenCalledTimes(1)
  })

  it('asks a danger confirmation naming both files, and sends nothing when it is declined', async () => {
    confirmRequire.mockResolvedValue(false)
    const send = vi.spyOn(filesApi, 'replaceContent')
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    expect(confirmRequire).toHaveBeenCalledWith({
      header: 'Replace file',
      message: 'The content of "a.png" will be replaced with "new.png". Its URL and references stay the same. The old content cannot be recovered.',
      severity: 'danger',
      acceptLabel: 'Replace file',
    })
    expect(send).not.toHaveBeenCalled()
  })

  it('sends nothing when the dialog moved to another file during the confirmation', async () => {
    const answer = deferred<boolean>()
    confirmRequire.mockReturnValue(answer.promise)
    const send = vi.spyOn(filesApi, 'replaceContent')
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    await w.setProps({ file: rowOf({ id: 'f2' }) as never })
    await flushPromises()
    answer.resolve(true)
    await flushPromises()
    expect(send).not.toHaveBeenCalled()
  })

  it('replaces with the loaded version, then shows the new size, dimensions and preview URL', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent').mockResolvedValue(replaced)
    const w = mountDialog()
    await flushPromises()
    const before = w.find('.md-preview img').attributes('src')
    const urlBefore = (w.find('#md-file-url').element as HTMLInputElement).value
    const file = png()
    await pick(w, file)
    expect(send).toHaveBeenCalledWith('f1', file, 3)
    expect(before).toContain('v=3')
    expect(w.find('.md-preview img').attributes('src')).toContain('v=4')
    expect((w.find('#md-file-url').element as HTMLInputElement).value).toBe(urlBefore)
    expect(urlBefore).not.toContain('v=')
    expect(w.text()).toContain('2×2')
    expect(w.text()).toContain('4.0 KB')
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'success', summary: 'File replaced' }))
    expect(w.emitted('replaced')).toEqual([[replaced]])
    expect(w.emitted('close')).toBeFalsy()
  })

  it('sends the version on screen after a save conflict refreshed only the form token', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent').mockRejectedValue(new ApiError(409, 'x', 'VERSION_CONFLICT'))
    vi.spyOn(itemsApi, 'update').mockRejectedValue(new ApiError(409, 'x', 'VERSION_CONFLICT'))
    const w = mountDialog()
    await flushPromises()
    vi.mocked(itemsApi.get).mockResolvedValue({ ...item, version: 5 } as never)
    await (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    const file = png()
    await pick(w, file)
    expect(send).toHaveBeenCalledWith('f1', file, 3)
  })

  it('keeps an unsaved title through the replace, and the next Save sends the new version', async () => {
    vi.spyOn(filesApi, 'replaceContent').mockResolvedValue(replaced)
    const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
    const w = mountDialog()
    await flushPromises()
    await titleInput(w).setValue('Edited')
    await pick(w, png())
    expect((titleInput(w).element as HTMLInputElement).value).toBe('Edited')
    await (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    expect(update).toHaveBeenCalledWith('file', 'f1', expect.objectContaining({
      version: 4,
      translations: expect.objectContaining({ en: expect.objectContaining({ title: 'Edited' }) }),
    }))
  })

  it('shows the conflict notice with Reload latest, takes focus, and does not fetch silently', async () => {
    vi.spyOn(filesApi, 'replaceContent').mockRejectedValue(new ApiError(409, 'x', 'VERSION_CONFLICT'))
    const w = mountDialog({ attach: true })
    await flushPromises()
    ;(document.activeElement as HTMLElement | null)?.blur()
    await pick(w, png())
    const notice = w.find('.md-conflict')
    expect(notice.text()).toContain('Someone else changed this file. Reload the latest version, then replace it.')
    expect(reloadButton(w)).toBeDefined()
    expect(document.activeElement).toBe(notice.element)
    expect(itemsApi.get).toHaveBeenCalledTimes(1)
    expect(w.emitted('replaced')).toBeFalsy()
    expect(w.text()).not.toContain('2×2')
  })

  it('words a later save conflict with the save text again', async () => {
    vi.spyOn(filesApi, 'replaceContent').mockRejectedValue(new ApiError(409, 'x', 'VERSION_CONFLICT'))
    vi.spyOn(itemsApi, 'update').mockRejectedValue(new ApiError(409, 'x', 'VERSION_CONFLICT'))
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    await (w.vm as unknown as { onSave: () => Promise<void> }).onSave()
    await flushPromises()
    expect(w.find('.md-conflict').text()).toContain('This file was changed by someone else.')
  })

  it('shows the localized size text for a 413', async () => {
    vi.spyOn(filesApi, 'replaceContent').mockRejectedValue(
      new ApiError(413, 'big', 'PAYLOAD_TOO_LARGE', [{ maxBytes: 2097152 }] as never))
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    expect(w.find('.md-error').text()).toBe('The file is over the size limit (2.0 MB).')
  })

  it('shows the server message for another error and the fallback for a non-Error', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent').mockRejectedValueOnce(new ApiError(400, 'Content does not match', 'BAD_USER_INPUT'))
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    expect(w.find('.md-error').text()).toBe('Content does not match')
    send.mockRejectedValueOnce('boom')
    await pick(w, png())
    expect(w.find('.md-error').text()).toBe('Replace failed')
  })

  it('returns focus to the button on success and to the error block on failure', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent').mockResolvedValueOnce(replaced)
    const w = mountDialog({ attach: true })
    await flushPromises()
    // A disabled button drops focus to the body in a browser; jsdom keeps it, so the test does the dropping.
    ;(document.activeElement as HTMLElement | null)?.blur()
    await pick(w, png())
    expect(document.activeElement).toBe(replaceButton(w)!.element)
    send.mockRejectedValueOnce(new Error('nope'))
    ;(document.activeElement as HTMLElement | null)?.blur()
    await pick(w, png())
    expect(document.activeElement).toBe(w.find('.md-error').element)
  })

  it('leaves focus where the user is typing when the replace finishes', async () => {
    vi.spyOn(filesApi, 'replaceContent').mockResolvedValueOnce(replaced).mockRejectedValueOnce(new Error('nope'))
    const w = mountDialog({ attach: true })
    await flushPromises()
    const title = titleInput(w).element as HTMLInputElement
    title.focus()
    await pick(w, png())
    expect(document.activeElement).toBe(title)
    await pick(w, png())
    expect(document.activeElement).toBe(title)
  })

  it.each([
    ['conflict', () => vi.spyOn(filesApi, 'replaceContent').mockRejectedValueOnce(new ApiError(409, 'x', 'VERSION_CONFLICT')), '.md-conflict'],
    ['success', () => vi.spyOn(filesApi, 'replaceContent').mockResolvedValueOnce(replaced), 'button.replace-target'],
  ])('moves focus to the outcome when it sits outside the dialog, as the closing confirmation does (%s)', async (_name, arrange, selector) => {
    arrange()
    const w = mountDialog({ attach: true })
    await flushPromises()
    const outside = document.body.appendChild(document.createElement('button'))
    containers.push(outside)
    replaceButton(w)!.element.classList.add('replace-target')
    // reka's focus trap would pull a real focus() on an outside element back into the dialog, so the closing
    // confirmation's hold on focus is simulated by what the document reports.
    const held = vi.spyOn(document, 'activeElement', 'get').mockReturnValue(outside)
    await pick(w, png())
    held.mockRestore()
    expect(document.activeElement).toBe(w.find(selector).element)
  })

  it.each([
    ['the dialog element', (w: Wrapper) => w.find('[role="dialog"]').element as HTMLElement],
    ['the Replace button', (w: Wrapper) => replaceButton(w)!.element as HTMLElement],
  ])('moves focus to the conflict notice when focus is on %s', async (_name, holder) => {
    vi.spyOn(filesApi, 'replaceContent').mockRejectedValueOnce(new ApiError(409, 'x', 'VERSION_CONFLICT'))
    const w = mountDialog({ attach: true })
    await flushPromises()
    const element = holder(w)
    element.setAttribute('tabindex', '-1')
    element.focus()
    expect(document.activeElement).toBe(element)
    await pick(w, png())
    expect(document.activeElement).toBe(w.find('.md-conflict').element)
  })

  it('shows an error toast when a replace settles after the component was unmounted', async () => {
    const d = deferred<ReplacedFile>()
    vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    w.unmount()
    d.reject(new Error('disk full'))
    await flushPromises()
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: 'disk full' }))
  })

  it('shows an error toast when a replace fails after the dialog was closed', async () => {
    const d = deferred<ReplacedFile>()
    vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    await w.setProps({ file: null })
    d.reject(new Error('disk full'))
    await flushPromises()
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: 'disk full' }))
  })

  it.each([
    [new ApiError(409, 'x', 'VERSION_CONFLICT'), 'Someone else changed this file. Reload the latest version, then replace it.'],
    [new ApiError(413, 'big', 'PAYLOAD_TOO_LARGE', [{ maxBytes: 2097152 }] as never), 'The file is over the size limit (2.0 MB).'],
    ['boom', 'Replace failed'],
  ])('words a failure after a switch in the toast (%#)', async (failure, text) => {
    const d = deferred<ReplacedFile>()
    vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    await w.setProps({ file: rowOf({ id: 'f2' }) as never })
    await flushPromises()
    d.reject(failure)
    await flushPromises()
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: text }))
  })

  describe('closing and reopening the same file during a replace', () => {
    const fresh = { ...item, version: 4, size: 4096, width: 2, height: 2 }

    async function reopen(w: Wrapper): Promise<void> {
      await w.setProps({ file: null })
      await w.setProps({ file: rowOf() as never })
    }
    const vmOf = (w: Wrapper) => w.vm as unknown as { model: { version?: number }; onSave: () => Promise<void> }

    it('keeps the controls disabled after the reopen while the request runs', async () => {
      const d = deferred<ReplacedFile>()
      vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
      const w = mountDialog()
      await flushPromises()
      await pick(w, png())
      await reopen(w)
      await flushPromises()
      expect(replaceButton(w)!.attributes('disabled')).toBeDefined()
      expect(saveButton(w).attributes('disabled')).toBeDefined()
      d.resolve(replaced)
      await flushPromises()
      expect(replaceButton(w)!.attributes('disabled')).toBeUndefined()
    })

    it('applies the answer that arrives after the reload finished, so the next Save sends the new version', async () => {
      const d = deferred<ReplacedFile>()
      vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
      const w = mountDialog()
      await flushPromises()
      await pick(w, png())
      await reopen(w)
      await flushPromises()
      d.resolve(replaced)
      await flushPromises()
      expect(vmOf(w).model.version).toBe(4)
      expect(w.text()).toContain('2×2')
      expect(w.find('.md-preview img').attributes('src')).toContain('v=4')
      await vmOf(w).onSave()
      await flushPromises()
      expect(update).toHaveBeenCalledWith('file', 'f1', expect.objectContaining({ version: 4 }))
    })

    it('loads again when the answer arrives before the reload finished, so the next Save sends the new version', async () => {
      const d = deferred<ReplacedFile>()
      vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
      const update = vi.spyOn(itemsApi, 'update').mockResolvedValue({} as never)
      const w = mountDialog()
      await flushPromises()
      await pick(w, png())
      const stale = deferred<unknown>()
      vi.mocked(itemsApi.get).mockReturnValueOnce(stale.promise as never).mockResolvedValue(fresh as never)
      await reopen(w)
      d.resolve(replaced)
      await flushPromises()
      stale.resolve(item)
      await flushPromises()
      expect(vmOf(w).model.version).toBe(4)
      expect(w.text()).toContain('2×2')
      await vmOf(w).onSave()
      await flushPromises()
      expect(update).toHaveBeenCalledWith('file', 'f1', expect.objectContaining({ version: 4 }))
    })

    it('shows a failure that arrives before the reload finished as a toast', async () => {
      const d = deferred<ReplacedFile>()
      vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
      const w = mountDialog()
      await flushPromises()
      await pick(w, png())
      vi.mocked(itemsApi.get).mockReturnValueOnce(new Promise(() => undefined) as never)
      await reopen(w)
      d.reject(new Error('disk full'))
      await flushPromises()
      expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: 'disk full' }))
    })
  })

  it('lets two files be replaced at once without one affecting the other\'s controls', async () => {
    const a = deferred<ReplacedFile>()
    const b = deferred<ReplacedFile>()
    vi.spyOn(filesApi, 'replaceContent').mockReturnValueOnce(a.promise).mockReturnValueOnce(b.promise)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    vi.mocked(itemsApi.get).mockResolvedValue({ ...item, id: 'f2', version: 9 } as never)
    await w.setProps({ file: rowOf({ id: 'f2', version: 9 }) as never })
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeUndefined()
    await pick(w, png())
    expect(replaceButton(w)!.attributes('disabled')).toBeDefined()
    a.resolve(replaced)
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeDefined()
    b.resolve({ ...replaced, id: 'f2', version: 10 })
    await flushPromises()
    expect(replaceButton(w)!.attributes('disabled')).toBeUndefined()
    expect((w.vm as unknown as { model: { version?: number } }).model.version).toBe(10)
  })

  it('does not write an in-flight result into another file, nor leave its buttons disabled', async () => {
    const d = deferred<ReplacedFile>()
    vi.spyOn(filesApi, 'replaceContent').mockReturnValue(d.promise)
    const w = mountDialog()
    await flushPromises()
    await pick(w, png())
    vi.mocked(itemsApi.get).mockResolvedValue({ ...item, id: 'f2', fileName: 'b.png', size: 2048, version: 9, width: 10, height: 10 } as never)
    await w.setProps({ file: rowOf({ id: 'f2', fileName: 'b.png', version: 9 }) as never })
    await flushPromises()
    expect(saveButton(w).attributes('disabled')).toBeUndefined()
    expect(replaceButton(w)!.attributes('disabled')).toBeUndefined()
    d.resolve(replaced)
    await flushPromises()
    const vm = w.vm as unknown as { model: { version?: number } }
    expect(vm.model.version).toBe(9)
    expect(w.text()).toContain('10×10')
    expect(w.text()).toContain('2.0 KB')
    expect(w.emitted('replaced')).toEqual([[replaced]])
  })

  it('clears the input after each pick, so the same file chosen twice triggers twice', async () => {
    const send = vi.spyOn(filesApi, 'replaceContent').mockResolvedValue(replaced)
    const w = mountDialog()
    await flushPromises()
    const file = png()
    await pick(w, file)
    expect((w.find('input[type="file"]').element as HTMLInputElement).value).toBe('')
    await pick(w, file)
    expect(send).toHaveBeenCalledTimes(2)
  })
})

describe('replace file texts', () => {
  const expected = {
    en: {
      replace: 'Replace file', replacing: 'Replacing…', replaceConfirmHeader: 'Replace file',
      replaceConfirmMessage: 'The content of "{current}" will be replaced with "{next}". Its URL and references stay the same. The old content cannot be recovered.',
      replaced: 'File replaced',
      replaceWrongType: 'The replacement must be the same kind of file. This file is {expected}; the selected file is {actual}.',
      replaceConflict: 'Someone else changed this file. Reload the latest version, then replace it.',
      replaceFailed: 'Replace failed',
    },
    'zh-TW': {
      replace: '替換檔案', replacing: '替換中…', replaceConfirmHeader: '替換檔案',
      replaceConfirmMessage: '「{current}」的內容會換成「{next}」。網址與引用維持不變，舊內容無法復原。',
      replaced: '已替換檔案',
      replaceWrongType: '只能換成同一種檔案。原檔是 {expected}，選取的是 {actual}。',
      replaceConflict: '此檔案已被他人變更。請重新載入最新版本後再替換。',
      replaceFailed: '替換失敗',
    },
  }
  it.each([['en', en], ['zh-TW', zhTW]] as const)('matches the agreed %s wording', (code, catalog) => {
    const media = (catalog as unknown as { media: Record<string, string> }).media
    for (const [key, text] of Object.entries(expected[code])) expect(media[key]).toBe(text)
  })
})
