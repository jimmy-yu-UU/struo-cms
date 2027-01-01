import type { Page } from '@playwright/test'
import { expect, SIZES, type Size } from './layoutTest'
import { EDIT } from './scenarios'

// The size with this width (and height, when given) from the list the suite runs at.
export const sizeOf = (width: number, height?: number): Size =>
  SIZES.find((s) => s.width === width && (height === undefined || s.height === height)) ?? SIZES[0]

// Every stylesheet the page links has been applied. A measurement taken before that reads unstyled boxes.
async function expectStylesLoaded(page: Page): Promise<void> {
  await expect
    .poll(() => page.evaluate(() => [...document.querySelectorAll<HTMLLinkElement>('link[rel=stylesheet]')].every((link) => link.sheet !== null)))
    .toBe(true)
}

// Opens a page from a blank one, so that an engine does not cut the last page's requests short, and
// returns once its stylesheets and fonts are in.
export async function openPage(page: Page, url: string): Promise<void> {
  await page.goto('about:blank')
  await page.goto(url)
  await expectStylesLoaded(page)
  await page.evaluate(() => document.fonts.ready)
}

// The create and edit page of the content collection, with its rich text editor ready to be used.
export async function openEdit(page: Page): Promise<void> {
  await openPage(page, EDIT)
  await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
  await expect(page.getByRole('textbox', { name: /field name/i }).first()).toHaveValue('Name 1')
}

// The desktop sidebar can be folded away; on a narrow screen it is a drawer and has no such state.
export async function setSidebar(page: Page, state: 'expanded' | 'collapsed'): Promise<void> {
  const sidebar = page.locator('[data-slot=sidebar][data-state]').first()
  if ((await sidebar.getAttribute('data-state')) !== state) {
    await page.getByRole('button', { name: /open navigation menu/i }).click()
  }
  await expect(sidebar).toHaveAttribute('data-state', state)
}
