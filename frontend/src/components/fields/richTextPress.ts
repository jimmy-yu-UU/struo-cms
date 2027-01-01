/**
 * What a right click or a touch press landed on, shared by the `contextmenu` and `pointerdown`
 * handlers so both route the same way.
 *
 * The image check comes first and the order is load-bearing: `<td><img></td>` is legal content, and
 * a table check alone would send a press on that image to the table menu.
 */
import { isInEditorTable } from './richTextTableActions'
import { isEditorImage } from './richTextImageActions'

export type PressTarget = { kind: 'image'; img: HTMLImageElement } | { kind: 'table' }

export interface PressPoint { x: number; y: number }

// The part of the TipTap editor `placeSelection` touches, so it can be checked without layout.
export interface PressSelectionEditor {
  view: {
    hasFocus: () => boolean
    focus: () => void
    posAtCoords: (coords: { left: number; top: number }) => { pos: number } | null
    posAtDOM: (node: Node, offset: number) => number
  }
  commands: {
    focus: (position?: number) => unknown
    setNodeSelection: (position: number) => unknown
  }
}

export function resolvePressTarget(target: EventTarget | null, root: HTMLElement): PressTarget | null {
  const img = isEditorImage(target, root)
  if (img) return { kind: 'image', img }
  return isInEditorTable(target, root) ? { kind: 'table' } : null
}

// Same test reka's context-menu trigger uses to start a long press: anything that is not a mouse.
export function isTouchOrPen(event: { pointerType: string }): boolean {
  return event.pointerType !== 'mouse'
}

/**
 * Puts DOM focus in the editor before a command builds its transaction. TipTap's focus command
 * focuses the editor while it holds a transaction it has not dispatched yet, and Safari (every
 * browser on iOS) answers the focus with a transaction of its own, so the held one is rejected as
 * mismatched. With the editor already focused the command has nothing left to focus.
 */
export function focusEditorView(ed: Pick<PressSelectionEditor['view'], 'hasFocus' | 'focus'>): void {
  if (!ed.hasFocus()) ed.focus()
}

/**
 * Commands act on the current selection, so the selection has to move to what was pressed first.
 * An image is selected as a node; a table cell takes the caret at the pressed point (which needs
 * real layout, so a live browser is what checks the position it resolves).
 */
export function placeSelection(ed: PressSelectionEditor, hit: PressTarget, point: PressPoint): void {
  if (hit.kind === 'image') {
    // The <img> sits first inside the node view's container, so offset 0 is the spot just before
    // the image node, which is what a node selection needs.
    ed.commands.setNodeSelection(ed.view.posAtDOM(hit.img, 0))
    return
  }
  const at = ed.view.posAtCoords({ left: point.x, top: point.y })
  if (!at) return
  focusEditorView(ed.view)
  ed.commands.focus(at.pos)
}
