import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { mount, flushPromises, type VueWrapper } from '@vue/test-utils'
import { nextTick } from 'vue'
import { setActivePinia, createPinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import type { Editor } from '@tiptap/vue-3'
import RichTextInput from './RichTextInput.vue'
import RichTextContextMenu from './RichTextContextMenu.vue'
import RichTextImageAltDialog from './RichTextImageAltDialog.vue'

// Table and image actions reached without a right click: the toolbar route, and the touch long
// press that opens the context menu.
const i18n = createI18n({
  legacy: false, locale: 'en', fallbackLocale: 'en',
  messages: { en: { common: { cancel: 'Cancel', confirm: 'Confirm' }, fields: { richtext: {
    table: 'Table', tableActions: 'Table actions', editAlt: 'Edit alt text',
    addRowBefore: 'Add row above', addRowAfter: 'Add row below',
    addColumnBefore: 'Add column left', addColumnAfter: 'Add column right',
    deleteRow: 'Delete row', deleteColumn: 'Delete column',
    toggleHeaderRow: 'Toggle header row', deleteTable: 'Delete table',
    tableSizeCols: '{count} column | {count} columns', tableSizeRows: '{count} row | {count} rows',
    customSize: 'Custom size…', placeholder: 'Write something…',
  } } } },
})
const globalOpts = {
  plugins: [i18n], stubs: { Button: true, MediaGrid: true, teleport: true }, renderStubDefaultSlot: true,
}

if (!document.elementFromPoint) document.elementFromPoint = () => null
if (!Range.prototype.getClientRects) Range.prototype.getClientRects = () => [] as unknown as DOMRectList
if (!Range.prototype.getBoundingClientRect) {
  Range.prototype.getBoundingClientRect = () => ({
    top: 0, bottom: 0, left: 0, right: 0, width: 0, height: 0, x: 0, y: 0, toJSON: () => undefined,
  }) as DOMRect
}

const IMG = '<p><img src="https://example.com/cat.png" alt="a cat"></p>'
const TABLE = '<table><tbody><tr><td>a</td><td>b</td></tr><tr><td>c</td><td>d</td></tr></tbody></table>'

async function waitForEditorReactivity(): Promise<void> {
  await new Promise<void>((resolve) => requestAnimationFrame(() => requestAnimationFrame(() => resolve())))
  await flushPromises()
}

function editorOf(w: VueWrapper): Editor {
  return (w.vm as unknown as { editor: Editor }).editor
}

// Returns a spy on the event's stopPropagation: jsdom clears the event's own flag after dispatch.
function press(type: string, el: Element, pointerType: string, isPrimary = true): ReturnType<typeof vi.spyOn> {
  const ev = new MouseEvent(type, { bubbles: true, cancelable: true, clientX: 5, clientY: 6 })
  Object.defineProperty(ev, 'pointerType', { value: pointerType })
  Object.defineProperty(ev, 'isPrimary', { value: isPrimary })
  const stop = vi.spyOn(ev, 'stopPropagation')
  el.dispatchEvent(ev)
  return stop
}

function tableTarget(w: VueWrapper): string | null {
  return w.findComponent(RichTextContextMenu).props('target')
}

function cellPos(ed: Editor, which: number): number {
  let n = 0
  let found = -1
  ed.state.doc.descendants((node, pos) => {
    if (node.type.name === 'tableCell' && n++ === which) found = pos + 2
  })
  return found
}

function imagePos(ed: Editor): number {
  let found = -1
  ed.state.doc.descendants((node, pos) => { if (node.type.name === 'image') found = pos })
  return found
}

function rowCount(w: VueWrapper): number {
  return w.findAll('.ProseMirror tr').length
}

beforeEach(() => { setActivePinia(createPinia()) })
afterEach(() => { vi.restoreAllMocks() })

describe('toolbar table actions', () => {
  async function inTable(disabled = false): Promise<VueWrapper> {
    const w = mount(RichTextInput, { props: { modelValue: TABLE, disabled }, global: globalOpts })
    await flushPromises()
    editorOf(w).commands.setTextSelection(cellPos(editorOf(w), 0))
    await waitForEditorReactivity()
    return w
  }

  it('names the table button for its actions while the caret is in a table', async () => {
    const w = await inTable()
    expect(w.get('[data-cmd="table"]').attributes('aria-label')).toBe('Table actions')
    w.unmount()
  })

  it('keeps the plain name outside a table', async () => {
    const w = mount(RichTextInput, { props: { modelValue: '<p>a</p>' }, global: globalOpts })
    await flushPromises()
    expect(w.get('[data-cmd="table"]').attributes('aria-label')).toBe('Table')
    w.unmount()
  })

  it('runs the same action as the context menu and keeps the caret in the table', async () => {
    const w = await inTable()
    await w.get('[data-cmd="table"]').trigger('click')
    await w.get('[data-cmd="table-addRowAfter"]').trigger('click')
    await flushPromises()
    expect(rowCount(w)).toBe(3)
    expect(editorOf(w).isActive('table')).toBe(true)
    w.unmount()
  })

  it('applies a second action to the same cell', async () => {
    const w = await inTable()
    for (const cmd of ['table-addRowAfter', 'table-addRowAfter']) {
      await waitForEditorReactivity()
      await w.get('[data-cmd="table"]').trigger('click')
      await w.get(`[data-cmd="${cmd}"]`).trigger('click')
      await flushPromises()
    }
    expect(rowCount(w)).toBe(4)
    w.unmount()
  })

  it('deletes the table, closes the popover and goes back to the plain button', async () => {
    const w = await inTable()
    await w.get('[data-cmd="table"]').trigger('click')
    await w.get('[data-cmd="table-deleteTable"]').trigger('click')
    await waitForEditorReactivity()
    expect(w.find('.ProseMirror table').exists()).toBe(false)
    expect(w.find('[data-cmd="table-deleteTable"]').exists()).toBe(false)
    expect(w.get('[data-cmd="table"]').attributes('aria-label')).toBe('Table')
    w.unmount()
  })

  it('closes the open popover when the field becomes disabled', async () => {
    const w = await inTable()
    await w.get('[data-cmd="table"]').trigger('click')
    expect(w.get('[data-cmd="table"]').attributes('data-state')).toBe('open')
    await w.setProps({ disabled: true })
    await waitForEditorReactivity()
    expect(w.get('[data-cmd="table"]').attributes('data-state')).toBe('closed')
    w.unmount()
  })

  it('offers no table actions in a disabled field', async () => {
    const w = await inTable(true)
    expect(w.get('[data-cmd="table"]').attributes('aria-label')).toBe('Table')
    w.unmount()
  })
})

describe('toolbar image description button', () => {
  it('is absent until an image is selected', async () => {
    const w = mount(RichTextInput, { props: { modelValue: IMG }, global: globalOpts })
    await flushPromises()
    await waitForEditorReactivity()
    expect(w.find('[data-cmd="imageAlt"]').exists()).toBe(false)
    editorOf(w).commands.setNodeSelection(imagePos(editorOf(w)))
    await waitForEditorReactivity()
    expect(w.find('[data-cmd="imageAlt"]').exists()).toBe(true)
    expect(w.get('[data-cmd="imageAlt"]').attributes('aria-label')).toBe('Edit alt text')
    w.unmount()
  })

  it('opens the alt dialog seeded with the selected image', async () => {
    const w = mount(RichTextInput, { props: { modelValue: IMG }, global: globalOpts })
    await flushPromises()
    editorOf(w).commands.setNodeSelection(imagePos(editorOf(w)))
    await waitForEditorReactivity()
    await w.get('[data-cmd="imageAlt"]').trigger('click')
    await flushPromises()
    const dialog = w.findComponent(RichTextImageAltDialog)
    expect(dialog.props('open')).toBe(true)
    expect(dialog.props('alt')).toBe('a cat')
    w.unmount()
  })

  it('is absent in a disabled field', async () => {
    const w = mount(RichTextInput, { props: { modelValue: IMG, disabled: true }, global: globalOpts })
    await flushPromises()
    editorOf(w).commands.setNodeSelection(imagePos(editorOf(w)))
    await waitForEditorReactivity()
    expect(w.find('[data-cmd="imageAlt"]').exists()).toBe(false)
    w.unmount()
  })
})

describe('a document that ends in a block with no paragraph after it', () => {
  const ENDS_IN_CODE = '<p>a</p><pre><code>code</code></pre>'

  async function settle(): Promise<void> {
    await new Promise<void>((resolve) => { setTimeout(resolve, 0) })
    await new Promise<void>((resolve) => { setTimeout(resolve, 0) })
    await flushPromises()
  }

  it.each([false, true])('has its trailing paragraph from the start and emits nothing (disabled: %s)', async (disabled) => {
    const w = mount(RichTextInput, { props: { modelValue: ENDS_IN_CODE, disabled }, global: globalOpts })
    await settle()
    expect(editorOf(w).state.doc.lastChild?.type.name).toBe('paragraph')
    expect(w.emitted('update:modelValue')).toBeUndefined()
    w.unmount()
  })

  it('leaves nothing to undo after opening the document', async () => {
    const w = mount(RichTextInput, { props: { modelValue: ENDS_IN_CODE }, global: globalOpts })
    await settle()
    expect(editorOf(w).can().undo()).toBe(false)
    w.unmount()
  })
})

describe('long press', () => {
  async function mountBoth(): Promise<VueWrapper> {
    const w = mount(RichTextInput, {
      props: { modelValue: `${IMG}<p>text</p>${TABLE}` }, global: globalOpts, attachTo: document.body,
    })
    await flushPromises()
    return w
  }

  it.each(['touch', 'pen'])('arms the table menu for a %s press on a cell, stopping nothing', async (type) => {
    const w = await mountBoth()
    const stop = press('pointerdown', w.get('.ProseMirror td').element, type)
    expect(stop).not.toHaveBeenCalled()
    await nextTick()
    expect(tableTarget(w)).toBe('table')
    w.unmount()
  })

  it('arms the image menu for a touch press on an image', async () => {
    const w = await mountBoth()
    press('pointerdown', w.get('.ProseMirror img').element, 'touch')
    await nextTick()
    expect(tableTarget(w)).toBe('image')
    w.unmount()
  })

  it.each(['touch', 'pen'])('stops a %s press anywhere else before reka can time it', async (type) => {
    const w = await mountBoth()
    press('pointerdown', w.get('.ProseMirror img').element, 'touch')
    const p = w.findAll('.ProseMirror > p').at(-1)!.element
    const stop = press('pointerdown', p, type)
    expect(stop).toHaveBeenCalled()
    await nextTick()
    expect(tableTarget(w)).toBeNull()
    w.unmount()
  })

  it('ignores a mouse press', async () => {
    const w = await mountBoth()
    const stop = press('pointerdown', w.findAll('.ProseMirror > p').at(-1)!.element, 'mouse')
    expect(stop).not.toHaveBeenCalled()
    expect(tableTarget(w)).toBeNull()
    w.unmount()
  })

  it('moves no selection and takes no focus while pressing', async () => {
    const w = await mountBoth()
    const ed = editorOf(w)
    const before = ed.state.selection.from
    const posAt = vi.spyOn(ed.view, 'posAtCoords')
    press('pointerdown', w.get('.ProseMirror td').element, 'touch')
    press('pointerdown', w.get('.ProseMirror img').element, 'touch')
    await nextTick()
    expect(ed.state.selection.from).toBe(before)
    expect(posAt).not.toHaveBeenCalled()
    expect(document.activeElement).not.toBe(ed.view.dom)
    w.unmount()
  })

  it('places the selection at the pressed point when the menu opens', async () => {
    const w = await mountBoth()
    const ed = editorOf(w)
    const target = cellPos(ed, 3)
    vi.spyOn(ed.view, 'posAtCoords').mockReturnValue({ pos: target, inside: -1, affinity: 0 })
    press('pointerdown', w.get('.ProseMirror td').element, 'touch')
    expect(ed.state.selection.from).not.toBe(target)
    w.findComponent(RichTextContextMenu).vm.$emit('open')
    expect(ed.state.selection.from).toBe(target)
    w.unmount()
  })

  it('selects the image when the menu opens over an image', async () => {
    const w = await mountBoth()
    const ed = editorOf(w)
    press('pointerdown', w.get('.ProseMirror img').element, 'touch')
    w.findComponent(RichTextContextMenu).vm.$emit('open')
    expect(ed.state.selection.constructor.name).toBe('NodeSelection')
    w.unmount()
  })

  it('places the selection a single time when a contextmenu event follows the press', async () => {
    const w = await mountBoth()
    const ed = editorOf(w)
    const first = cellPos(ed, 1)
    const second = cellPos(ed, 3)
    const posAt = vi.spyOn(ed.view, 'posAtCoords')
      .mockReturnValueOnce({ pos: first, inside: -1, affinity: 0 })
      .mockReturnValue({ pos: second, inside: -1, affinity: 0 })
    const cell = w.get('.ProseMirror td').element
    press('pointerdown', cell, 'touch')
    cell.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))
    w.findComponent(RichTextContextMenu).vm.$emit('open')
    expect(posAt).toHaveBeenCalledTimes(1)
    expect(ed.state.selection.from).toBe(first)
    w.unmount()
  })

  it('ignores a press when the field is disabled', async () => {
    const w = mount(RichTextInput, { props: { modelValue: TABLE, disabled: true }, global: globalOpts })
    await flushPromises()
    press('pointerdown', w.get('.ProseMirror td').element, 'touch')
    await nextTick()
    expect(tableTarget(w)).toBeNull()
    w.findComponent(RichTextContextMenu).vm.$emit('open')
    w.unmount()
  })

  it('leaves the selection alone when the menu opens with nothing pressed', async () => {
    const w = await mountBoth()
    const ed = editorOf(w)
    const before = ed.state.selection.from
    const posAt = vi.spyOn(ed.view, 'posAtCoords')
    w.findComponent(RichTextContextMenu).vm.$emit('open')
    expect(posAt).not.toHaveBeenCalled()
    expect(ed.state.selection.from).toBe(before)
    w.unmount()
  })
})

