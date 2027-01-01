import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test, type Size } from './layoutTest'
import { EDIT } from './scenarios'

const sizeOf = (width: number): Size => SIZES.find((s) => s.width === width) ?? SIZES[0]
const PHONE = sizeOf(375)

type Box = { left: number; right: number; top: number; bottom: number; width: number }
const boxOf = (page: Page, selector: string, nth = 0): Promise<Box> =>
  page.locator(selector).nth(nth).evaluate((el) => {
    const b = el.getBoundingClientRect()
    return { left: b.left, right: b.right, top: b.top, bottom: b.bottom, width: b.width }
  })

// Text that runs out of its own box on the right: the element's content is wider than the element.
const runsOut = (page: Page, selector: string): Promise<string[]> =>
  page.locator(selector).evaluateAll((els) =>
    els.filter((el) => el.scrollWidth > el.clientWidth + 1).map((el) => `${el.localName}: ${el.scrollWidth} > ${el.clientWidth}`),
  )

const pageWidths = (page: Page) =>
  page.evaluate(() => ({ scrollWidth: document.documentElement.scrollWidth, clientWidth: document.documentElement.clientWidth }))

async function openEdit(page: Page): Promise<void> {
  await page.goto(EDIT)
  await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
  await expect(page.getByRole('textbox', { name: /field name/i }).first()).toHaveValue('Name 1')
}

async function expectInside(page: Page, locator: ReturnType<Page['locator']>, what: string): Promise<void> {
  const size = page.viewportSize()!
  const box = await locator.boundingBox()
  expect(box, `${what} is shown`).not.toBeNull()
  expect.soft(box!.x, `${what} starts inside the window`).toBeGreaterThanOrEqual(-1)
  expect.soft(box!.y, `${what} starts inside the window`).toBeGreaterThanOrEqual(-1)
  expect.soft(box!.x + box!.width, `${what} ends inside the window`).toBeLessThanOrEqual(size.width + 1)
  expect.soft(box!.y + box!.height, `${what} ends inside the window`).toBeLessThanOrEqual(size.height + 1)
}

test.describe('a refused save', () => {
  for (const size of [PHONE, sizeOf(1280)]) {
    test.describe(sizeName(size), () => {
      test.use({ size, mockOptions: { rejectSave: true } })

      test('keeps the page as wide as the window and the messages inside their boxes', async ({ page }) => {
        await openEdit(page)
        await page.getByRole('button', { name: /^save$/i }).click()
        await expect(page.locator('p.error').first()).toBeVisible()
        await expect(page.getByRole('alert').first()).toBeVisible()
        const { scrollWidth, clientWidth } = await pageWidths(page)
        expect.soft(scrollWidth, 'the page is as wide as the window').toBe(clientWidth)
        expect.soft(await runsOut(page, '[role=alert], [data-slot=field-error]'), 'error text stays in its box').toEqual([])
        await expectInside(page, page.locator('p.error').first(), 'the server error')
      })
    })
  }
})

test.describe('a title without a break', () => {
  for (const size of [PHONE, sizeOf(1280)]) {
    test.describe(sizeName(size), () => {
      test.use({ size, mockOptions: { longLabel: true } })

      test('stays inside the page header', async ({ page }) => {
        await openEdit(page)
        await expectInside(page, page.getByRole('heading', { level: 1 }), 'the page title')
        expect.soft(await runsOut(page, 'h1'), 'the title stays in its box').toEqual([])
      })
    })
  }
})

test.describe('the language tabs', () => {
  test.use({ size: PHONE })

  test('End and Home bring the tab into the strip and leave the page where it is', async ({ page }) => {
    await openEdit(page)
    const tabs = page.getByRole('tab')
    await tabs.first().focus({ preventScroll: true } as never)
    // The strip is above the window when the page is scrolled down.
    await page.evaluate(() => window.scrollTo(0, 420))
    const before = await page.evaluate(() => [scrollX, scrollY])
    for (const [key, index] of [['End', 5], ['Home', 0]] as const) {
      await page.keyboard.press(key)
      await expect(tabs.nth(index)).toBeFocused()
      const strip = await boxOf(page, '[data-slot=tabs-list]')
      const tab = await tabs.nth(index).boundingBox()
      expect.soft(tab!.x, `${key}: the tab starts inside the strip`).toBeGreaterThanOrEqual(strip.left - 1)
      expect.soft(tab!.x + tab!.width, `${key}: the tab ends inside the strip`).toBeLessThanOrEqual(strip.right + 1)
      expect.soft(await page.evaluate(() => [scrollX, scrollY]), `${key}: the page did not move`).toEqual(before)
    }
  })
})

test.describe('the editor', () => {
  for (const size of [PHONE, sizeOf(1280)]) {
    test.describe(sizeName(size), () => {
      test.use({ size })

      test('keeps the caret in its box while tabbing through the wide table, with no vertical overflow', async ({ page }) => {
        await openEdit(page)
        const content = page.locator('.rich-text__content').first()
        await page.locator('.ProseMirror td').first().click()
        for (let i = 0; i < 5; i++) await page.keyboard.press('Tab')
        await page.keyboard.type('typed')
        const { caret, box, vertical } = await content.evaluate((el) => {
          const c = getSelection()!.getRangeAt(0).getBoundingClientRect()
          const b = el.getBoundingClientRect()
          return { caret: { left: c.left, right: c.right }, box: { left: b.left, right: b.right }, vertical: el.scrollHeight - el.clientHeight }
        })
        expect.soft(caret.left, 'the caret starts inside the box').toBeGreaterThanOrEqual(box.left - 1)
        expect.soft(caret.right, 'the caret ends inside the box').toBeLessThanOrEqual(box.right + 1)
        expect.soft(vertical, 'the box has no vertical overflow').toBeLessThanOrEqual(0)
      })

      test('opens the bubble menu and the slash menu inside the window after a sideways scroll', async ({ page }) => {
        await openEdit(page)
        const content = page.locator('.rich-text__content').first()
        const scrolled = await content.evaluate((el) => {
          el.scrollLeft = el.scrollWidth
          return el.scrollLeft
        })
        test.skip(scrolled === 0, 'nothing to scroll at this width')
        await page.locator('.ProseMirror p').first().click()
        await page.keyboard.press('ControlOrMeta+A')
        const bubble = page.locator('[data-cmd=bold]').last()
        await expect(bubble).toBeVisible()
        await expectInside(page, bubble, 'the bubble menu')
        await page.keyboard.press('ArrowRight')
        await page.keyboard.press('Enter')
        await page.keyboard.type('/')
        const menu = page.getByRole('listbox').first()
        await expect(menu).toBeVisible()
        await expectInside(page, menu, 'the slash menu')
      })
    })
  }
})
