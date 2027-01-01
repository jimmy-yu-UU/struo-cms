import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test, WIDE, type Size } from './layoutTest'
import { mockApi } from './mockApi'
import { reach } from './reach'
import { EDIT, LIST } from './scenarios'

const DESKTOP_WIDTH = 1280

// Whether an ancestor of the table scrolls sideways, so a wide table stays inside its own box.
function tableHasOwnScroller(page: Page): Promise<boolean> {
  return page.evaluate(() => {
    for (let el = document.querySelector('table')?.parentElement; el; el = el.parentElement) {
      if (el === document.documentElement || el === document.body) return false
      if (/auto|scroll/.test(getComputedStyle(el).overflowX)) return true
    }
    return false
  })
}

function pageOverflow(page: Page): Promise<{ scrollWidth: number; clientWidth: number }> {
  return page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    clientWidth: document.documentElement.clientWidth,
  }))
}

async function openList(page: Page): Promise<void> {
  await mockApi(page)
  await page.goto(LIST)
  await expect(page.getByText('Name 1').first()).toBeVisible()
}

// The desktop sidebar can be folded away; on a narrow screen it is a drawer and has no such state.
async function setSidebar(page: Page, state: 'expanded' | 'collapsed'): Promise<void> {
  const sidebar = page.locator('[data-slot=sidebar][data-state]').first()
  if ((await sidebar.getAttribute('data-state')) !== state) {
    await page.getByRole('button', { name: /open navigation menu/i }).click()
  }
  await expect(sidebar).toHaveAttribute('data-state', state)
}

async function expectListFits(page: Page, size: Size): Promise<void> {
  const { scrollWidth, clientWidth } = await pageOverflow(page)
  expect.soft(scrollWidth, 'the page is as wide as the window').toBe(clientWidth)
  expect.soft(await tableHasOwnScroller(page), 'the table scrolls inside its own container').toBe(true)
  const box = await page.getByRole('button', { name: /^new$/i }).boundingBox()
  expect.soft(box, 'the New button is shown').not.toBeNull()
  const { x, width } = box ?? { x: -1, width: 0 }
  expect.soft(x, 'New starts inside the window').toBeGreaterThanOrEqual(0)
  expect.soft(x + width, 'New ends inside the window').toBeLessThanOrEqual(size.width)
  expect.soft(await reach(page), 'everything reachable').toEqual([])
}

for (const size of [...SIZES, WIDE]) {
  test.describe(`${sizeName(size)} list`, () => {
    test.use({ size })

    const wide = size.width >= DESKTOP_WIDTH
    for (const state of wide ? (['expanded', 'collapsed'] as const) : ([undefined] as const)) {
      test(`the list fits${state ? `, sidebar ${state}` : ''}`, async ({ page }) => {
        await openList(page)
        if (state) await setSidebar(page, state)
        await expectListFits(page, size)
      })
    }
  })

  test.describe(`${sizeName(size)} top bar`, () => {
    test.use({ size })

    test('the top bar stays at the top of a long edit page', async ({ page }) => {
      await mockApi(page)
      await page.goto(EDIT)
      await expect(page.getByRole('button', { name: /^save$/i })).toBeAttached()
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
      await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(0)
      const top = await page.locator('header').first().evaluate((el) => el.getBoundingClientRect().top)
      expect(top).toBe(0)
    })
  })
}
