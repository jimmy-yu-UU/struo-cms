import { onBeforeUnmount, onMounted, ref, watch, type Ref } from 'vue'

// Layers that take Escape themselves: a dialog, a confirmation, a menu or an open list.
const OPEN_LAYER = '[role=dialog],[role=alertdialog],[role=menu],[role=listbox]'
const TYPING = 'input,textarea,select,[contenteditable]:not([contenteditable="false"])'

export type SelectModeOptions = {
  // False where nothing can be selected (the trash, or no right to move); the mode ends there.
  available: Readonly<Ref<boolean>>
  // Empties the selection the mode builds.
  clear: () => void
  // True while the page itself has a dialog open that Escape belongs to.
  blocked: () => boolean
  // Runs after the mode ended and the selection was cleared; what it drew (checkboxes, the toolbar)
  // is gone by then, so it is where a focus that was in it is put back.
  afterEnd?: () => void
}

function escapeIsForTheMode(ev: KeyboardEvent, blocked: () => boolean): boolean {
  if (ev.key !== 'Escape' || ev.defaultPrevented || blocked()) return false
  if (ev.target instanceof Element && ev.target.closest(TYPING)) return false
  return document.querySelector(OPEN_LAYER) === null
}

// The switch that lets items be selected with a tap: whether the mode is on, and how it ends.
// Ending it always empties the selection, so nothing stays selected out of sight.
export function useSelectMode({ available, clear, blocked, afterEnd }: SelectModeOptions) {
  const selecting = ref(false)

  function end(): void {
    selecting.value = false
    clear()
    afterEnd?.()
  }
  function toggle(): void {
    if (selecting.value) end()
    else if (available.value) selecting.value = true
  }
  function onKeydown(ev: KeyboardEvent): void {
    if (selecting.value && escapeIsForTheMode(ev, blocked)) end()
  }

  watch(available, (now) => { if (!now && selecting.value) end() })
  onMounted(() => document.addEventListener('keydown', onKeydown))
  onBeforeUnmount(() => document.removeEventListener('keydown', onKeydown))

  return { selecting, toggle, end }
}
