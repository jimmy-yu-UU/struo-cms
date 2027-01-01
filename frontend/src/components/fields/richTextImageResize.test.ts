import { describe, it, expect, vi } from 'vitest'
import { guardUnmovedResize, MIN_RESIZE_MOVE } from './richTextImageResize'

function makeView(width = 120, height = 80) {
  const container = document.createElement('div')
  const handle = document.createElement('div')
  const element = document.createElement('img')
  container.append(element, handle)
  Object.defineProperty(element, 'offsetWidth', { value: width })
  Object.defineProperty(element, 'offsetHeight', { value: height })
  const onResize = vi.fn((w: number, h: number) => {
    element.style.width = `${w}px`
    element.style.height = `${h}px`
  })
  const onCommit = vi.fn()
  const view = { container, element, onResize, onCommit }
  guardUnmovedResize(view)
  return { view, handle, element, onResize, onCommit, press: () => handle.dispatchEvent(new MouseEvent('mousedown', { bubbles: true })) }
}

describe('guardUnmovedResize', () => {
  it('commits nothing when the drag never resized the image', () => {
    const { view, press, onCommit } = makeView()
    press()
    view.onCommit(120, 80)
    expect(onCommit).not.toHaveBeenCalled()
  })

  it('treats a movement below the threshold as none and puts the inline size back', () => {
    const { view, element, press, onCommit } = makeView()
    element.style.width = '100px'
    press()
    view.onResize?.(120 + MIN_RESIZE_MOVE - 1, 80)
    expect(element.style.width).not.toBe('100px')
    view.onCommit(122, 80)
    expect(onCommit).not.toHaveBeenCalled()
    expect(element.style.width).toBe('100px')
    expect(element.style.height).toBe('')
  })

  it('commits a drag that moved the size by the threshold or more', () => {
    const { view, press, onCommit } = makeView()
    press()
    view.onResize?.(120 + MIN_RESIZE_MOVE, 80)
    view.onCommit(123, 80)
    expect(onCommit).toHaveBeenCalledExactlyOnceWith(123, 80)
  })

  it('judges each drag on its own', () => {
    const { view, press, onCommit } = makeView()
    press()
    view.onResize?.(160, 80)
    view.onCommit(160, 80)
    press()
    view.onCommit(160, 80)
    expect(onCommit).toHaveBeenCalledTimes(1)
  })

  it('starts a drag from a touch as well', () => {
    const { view, handle, onCommit } = makeView()
    handle.dispatchEvent(new Event('touchstart', { bubbles: true }))
    view.onCommit(120, 80)
    expect(onCommit).not.toHaveBeenCalled()
  })
})
