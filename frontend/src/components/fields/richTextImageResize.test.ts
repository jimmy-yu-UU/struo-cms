import { afterEach, describe, it, expect, vi } from 'vitest'
import { guardUnmovedResize, markSmallImage, MIN_RESIZE_MOVE, SMALL_IMAGE } from './richTextImageResize'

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

describe('markSmallImage', () => {
  let notify: () => void = () => undefined
  let disconnected = false
  class FakeObserver {
    constructor(callback: () => void) { notify = callback }
    observe(): void { /* the test calls notify */ }
    disconnect(): void { disconnected = true }
  }

  afterEach(() => { vi.unstubAllGlobals(); disconnected = false })

  function setup(width: number, height: number) {
    vi.stubGlobal('ResizeObserver', FakeObserver)
    const container = document.createElement('div')
    const element = document.createElement('img')
    container.append(element)
    const size = { width, height }
    element.getBoundingClientRect = () => ({ ...size, x: 0, y: 0, top: 0, left: 0, right: size.width, bottom: size.height, toJSON: () => ({}) })
    const destroy = vi.fn()
    const view = { container, element, destroy }
    markSmallImage(view)
    return { view, container, size, destroy }
  }

  it('marks an image narrower or shorter than the limit and clears the mark when it grows', () => {
    const { container, size } = setup(SMALL_IMAGE - 1, 200)
    notify()
    expect(container.hasAttribute('data-small')).toBe(true)
    size.width = SMALL_IMAGE
    notify()
    expect(container.hasAttribute('data-small')).toBe(false)
    size.height = 10
    notify()
    expect(container.hasAttribute('data-small')).toBe(true)
  })

  it('stops observing when the view is destroyed, and still runs its own destroy', () => {
    const { view, destroy } = setup(300, 300)
    view.destroy()
    expect(disconnected).toBe(true)
    expect(destroy).toHaveBeenCalledOnce()
  })

  it('does nothing where the browser has no ResizeObserver', () => {
    vi.stubGlobal('ResizeObserver', undefined)
    const container = document.createElement('div')
    const view = { container, element: document.createElement('img'), destroy: vi.fn() }
    expect(() => markSmallImage(view)).not.toThrow()
  })
})
