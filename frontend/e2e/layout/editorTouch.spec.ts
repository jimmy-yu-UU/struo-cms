import type { Locator, Page } from '@playwright/test'
import { expect, SIZES, sizeName, test, type Size } from './layoutTest'
import { reach } from './reach'
import { EDIT } from './scenarios'

const sizeOf = (width: number, height: number): Size => SIZES.find((s) => s.width === width && s.height === height) ?? SIZES[0]
const SIZES_TESTED = [sizeOf(375, 667), sizeOf(667, 375)]

// Longer than the menu's own press delay, so a timer that is still running would have fired.
const HOLD_MS = 1000
const TABLE_ACTIONS = 8

// The cell that holds the heading: a cell in the second table of the long body.
const CELL = '.ProseMirror td:has(h2)'
const PARAGRAPH = '.ProseMirror > p'

async function openEdit(page: Page): Promise<void> {
  await page.goto(EDIT)
  await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
  await expect(page.getByRole('textbox', { name: /field name/i }).first()).toHaveValue('Name 1')
}

// A touch pointer goes down on the element's middle and stays there; the page gets no `contextmenu`
// event, as on iOS Safari. Returns the function that lifts it.
async function pressDown(target: Locator): Promise<() => Promise<void>> {
  await target.scrollIntoViewIfNeeded()
  const fire = (type: string): Promise<void> => target.evaluate((el, eventType) => {
    const box = el.getBoundingClientRect()
    const init = { bubbles: true, cancelable: true, pointerType: 'touch', pointerId: 5, isPrimary: true, clientX: box.left + box.width / 2, clientY: box.top + box.height / 2 }
    el.dispatchEvent(new PointerEvent(eventType, init))
  }, type)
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
      await page.waitForTimeout(HOLD_MS)
      await release()
      expect(await menuItems(page)).toHaveLength(TABLE_ACTIONS)
      expect(await reach(page), 'everything is reachable').toEqual([])
      await expectActsOnPressedTable(page)
    })

    test('a long press on a paragraph opens no menu and leaves focus and the caret alone', async ({ page }) => {
      await openEdit(page)
      const name = page.getByRole('textbox', { name: /field name/i }).first()
      await name.focus()
      const release = await pressDown(page.locator(PARAGRAPH).first())
      await page.waitForTimeout(HOLD_MS)
      await release()
      await expect(page.locator('[role=menu]')).toHaveCount(0)
      await expect(name).toBeFocused()
    })

    test('a touch scroll over the editor leaves the focus and the menu alone', async ({ page }) => {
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
      await page.waitForTimeout(HOLD_MS)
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
    await page.waitForTimeout(HOLD_MS)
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
    await page.waitForTimeout(300)
    await expect(page.locator('[role=menu]')).toHaveCount(0)
  })
})

test.describe('the press that also sends a contextmenu event', () => {
  test.use({ size: sizeOf(375, 667) })

  test('opens one menu', async ({ page, browserName }) => {
    test.skip(browserName !== 'chromium', 'Android sends the event; only Chromium runs there')
    await openEdit(page)
    const target = page.locator(`${CELL} h2`).first()
    const release = await pressDown(target)
    await page.waitForTimeout(500)
    await sendContextMenu(target)
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    await page.waitForTimeout(HOLD_MS)
    await release()
    await expect(page.locator('[role=menu]')).toHaveCount(1)
    expect(await menuItems(page)).toHaveLength(TABLE_ACTIONS)
    await expectActsOnPressedTable(page)
  })
})

test.describe('a real touch scroll', () => {
  test.use({ size: sizeOf(375, 667) })

  test('over the editor moves the page, not the caret or the focus', async ({ page, browserName }) => {
    test.skip(browserName !== 'chromium', 'Only Chromium can send real touch input')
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
      await page.waitForTimeout(16)
    }
    await touch('touchEnd', 0)
    await page.waitForTimeout(HOLD_MS)
    expect(await page.evaluate(() => scrollY), 'the page scrolled').toBeGreaterThan(0)
    await expect(page.locator('[role=menu]')).toHaveCount(0)
    await expect(name).toBeFocused()
  })
})
