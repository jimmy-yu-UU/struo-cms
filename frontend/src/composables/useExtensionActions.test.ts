import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { defineComponent, h, isReactive, nextTick, type Component } from 'vue'
import { mount, flushPromises } from '@vue/test-utils'
import { ApiError } from '../api/apiError'
import { i18n } from '../i18n'
import type { ActionContext, ExtensionAction } from '../lib/extensions'
import { useExtensionActions } from './useExtensionActions'

const toastAdd = vi.hoisted(() => vi.fn())
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

const context: ActionContext = {
  collection: 'posts', canRead: true, canWrite: true, canDelete: true, refresh: () => Promise.resolve(),
}
const base = { collections: ['posts'], label: 'x' }

function setup() {
  let api!: ReturnType<typeof useExtensionActions>
  const wrapper = mount(defineComponent({
    setup() { api = useExtensionActions(); return () => h('button', { id: 'opener' }) },
  }), { attachTo: document.body })
  return { api, wrapper }
}

function deferred<T = void>() {
  let resolve!: (v: T) => void
  let reject!: (e: unknown) => void
  const promise = new Promise<T>((res, rej) => { resolve = res; reject = rej })
  return { promise, resolve, reject }
}

let errorLog: ReturnType<typeof vi.spyOn>
beforeEach(() => {
  toastAdd.mockClear()
  document.body.innerHTML = ''
  errorLog = vi.spyOn(console, 'error').mockImplementation(() => {})
})
afterEach(() => { errorLog.mockRestore() })

describe('useExtensionActions run', () => {
  it('is busy while pending and idle after success', async () => {
    const { api } = setup()
    const d = deferred()
    const action: ExtensionAction<ActionContext> = { ...base, id: 'a', run: () => d.promise }
    const p = api.trigger(action, context)
    expect(api.isBusy('a')).toBe(true)
    expect(api.anyBusy.value).toBe(true)
    d.resolve()
    await p
    expect(api.isBusy('a')).toBe(false)
    expect(api.anyBusy.value).toBe(false)
    expect(toastAdd).not.toHaveBeenCalled()
  })

  it('is idle again after a rejection', async () => {
    const { api } = setup()
    const action: ExtensionAction<ActionContext> = { ...base, id: 'a', run: () => Promise.reject(new Error('no')) }
    await api.trigger(action, context)
    expect(api.isBusy('a')).toBe(false)
  })

  it('ignores a second trigger with the same key while busy, but runs another key', async () => {
    const { api } = setup()
    const d = deferred()
    const run = vi.fn(() => d.promise)
    const action: ExtensionAction<ActionContext> = { ...base, id: 'a', run }
    const first = api.trigger(action, context, 'row-1')
    await api.trigger(action, context, 'row-1')
    expect(run).toHaveBeenCalledTimes(1)
    const other = api.trigger(action, context, 'row-2')
    expect(run).toHaveBeenCalledTimes(2)
    expect(api.isBusy('row-2')).toBe(true)
    d.resolve()
    await Promise.all([first, other])
  })

  it('defaults the key to the action id', async () => {
    const { api } = setup()
    const d = deferred()
    const p = api.trigger({ ...base, id: 'by-id', run: () => d.promise }, context)
    expect(api.isBusy('by-id')).toBe(true)
    d.resolve()
    await p
  })

  it('shows one error toast with the failure message and trace id for a rejection', async () => {
    const { api } = setup()
    const err = new ApiError(500, 'Boom', undefined, undefined, undefined, 'trace-9')
    await api.trigger({ ...base, id: 'a', run: () => Promise.reject(err) }, context)
    expect(toastAdd).toHaveBeenCalledTimes(1)
    expect(toastAdd).toHaveBeenCalledWith({
      severity: 'error',
      summary: 'Boom',
      detail: i18n.global.t('errors.traceIdLine', { id: 'trace-9' }),
    })
  })

  it('treats a synchronous throw like a rejection and uses the fallback text for a non-Error', async () => {
    const { api } = setup()
    await api.trigger({ ...base, id: 'a', run: () => { throw 'plain' } }, context)
    expect(toastAdd).toHaveBeenCalledTimes(1)
    expect(toastAdd.mock.calls[0][0]).toMatchObject({ severity: 'error', summary: i18n.global.t('common.actionFailed') })
    expect(api.isBusy('a')).toBe(false)
  })
})

