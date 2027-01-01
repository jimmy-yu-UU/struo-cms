import type { Locator, Page } from '@playwright/test'
import { expect, sizeName, test } from './layoutTest'
import { reach } from './reach'
import { nextFrames, openEdit, sizeOf } from './helpers'

const SIZES_TESTED = [sizeOf(375, 667), sizeOf(667, 375)]

// Longer than the menu's own press delay, so a timer that is still running would have fired.
const HOLD_MS = 1000

// A case that must show no menu after a long press runs under the page's fake clock, installed before
// the page loads, and passes the time at once: the menu's timer fires now, or it is not running.
const holdPastTheDelay = (page: Page): Promise<void> => page.clock.runFor(HOLD_MS)
const TABLE_ACTIONS = 8

// The cell that holds the heading: a cell in the second table of the long body.
const CELL = '.ProseMirror td:has(h2)'
const PARAGRAPH = '.ProseMirror > p'

// A touch pointer goes down on the element's middle and stays there; the page gets no `contextmenu`
// event, as on iOS Safari. Returns the function that lifts it. A second finger has its own id and is
// not the primary pointer.
async function pressDown(target: Locator, finger = 0): Promise<() => Promise<void>> {
  await target.scrollIntoViewIfNeeded()
  const fire = (type: string): Promise<void> => target.evaluate((el, [eventType, index]) => {
    const box = el.getBoundingClientRect()
    const init = {
      bubbles: true, cancelable: true, pointerType: 'touch', pointerId: 5 + Number(index), isPrimary: index === 0,
      clientX: box.left + box.width / 2, clientY: box.top + box.height / 2,
    }
    el.dispatchEvent(new PointerEvent(eventType, init))
  }, [type, finger] as const)
  await fire('pointerdown')
  return () => fire('pointerup')
}

// What the browser sends on Android after about half a second of the same press.
const sendContextMenu = (target: Locator): Promise<void> => target.evaluate((el) => {
  const box = el.getBoundingClientRect()
  el.dispatchEvent(new MouseEvent('contextmenu', { bubbles: true, cancelable: true, clientX: box.left + box.width / 2, clientY: box.top + box.height / 2 }))
})

const menuItems = (page: Page): Promise<string[]> =>
  page.locator('[role=menu] [role=menuitem]').allTextContents().then((t) => t.map((s) => s.trim()))

const selectionIsIn = (page: Page, selector: string): Promise<boolean> =>
  page.evaluate((sel) => {
    const node = getSelection()?.anchorNode
    const el = node instanceof Element ? node : node?.parentElement
    return !!el?.closest(sel)
  }, selector)

// The menu holds the focus, so the proof that the caret went to the pressed cell is the action: it
// removes the table that holds that cell and leaves the other one.
async function expectActsOnPressedTable(page: Page): Promise<void> {
  const tables = page.locator('.ProseMirror table')
  const before = await tables.count()
  await page.locator('[role=menu] [data-cmd=table-deleteTable]').click()
  await expect(tables).toHaveCount(before - 1)
  await expect(page.locator('.ProseMirror table:has(h2)')).toHaveCount(0)
}

