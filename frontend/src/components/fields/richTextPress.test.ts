import { describe, it, expect, afterEach, vi } from 'vitest'
import { resolvePressTarget, isTouchOrPen, placeSelection, focusEditorView, type PressSelectionEditor } from './richTextPress'

function build(): { root: HTMLElement; img: HTMLImageElement; cell: HTMLElement; p: HTMLElement; cellImg: HTMLImageElement } {
  const host = document.createElement('div')
  host.innerHTML =
    '<div class="pm"><p id="p">text</p><div data-resize-container><img id="i" src="a.png"></div>'
    + '<table><tbody><tr><td id="c">cell<img id="ci" src="b.png"></td></tr></tbody></table></div>'
  document.body.appendChild(host)
  const q = <T extends HTMLElement>(s: string) => host.querySelector(s) as T
  return { root: q('.pm'), img: q('#i'), cell: q('#c'), p: q('#p'), cellImg: q('#ci') }
}

afterEach(() => { document.body.innerHTML = '' })

describe('resolvePressTarget', () => {
  it('resolves an image to the image and a cell to the table', () => {
    const { root, img, cell } = build()
    expect(resolvePressTarget(img, root)).toEqual({ kind: 'image', img })
    expect(resolvePressTarget(cell, root)).toEqual({ kind: 'table' })
  })

  it('prefers the image over the table around it', () => {
    const { root, cellImg } = build()
    expect(resolvePressTarget(cellImg, root)).toEqual({ kind: 'image', img: cellImg })
  })

  it('resolves a paragraph and a missing target to nothing', () => {
    const { root, p } = build()
    expect(resolvePressTarget(p, root)).toBeNull()
    expect(resolvePressTarget(null, root)).toBeNull()
  })
})

describe('isTouchOrPen', () => {
  it.each([['touch', true], ['pen', true], ['mouse', false]])('%s -> %s', (pointerType, expected) => {
    expect(isTouchOrPen({ pointerType })).toBe(expected)
  })
})

describe('placeSelection', () => {
  function fakeEditor(pos: number | null): { ed: PressSelectionEditor; focus: ReturnType<typeof vi.fn>; node: ReturnType<typeof vi.fn>; viewFocus: ReturnType<typeof vi.fn> } {
    const focus = vi.fn()
    const node = vi.fn()
    const viewFocus = vi.fn()
    const ed: PressSelectionEditor = {
      view: {
        posAtCoords: () => (pos === null ? null : { pos }),
        posAtDOM: () => 7,
        hasFocus: () => false,
        focus: viewFocus,
      },
      commands: { focus, setNodeSelection: node },
    }
    return { ed, focus, node, viewFocus }
  }

  it('focuses the position under the pressed point for a table', () => {
    const { ed, focus } = fakeEditor(12)
    placeSelection(ed, { kind: 'table' }, { x: 3, y: 4 })
    expect(focus).toHaveBeenCalledWith(12)
  })

  it('focuses the editor view before the focus command builds its transaction', () => {
    const { ed, focus, viewFocus } = fakeEditor(12)
    const order: string[] = []
    viewFocus.mockImplementation(() => order.push('view'))
    focus.mockImplementation(() => order.push('command'))
    placeSelection(ed, { kind: 'table' }, { x: 3, y: 4 })
    expect(order).toEqual(['view', 'command'])
  })

  it('leaves the selection alone when no position resolves', () => {
    const { ed, focus, viewFocus } = fakeEditor(null)
    placeSelection(ed, { kind: 'table' }, { x: 3, y: 4 })
    expect(focus).not.toHaveBeenCalled()
    expect(viewFocus).not.toHaveBeenCalled()
  })

  it('selects the image node for an image', () => {
    const { ed, node } = fakeEditor(12)
    const img = document.createElement('img')
    placeSelection(ed, { kind: 'image', img }, { x: 3, y: 4 })
    expect(node).toHaveBeenCalledWith(7)
  })
})

describe('focusEditorView', () => {
  it('focuses a view that has no focus and leaves a focused one alone', () => {
    const focus = vi.fn()
    focusEditorView({ hasFocus: () => false, focus })
    focusEditorView({ hasFocus: () => true, focus })
    expect(focus).toHaveBeenCalledTimes(1)
  })
})
