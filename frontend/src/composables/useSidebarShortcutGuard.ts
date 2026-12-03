import { onBeforeUnmount, onMounted } from 'vue'

const EDITABLE = 'input, textarea, select, [contenteditable]:not([contenteditable="false"])'

function isSidebarShortcut(event: KeyboardEvent): boolean {
  return event.key === 'b' && (event.metaKey || event.ctrlKey)
}

function isEditableTarget(target: EventTarget | null): boolean {
  return target instanceof Element && target.closest(EDITABLE) !== null
}

// The vendored SidebarProvider toggles the sidebar on Ctrl/Cmd+B from a bubble-phase keydown
// listener on `window`. A listener on `document` sits between the target and `window` in the
// bubble path, so it runs after the editable element's own handlers (the rich-text editor applies
// bold there) and before the vendored one, whatever order the two were registered in. For an
// editable target it stops the event from reaching `window`; it neither cancels the event nor
// touches the target's own handling.
export function useSidebarShortcutGuard(): void {
  function onKeydown(event: KeyboardEvent): void {
    if (isSidebarShortcut(event) && isEditableTarget(event.target)) event.stopPropagation()
  }
  onMounted(() => document.addEventListener('keydown', onKeydown))
  onBeforeUnmount(() => document.removeEventListener('keydown', onKeydown))
}