for (const size of SIZES_TESTED) {
  test.describe(`${sizeName(size)} table actions without a right click`, () => {
    test.use({ size })

    test('a long press on a cell opens the eight actions in one menu, with the caret in that cell', async ({ page }) => {
      await openEdit(page)
      const release = await pressDown(page.locator(`${CELL} h2`).first())
      await expect(page.locator('[role=menu]')).toHaveCount(1)
      await release()
      expect(await menuItems(page)).toHaveLength(TABLE_ACTIONS)
      expect(await reach(page), 'everything is reachable').toEqual([])
      await expectActsOnPressedTable(page)
    })

    test('a long press on a paragraph opens no menu and leaves focus and the caret alone', async ({ page }) => {
      await page.clock.install()
      await openEdit(page)
      const name = page.getByRole('textbox', { name: /field name/i }).first()
      await name.focus()
      const release = await pressDown(page.locator(PARAGRAPH).first())
      await holdPastTheDelay(page)
      await release()
      await expect(page.locator('[role=menu]')).toHaveCount(0)
      await expect(name).toBeFocused()
    })

    test('a touch scroll over the editor leaves the focus and the menu alone', async ({ page }) => {
      await page.clock.install()
      await openEdit(page)
      const name = page.getByRole('textbox', { name: /field name/i }).first()
      await name.focus()
      const target = page.locator(`${CELL} h2`).first()
      await target.scrollIntoViewIfNeeded()
      const release = await pressDown(target)
      // The browser takes the finger over for a scroll and cancels the pointer.
      await target.evaluate((el) => {
        el.dispatchEvent(new PointerEvent('pointercancel', { bubbles: true, pointerType: 'touch', pointerId: 5 }))
      })
      await release()
      await holdPastTheDelay(page)
      await expect(page.locator('[role=menu]')).toHaveCount(0)
      await expect(name).toBeFocused()
    })

    test('the table button lists the actions while the caret is in a cell, and each one applies to that cell', async ({ page }) => {
      await openEdit(page)
      const tables = page.locator('.ProseMirror table')
      const before = await tables.count()
      await page.locator(`${CELL} h2`).first().click()
      const button = page.locator('[data-cmd=table]').first()
      await expect(button).toHaveAccessibleName(/table actions/i)
      await button.click()
      const actions = page.locator('[data-cmd^="table-"]')
      await expect(actions).toHaveCount(TABLE_ACTIONS)
      expect(await reach(page), 'the list is reachable').toEqual([])
      await page.locator('[data-cmd=table-addColumnAfter]').click()
      await expect(actions).toHaveCount(0)
      await expect(page.locator('.ProseMirror')).toBeFocused()
      expect(await selectionIsIn(page, CELL), 'the caret stays in the cell').toBe(true)
      await button.click()
      await page.locator('[data-cmd=table-deleteTable]').click()
      await expect(tables).toHaveCount(before - 1)
      await expect(actions).toHaveCount(0)
      await expect(button).toHaveAccessibleName(/^table$/i)
    })
  })
}

test.describe('an image in the text', () => {
  test.use({ size: sizeOf(375, 667) })

  async function insertImage(page: Page): Promise<void> {
    await openEdit(page)
    // The mock serves a one-pixel picture, too small to press on in every engine.
    await page.addStyleTag({ content: '.ProseMirror img { width: 160px !important; height: 100px !important; }' })
    await page.locator(PARAGRAPH).first().click()
    await page.locator('[data-cmd=image]').first().click()
    await page.getByRole('dialog').locator('.media-tile').first().click()
    await expect(page.locator('.ProseMirror img')).toHaveCount(1)
    // The dialog fades out over the page; a press before it is gone lands on its overlay.
    await expect(page.getByRole('dialog')).toHaveCount(0)
  }

  test('a long press opens the image actions', async ({ page }) => {
    await insertImage(page)
    const release = await pressDown(page.locator('.ProseMirror img'))
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    await release()
    expect(await menuItems(page)).toHaveLength(2)
    await page.locator('[role=menu] [data-cmd=image-editAlt]').click()
    await expect(page.getByRole('dialog')).toBeVisible()
  })

  test('the description button shows only while the image is selected and opens the dialog', async ({ page }) => {
    await insertImage(page)
    await page.locator(PARAGRAPH).first().click()
    await expect(page.locator('[data-cmd=imageAlt]')).toHaveCount(0)
    await page.locator('.ProseMirror img').click()
    const button = page.locator('[data-cmd=imageAlt]')
    await expect(button).toBeVisible()
    await button.click()
    await expect(page.getByRole('dialog')).toBeVisible()
  })
})

