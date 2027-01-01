import { describe, it, expect, vi, afterEach } from 'vitest'
import { ref } from 'vue'
import type { Editor } from '@tiptap/vue-3'
import { useRichTextPress, type ContextMenuHandle } from './useRichTextPress'

function setup(disabled = false) {
  const root = document.createElement('div')
  root.innerHTML = '<table><tbody><tr><td id="cell">x</td></tr></tbody></table><p id="para">text</p>'
  document.body.append(root)
  const menu: ContextMenuHandle = { isOpen: vi.fn(() => false), close: vi.fn() }
  const editor = { value: { view: { posAtCoords: () => ({ pos: 3 }), posAtDOM: () => 3 }, commands: { focus: vi.fn(), setNodeSelection: vi.fn() } } as unknown as Editor }
  const press = useRichTextPress(editor, () => disabled, ref(root), ref(menu))
  return { root, menu, press, editor, cell: root.querySelector('#cell')!, para: root.querySelector('#para')! }
}

function pointer(target: Element, init: Partial<PointerEventInit> = {}): PointerEvent {
  const event = new PointerEvent('pointerdown', { bubbles: true, pointerType: 'touch', isPrimary: true, ...init })
  Object.defineProperty(event, 'target', { value: target })
  return event
}

afterEach(() => { document.body.replaceChildren(); vi.restoreAllMocks() })

describe('useRichTextPress', () => {
  it('arms the table menu for a touch on a cell', () => {
    const { press, cell } = setup()
    press.onContentPointerDown(pointer(cell))
    expect(press.contextMenuTarget.value).toBe('table')
  })

  it('stops a touch on plain text before the menu sees it and arms nothing', () => {
    const { press, para } = setup()
    const event = pointer(para)
    const stop = vi.spyOn(event, 'stopPropagation')
    press.onContentPointerDown(event)
    expect(stop).toHaveBeenCalled()
    expect(press.contextMenuTarget.value).toBeNull()
  })

  it('ignores a mouse press', () => {
    const { press, cell } = setup()
    press.onContentPointerDown(pointer(cell, { pointerType: 'mouse' }))
    expect(press.contextMenuTarget.value).toBeNull()
  })

  it('closes an open menu on a touch instead of arming another', () => {
    const { press, menu, cell } = setup()
    vi.mocked(menu.isOpen).mockReturnValue(true)
    press.onContentPointerDown(pointer(cell))
    expect(menu.close).toHaveBeenCalled()
    expect(press.contextMenuTarget.value).toBeNull()
  })

  it('arms nothing in a disabled field', () => {
    const { press, cell } = setup(true)
    press.onContentPointerDown(pointer(cell))
    expect(press.contextMenuTarget.value).toBeNull()
  })

  it('sends the mouseup a finished touch resize waits for, and only then', () => {
    const { root, press } = setup()
    const up = vi.fn()
    document.addEventListener('mouseup', up)
    press.finishTouchResize()
    expect(up).not.toHaveBeenCalled()
    const handle = document.createElement('div')
    handle.dataset.resizeState = 'true'
    root.append(handle)
    press.finishTouchResize()
    expect(up).toHaveBeenCalledTimes(1)
    document.removeEventListener('mouseup', up)
  })

  it('places the selection for a long press only when the menu opens, and only once', () => {
    const { press, cell, editor } = setup()
    const focus = editor.value.commands.focus as ReturnType<typeof vi.fn>
    press.onContentPointerDown(pointer(cell, { clientX: 5, clientY: 6 }))
    expect(focus).not.toHaveBeenCalled()
    press.onContextMenuOpen()
    expect(focus).toHaveBeenCalledTimes(1)
    press.onContextMenuOpen()
    expect(focus).toHaveBeenCalledTimes(1)
  })
})
