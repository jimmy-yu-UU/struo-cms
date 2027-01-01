import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test, WIDE, type Size } from './layoutTest'
import { guid, LONG_FOLDER_NAME } from './mockData'
import { nextFrames, scrollSettled, setSidebar, sizeOf } from './helpers'
import { en, HAS_TRADITIONAL_CHINESE } from './labels'

// The name the list leaves for itself: with the detail columns shown at least this much, otherwise
// at least the smaller amount. About 200 and 120 px by design; the limits carry a margin because the
// system fonts of machines differ and the columns that do not wrap differ with them.
const NAME_WITH_DETAILS = 180
const NAME_WITHOUT_DETAILS = 100

async function openListView(page: Page): Promise<void> {
  await page.goto('/media')
  await expect(page.locator('.media-tile').first()).toBeVisible()
  await page.getByLabel(/list view/i).first().click()
  await expect(page.getByRole('columnheader', { name: en.media.colName })).toBeVisible()
}

// 1193 and 1440 leave the list wide enough for the detail columns with the sidebar open.
const SIZES_TESTED: Size[] = [
  ...[375, 768, 820, 1024, 1280].map((w) => SIZES.find((s) => s.width === w)!),
  { width: 1193, height: 800, touch: false },
  WIDE,
]
for (const size of SIZES_TESTED) {
  const width = size.width
  // The desktop sidebar can be folded away; below it is a drawer.
  const states = width > 768 ? (['expanded', 'collapsed'] as const) : ([undefined] as const)
  for (const state of states) {
    test.describe(`${sizeName(size)} media list${state ? `, sidebar ${state}` : ''}`, () => {
      test.use({ size })

      test('leaves the name a useful width and keeps the actions in the window', async ({ page }) => {
        await openListView(page)
        if (state) await setSidebar(page, state)
        const info = await page.evaluate(() => {
          const shown = (el: Element | null) => !!el && getComputedStyle(el).display !== 'none'
          const name = document.querySelector('td.media-list__name')!.getBoundingClientRect()
          const actions = document.querySelector('td.media-list__actions')!.getBoundingClientRect()
          return {
            details: shown(document.querySelector('th.media-list__extra')),
            name: name.width,
            actionsRight: actions.right,
            actionsLeft: actions.left,
            window: document.documentElement.clientWidth,
            page: document.documentElement.scrollWidth,
          }
        })
        expect.soft(info.name, 'width of the name').toBeGreaterThanOrEqual(info.details ? NAME_WITH_DETAILS : NAME_WITHOUT_DETAILS)
        expect.soft(info.actionsLeft, 'the actions start inside the window').toBeGreaterThanOrEqual(0)
        expect.soft(info.actionsRight, 'the actions end inside the window').toBeLessThanOrEqual(info.window)
        expect.soft(info.page, 'the page is as wide as the window').toBe(info.window)
      })
    })
  }
}

test.describe('a folder name without a break', () => {
  test.use({ size: SIZES.find((s) => s.width === 375)! })

  test('is cut with an ellipsis in the move dialog and carries its full name', async ({ page }) => {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await page.locator('.media-tile').first().click({ modifiers: ['ControlOrMeta'] })
    await page.locator('[data-test=selection-move]').click()
    const option = page.locator(`[data-test=move-option][title="${LONG_FOLDER_NAME}"]`)
    await expect(option, 'the option names the folder in full').toBeVisible()
    const ellipsis = await option.evaluate((el) => {
      const label = el.querySelector('[data-part=label], span, .truncate') ?? el
      return { overflow: getComputedStyle(label).textOverflow, fits: el.scrollWidth <= el.clientWidth + 1 }
    })
    expect.soft(ellipsis.overflow, 'the name ends in an ellipsis').toBe('ellipsis')
    expect.soft(ellipsis.fits, 'the name fits its button').toBe(true)
  })
})

