import { onBeforeUnmount, onMounted, type Ref } from 'vue'

// A fixed bar over the end of the page hides what the browser thinks is already visible, so it does not
// scroll a focused element that sits under the bar. This brings such an element up to just above the bar;
// `scroll-padding-bottom` (tokens.css) sets how far. Only while the bar is pinned to the screen, and not for an
// element taller than the room above the bar (an editor): it cannot be brought clear, and the browser keeps the
// caret in view.
export function useFocusClearOfBar(bar: Ref<HTMLElement | null>): void {
  function onFocusIn(event: FocusEvent): void {
    const target = event.target
    const el = bar.value
    if (!(target instanceof HTMLElement) || !el || el.contains(target)) return
    if (getComputedStyle(el).position !== 'fixed') return
    const covered = el.getBoundingClientRect()
    const box = target.getBoundingClientRect()
    const roomAbove = covered.top - (Number.parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0)
    if (box.height > roomAbove) return
    if (box.bottom > covered.top && box.top < covered.bottom) target.scrollIntoView({ block: 'nearest' })
  }

  onMounted(() => document.addEventListener('focusin', onFocusIn))
  onBeforeUnmount(() => document.removeEventListener('focusin', onFocusIn))
}
