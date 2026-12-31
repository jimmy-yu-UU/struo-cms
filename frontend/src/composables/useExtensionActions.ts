import { computed, onScopeDispose, nextTick, ref, shallowRef, type Component, type ComputedRef, type ShallowRef } from 'vue'
import { i18n } from '../i18n'
import { traceIdDetail } from '../api/apiClient'
import { writeFailureMessage } from '../lib/apiErrorMessage'
import type { ActionContext, ExtensionAction } from '../lib/extensions'
import { useToast } from './useToast'

export type OpenDialog = { component: Component; context: ActionContext; key: number }

/**
 * Runs extension actions for one page: a busy flag per button key, errors as toasts, and the one
 * lazily loaded dialog the page hosts. Nothing is written or shown once the owner has unmounted.
 */
export function useExtensionActions(): {
  isBusy: (key: string) => boolean
  anyBusy: ComputedRef<boolean>
  trigger: <C extends ActionContext>(action: ExtensionAction<C>, context: C, key?: string) => Promise<void>
  openDialog: ShallowRef<OpenDialog | null>
  closeDialog: () => void
} {
  const toast = useToast()
  const busy = ref<ReadonlySet<string>>(new Set())
  const openDialog = shallowRef<OpenDialog | null>(null)
  let alive = true
  let requests = 0
  let returnFocusTo: HTMLElement | null = null
  onScopeDispose(() => { alive = false })

  const setBusy = (key: string, on: boolean): void => {
    const next = new Set(busy.value)
    if (on) next.add(key)
    else next.delete(key)
    busy.value = next
  }

  const showError = (summary: string, detail?: string): void => {
    toast.add({ severity: 'error', summary, detail })
  }

  // A later request supersedes an earlier one, so a slow loader never replaces a newer dialog.
  async function load(action: ExtensionAction<ActionContext>, context: ActionContext, opener: HTMLElement | null): Promise<void> {
    if (action.dialog === undefined) return
    requests += 1
    const request = requests
    let component: Component
    try {
      component = (await action.dialog()).default
    } catch (e) {
      console.error('Extension action "%s": the dialog could not be loaded.', action.id, e)
      if (alive && request === requests) showError(i18n.global.t('extensions.dialogLoadFailed'))
      return
    }
    if (!alive || request !== requests) return
    returnFocusTo = opener
    openDialog.value = { component, context, key: request }
  }

  async function trigger<C extends ActionContext>(action: ExtensionAction<C>, context: C, key: string = action.id): Promise<void> {
    if (busy.value.has(key)) return
    setBusy(key, true)
    try {
      if (action.dialog !== undefined) {
        const opener = document.activeElement instanceof HTMLElement ? document.activeElement : null
        await load(action as ExtensionAction<ActionContext>, context, opener)
      } else {
        await action.run(context)
      }
    } catch (e) {
      if (alive) showError(writeFailureMessage(e, i18n.global.t, 'common.actionFailed'), traceIdDetail(e))
    } finally {
      if (alive) setBusy(key, false)
    }
  }

  function closeDialog(): void {
    openDialog.value = null
    const target = returnFocusTo
    returnFocusTo = null
    void nextTick(() => { if (target?.isConnected) target.focus() })
  }

  return {
    isBusy: (key) => busy.value.has(key),
    anyBusy: computed(() => busy.value.size > 0),
    trigger,
    openDialog,
    closeDialog,
  }
}