test.describe('a right click with a mouse', () => {
  test.use({ size: sizeOf(1280, 800) })

  test('on a cell opens the table actions, on an image the image actions, on a paragraph no menu of ours', async ({ page }) => {
    await openEdit(page)
    await page.addStyleTag({ content: '.ProseMirror img { width: 160px !important; height: 100px !important; }' })
    await page.locator(`${CELL} h2`).first().click({ button: 'right' })
    await expect(page.locator('[role=menu] [role=menuitem]')).toHaveCount(TABLE_ACTIONS)
    await page.keyboard.press('Escape')
    await expect(page.locator('[role=menu]')).toHaveCount(0)

    await page.locator(PARAGRAPH).first().click()
    await page.locator('[data-cmd=image]').first().click()
    await page.getByRole('dialog').locator('.media-tile').first().click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await page.locator('.ProseMirror img').click({ button: 'right' })
    await expect(page.locator('[role=menu] [role=menuitem]')).toHaveCount(2)
    await page.keyboard.press('Escape')
    await expect(page.locator('[role=menu]')).toHaveCount(0)

    await page.locator(PARAGRAPH).first().click({ button: 'right' })
    await nextFrames(page, 3)
    await expect(page.locator('[role=menu]')).toHaveCount(0)
  })
})

test.describe('the press that also sends a contextmenu event', () => {
  test.use({ size: sizeOf(375, 667) })

  test('opens one menu', async ({ page, browserName }) => {
    // Only Chromium emulates an Android agent.
    test.skip(browserName !== 'chromium', 'Android sends the event; only Chromium runs there')
    await page.clock.install()
    await openEdit(page)
    const target = page.locator(`${CELL} h2`).first()
    const release = await pressDown(target)
    await page.clock.runFor(500)
    await sendContextMenu(target)
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    await holdPastTheDelay(page)
    await release()
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    expect(await menuItems(page)).toHaveLength(TABLE_ACTIONS)
    await expectActsOnPressedTable(page)
  })
})

test.describe('a real touch scroll', () => {
  test.use({ size: sizeOf(375, 667) })

  test('over the editor moves the page, not the caret or the focus', async ({ page, browserName }) => {
    // Only Chromium's protocol can send real touch input.
    test.skip(browserName !== 'chromium', 'Only Chromium can send real touch input')
    await page.clock.install()
    await openEdit(page)
    const name = page.getByRole('textbox', { name: /field name/i }).first()
    await name.focus()
    const box = (await page.locator(PARAGRAPH).first().boundingBox())!
    const x = box.x + 20
    const startY = Math.min(box.y + box.height / 2, 600)
    const cdp = await page.context().newCDPSession(page)
    const touch = (type: 'touchStart' | 'touchMove' | 'touchEnd', y: number): Promise<unknown> =>
      cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x, y }] })
    await touch('touchStart', startY)
    for (let step = 1; step <= 8; step++) {
      await touch('touchMove', startY - step * 40)
      await nextFrames(page, 1)
    }
    await touch('touchEnd', 0)
    await holdPastTheDelay(page)
    expect(await page.evaluate(() => scrollY), 'the page scrolled').toBeGreaterThan(0)
    await expect(page.locator('[role=menu]')).toHaveCount(0)
    await expect(name).toBeFocused()
  })
})

test.describe('a menu that is open', () => {
  test.use({ size: sizeOf(375, 667) })

  test('is closed by a touch on text, and the page answers afterwards', async ({ page }) => {
    await openEdit(page)
    const release = await pressDown(page.locator(`${CELL} h2`).first())
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    await release()
    await (await pressDown(page.locator(PARAGRAPH).first()))()
    await expect(page.locator('[role=menu]')).toHaveCount(0)
    await page.locator(PARAGRAPH).first().click()
    await expect(page.locator('.ProseMirror')).toBeFocused()
  })

  test('is closed, not moved, by a press on another cell', async ({ page }) => {
    await page.clock.install()
    await openEdit(page)
    const release = await pressDown(page.locator(`${CELL} h2`).first())
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    await release()
    const other = page.locator('.ProseMirror td:has(h3)').first()
    await pressDown(other)
    await holdPastTheDelay(page)
    await expect(page.locator('[role=menu]')).toHaveCount(0)
  })
})

test.describe('two fingers', () => {
  test.use({ size: sizeOf(375, 667) })

  test('one on a cell and one on text: the cell still gets its menu, with every action', async ({ page }) => {
    await openEdit(page)
    const releaseCell = await pressDown(page.locator(`${CELL} h2`).first())
    const releaseText = await pressDown(page.locator(PARAGRAPH).first(), 1)
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    await releaseText()
    await releaseCell()
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    expect(await menuItems(page)).toHaveLength(TABLE_ACTIONS)
  })
})