test.describe('the file details dialog', () => {
  test.use({ size: SIZES.find((s) => s.width === 375)! })

  test('scrolls only its language strip, not the whole dialog', async ({ page }) => {
    await page.goto('/media')
    await page.locator('.media-tile').first().click()
    const dialog = page.getByRole('dialog', { name: /file details/i })
    await expect(dialog.getByLabel(/alt text/i)).toBeVisible()
    const widths = await dialog.evaluate((el) => ({ scroll: el.scrollWidth, client: el.clientWidth }))
    expect.soft(widths.scroll, 'the dialog has nothing to scroll sideways').toBeLessThanOrEqual(widths.client)
    const strip = dialog.locator('[data-slot=toggle-group]').first()
    await expect(strip).toBeVisible()
    expect.soft(await strip.evaluate((el) => getComputedStyle(el).overflowX), 'the strip scrolls').toMatch(/auto|scroll/)
  })
})

test.describe('a confirmation with a long name', () => {
  for (const width of [375, 1280]) {
    test.describe(sizeName(SIZES.find((s) => s.width === width)!), () => {
      test.use({ size: SIZES.find((s) => s.width === width)! })

      test('keeps its buttons and text inside the dialog', async ({ page }) => {
        await openListView(page)
        await page.getByRole('button', { name: /delete folder/i }).first().click()
        const dialog = page.getByRole('alertdialog')
        await expect(dialog).toBeVisible()
        const frame = await dialog.boundingBox()
        for (const button of await dialog.getByRole('button').all()) {
          const box = await button.boundingBox()
          const name = (await button.innerText()).trim()
          expect.soft(box!.x, `${name} starts inside the dialog`).toBeGreaterThanOrEqual(frame!.x - 1)
          expect.soft(box!.x + box!.width, `${name} ends inside the dialog`).toBeLessThanOrEqual(frame!.x + frame!.width + 1)
        }
        const widths = await dialog.evaluate((el) => ({ scroll: el.scrollWidth, client: el.clientWidth }))
        expect.soft(widths.scroll, 'the text stays inside the dialog').toBeLessThanOrEqual(widths.client)
      })
    })
  }
})

test.describe('inside a folder with a long name', () => {
  for (const width of [375, 1280]) {
    test.describe(sizeName(SIZES.find((s) => s.width === width)!), () => {
      test.use({ size: SIZES.find((s) => s.width === width)! })

      test('the path stays inside the window', async ({ page }) => {
        await page.goto('/media')
        await expect(page.locator('.media-tile').first()).toBeVisible()
        await page.getByRole('button', { name: new RegExp(LONG_FOLDER_NAME.slice(0, 20)) }).first().click()
        const crumb = page.locator('.media-crumb')
        await expect(crumb.getByText(LONG_FOLDER_NAME)).toBeVisible()
        const box = (await crumb.boundingBox())!
        const window = page.viewportSize()!
        expect.soft(box.x + box.width, 'the path ends inside the window').toBeLessThanOrEqual(window.width)
        const inner = await crumb.evaluate((el) => [...el.children].map((c) => c.getBoundingClientRect().right))
        expect.soft(Math.max(...inner), 'every part of the path ends inside the window').toBeLessThanOrEqual(window.width)
      })
    })
  }
})

const PHONE = SIZES.find((s) => s.width === 375)!
const selectButton = (page: Page) => page.getByRole('button', { name: en.media.selectMode, exact: true })

