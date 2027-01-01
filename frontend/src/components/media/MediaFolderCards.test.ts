import { describe, it, expect, vi } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { nextTick } from 'vue'
import { createI18n } from 'vue-i18n'
import MediaFolderCards from './MediaFolderCards.vue'
import type { FolderRow } from '../../lib/folderTree'
import { DRAG_MIME, serializeMovePayload, type MovePayload } from '../../lib/mediaMove'

const i18n = createI18n({
  legacy: false,
  locale: 'en',
  fallbackLocale: 'en',
  messages: { en: { media: {
    folderRename: 'Rename folder', folderDelete: 'Delete folder', folderOpen: 'Open folder {name}',
    menuOpen: 'Open', menuMove: 'Move to…', menuRename: 'Rename', menuDelete: 'Delete',
  } } },
})

const folders: FolderRow[] = [
  { id: 'a', name: 'Alpha', parentId: null },
  { id: 'b', name: 'Beta', parentId: null },
]

function mountCards(canManage: boolean, extraProps: Record<string, unknown> = {}) {
  return mount(MediaFolderCards, {
    props: { folders, canManage, ...extraProps },
    global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
  })
}

async function openCardMenu(w: ReturnType<typeof mountCards>, index = 0) {
  await w.findAll('.folder-card')[index].trigger('contextmenu')
  await flushPromises()
}