test.describe('the popover after an action', () => {
  test.use({ size: sizeOf(375, 667) })

  test('never shows the insert grid while it closes after Delete table', async ({ page }) => {
    await openEdit(page)
    await page.locator(`${CELL} h2`).first().click()
    await page.locator('[data-cmd=table]').first().click()
    await expect(page.locator('[data-cmd=table-deleteTable]')).toBeVisible()
    await page.evaluate(() => {
      const seen: string[] = []
      ;(window as unknown as { gridSeen: string[] }).gridSeen = seen
      new MutationObserver(() => {
        if (document.querySelector('[data-cell]')) seen.push('grid')
      }).observe(document.body, { childList: true, subtree: true })
    })
    await page.locator('[data-cmd=table-deleteTable]').click()
    await expect(page.locator('[data-cmd^="table-"]')).toHaveCount(0)
    await nextFrames(page, 3)
    expect(await page.evaluate(() => (window as unknown as { gridSeen: string[] }).gridSeen)).toEqual([])
  })
})

test.describe('several cells selected', () => {
  test.use({ size: sizeOf(1280, 800) })

  test('the toolbar deletes both columns, and undo brings them back', async ({ page }) => {
    await openEdit(page)
    // The second table of the body; it stays the second one while its columns come and go.
    const table = page.locator('.ProseMirror table').nth(1)
    const cells = table.locator('tr').first().locator('td')
    await expect(cells).toHaveCount(3)
    await cells.nth(0).scrollIntoViewIfNeeded()
    const a = (await cells.nth(0).boundingBox())!
    const b = (await cells.nth(1).boundingBox())!
    await page.mouse.move(a.x + 10, a.y + a.height / 2)
    await page.mouse.down()
    await page.mouse.move(b.x + 10, b.y + b.height / 2, { steps: 5 })
    await page.mouse.up()
    await expect(table.locator('.selectedCell')).toHaveCount(2)
    await page.locator('[data-cmd=table]').first().click()
    await page.locator('[data-cmd=table-deleteColumn]').click()
    await expect(cells).toHaveCount(1)
    // TipTap focuses the editor one animation frame after the command.
    await expect(page.locator('.ProseMirror')).toBeFocused()
    await page.keyboard.press('ControlOrMeta+z')
    await expect(cells).toHaveCount(3)
  })
})

// A document that ends in a code block gets its trailing paragraph when the editor starts, so the
// first command from the toolbar works. Android is sent as its user agent, as TipTap tells it apart
// by that.
const ANDROID = 'Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36'

for (const android of [false, true]) {
  test.describe(`the first toolbar action on an untouched document${android ? ' (Android)' : ''}`, () => {
    test.use({ size: sizeOf(375, 667), ...(android ? { userAgent: ANDROID } : {}) })

    test.beforeEach(async ({ page, browserName }) => {
      // The Android agent string is Chromium's.
      test.skip(android && browserName !== 'chromium', 'The Android agent is Chromium')
      await openEdit(page)
      // The editor adds that paragraph in its own create step, a moment after the field is shown and before anyone can act.
      await expect
        .poll(() => page.evaluate(() => document.querySelector('.ProseMirror')!.lastElementChild!.localName), { message: 'the body ends in a paragraph without any action' })
        .toBe('p')
    })

    test('a heading', async ({ page }) => {
      const before = await page.locator('.ProseMirror > h2').count()
      await page.locator('[data-cmd=headings]').first().click()
      await page.locator('[data-cmd=h2]').click()
      await expect(page.locator('.ProseMirror > h2')).toHaveCount(before + 1)
    })

    test('a table', async ({ page }) => {
      const before = await page.locator('.ProseMirror table').count()
      await page.locator('[data-cmd=table]').first().click()
      await page.locator('[data-cell="2-2"]').click()
      await expect(page.locator('.ProseMirror table')).toHaveCount(before + 1)
    })

    test('an image', async ({ page }) => {
      await page.locator('[data-cmd=image]').first().click()
      await page.getByRole('dialog').locator('.media-tile').first().click()
      await expect(page.locator('.ProseMirror img')).toHaveCount(1)
    })

    test('a link', async ({ page }) => {
      await page.locator('[data-cmd=link]').first().click()
      await expect(page.getByRole('dialog')).toBeVisible()
    })
  })
}