test.describe('selecting without a keyboard', () => {
  test.use({ size: PHONE })

  test('tap Select, tap two files and a folder, move them: the mode is over', async ({ page, mock }) => {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await selectButton(page).tap()
    await expect(selectButton(page)).toHaveAttribute('aria-pressed', 'true')
    await expect(page.getByRole('checkbox').first()).toBeVisible()

    await page.locator('.media-tile').nth(0).tap()
    await page.locator('.media-tile').nth(1).tap()
    await page.locator('.folder-card').nth(0).tap()
    await expect(page.getByText('3 selected')).toBeVisible()
    await expect(page.getByRole('dialog'), 'a tap opened nothing').toHaveCount(0)

    await page.locator('[data-test=selection-move]').tap()
    await page.locator(`[data-test=move-option][data-folder-id="${guid(101)}"]`).tap()

    await expect.poll(() => mock.updates.length).toBe(3)
    expect(mock.updates.map((u) => u.target).sort()).toEqual([`file/${guid(1)}`, `file/${guid(2)}`, `mediaFolder/${guid(100)}`])
    await expect(selectButton(page)).toHaveAttribute('aria-pressed', 'false')
    await expect(page.getByRole('checkbox')).toHaveCount(0)
    await expect(page.locator('.media-selection-toolbar')).toHaveCount(0)
    await expect(page.locator('.media-tile'), 'the moved files left the list').toHaveCount(2)
    await expect(selectButton(page), 'the focus is on Select, not lost').toBeFocused()
  })

  test('the first tap moves nothing under the next one', async ({ page }) => {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await selectButton(page).tap()
    await expect(page.getByText('0 selected')).toBeVisible()
    await expect(page.locator('[data-test=selection-move]')).toBeDisabled()
    const card = page.locator('.folder-card').nth(2)
    const before = (await card.boundingBox())!
    await page.locator('.folder-card').nth(1).tap()
    await expect(page.getByText('1 selected')).toBeVisible()
    const after = (await card.boundingBox())!
    expect(after.y, 'the third folder did not move').toBe(before.y)
    await card.tap()
    await expect(page.getByText('2 selected')).toBeVisible()
  })

  test('the toolbar stays below the top bar and covers no item that is tabbed to', async ({ page }) => {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await selectButton(page).tap()
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    const bar = page.locator('.media-selection-toolbar')
    await expect(bar).toBeVisible()
    const bars = await page.evaluate(() => ({
      top: document.querySelector('header')!.getBoundingClientRect().bottom,
      tool: document.querySelector('.media-selection-toolbar')!.getBoundingClientRect().top,
    }))
    expect.soft(bars.tool, 'the toolbar sits right below the top bar').toBeGreaterThanOrEqual(bars.top - 1)
    expect.soft(bars.tool, 'the toolbar sits right below the top bar').toBeLessThanOrEqual(bars.top + 4)
    const covered = await page.evaluate(() => {
      const box = document.querySelector('.media-selection-toolbar')!.getBoundingClientRect()
      const hit = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2)
      return !hit?.closest('.media-selection-toolbar')
    })
    expect(covered, 'nothing lies over the toolbar').toBe(false)

    await page.locator('.media-tile').last().focus()
    const hidden: string[] = []
    for (let step = 0; step < 70; step++) {
      await page.keyboard.press('Shift+Tab')
      await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))))
      const state = await page.evaluate(() => {
        const el = document.activeElement
        const tool = document.querySelector('.media-selection-toolbar')!.getBoundingClientRect().bottom
        if (!el || !el.closest('.media-body')) return null
        return { top: el.getBoundingClientRect().top, tool, label: (el.getAttribute('aria-label') || el.textContent || el.className).slice(0, 30) }
      })
      if (state && state.top < state.tool - 1) hidden.push(`${state.label} at ${Math.round(state.top)} under ${Math.round(state.tool)}`)
    }
    expect(hidden, 'every focused item is below the toolbar').toEqual([])
  })

  test('a tap on a file in list view selects it and opens nothing', async ({ page }) => {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await page.getByLabel(/list view/i).first().tap()
    await selectButton(page).tap()
    await page.locator('.media-list__row').last().tap()
    await expect(page.getByText('1 selected')).toBeVisible()
    await expect(page.getByRole('dialog')).toHaveCount(0)
  })

  test('Escape leaves the mode', async ({ page }) => {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await selectButton(page).tap()
    await page.locator('.media-tile').first().tap()
    await page.keyboard.press('Escape')
    await expect(selectButton(page)).toHaveAttribute('aria-pressed', 'false')
    await expect(page.locator('.media-selection-toolbar')).toHaveCount(0)
  })
})

