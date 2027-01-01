import { describe, it, expect } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createI18n } from 'vue-i18n'
import MediaContextMenu from './MediaContextMenu.vue'

const i18n = createI18n({
  legacy: false,
  locale: 'en',
  fallbackLocale: 'en',
  messages: { en: { media: {
    menuOpen: 'Open', menuMove: 'Move to…', menuRename: 'Rename', menuDelete: 'Delete',
  } } },
})

type MenuProps = InstanceType<typeof MediaContextMenu>['$props']

function mountMenu(props: MenuProps) {
  // reka's ContextMenu portal is itself named "Teleport" -- see UserMenu.test.ts for the same
  // stub requirement with DropdownMenu.
  return mount(MediaContextMenu, {
    props,
    slots: { default: '<button type="button" class="target">Item</button>' },
    global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
  })
}

async function openMenu(w: ReturnType<typeof mountMenu>) {
  await w.find('.target').trigger('contextmenu')
  await flushPromises()
}

describe('MediaContextMenu', () => {
  it('renders the slot content as the trigger element, not a wrapping element of its own', () => {
    const w = mountMenu({ kind: 'file' })
    // reka's trigger stamps data-state on whatever element it renders as; with as-child that is
    // the slotted button itself, not a wrapper around it.
    expect(w.find('.target').attributes('data-state')).toBeDefined()
    expect(w.find('[data-state]').element).toBe(w.find('.target').element)
  })

  it('opens the menu on right-click and shows Open for a file with no move/delete grants', async () => {
    const w = mountMenu({ kind: 'file' })
    await openMenu(w)
    expect(w.find('[data-test="menu-open"]').exists()).toBe(true)
    expect(w.find('[data-test="menu-move"]').exists()).toBe(false)
    expect(w.find('[data-test="menu-delete"]').exists()).toBe(false)
    expect(w.find('[data-test="menu-rename"]').exists()).toBe(false)
  })

  it('shows Move and Delete for a file when both grants are true', async () => {
    const w = mountMenu({ kind: 'file', canMove: true, canDelete: true })
    await openMenu(w)
    expect(w.find('[data-test="menu-move"]').exists()).toBe(true)
    expect(w.find('[data-test="menu-delete"]').exists()).toBe(true)
  })

  it('never shows Rename for a file kind, even when canRename is true', async () => {
    const w = mountMenu({ kind: 'file', canRename: true })
    await openMenu(w)
    expect(w.find('[data-test="menu-rename"]').exists()).toBe(false)
  })

  // `variant="destructive"` alone resolves to
  // `data-[variant=destructive]:text-destructive-foreground`, and tokens.css deliberately leaves
  // `--color-destructive-foreground` undeclared -- verified against the actual `pnpm build`
  // output that Tailwind v4 never emits ANY rule for that utility (zero occurrences of
  // "destructive-foreground" anywhere in the compiled stylesheet), so Delete rendered in the
  // ordinary popover foreground instead of red. `text-destructive` is the real, always-declared
  // token this call site restores explicitly.
  it('gives the Delete entry an explicit text-destructive class (variant="destructive" alone is a no-op)', async () => {
    const w = mountMenu({ kind: 'file', canDelete: true })
    await openMenu(w)
    expect(w.find('[data-test="menu-delete"]').classes()).toContain('text-destructive')
  })

  // Blocker 3 (final review): Delete lost its red on hover/focus because the vendored
  // ContextMenuItem's own base classes carry `focus:text-accent-foreground`, and the call site's
  // plain `text-destructive` (no `focus:` variant) never conflicted with it in twMerge's eyes, so
  // both survived cn()'s merge with the base's later in source order -- winning the cascade.
  // jsdom does not run Tailwind (see RichTextInput.test.ts's own comment on this), so no test here
  // can observe the painted colour; what CAN be observed is the actual rendered class attribute,
  // which is exactly what `cn()`'s twMerge decided to keep. `focus:text-accent-foreground` must be
  // GONE (twMerge treats it and the added `focus:text-destructive` as the same modifier+property
  // group and drops the earlier one), and `focus:text-destructive` must be present.
  it('drops the vendored focus:text-accent-foreground in favour of focus:text-destructive after cn()\'s merge', async () => {
    const w = mountMenu({ kind: 'file', canDelete: true })
    await openMenu(w)
    const classes = w.find('[data-test="menu-delete"]').classes()
    expect(classes).toContain('focus:text-destructive')
    expect(classes).not.toContain('focus:text-accent-foreground')
  })

  it('shows Rename for a folder only when canRename is true', async () => {
    const withGrant = mountMenu({ kind: 'folder', canRename: true })
    await openMenu(withGrant)
    expect(withGrant.find('[data-test="menu-rename"]').exists()).toBe(true)

    const withoutGrant = mountMenu({ kind: 'folder', canRename: false })
    await openMenu(withoutGrant)
    expect(withoutGrant.find('[data-test="menu-rename"]').exists()).toBe(false)
  })

  it('emits open when Open is selected', async () => {
    const w = mountMenu({ kind: 'file' })
    await openMenu(w)
    await w.find('[data-test="menu-open"]').trigger('click')
    expect(w.emitted('open')).toHaveLength(1)
  })

  it('emits move when Move is selected', async () => {
    const w = mountMenu({ kind: 'file', canMove: true })
    await openMenu(w)
    await w.find('[data-test="menu-move"]').trigger('click')
    expect(w.emitted('move')).toHaveLength(1)
  })

  it('emits remove when Delete is selected', async () => {
    const w = mountMenu({ kind: 'folder', canDelete: true })
    await openMenu(w)
    await w.find('[data-test="menu-delete"]').trigger('click')
    expect(w.emitted('remove')).toHaveLength(1)
  })

  it('emits rename when Rename is selected on a folder', async () => {
    const w = mountMenu({ kind: 'folder', canRename: true })
    await openMenu(w)
    await w.find('[data-test="menu-rename"]').trigger('click')
    expect(w.emitted('rename')).toHaveLength(1)
  })

  // reka's own ContextMenuItem already refuses to emit `select` when `disabled` is set, and
  // @vue/test-utils' trigger('click') dispatches fine on it regardless (it is a <div
  // role="menuitem">, not a native <button>, so VTU's isDisabled() check never applies) -- so a
  // DOM-driven test alone would pass even if this component's own guard were deleted, as long as
  // reka's internal one stayed intact. Call the exposed handlers directly, the same way
  // MediaMoveDialog's test calls `choose()` on a disabled option, to prove THIS component's own
  // guard -- not reka's -- is what refuses the action.
  it('does not emit move from the exposed handler when canMove is false', () => {
    const w = mountMenu({ kind: 'file', canMove: false })
    ;(w.vm as unknown as { onMove: () => void }).onMove()
    expect(w.emitted('move')).toBeUndefined()
  })

  it('does not emit remove from the exposed handler when canDelete is false', () => {
    const w = mountMenu({ kind: 'file', canDelete: false })
    ;(w.vm as unknown as { onRemove: () => void }).onRemove()
    expect(w.emitted('remove')).toBeUndefined()
  })

  it('does not emit rename from the exposed handler when canRename is false', () => {
    const w = mountMenu({ kind: 'folder', canRename: false })
    ;(w.vm as unknown as { onRename: () => void }).onRename()
    expect(w.emitted('rename')).toBeUndefined()
  })

  it('forwards disabled to the trigger so a disabled menu never opens (e.g. trashed items)', async () => {
    const w = mountMenu({ kind: 'file', canMove: true, canDelete: true, disabled: true })
    await openMenu(w)
    expect(w.find('[data-test="menu-open"]').exists()).toBe(false)
  })
})
describe('MediaContextMenu, the click that ends a touch press', () => {
  const press = (el: Element, type: string, pointerType: string) => {
    const ev = new MouseEvent(type, { bubbles: true, cancelable: true, button: 0 })
    Object.defineProperty(ev, 'pointerType', { value: pointerType })
    el.dispatchEvent(ev)
  }
  // A click with a click count, as a finger or a mouse makes it; a keyboard click has none.
  const click = (w: ReturnType<typeof mountMenu>, detail: number) =>
    w.get('.target').element.dispatchEvent(new MouseEvent('click', { bubbles: true, cancelable: true, detail }))
  // Raw touch events: the press, the menu that opens on it, the release, and the click some
  // browsers send when the release comes.
  async function longPress(w: ReturnType<typeof mountMenu>, pointerType = 'touch') {
    const el = w.get('.target').element
    press(el, 'pointerdown', pointerType)
    el.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))
    await flushPromises()
    press(el, 'pointerup', pointerType)
  }
  function mountWithClicks() {
    const clicks: string[] = []
    const w = mount(MediaContextMenu, {
      props: { kind: 'file', canMove: true },
      slots: { default: '<button type="button" class="target">Item</button>' },
      attrs: {},
      global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
      attachTo: document.body,
    })
    w.get('.target').element.addEventListener('click', () => clicks.push('click'))
    return { w, clicks }
  }

  it.each(['touch', 'pen'])('swallows the click that ends a %s long press, and only that one', async (type) => {
    const { w, clicks } = mountWithClicks()
    await longPress(w, type)
    click(w, 1)
    expect(clicks).toEqual([])
    await w.get('.target').trigger('click')
    expect(clicks).toEqual(['click'])
  })

  it('lets the next press through when the browser sent no click after the release', async () => {
    const { w, clicks } = mountWithClicks()
    await longPress(w)
    press(w.get('.target').element, 'pointerdown', 'touch')
    press(w.get('.target').element, 'pointerup', 'touch')
    await w.get('.target').trigger('click')
    expect(clicks).toEqual(['click'])
  })

  it('lets a keyboard click through after a press that ended without a click', async () => {
    const { w, clicks } = mountWithClicks()
    await longPress(w)
    // Enter on a focused button and element.click() carry no click count.
    click(w, 0)
    expect(clicks).toEqual(['click'])
    click(w, 1)
    expect(clicks).toEqual(['click', 'click'])
  })

  it('does not touch the click after a right click or a menu opened from the keyboard', async () => {
    const { w, clicks } = mountWithClicks()
    press(w.get('.target').element, 'pointerdown', 'mouse')
    w.get('.target').element.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true }))
    await flushPromises()
    await w.get('.target').trigger('click')
    expect(clicks).toEqual(['click'])
  })
})
