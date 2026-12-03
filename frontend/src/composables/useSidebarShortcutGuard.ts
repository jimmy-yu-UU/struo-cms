import { onBeforeUnmount, onMounted } from 'vue'

const CONTENTEDITABLE = '[contenteditable]:not([contenteditable="false"])'
const FORM_FIELD = 'input, textarea, select'

function isSidebarShortcut(event: KeyboardEvent): boolean {
  return event.key === 'b' && (event.metaKey || event.ctrlKey)
}

function isEditableTarget(target: EventTarget | null): target is Element {
  return target instanceof Element && target.closest(`${FORM_FIELD}, ${CONTENTEDITABLE}`) !== null
}

// A form field outside any contenteditable region: nothing in the page handles Ctrl/Cmd+B there.
function isPlainFormField(target: Element): boolean {
  return target.closest(FORM_FIELD) !== null && target.closest(CONTENTEDITABLE) === null
}

// The vendored SidebarProvider toggles the sidebar on Ctrl/Cmd+B from a bubble-phase keydown
// listener on `window`. A listener on `document` sits between the target and `window` in the
// bubble path, so it runs after the editable element's own handlers (the rich-text editor applies
// bold there) and before the vendored one, whatever order the two were registered in. For an
// editable target it stops the event from reaching `window`. In a plain form field it also cancels
// the default, which the vendored handler would have done, so a browser shortcut such as Firefox's
// bookmarks sidebar does not open. In a contenteditable it never cancels: the editor owns the event.
export function useSidebarShortcutGuard(): void {
  function onKeydown(event: KeyboardEvent): void {
    if (!isSidebarShortcut(event) || !isEditableTarget(event.target)) return
    event.stopPropagation()
    if (isPlainFormField(event.target)) event.preventDefault()
  }
  onMounted(() => document.addEventListener('keydown', onKeydown))
  onBeforeUnmount(() => document.removeEventListener('keydown', onKeydown))
}