test.describe('the checkbox of a folder card', () => {
  test.use({ size: sizeOf(1280) })

  test('leaves the card draggable, toggles once from its padding and adds no overflow', async ({ page, mock, browserName }) => {
    // Playwright's mouse does not start a native drag in WebKit, with or without the checkboxes.
    test.skip(browserName === 'webkit', 'no native drag in WebKit')
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    const cards = page.locator('.folder-card')
    await cards.nth(1).locator('.folder-card__name').dragTo(cards.nth(0))
    await expect.poll(() => mock.updates.length, 'a drag without checkboxes moves the folder').toBe(1)
    await selectButton(page).click()
    await page.locator('.folder-card label').first().click({ position: { x: 1, y: 1 } })
    await expect(page.getByText('1 selected')).toBeVisible()
    await expect(page.getByRole('dialog'), 'a tap on the padding opens nothing').toHaveCount(0)
    await page.locator('.folder-card label').first().click({ position: { x: 1, y: 1 } })
    await expect(page.getByText('0 selected')).toBeVisible()
    const widths = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, client: document.documentElement.clientWidth }))
    expect(widths.scroll, 'the page is as wide as the window').toBe(widths.client)
    await cards.nth(2).locator('.folder-card__name').dragTo(cards.nth(0))
    await expect.poll(() => mock.updates.length, 'a drag with checkboxes shown moves the folder').toBe(2)
  })
})

test.describe('a selection that the list does not hold', () => {
  test.use({ size: PHONE })

  const tileNamed = (page: Page, name: string) => page.locator('.media-tile', { hasText: name })

  async function startSelecting(page: Page): Promise<void> {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await selectButton(page).tap()
  }

  test('switching from grid to list view leaves nothing selected', async ({ page }) => {
    await startSelecting(page)
    await page.locator('.media-tile').first().tap()
    await page.locator('.folder-card').first().tap()
    await expect(page.getByText('2 selected')).toBeVisible()
    await page.getByLabel(en.media.viewList).first().tap()
    await expect(page.getByRole('columnheader', { name: en.media.colName })).toBeVisible()
    await expect(page.getByText('0 selected')).toBeVisible()
    await expect(page.locator('[data-test=selection-move]')).toBeDisabled()
  })

  test('a search that replaces the list deselects what left it, and the files that return are not selected', async ({ page }) => {
    await startSelecting(page)
    await tileNamed(page, 'notes.txt').tap()
    await tileNamed(page, 'photo.png').tap()
    await expect(page.getByText('2 selected')).toBeVisible()
    await page.getByPlaceholder(en.media.searchPlaceholder).fill('contract')
    await expect(page.locator('.media-tile')).toHaveCount(1)
    await expect(page.getByText('0 selected')).toBeVisible()
    await expect(page.locator('[data-test=selection-move]')).toBeDisabled()
    await page.getByPlaceholder(en.media.searchPlaceholder).fill('')
    await expect(page.locator('.media-tile')).toHaveCount(4)
    await expect(page.getByText('0 selected')).toBeVisible()
  })
})

