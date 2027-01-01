// TipTap's image resize view commits the size it reads from the image when the pointer is
// released, even when the press never moved, which would store the width an image happened to
// have. This keeps a press or a tiny movement from saving anything.

// A size change smaller than this, in pixels, counts as no movement.
export const MIN_RESIZE_MOVE = 3

// The parts of TipTap's `ResizableNodeView` that the guard uses.
export type ResizableView = {
  container: HTMLElement
  element: HTMLElement
  onResize?: (width: number, height: number) => void
  onCommit: (width: number, height: number) => void
}

type DragStart = { width: number; height: number; inlineWidth: string; inlineHeight: string; moved: boolean }

export function guardUnmovedResize(view: ResizableView): void {
  let drag: DragStart | null = null
  const begin = (): void => {
    const { element } = view
    drag = {
      width: element.offsetWidth,
      height: element.offsetHeight,
      inlineWidth: element.style.width,
      inlineHeight: element.style.height,
      moved: false,
    }
  }
  // Capturing, so the size is read before the handle's own listener starts the drag.
  view.container.addEventListener('mousedown', begin, true)
  view.container.addEventListener('touchstart', begin, true)

  const resize = view.onResize
  view.onResize = (width, height) => {
    if (drag && (Math.abs(width - drag.width) >= MIN_RESIZE_MOVE || Math.abs(height - drag.height) >= MIN_RESIZE_MOVE)) {
      drag.moved = true
    }
    resize?.(width, height)
  }

  const commit = view.onCommit
  view.onCommit = (width, height) => {
    const finished = drag
    drag = null
    if (finished?.moved) {
      commit(width, height)
      return
    }
    // A movement that did not count left its size on the image; the stored size stays as it was.
    if (finished) {
      view.element.style.width = finished.inlineWidth
      view.element.style.height = finished.inlineHeight
    }
  }
}