describe('useExtensionActions dialog', () => {
  const Dlg: Component = defineComponent({ render: () => null })

  it('is busy while the loader is pending, then holds the component and context', async () => {
    const { api } = setup()
    const d = deferred<{ default: Component }>()
    const p = api.trigger({ ...base, id: 'd', dialog: () => d.promise }, context)
    expect(api.isBusy('d')).toBe(true)
    expect(api.openDialog.value).toBeNull()
    d.resolve({ default: Dlg })
    await p
    expect(api.isBusy('d')).toBe(false)
    expect(api.openDialog.value?.component).toBe(Dlg)
    expect(api.openDialog.value?.context).toBe(context)
  })

  it('does not make the loaded component reactive', async () => {
    const { api } = setup()
    await api.trigger({ ...base, id: 'd', dialog: () => Promise.resolve({ default: Dlg }) }, context)
    expect(api.openDialog.value?.component).toBe(Dlg)
    expect(isReactive(api.openDialog.value?.component)).toBe(false)
  })

  it('shows one load-failed toast and opens nothing when the loader rejects', async () => {
    const { api } = setup()
    const failure = new Error('chunk')
    await api.trigger({ ...base, id: 'd', dialog: () => Promise.reject(failure) }, context)
    expect(errorLog).toHaveBeenCalledWith('Extension action "%s": the dialog could not be loaded.', 'd', failure)
    expect(toastAdd).toHaveBeenCalledTimes(1)
    expect(toastAdd.mock.calls[0][0]).toMatchObject({
      severity: 'error', summary: i18n.global.t('extensions.dialogLoadFailed'),
    })
    expect(api.openDialog.value).toBeNull()
    expect(api.isBusy('d')).toBe(false)
  })

  it('gives each opening a fresh key', async () => {
    const { api } = setup()
    const action = { ...base, id: 'd', dialog: () => Promise.resolve({ default: Dlg }) }
    await api.trigger(action, context)
    const first = api.openDialog.value?.key
    await api.trigger(action, context)
    expect(api.openDialog.value?.key).not.toBe(first)
  })

  it('closeDialog clears the dialog and returns focus to the opener', async () => {
    const { api, wrapper } = setup()
    const opener = wrapper.get('#opener').element as HTMLElement
    opener.focus()
    const d = deferred<{ default: Component }>()
    const p = api.trigger({ ...base, id: 'd', dialog: () => d.promise }, context)
    opener.blur()
    document.body.focus()
    d.resolve({ default: Dlg })
    await p
    api.closeDialog()
    expect(api.openDialog.value).toBeNull()
    await nextTick()
    expect(document.activeElement).toBe(opener)
  })

  it('does not focus an opener that left the document', async () => {
    const { api, wrapper } = setup()
    const opener = wrapper.get('#opener').element as HTMLElement
    const focus = vi.spyOn(opener, 'focus')
    opener.focus()
    focus.mockClear()
    await api.trigger({ ...base, id: 'd', dialog: () => Promise.resolve({ default: Dlg }) }, context)
    opener.remove()
    api.closeDialog()
    await nextTick()
    expect(focus).not.toHaveBeenCalled()
  })
})

describe('useExtensionActions superseded requests', () => {
  const A: Component = defineComponent({ render: () => null })
  const B: Component = defineComponent({ render: () => null })

  it('keeps a later dialog when an earlier slow loader resolves afterwards', async () => {
    const { api } = setup()
    const slow = deferred<{ default: Component }>()
    const first = api.trigger({ ...base, id: 'a', dialog: () => slow.promise }, context)
    await api.trigger({ ...base, id: 'b', dialog: () => Promise.resolve({ default: B }) }, context)
    expect(api.openDialog.value?.component).toBe(B)
    slow.resolve({ default: A })
    await first
    expect(api.openDialog.value?.component).toBe(B)
    expect(api.isBusy('a')).toBe(false)
  })

  it('shows no toast for a superseded loader that rejects, but still logs it', async () => {
    const { api } = setup()
    const slow = deferred<{ default: Component }>()
    const failure = new Error('late')
    const first = api.trigger({ ...base, id: 'a', dialog: () => slow.promise }, context)
    await api.trigger({ ...base, id: 'b', dialog: () => Promise.resolve({ default: B }) }, context)
    slow.reject(failure)
    await first
    expect(toastAdd).not.toHaveBeenCalled()
    expect(errorLog).toHaveBeenCalledWith('Extension action "%s": the dialog could not be loaded.', 'a', failure)
    expect(api.openDialog.value?.component).toBe(B)
  })
})

describe('useExtensionActions after unmount', () => {
  const Dlg: Component = defineComponent({ render: () => null })

  it('opens nothing when a pending loader resolves', async () => {
    const { api, wrapper } = setup()
    const d = deferred<{ default: Component }>()
    const p = api.trigger({ ...base, id: 'd', dialog: () => d.promise }, context)
    wrapper.unmount()
    d.resolve({ default: Dlg })
    await p
    await flushPromises()
    expect(api.openDialog.value).toBeNull()
  })

  it('shows no toast when a pending loader or run rejects', async () => {
    const { api, wrapper } = setup()
    const d = deferred<{ default: Component }>()
    const r = deferred()
    const p1 = api.trigger({ ...base, id: 'd', dialog: () => d.promise }, context)
    const p2 = api.trigger({ ...base, id: 'r', run: () => r.promise }, context)
    wrapper.unmount()
    d.reject(new Error('late'))
    r.reject(new Error('late'))
    await Promise.all([p1, p2])
    expect(toastAdd).not.toHaveBeenCalled()
  })
})