for (const width of [320, 375]) {
  test.describe(`the selection toolbar at ${width}`, () => {
    test.use({ size: SIZES.find((s) => s.width === width)!, mockOptions: { uiLocale: 'zh-TW' } })

    test('wraps inside the window', async ({ page }) => {
      // The Chinese labels below exist only in a build that offers Traditional Chinese.
      test.skip(!HAS_TRADITIONAL_CHINESE, 'this build does not offer Traditional Chinese')
      await page.goto('/media')
      await expect(page.locator('.media-tile').first()).toBeVisible()
      await page.getByRole('button', { name: '選取', exact: true }).tap()
      await page.locator('.media-tile').first().tap()
      const toolbar = page.locator('.media-selection-toolbar')
      await expect(toolbar).toBeVisible()
      const fit = await toolbar.evaluate((el) => {
        const window = document.documentElement.clientWidth
        const box = el.getBoundingClientRect()
        return {
          window,
          right: box.right,
          left: box.left,
          parts: [...el.children].map((c) => c.getBoundingClientRect().right),
          page: document.documentElement.scrollWidth,
        }
      })
      expect.soft(fit.left, 'the toolbar starts inside the window').toBeGreaterThanOrEqual(0)
      expect.soft(fit.right, 'the toolbar ends inside the window').toBeLessThanOrEqual(fit.window)
      expect.soft(Math.max(...fit.parts), 'every control ends inside the window').toBeLessThanOrEqual(fit.window)
      expect.soft(fit.page, 'the page is as wide as the window').toBe(fit.window)
    })
  })
}
test.describe('the select mode on a scrolled page', () => {
  test.use({ size: PHONE })

  async function openInMode(page: Page): Promise<void> {
    await page.goto('/media')
    await expect(page.locator('.media-tile').first()).toBeVisible()
    await selectButton(page).click()
    await expect(page.getByText('0 selected')).toBeVisible()
  }
  const scrollY = (page: Page) => page.evaluate(() => Math.round(window.scrollY))

  test('a press just below the toolbar selects the item and does not scroll the list', async ({ page }) => {
    await openInMode(page)
    const edge = await page.evaluate(() => {
      const bar = document.querySelector('.media-toolbar-stick')!
      const tile = document.querySelectorAll('.media-tile')[1]
      // The bar is stuck only after the page has scrolled past it, so the distance is measured again.
      for (let pass = 0; pass < 3; pass++) window.scrollBy(0, tile.getBoundingClientRect().top - bar.getBoundingClientRect().bottom - 3)
      return { bottom: bar.getBoundingClientRect().bottom, left: tile.getBoundingClientRect().left + 40 }
    })
    await scrollSettled(page)
    const bottom = await page.evaluate(() => document.querySelector('.media-toolbar-stick')!.getBoundingClientRect().bottom)
    const before = await scrollY(page)
    await page.mouse.move(edge.left, bottom + 5)
    await page.mouse.down()
    await nextFrames(page)
    await page.mouse.up()
    await expect(page.getByText('1 selected')).toBeVisible()
    expect(await scrollSettled(page), 'the list stayed put').toBe(before)
  })

  test('Clear selection, Escape from a checkbox and a cancelled move leave the page where it is', async ({ page }) => {
    await openInMode(page)
    await page.locator('.media-tile').nth(1).click()
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    await scrollSettled(page)
    // Taking the toolbar out of the page shortens it by the toolbar's height; a jump to the top is far more.
    const TOOLBAR_SLACK = 100
    let start = await scrollY(page)
    expect(start, 'the page is scrolled').toBeGreaterThan(300)

    await page.locator('[data-test=selection-clear]').click()
    expect(await scrollSettled(page), 'Clear selection').toBeGreaterThan(start - TOOLBAR_SLACK)

    await selectButton(page).click()
    await page.locator('.media-tile').nth(1).click()
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    await scrollSettled(page)
    start = await scrollY(page)
    await page.locator('.media-tile__check [role=checkbox]').last().focus()
    await page.keyboard.press('Escape')
    expect(await scrollSettled(page), 'Escape').toBeGreaterThan(start - TOOLBAR_SLACK)

    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    await scrollSettled(page)
    await page.locator('.media-tile').nth(1).click({ button: 'right' })
    await expect(page.locator('[data-test=menu-move]')).toBeVisible()
    start = await scrollY(page)
    await page.locator('[data-test=menu-move]').click()
    await expect(page.getByRole('dialog')).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog')).toHaveCount(0)
    expect(await scrollSettled(page), 'a cancelled move').toBe(start)
  })

  test('the loading veil leaves the top bar and the toolbar usable', async ({ page }) => {
    await openInMode(page)
    let release!: () => void
    const gate = new Promise<void>((resolve) => { release = resolve })
    await page.route((url) => url.pathname === '/api/items/file', async (route) => {
      await gate
      await route.fallback()
    })
    await page.getByPlaceholder(/search files/i).fill('x')
    await expect(page.locator('.media-refresh-veil')).toBeVisible()
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    await scrollSettled(page)
    const hits = await page.evaluate(() => {
      const at = (el: Element) => {
        const box = el.getBoundingClientRect()
        return document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2)
      }
      const veil = document.querySelector('.media-refresh-veil')!.getBoundingClientRect()
      const header = document.querySelector('header')!.getBoundingClientRect()
      return {
        veilTop: veil.top,
        headerBottom: header.bottom,
        header: !!at(document.querySelector('header')!)?.closest('.media-refresh-veil'),
        toolbar: !!at(document.querySelector('.media-selection-toolbar')!)?.closest('.media-refresh-veil'),
      }
    })
    release()
    expect(hits.veilTop, 'the veil reaches under the top bar').toBeLessThan(hits.headerBottom)
    expect(hits.header, 'the veil is not over the top bar').toBe(false)
    expect(hits.toolbar, 'the veil is not over the toolbar').toBe(false)
  })
})
