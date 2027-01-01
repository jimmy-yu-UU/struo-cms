// TipTap's image resize view commits the size it reads from the image when the pointer is
// released, even when the press never moved, which would store the width an image happened to
// have. This commits only when the displayed size differs from the size at the press.

// A size change smaller than this, in pixels, counts as no movement.
export const MIN_RESIZE_MOVE = 3

// The parts of TipTap's `ResizableNodeView` that the guard uses.
export type ResizableView = {
  container: HTMLElement
  element: HTMLElement
  onCommit: (width: number, height: number) => void
}

type DragStart = { width: number; height: number; inlineWidth: string; inlineHeight: string }

export function guardUnmovedResize(view: ResizableView): void {
  let drag: DragStart | null = null
  const begin = (): void => {
    const { element } = view
    drag = {
      width: element.offsetWidth,
      height: element.offsetHeight,
      inlineWidth: element.style.width,
      inlineHeight: element.style.height,
    }
  }
  // Capturing, so the size is read before the handle's own listener starts the drag.
  view.container.addEventListener('mousedown', begin, true)
  view.container.addEventListener('touchstart', begin, true)

  const commit = view.onCommit
  view.onCommit = (width, height) => {
    const finished = drag
    drag = null
    const moved = !finished
      || Math.abs(width - finished.width) >= MIN_RESIZE_MOVE
      || Math.abs(height - finished.height) >= MIN_RESIZE_MOVE
    if (moved) {
      commit(width, height)
      return
    }
    // A change that did not count left its size on the image; the stored size stays as it was.
    view.element.style.width = finished.inlineWidth
    view.element.style.height = finished.inlineHeight
  }
}

// An image narrower or shorter than this, in pixels, is small: only its bottom-right handle gets
// the larger touch area (tokens.css), so the rest of the image can still be tapped.
export const SMALL_IMAGE = 72

export type MarkableView = { container: HTMLElement; element: HTMLElement; destroy: () => void }

// Keeps `data-small` on the view's container while the image is small.
export function markSmallImage(view: MarkableView): void {
  if (typeof ResizeObserver === 'undefined') return
  const update = (): void => {
    const { width, height } = view.element.getBoundingClientRect()
    view.container.toggleAttribute('data-small', Math.min(width, height) < SMALL_IMAGE)
  }
  const observer = new ResizeObserver(update)
  observer.observe(view.element)
  const destroy = view.destroy.bind(view)
  view.destroy = () => {
    observer.disconnect()
    destroy()
  }
}