describe('a press while the menu is open or another finger is down', () => {
  async function mountBoth(): Promise<VueWrapper> {
    const w = mount(RichTextInput, {
      props: { modelValue: `<p>text</p>${TABLE}` }, global: globalOpts, attachTo: document.body,
    })
    await flushPromises()
    return w
  }

  async function openMenuOnCell(w: VueWrapper): Promise<void> {
    w.get('.ProseMirror td').element.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))
    await nextTick()
    await nextTick()
    await nextTick()
    expect(isOpen(w)).toBe(true)
  }

  const isOpen = (w: VueWrapper): boolean =>
    (w.findComponent(RichTextContextMenu).vm as unknown as { isOpen: () => boolean }).isOpen()

  it.each([
    ['text', '.ProseMirror > p'],
    ['another cell', '.ProseMirror td:nth-child(2)'],
  ])('closes the open menu on a touch press on %s, stops it and keeps the target and selection', async (_label, selector) => {
    const w = await mountBoth()
    await openMenuOnCell(w)
    const ed = editorOf(w)
    const before = ed.state.selection.from
    const stop = press('pointerdown', w.get(selector).element, 'touch')
    await nextTick()
    expect(stop).toHaveBeenCalled()
    expect(isOpen(w)).toBe(false)
    expect(tableTarget(w)).toBe('table')
    expect(ed.state.selection.from).toBe(before)
    w.unmount()
  })

  it('leaves the first finger armed when a second finger goes down', async () => {
    const w = await mountBoth()
    const ed = editorOf(w)
    const target = cellPos(ed, 3)
    vi.spyOn(ed.view, 'posAtCoords').mockReturnValue({ pos: target, inside: -1, affinity: 0 })
    press('pointerdown', w.get('.ProseMirror td').element, 'touch')
    const stop = press('pointerdown', w.get('.ProseMirror > p').element, 'touch', false)
    await nextTick()
    expect(stop).toHaveBeenCalled()
    expect(tableTarget(w)).toBe('table')
    w.findComponent(RichTextContextMenu).vm.$emit('open')
    expect(ed.state.selection.from).toBe(target)
    w.unmount()
  })

  it('stops a second finger that is not on a cell or an image without arming anything', async () => {
    const w = await mountBoth()
    const stop = press('pointerdown', w.get('.ProseMirror td').element, 'touch', false)
    await nextTick()
    expect(stop).toHaveBeenCalled()
    expect(tableTarget(w)).toBeNull()
    w.unmount()
  })
})

describe('a finger lifted after dragging an image handle', () => {
  async function mountImage(): Promise<VueWrapper> {
    const w = mount(RichTextInput, { props: { modelValue: IMG }, global: globalOpts, attachTo: document.body })
    await flushPromises()
    return w
  }

  it.each(['touchend', 'touchcancel'])('sends the mouseup the resize waits for on %s', async (type) => {
    const w = await mountImage()
    const container = w.get('[data-resize-container]').element as HTMLElement
    container.dataset.resizeState = 'true'
    const sent = vi.fn()
    document.addEventListener('mouseup', sent)
    container.dispatchEvent(new Event(type, { bubbles: true }))
    document.removeEventListener('mouseup', sent)
    expect(sent).toHaveBeenCalledTimes(1)
    w.unmount()
  })

  it('sends nothing when no handle is being dragged', async () => {
    const w = await mountImage()
    const sent = vi.fn()
    document.addEventListener('mouseup', sent)
    w.get('[data-resize-container]').element.dispatchEvent(new Event('touchend', { bubbles: true }))
    document.removeEventListener('mouseup', sent)
    expect(sent).not.toHaveBeenCalled()
    w.unmount()
  })
})