describe('MediaFolderCards', () => {
  it('renders a card per folder with its name', () => {
    const w = mountCards(false)
    const cards = w.findAll('.folder-card')
    expect(cards).toHaveLength(2)
    expect(cards[0].text()).toContain('Alpha')
    expect(cards[1].text()).toContain('Beta')
  })

  it('emits open with the folder id when a card is clicked', async () => {
    const w = mountCards(false)
    await w.findAll('.folder-card')[1].trigger('click')
    expect(w.emitted('open')).toEqual([['b']])
  })

  it('shows no manage buttons when canManage is false', () => {
    const w = mountCards(false)
    expect(w.findAllComponents({ name: 'Button' })).toHaveLength(0)
  })

  it('shows rename/delete buttons when canManage is true and stops click propagation', async () => {
    const w = mountCards(true)
    const firstCard = w.findAll('.folder-card')[0]
    const buttons = firstCard.findAllComponents({ name: 'Button' })
    expect(buttons).toHaveLength(2)

    await buttons[0].trigger('click')
    expect(w.emitted('rename')).toEqual([[folders[0]]])
    expect(w.emitted('open')).toBeUndefined()

    await buttons[1].trigger('click')
    expect(w.emitted('remove')).toEqual([[folders[0]]])
    expect(w.emitted('open')).toBeUndefined()
  })

  describe('open control', () => {
    const INTERACTIVE = 'button, a[href], input, select, textarea, [role="button"], [role="checkbox"], [tabindex]'

    it('is a small real button named "Open folder <name>", and the card itself is not a focusable control', () => {
      const w = mountCards(true, { canMove: true, selection: { files: [], folders: ['b'] } })
      const card = w.findAll('.folder-card')[1]
      expect(card.attributes('role')).toBeUndefined()
      expect(card.attributes('tabindex')).toBeUndefined()
      const open = card.get('button.folder-card__open')
      expect(open.attributes('type')).toBe('button')
      expect(open.attributes('aria-label')).toBe('Open folder Beta')
      expect(open.text()).toBe('')
      expect(open.find('.lucide-folder').exists()).toBe(true)
    })

    it('keeps the folder name and the draggable card outside any button', () => {
      const w = mountCards(false, { canMove: true })
      const card = w.findAll('.folder-card')[0]
      expect(card.attributes('draggable')).toBe('true')
      const name = card.get('.folder-card__name')
      expect(name.text()).toBe('Alpha')
      expect(name.element.closest('button')).toBeNull()
    })

    it('opens exactly once when the open button is activated (Enter and Space on a native button fire click)', async () => {
      const w = mountCards(false)
      await w.findAll('.folder-card__open')[1].trigger('click')
      expect(w.emitted('open')).toEqual([['b']])
    })

    it('nests no interactive element inside another interactive element', () => {
      const w = mountCards(true, { canMove: true, selection: { files: [], folders: ['b'] } })
      const all = Array.from((w.element as HTMLElement).querySelectorAll<HTMLElement>(INTERACTIVE))
      expect(all.length).toBeGreaterThan(0)
      for (const el of all) {
        expect(el.parentElement?.closest(INTERACTIVE)).toBeNull()
      }
    })

    it('does not open when the checkbox or a manage button is clicked', async () => {
      const w = mountCards(true, { canMove: true, selection: { files: [], folders: ['b'] } })
      const card = w.findAll('.folder-card')[0]
      await card.get('[role="checkbox"]').trigger('click')
      for (const b of card.findAll('button:not(.folder-card__open)')) await b.trigger('click')
      expect(w.emitted('open')).toBeUndefined()
    })
  })

  // findAllComponents({ name: 'Button' }) above cannot tell which component mounted, so these
  // assertions target what is actually observable: lucide icon identity (an SVG, not a font glyph)
  // and an explicit type="button" on both action buttons.
  it('renders the folder icon as a lucide icon', () => {
    const w = mountCards(false)
    expect(w.find('.lucide-folder').exists()).toBe(true)
  })

  it('renders the rename/delete actions as lucide icons with an explicit type="button"', () => {
    const w = mountCards(true)
    const firstCard = w.findAll('.folder-card')[0]
    expect(firstCard.find('.lucide-pencil').exists()).toBe(true)
    expect(firstCard.find('.lucide-trash-2').exists()).toBe(true)

    const buttons = firstCard.findAllComponents({ name: 'Button' })
    expect(buttons[0].attributes('type')).toBe('button')
    expect(buttons[1].attributes('type')).toBe('button')
  })

  it('emits dropOn with the parsed payload when a media drag is dropped on a card', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const payload = { files: ['f1'], folders: [] }
    const dataTransfer = {
      types: [DRAG_MIME],
      getData: (t: string) => (t === DRAG_MIME ? serializeMovePayload(payload) : ''),
      dropEffect: '',
    }
    await w.find('.folder-card').trigger('drop', { dataTransfer })
    expect(w.emitted('dropOn')?.[0]).toEqual([folders[0].id, payload])
  })

  it('ignores a drop carrying no media payload', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const dataTransfer = { types: ['text/plain'], getData: () => 'hello', dropEffect: '' }
    await w.find('.folder-card').trigger('drop', { dataTransfer })
    expect(w.emitted('dropOn')).toBeUndefined()
  })

  it('clears the drop-highlight on dragleave', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const card = w.find('.folder-card')
    const dataTransfer = { types: [DRAG_MIME], getData: () => '', dropEffect: '' }
    await card.trigger('dragover', { dataTransfer })
    expect(card.attributes('data-dropping')).toBe('true')
    await card.trigger('dragleave')
    expect(card.attributes('data-dropping')).toBeUndefined()
  })

  // Permissions: folder moves require canWrite('mediaFolder') -- without that grant the card
  // must not be a drag source at all, regardless of canManage (which also covers delete-only
  // users who should still be able to see rename/delete but not drag folders around).
  it('is not draggable when canMove is false or unset', () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    expect(w.find('.folder-card').attributes('draggable')).toBeUndefined()
  })

  it('is draggable when canMove is true', () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true, canMove: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    expect(w.find('.folder-card').attributes('draggable')).toBe('true')
  })

  // Same bypass risk as MediaGrid: a text-selection drag started inside a non-draggable card can
  // still bubble a `dragstart` up to it. `onDragStart` itself must refuse to write a payload when
  // canMove is false rather than relying solely on the `draggable` attribute.
  it('does not write a drag payload on dragstart when canMove is false', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true, canMove: false }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const setData = vi.fn()
    await w.find('.folder-card').trigger('dragstart', { dataTransfer: { setData, types: [], effectAllowed: '' } })
    expect(setData).not.toHaveBeenCalled()
  })

  // dragleave follows the mouseout model: it fires on every boundary crossing, not only as a
  // bubbled child event, so it must be discriminated by relatedTarget rather than by `.self` or
  // by "did this fire on a child". Two directions, covered separately so a regression in either
  // one is caught on its own:

  // Crossing FROM the card's own area ONTO a child (icon/name) targets the CARD itself
  // (target === currentTarget) with relatedTarget = the child -- still inside the card, so the
  // highlight must survive. A naive `.self`-style guard passes this event through and clears the
  // highlight, which is wrong.
  it('keeps the drop-highlight when dragleave targets the card itself but relatedTarget is still inside it', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const card = w.find('.folder-card')
    const dataTransfer = { types: [DRAG_MIME], getData: () => '', dropEffect: '' }
    await card.trigger('dragover', { dataTransfer })
    expect(card.attributes('data-dropping')).toBe('true')
    await card.trigger('dragleave', { relatedTarget: card.find('.folder-card__name').element })
    expect(card.attributes('data-dropping')).toBe('true')
  })

  // Leaving the card entirely FROM OVER a child fires dragleave AT the child (it bubbles up), with
  // relatedTarget outside the card -- the highlight must clear. A `.self` guard filters this event
  // out entirely (target !== currentTarget), leaving a stale highlight forever.
  it('clears the drop-highlight when dragleave bubbles from a child with relatedTarget outside the card', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const card = w.find('.folder-card')
    const dataTransfer = { types: [DRAG_MIME], getData: () => '', dropEffect: '' }
    await card.trigger('dragover', { dataTransfer })
    expect(card.attributes('data-dropping')).toBe('true')
    await card.find('.folder-card__name').trigger('dragleave', { relatedTarget: null })
    expect(card.attributes('data-dropping')).toBeUndefined()
  })

  // A drag can end without ever reaching a drop (Esc, or dropping somewhere that isn't a
  // registered target) -- nothing else would reset the highlight in that case, and it would sit
  // stale on a card the pointer has long left. `dragend` may fire on a DIFFERENT component's
  // element entirely (a MediaGrid file tile started the drag), so this must be caught at the
  // document level, not scoped to this card's own listeners.
  it('clears the drop-highlight when a drag ends anywhere (abandoned drag, not just a drop on this card)', async () => {
    const w = mount(MediaFolderCards, { props: { folders, canManage: true }, global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true } })
    const card = w.find('.folder-card')
    const dataTransfer = { types: [DRAG_MIME], getData: () => '', dropEffect: '' }
    await card.trigger('dragover', { dataTransfer })
    expect(card.attributes('data-dropping')).toBe('true')
    document.dispatchEvent(new Event('dragend'))
    await nextTick()
    expect(card.attributes('data-dropping')).toBeUndefined()
  })

  // Right-click context menu: folder cards additionally offer Rename, gated separately
  // from Move/Delete.
  describe('context menu', () => {
    it('always offers Open, regardless of grants', async () => {
      const w = mountCards(false)
      await openCardMenu(w)
      expect(w.find('[data-test="menu-open"]').exists()).toBe(true)
    })

    it('hides Rename, Move and Delete without the matching grants', async () => {
      const w = mountCards(false)
      await openCardMenu(w)
      expect(w.find('[data-test="menu-rename"]').exists()).toBe(false)
      expect(w.find('[data-test="menu-move"]').exists()).toBe(false)
      expect(w.find('[data-test="menu-delete"]').exists()).toBe(false)
    })

    it('shows Rename, Move and Delete when their grants are true', async () => {
      const w = mountCards(false, { canRename: true, canMove: true, canDelete: true })
      await openCardMenu(w)
      expect(w.find('[data-test="menu-rename"]').exists()).toBe(true)
      expect(w.find('[data-test="menu-move"]').exists()).toBe(true)
      expect(w.find('[data-test="menu-delete"]').exists()).toBe(true)
    })

    it('emits open with the folder id when Open is selected', async () => {
      const w = mountCards(false)
      await openCardMenu(w, 1)
      await w.find('[data-test="menu-open"]').trigger('click')
      expect(w.emitted('open')).toEqual([['b']])
    })

    it('emits rename with the folder object when Rename is selected', async () => {
      const w = mountCards(false, { canRename: true })
      await openCardMenu(w, 1)
      await w.find('[data-test="menu-rename"]').trigger('click')
      expect(w.emitted('rename')).toEqual([[folders[1]]])
    })

    it('emits requestMove with a single-folder payload when Move is selected', async () => {
      const w = mountCards(false, { canMove: true })
      await openCardMenu(w, 1)
      await w.find('[data-test="menu-move"]').trigger('click')
      expect(w.emitted('requestMove')?.[0]).toEqual([{ files: [], folders: ['b'] }])
    })

    it('emits remove with the folder object when Delete is selected', async () => {
      const w = mountCards(false, { canDelete: true })
      await openCardMenu(w, 1)
      await w.find('[data-test="menu-delete"]').trigger('click')
      expect(w.emitted('remove')).toEqual([[folders[1]]])
    })

    // reka's ContextMenuTrigger also opens on a still touch/pen press,
    // armed by its OWN @pointerdown listener (reka-ui/src/ContextMenu/ContextMenuTrigger.vue:70-79,
    // bound at line 115) -- not a `contextmenu` event, so `@contextmenu.stop` alone never sees
    // that path. Without an equivalent `.stop` on pointerdown, a long press on a card would arm
    // the timer on the card's own trigger AND bubble to open the outer empty-space trigger too.
    //
    // A default `mount()` attaches to a detached fragment, not `document` -- a dispatched event
    // bubbles to the top of THAT fragment and stops there regardless of whether `.stop` is
    // present, so a `document`-level listener would never fire either way and the assertion
    // would be unfalsifiable. `attachTo: document.body` puts the mounted tree in the real
    // document so bubbling (or its absence) is actually observable.
    it('stops pointerdown from bubbling past the card (reka\'s long-press path listens on pointerdown, not contextmenu)', async () => {
      const w = mount(MediaFolderCards, {
        props: { folders, canManage: false },
        global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
        attachTo: document.body,
      })
      const spy = vi.fn()
      document.addEventListener('pointerdown', spy)
      try {
        await w.find('.folder-card').trigger('pointerdown', { pointerType: 'touch' })
      } finally {
        document.removeEventListener('pointerdown', spy)
        w.unmount()
      }
      expect(spy).not.toHaveBeenCalled()
    })
  })

  // Batch selection.
  describe('batch selection', () => {
    const empty: MovePayload = { files: [], folders: [] }

    it('renders no checkbox while the selection is empty', () => {
      const w = mountCards(false, { canMove: true, selection: empty })
      expect(w.find('[role="checkbox"]').exists()).toBe(false)
    })

    it('shows a checkbox on every card once the selection is non-empty', () => {
      const w = mountCards(false, { canMove: true, selection: { files: [], folders: ['b'] } })
      expect(w.findAll('[role="checkbox"]')).toHaveLength(2)
    })

    it('checks the box for a selected folder and leaves others unchecked', () => {
      const w = mountCards(false, { canMove: true, selection: { files: [], folders: ['b'] } })
      const boxes = w.findAll('[role="checkbox"]')
      expect(boxes[0].attributes('aria-checked')).toBe('false')
      expect(boxes[1].attributes('aria-checked')).toBe('true')
    })

    it('does not show a checkbox when canMove is false, even with a non-empty selection', () => {
      const w = mountCards(false, { canMove: false, selection: { files: [], folders: ['a'] } })
      expect(w.find('[role="checkbox"]').exists()).toBe(false)
    })

    it('emits toggleSelect(folder, id) when the checkbox is toggled, and does not also open', async () => {
      const w = mountCards(false, { canMove: true, selection: { files: [], folders: ['b'] } })
      await w.findAll('[role="checkbox"]')[0].trigger('click')
      expect(w.emitted('toggleSelect')?.[0]).toEqual(['folder', 'a'])
      expect(w.emitted('open')).toBeUndefined()
    })

    it('a plain click still opens the folder, even while a selection exists', async () => {
      const w = mountCards(false, { canMove: true, selection: { files: [], folders: ['b'] } })
      await w.findAll('.folder-card')[0].trigger('click')
      expect(w.emitted('open')?.[0]).toEqual(['a'])
      expect(w.emitted('toggleSelect')).toBeUndefined()
    })

    it('a ctrl-click toggles selection instead of opening', async () => {
      const w = mountCards(false, { canMove: true, selection: empty })
      await w.findAll('.folder-card')[0].trigger('click', { ctrlKey: true })
      expect(w.emitted('toggleSelect')?.[0]).toEqual(['folder', 'a'])
      expect(w.emitted('open')).toBeUndefined()
    })

    it('a shift-click toggles selection instead of opening', async () => {
      const w = mountCards(false, { canMove: true, selection: empty })
      await w.findAll('.folder-card')[0].trigger('click', { shiftKey: true })
      expect(w.emitted('toggleSelect')?.[0]).toEqual(['folder', 'a'])
      expect(w.emitted('open')).toBeUndefined()
    })

    // Same reasoning as MediaGrid's own guard test: reach the exposed handler directly, with the
    // grant off, to prove the refusal is this component's own doing, not just an absent checkbox.
    it('refuses to emit toggleSelect via its own handler when canMove is false', () => {
      const w = mountCards(false, { canMove: false, selection: empty })
      ;(w.vm as unknown as { toggleBatchSelect: (id: string) => void }).toggleBatchSelect('a')
      expect(w.emitted('toggleSelect')).toBeUndefined()
    })

    it('drags only the clicked folder when it is not part of the current selection', async () => {
      const w = mountCards(false, { canMove: true, selection: { files: [], folders: ['b'] } })
      const setData = vi.fn()
      await w.findAll('.folder-card')[0].trigger('dragstart', { dataTransfer: { setData, types: [], effectAllowed: '' } })
      expect(setData).toHaveBeenCalledWith(DRAG_MIME, serializeMovePayload({ files: [], folders: ['a'] }))
    })

    it('drags the whole selection when the dragged folder is already selected', async () => {
      const selection = { files: ['f9'], folders: ['a', 'b'] }
      const w = mountCards(false, { canMove: true, selection })
      const setData = vi.fn()
      await w.findAll('.folder-card')[0].trigger('dragstart', { dataTransfer: { setData, types: [], effectAllowed: '' } })
      expect(setData).toHaveBeenCalledWith(DRAG_MIME, serializeMovePayload(selection))
    })
  })
})

