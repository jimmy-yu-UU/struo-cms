import { ref, type Ref } from 'vue'
import {
  resolvePressTarget, isTouchOrPen, placeSelection, type PressTarget, type PressPoint,
} from './richTextPress'
import type { Editor } from '@tiptap/vue-3'

// The parts of RichTextContextMenu the press handlers use.
export type ContextMenuHandle = { isOpen: () => boolean; close: () => void }

// Press, long-press and resize-finish handling for the editor's content area: decides which menu a
// right click or a long press gets, places the selection when the menu opens, and completes an image
// resize that a finger started.
// The template owns the two element refs, so they are passed in.
export function useRichTextPress(
  editor: { readonly value: Editor | undefined },
  isDisabled: () => boolean,
  contentRoot: Ref<HTMLElement | null>,
  contextMenuRef: Ref<ContextMenuHandle | null>,
) {
  // Which action list RichTextContextMenu shows for the CURRENT right-click.
  const contextMenuTarget = ref<'table' | 'image' | null>(null)

  // Runs in the CAPTURE phase on a wrapper that is a STRICT ANCESTOR of reka's own trigger element
  // (see the template in RichTextInput.vue), and decides synchronously which menu the user gets.
  //
  // The handler MUST sit outside RichTextContextMenu, not on the element reka binds to:
  // stopPropagation() does not stop other listeners on the SAME element, and at-target listeners
  // fire in registration order, which is not ours to control. From a strict ancestor the capture
  // listener always runs first, so stopPropagation() reliably keeps the event away from reka.
  //
  // stopPropagation() rather than driving reka's own `disabled` prop, because that prop can never
  // arrive in time: reka's handleContextMenu reads `disabled` synchronously as its first statement,
  // and Vue applies prop updates on a microtask, which cannot run between capture and bubble.
  // Suppressing the event this way also stops ProseMirror's own contextmenu handler, whose only job
  // is to flush a pending IME composition -- an accepted trade for a possibly-stale native menu
  // mid-composition.
  //
  // Which menu a press gets is decided by resolvePressTarget, which the touch handler below shares.
  function onContentContextMenu(e: MouseEvent): void {
    // A long press can fire both this event and reka's own press timer; this path places the
    // selection now, so the timer's later open has nothing left to place.
    pendingPress = null
    const root = contentRoot.value
    const ed = editor.value
    const hit = root && ed ? resolvePressTarget(e.target, root) : null
    if (!hit) { e.stopPropagation(); contextMenuTarget.value = null; return }
    // Both disabled branches clear `target` rather than leaving it, so a read-only field can never
    // keep an action list armed from an earlier right-click made while it was still editable.
    if (isDisabled()) { contextMenuTarget.value = null; return }
    contextMenuTarget.value = hit.kind
    if (ed) placeSelection(ed, hit, { x: e.clientX, y: e.clientY })
  }

  // A touch or pen press is what starts reka's long-press timer, and iOS Safari sends no
  // `contextmenu` at all, so the menu's content is decided here as well. A press anywhere that has no
  // menu is stopped before reka sees it: no timer runs, no empty menu opens, and the browser's own
  // long-press text selection is left alone.
  //
  // The press itself moves no selection and takes no focus, so scrolling with a finger over the text
  // does not disturb the caret. The selection is placed when the menu opens (onContextMenuOpen).
  let pendingPress: { hit: PressTarget; point: PressPoint } | null = null

  function onContentPointerDown(e: PointerEvent): void {
    if (!isTouchOrPen(e)) return
    // A second finger neither arms nor disarms anything: the first finger's press is still the one.
    if (!e.isPrimary) { e.stopPropagation(); return }
    // Stopping the press hides it from reka's own outside-press listener, so an open menu is closed
    // here; the press does nothing else.
    if (contextMenuRef.value?.isOpen()) { e.stopPropagation(); contextMenuRef.value.close(); return }
    pendingPress = null
    const root = contentRoot.value
    const hit = root && editor.value ? resolvePressTarget(e.target, root) : null
    if (!hit) { e.stopPropagation(); contextMenuTarget.value = null; return }
    if (isDisabled()) { contextMenuTarget.value = null; return }
    contextMenuTarget.value = hit.kind
    pendingPress = { hit, point: { x: e.clientX, y: e.clientY } }
  }

  // TipTap's image resize handles follow a finger (touchmove) but commit the new size only on
  // `mouseup`, which a touch drag never sends, so the size would never be stored. When a finger lifts
  // (or is taken over) while a handle is being dragged, the mouseup it waits for is sent for it.
  function finishTouchResize(): void {
    if (contentRoot.value?.querySelector('[data-resize-state="true"]')) document.dispatchEvent(new MouseEvent('mouseup'))
  }

  function onContextMenuOpen(): void {
    const press = pendingPress
    pendingPress = null
    if (press && editor.value) placeSelection(editor.value, press.hit, press.point)
  }

  return {
    contextMenuTarget,
    onContentContextMenu, onContentPointerDown, finishTouchResize, onContextMenuOpen,
  }
}