test.describe('resizing an image with a finger', () => {
  test.use({ size: sizeOf(375, 667) })

  async function insertSizedImage(page: Page): Promise<void> {
    await openEdit(page)
    // The mock serves a one-pixel picture; give it a width a drag can change.
    await page.addStyleTag({ content: '.ProseMirror img { width: 160px; }' })
    await page.locator(PARAGRAPH).first().click()
    await page.locator('[data-cmd=image]').first().click()
    await page.getByRole('dialog').locator('.media-tile').first().click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await page.locator('.ProseMirror img').click()
  }

  // Touch-type events, for engines that cannot send real touch input: the handle is dragged `distance` px right (0 is a tap).
  async function dragHandleByTouchEvents(handle: Locator, distance = 60): Promise<void> {
    await handle.evaluate(async (el, far) => {
      const box = el.getBoundingClientRect()
      const x = box.left + box.width / 2
      const y = box.top + box.height / 2
      // Plain events carrying the touch lists: WebKit on a desktop has no Touch constructor.
      const point = (dx: number): { clientX: number; clientY: number } => ({ clientX: x + dx, clientY: y })
      const send = (type: string, dx: number, ended = false): void => {
        const event = new Event(type, { bubbles: true, cancelable: true })
        const list = ended ? [] : [point(dx)]
        Object.defineProperties(event, {
          touches: { value: list }, targetTouches: { value: list }, changedTouches: { value: [point(dx)] },
        })
        el.dispatchEvent(event)
      }
      send('touchstart', 0)
      for (let dx = 10; dx <= far; dx += 10) {
        send('touchmove', dx)
        await new Promise<void>((resolve) => { requestAnimationFrame(() => resolve()) })
      }
      send('touchend', far, true)
    }, distance)
  }

  async function dragHandleByRealTouch(page: Page, handle: Locator, distance = 60): Promise<void> {
    const box = (await handle.boundingBox())!
    const x = box.x + box.width / 2
    const y = box.y + box.height / 2
    const cdp = await page.context().newCDPSession(page)
    const send = (type: 'touchStart' | 'touchMove' | 'touchEnd', dx: number): Promise<unknown> =>
      cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x: x + dx, y }] })
    await send('touchStart', 0)
    for (let dx = 10; dx <= distance; dx += 10) {
      await send('touchMove', dx)
      await nextFrames(page, 1)
    }
    await send('touchEnd', 0)
  }

  test('commits the width when the finger lifts', async ({ page, browserName }) => {
    await insertSizedImage(page)
    const img = page.locator('.ProseMirror img')
    const before = (await img.boundingBox())!.width
    const handle = page.locator('[data-resize-handle="bottom-right"]')
    await expect(handle).toBeVisible()
    if (browserName === 'chromium') await dragHandleByRealTouch(page, handle)
    else await dragHandleByTouchEvents(handle)
    // The stored value, not the screen: the document's own HTML carries the width once it is committed.
    await expect.poll(
      () => page.evaluate(() => (document.querySelector('.ProseMirror') as unknown as { editor: { getHTML: () => string } }).editor.getHTML()),
      'the width is committed to the image',
    ).toMatch(/<img[^>]* width="\d+"/)
    expect((await img.boundingBox())!.width, 'the image is wider').toBeGreaterThan(before + 30)
  })

  const storedHtml = (page: Page): Promise<string> =>
    page.evaluate(() => (document.querySelector('.ProseMirror') as unknown as { editor: { getHTML: () => string } }).editor.getHTML())

  test('a tap on a handle stores no width and leaves the image as it was', async ({ page, browserName }) => {
    await insertSizedImage(page)
    const img = page.locator('.ProseMirror img')
    const before = (await img.boundingBox())!.width
    const handle = page.locator('[data-resize-handle="bottom-right"]')
    if (browserName === 'chromium') await dragHandleByRealTouch(page, handle, 0)
    else await dragHandleByTouchEvents(handle, 0)
    await expect.poll(() => page.locator('[data-resize-container]').getAttribute('data-resize-state'), 'the press is over').toBe('false')
    expect(await storedHtml(page), 'no width stored').not.toMatch(/<img[^>]* width=/)
    expect((await img.boundingBox())!.width, 'the image keeps its size').toBeCloseTo(before, 0)
  })

  test('a click with the mouse on a handle stores no width either', async ({ page }) => {
    await insertSizedImage(page)
    await page.locator('[data-resize-handle="bottom-right"]').dispatchEvent('mousedown', { clientX: 0, clientY: 0 })
    await page.evaluate(() => document.dispatchEvent(new MouseEvent('mouseup')))
    expect(await storedHtml(page), 'no width stored').not.toMatch(/<img[^>]* width=/)
    await expect(page.locator('[data-resize-container]')).toHaveAttribute('data-resize-state', 'false')
  })

  test('a movement of two pixels counts as none and the inline size is put back', async ({ page }) => {
    await insertSizedImage(page)
    const img = page.locator('.ProseMirror img')
    const before = (await img.boundingBox())!.width
    const handle = page.locator('[data-resize-handle="bottom-right"]')
    await handle.evaluate(async (el) => {
      const box = el.getBoundingClientRect()
      const x = box.left + box.width / 2
      const y = box.top + box.height / 2
      el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, clientX: x, clientY: y }))
      document.dispatchEvent(new MouseEvent('mousemove', { clientX: x + 2, clientY: y }))
      document.dispatchEvent(new MouseEvent('mouseup'))
    })
    expect(await storedHtml(page), 'no width stored').not.toMatch(/<img[^>]* width=/)
    expect((await img.boundingBox())!.width, 'the image keeps its size').toBeCloseTo(before, 0)
  })

  test.describe('an image stored wider than its column', () => {
    const STORED_WIDTH = 600

    async function insertWideImage(page: Page): Promise<void> {
      await openEdit(page)
      // The column is narrower than the stored width, so the image is shown at the column's width.
      await page.addStyleTag({ content: `.ProseMirror img { width: ${STORED_WIDTH}px; max-width: 100%; }` })
      await page.locator(PARAGRAPH).first().click()
      await page.locator('[data-cmd=image]').first().click()
      await page.getByRole('dialog').locator('.media-tile').first().click()
      await expect(page.getByRole('dialog')).toHaveCount(0)
      await page.locator('.ProseMirror img').click()
      await page.evaluate((width) => {
        const { editor } = document.querySelector('.ProseMirror') as unknown as { editor: { commands: { updateAttributes: (name: string, attrs: object) => boolean } } }
        editor.commands.updateAttributes('image', { width })
      }, STORED_WIDTH)
      await expect.poll(() => storedHtml(page)).toContain(`width="${STORED_WIDTH}"`)
    }

    async function dragHandle(page: Page, dx: number): Promise<void> {
      await page.locator('[data-resize-handle="bottom-right"]').evaluate((el, move) => {
        const box = el.getBoundingClientRect()
        const x = box.left + box.width / 2
        const y = box.top + box.height / 2
        el.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, clientX: x, clientY: y }))
        document.dispatchEvent(new MouseEvent('mousemove', { clientX: x + move, clientY: y }))
        document.dispatchEvent(new MouseEvent('mouseup'))
      }, dx)
    }

    const storedWidth = async (page: Page): Promise<number> =>
      Number(/<img[^>]* width="(\d+)"/.exec(await storedHtml(page))?.[1])

    test('keeps its stored width when the handle is dragged outward', async ({ page }) => {
      await insertWideImage(page)
      await dragHandle(page, 60)
      await expect(page.locator('[data-resize-container]')).toHaveAttribute('data-resize-state', 'false')
      expect(await storedWidth(page)).toBe(STORED_WIDTH)
    })

    test('stores a smaller width when the handle is dragged inward by 80px', async ({ page }) => {
      await insertWideImage(page)
      await dragHandle(page, -80)
      await expect(page.locator('[data-resize-container]')).toHaveAttribute('data-resize-state', 'false')
      expect(await storedWidth(page)).toBeLessThan(STORED_WIDTH)
    })
  })
})