describe('MediaFolderCards selecting', () => {
  it('shows a checkbox named after each folder before anything is selected', () => {
    const w = mountCards(false, { selecting: true, canMove: true })
    const boxes = w.findAll('[role="checkbox"]')
    expect(boxes).toHaveLength(2)
    expect(w.get(`label[for="${boxes[0].attributes('id')}"]`).text()).toContain('Alpha')
  })

  it('toggles the folder on a tap of the card or of its open control, and never opens it', async () => {
    const w = mountCards(false, { selecting: true, canMove: true })
    await w.findAll('.folder-card')[0].trigger('click')
    await w.findAll('.folder-card')[1].find('.folder-card__open').trigger('click')
    await w.findAll('.folder-card')[1].find('.folder-card__name').trigger('click')
    expect(w.emitted('toggleSelect')).toEqual([['folder', 'a'], ['folder', 'b'], ['folder', 'b']])
    expect(w.emitted('open')).toBeUndefined()
  })

  it('does nothing on a tap of a folder that cannot be moved, and marks it unavailable', async () => {
    const w = mountCards(false, { selecting: true, canMove: false })
    const card = w.findAll('.folder-card')[0]
    expect(card.classes()).toContain('is-unavailable')
    await card.trigger('click')
    expect(w.emitted('toggleSelect')).toBeUndefined()
    expect(w.emitted('open')).toBeUndefined()
  })

  it('opens the folder on a plain click while it is off', async () => {
    const w = mountCards(false, { canMove: true })
    await w.findAll('.folder-card')[0].trigger('click')
    expect(w.emitted('open')?.[0]).toEqual(['a'])
    expect(w.findAll('.folder-card')[0].attributes('aria-disabled')).toBeUndefined()
  })

  it.each([{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }])('a %o click toggles in both states', async (mods) => {
    for (const selecting of [false, true]) {
      const w = mountCards(false, { selecting, canMove: true })
      await w.findAll('.folder-card')[0].trigger('click', mods)
      expect(w.emitted('toggleSelect')).toEqual([['folder', 'a']])
      expect(w.emitted('open')).toBeUndefined()
    }
  })
})
describe('MediaFolderCards selecting, for a screen reader', () => {
  it('gives the open control a pressed state in the mode only', () => {
    const on = mountCards(false, { selecting: true, canMove: true, selection: { files: [], folders: ['b'] } })
    expect(on.findAll('.folder-card__open').map((b) => b.attributes('aria-pressed'))).toEqual(['false', 'true'])
    const off = mountCards(false, { canMove: true })
    expect(off.get('.folder-card__open').attributes('aria-pressed')).toBeUndefined()
  })

  it('puts aria-disabled on the control, not on the card', () => {
    const w = mountCards(false, { selecting: true, canMove: false })
    expect(w.get('.folder-card').attributes('aria-disabled')).toBeUndefined()
    expect(w.get('.folder-card__open').attributes('aria-disabled')).toBe('true')
  })
})
// Raw touch events: a long press opens the menu, and some browsers send a click on the release.
async function rawLongPress(el: Element): Promise<void> {
  const fire = (type: string) => {
    const ev = new MouseEvent(type, { bubbles: true, cancelable: true, button: 0 })
    Object.defineProperty(ev, 'pointerType', { value: 'touch' })
    el.dispatchEvent(ev)
  }
  fire('pointerdown')
  el.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))
  await flushPromises()
  fire('pointerup')
  el.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, detail: 1 }))
}

describe('MediaFolderCards, the click that ends a long press', () => {
  it.each([false, true])('opens nothing and toggles nothing, then the next tap works (mode on: %s)', async (selecting) => {
    const w = mountCards(false, { selecting, canMove: true })
    await rawLongPress(w.findAll('.folder-card')[0].element)
    expect(w.emitted('open')).toBeUndefined()
    expect(w.emitted('toggleSelect')).toBeUndefined()
    await w.findAll('.folder-card')[0].trigger('click')
    expect(selecting ? w.emitted('toggleSelect') : w.emitted('open')).toHaveLength(1)
  })
})
