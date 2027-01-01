import { onBeforeUnmount, onMounted, type Ref } from 'vue'

// A fixed bar over the end of the page hides what the browser thinks is already visible, so it does not
// scroll a focused element that sits under the bar. This brings such an element up to just above the bar;
// `scroll-padding-bottom` (tokens.css) sets how far. Only while the bar is pinned to the screen, and not for an
// element taller than the room above the bar (an editor): it cannot be brought clear, and the browser keeps the
// caret in view.
//
// Not while a press is in progress: a pointer focuses its target between press and release, and scrolling then
// moves the control away from under the finger and loses the click. A press starts with `pointerdown` or
// `mousedown` (touch sends `mousedown` and the focus only after `pointerup`) and ends with `click`, `keydown` or
// `pointercancel`, or just after `pointerup` / `mouseup`, once the focus that follows has passed.
const PRESS_START = ['pointerdown', 'mousedown'] as const
const PRESS_END = ['click', 'keydown', 'pointercancel'] as const
const PRESS_RELEASE = ['pointerup', 'mouseup'] as const

export function useFocusClearOfBar(bar: Ref<HTMLElement | null>): void {
  let pressing = false
  let release: ReturnType<typeof setTimeout> | undefined

  const startPress = (): void => { clearTimeout(release); pressing = true }
  const endPress = (): void => { clearTimeout(release); pressing = false }
  const endPressSoon = (): void => { clearTimeout(release); release = setTimeout(endPress) }

  function onFocusIn(event: FocusEvent): void {
    const target = event.target
    const el = bar.value
    if (pressing || !(target instanceof HTMLElement) || !el || el.contains(target)) return
    if (getComputedStyle(el).position !== 'fixed') return
    const covered = el.getBoundingClientRect()
    const box = target.getBoundingClientRect()
    const roomAbove = covered.top - (Number.parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0)
    if (box.height > roomAbove) return
    if (box.bottom > covered.top && box.top < covered.bottom) target.scrollIntoView({ block: 'nearest' })
  }

  // Capture phase: the press is noted before any handler of the page can stop it.
  onMounted(() => {
    for (const type of PRESS_START) document.addEventListener(type, startPress, true)
    for (const type of PRESS_END) document.addEventListener(type, endPress, true)
    for (const type of PRESS_RELEASE) document.addEventListener(type, endPressSoon, true)
    document.addEventListener('focusin', onFocusIn)
  })
  onBeforeUnmount(() => {
    for (const type of PRESS_START) document.removeEventListener(type, startPress, true)
    for (const type of PRESS_END) document.removeEventListener(type, endPress, true)
    for (const type of PRESS_RELEASE) document.removeEventListener(type, endPressSoon, true)
    document.removeEventListener('focusin', onFocusIn)
    clearTimeout(release)
  })
}
