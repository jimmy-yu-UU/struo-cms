import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest'
import { defineComponent, h, ref } from 'vue'
import { mount, type VueWrapper } from '@vue/test-utils'
import { useFocusClearOfBar } from './useFocusClearOfBar'

const scrollIntoView = vi.fn()
let wrapper: VueWrapper | undefined

function box(top: number, bottom: number): DOMRect {
  return { top, bottom, left: 0, right: 100, width: 100, height: bottom - top, x: 0, y: top, toJSON: () => ({}) }
}

// A page with a bar at 500..560 and two inputs: one under the bar, one above it.
function mountPage(barPosition: 'fixed' | 'static') {
  const bar = ref<HTMLElement | null>(null)
  wrapper = mount(
    defineComponent({
      setup() {
        useFocusClearOfBar(bar)
        return () => h('div', [
          h('input', { id: 'above' }),
          h('input', { id: 'under' }),
          h('div', { ref: bar, style: `position:${barPosition}`, id: 'bar' }, [h('button', { id: 'save' })]),
        ])
      },
    }),
    { attachTo: document.body },
  )
  const rects: Record<string, DOMRect> = { bar: box(500, 560), above: box(100, 136), under: box(520, 556), save: box(510, 546) }
  for (const [id, rect] of Object.entries(rects)) {
    vi.spyOn(document.getElementById(id)!, 'getBoundingClientRect').mockReturnValue(rect)
  }
}

const press = (id: string, type: string) => document.getElementById(id)!.dispatchEvent(new Event(type, { bubbles: true }))
const focus = (id: string) => document.getElementById(id)!.dispatchEvent(new FocusEvent('focusin', { bubbles: true }))

describe('useFocusClearOfBar', () => {
  beforeEach(() => {
    Element.prototype.scrollIntoView = scrollIntoView
  })
  afterEach(() => {
    wrapper?.unmount()
    scrollIntoView.mockReset()
  })

  it.each([
    { name: 'scrolls a focused element that sits under the bar to just above it', id: 'under', rect: undefined, scrolls: true },
    { name: 'leaves an element above the bar alone', id: 'above', rect: undefined, scrolls: false },
    { name: 'leaves an element taller than the room above the bar alone', id: 'under', rect: box(100, 700), scrolls: false },
  ])('$name', ({ id, rect, scrolls }) => {
    mountPage('fixed')
    if (rect) vi.spyOn(document.getElementById(id)!, 'getBoundingClientRect').mockReturnValue(rect)
    focus(id)
    if (scrolls) expect(scrollIntoView).toHaveBeenCalledWith({ block: 'nearest' })
    else expect(scrollIntoView).not.toHaveBeenCalled()
  })

  describe('while a press is in progress', () => {
    it.each(['pointerdown', 'mousedown'])('a focus after %s is left alone, so the press is not lost', (type) => {
      mountPage('fixed')
      press('under', type)
      focus('under')
      expect(scrollIntoView).not.toHaveBeenCalled()
    })

    it.each(['click', 'keydown', 'pointercancel'])('%s ends the press', (type) => {
      mountPage('fixed')
      press('under', 'pointerdown')
      press('above', type)
      focus('under')
      expect(scrollIntoView).toHaveBeenCalledWith({ block: 'nearest' })
    })

    it.each(['pointerup', 'mouseup'])('%s ends it after the focus that follows', (type) => {
      vi.useFakeTimers()
      try {
        mountPage('fixed')
        press('under', 'pointerdown')
        press('under', type)
        focus('under')
        expect(scrollIntoView).not.toHaveBeenCalled()
        vi.runAllTimers()
        focus('under')
        expect(scrollIntoView).toHaveBeenCalledWith({ block: 'nearest' })
      } finally {
        vi.useRealTimers()
      }
    })
  })

  it('leaves the bar and what is in it alone', () => {
    mountPage('fixed')
    focus('save')
    expect(scrollIntoView).not.toHaveBeenCalled()
  })

  it('does nothing while the bar is part of the page flow', () => {
    mountPage('static')
    focus('under')
    expect(scrollIntoView).not.toHaveBeenCalled()
  })

  it('stops listening when the page is left', () => {
    mountPage('fixed')
    wrapper!.unmount()
    wrapper = undefined
    document.body.append(Object.assign(document.createElement('input'), { id: 'late' }))
    vi.spyOn(document.getElementById('late')!, 'getBoundingClientRect').mockReturnValue(box(520, 556))
    focus('late')
    expect(scrollIntoView).not.toHaveBeenCalled()
    document.getElementById('late')!.remove()
  })
})
