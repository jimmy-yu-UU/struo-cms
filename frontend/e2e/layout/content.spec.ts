import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test, type Size } from './layoutTest'
import { EDIT, LIST } from './scenarios'
import { PRODUCTS } from './mockData'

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

  test('End and Home bring a visible tab into the strip', async ({ page }) => {
    await openEdit(page)
    const tabs = page.getByRole('tab')
    await tabs.first().focus()
    for (const [key, index] of [['End', 5], ['Home', 0]] as const) {
      await page.keyboard.press(key)
      await expect(tabs.nth(index)).toBeFocused()
      const strip = await boxOf(page, '[data-slot=tabs-list]')
      const tab = await tabs.nth(index).boundingBox()
      expect.soft(tab!.x, `${key}: the tab starts inside the strip`).toBeGreaterThanOrEqual(strip.left - 1)
      expect.soft(tab!.x + tab!.width, `${key}: the tab ends inside the strip`).toBeLessThanOrEqual(strip.right + 1)
      await expectInside(page, tabs.nth(index), `${key}: the focused tab`)
    }
  })

  test('switching language does not move a page whose strip is in view', async ({ page }) => {
    await openEdit(page)
    const tabs = page.getByRole('tab')
    await tabs.first().focus()
    await page.evaluate(() => window.scrollTo(0, 60))
    const before = await page.evaluate(() => scrollY)
    await page.keyboard.press('End')
    await expect(tabs.nth(5)).toBeFocused()
    await page.waitForTimeout(300)
    expect(await page.evaluate(() => scrollY), 'the page did not move').toBe(before)
  })
})

test.describe('a focused field', () => {
  // At 1280 the browsers themselves do not keep the field in place for an inserted box, whatever the page sets.
  for (const size of [PHONE]) {
    test.describe(sizeName(size), () => {
      test.use({ size })

      test('keeps its place when an image above it finishes loading', async ({ page }) => {
        await openEdit(page)
        const field = page.getByRole('textbox', { name: /field spec5/i }).first()
        await field.scrollIntoViewIfNeeded()
        await field.focus()
        await page.evaluate(() => window.scrollTo(0, 300))
        expect(await page.evaluate(() => scrollY), 'the page is scrolled').toBeGreaterThan(0)
        const before = (await field.boundingBox())!.y
        // A picture above the field that takes its height only when it has loaded.
        await page.evaluate(() => {
          const form = document.querySelector('.item-form-view')!
          const box = document.createElement('div')
          box.id = 'late-image'
          box.style.height = '0px'
          form.prepend(box)
        })
        await page.evaluate(() => {
          document.getElementById('late-image')!.style.height = '400px'
        })
        await page.waitForTimeout(200)
        const after = (await field.boundingBox())!.y
        expect(after, 'the field stays where it was on the screen').toBeCloseTo(before, 0)
      })
    })
  }
})

test.describe('a field that failed a save, saved from further down the page', () => {
  for (const size of [PHONE, sizeOf(1280)]) {
    test.describe(sizeName(size), () => {
      test.use({ size, mockOptions: { rejectSave: true } })

      test('is shown whole below the top bar', async ({ page }) => {
        await openEdit(page)
        const field = page.getByRole('textbox', { name: /field spec9/i }).first()
        await field.scrollIntoViewIfNeeded()
        await page.evaluate(() => window.scrollTo(0, 900))
        await field.focus()
        await page.getByRole('button', { name: /^save$/i }).dispatchEvent('click')
        await expect(page.locator('p.error').first()).toBeVisible()
        const bar = await boxOf(page, 'header')
        const invalid = page.locator('[aria-invalid=true]').first()
        await expect(invalid).toBeFocused()
        await page.waitForTimeout(400)
        const box = (await invalid.boundingBox())!
        expect.soft(box.y, 'the field starts below the top bar').toBeGreaterThanOrEqual(bar.bottom)
        expect.soft(box.y + box.height, 'the field ends inside the window').toBeLessThanOrEqual(page.viewportSize()!.height)
      })
    })
  }
})

test.describe('a heading in a table cell', () => {
  for (const size of [PHONE, sizeOf(1280)]) {
    test.describe(sizeName(size), () => {
      test.use({ size })

      test('is not broken inside its word', async ({ page }) => {
        await openEdit(page)
        const heading = page.locator('.ProseMirror td h2').first()
        await heading.scrollIntoViewIfNeeded()
        const lines = await heading.evaluate((el) => {
          const style = getComputedStyle(el)
          return Math.round(el.getBoundingClientRect().height / Number.parseFloat(style.lineHeight))
        })
        expect(lines, 'the word sits on one line').toBe(1)
      })
    })
  }
})

test.describe('a message from the server in a notice', () => {
  for (const width of [320, 1280]) {
    test.describe(sizeName(sizeOf(width)), () => {
      test.use({ size: sizeOf(width), mockOptions: { rejectDelete: true } })

      test('stays inside the window', async ({ page }) => {
        await page.goto('/media')
        await expect(page.locator('.media-tile').first()).toBeVisible()
        await page.getByLabel(/list view/i).first().click()
        await page.getByRole('button', { name: /delete folder/i }).first().click({ force: true })
        await page.getByRole('alertdialog').getByRole('button').last().click()
        const toast = page.locator('[data-sonner-toast]').first()
        await expect(toast).toBeVisible()
        // The notice slides in from above the window.
        await expect.poll(async () => (await toast.boundingBox())?.y ?? Number.NEGATIVE_INFINITY).toBeGreaterThanOrEqual(-1)
        await expectInside(page, toast, 'the notice')
        expect.soft(await runsOut(page, '[data-sonner-toast] [data-title]'), 'the text stays in the notice').toEqual([])
      })
    })
  }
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
        const caret = await page.evaluate(() => {
          const b = getSelection()!.getRangeAt(0).getBoundingClientRect()
          return { top: b.top, bottom: b.bottom }
        })
        expect.soft(caret.bottom, 'the caret is inside the window').toBeLessThanOrEqual(page.viewportSize()!.height)
        const menu = page.getByRole('listbox').first()
        await expect(menu).toBeVisible()
        await expectInside(page, menu, 'the slash menu')
      })
    })
  }
})

test.describe('the loading veil of a collection list', () => {
  test.use({ size: { width: 320, height: 260, touch: true } })

  test('leaves the top bar usable while the table reloads', async ({ page }) => {
    await page.goto(LIST)
    await expect(page.getByText('Name 1').first()).toBeVisible()
    let release!: () => void
    const gate = new Promise<void>((resolve) => { release = resolve })
    await page.route((url) => url.pathname === `/api/items/${PRODUCTS}`, async (route) => {
      await gate
      await route.fallback()
    })
    await page.getByRole('button', { name: /^trash$/i }).click()
    await expect(page.getByRole('status').filter({ hasText: /loading/i }).first()).toBeAttached()
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    await page.waitForTimeout(200)
    const hit = await page.evaluate(() => {
      const veil = document.querySelector('[data-testid=data-table-container] > [role=status]')!.getBoundingClientRect()
      const header = document.querySelector('header')!.getBoundingClientRect()
      const top = document.elementFromPoint(header.left + header.width / 2, header.top + header.height / 2)
      return { reaches: veil.top < header.bottom, over: !!top?.closest('[role=status]') }
    })
    release()
    expect(hit.reaches, 'the veil reaches under the top bar').toBe(true)
    expect(hit.over, 'the veil is not over the top bar').toBe(false)
  })
})
