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

// Resolves after the page has painted this many frames, which is when a layout or a scroll that an
// event started has been applied.
export function nextFrames(page: Page, frames = 2): Promise<void> {
  return page.evaluate(
    (count) =>
      new Promise<void>((resolve) => {
        let left = count
        const tick = (): void => {
          left -= 1
          if (left <= 0) resolve()
          else requestAnimationFrame(tick)
        }
        requestAnimationFrame(tick)
      }),
    frames,
  )
}

// The vertical scroll position once it has stayed the same for three frames in a row, so that a
// scroll the page started itself (smooth, or caused by a focus or a layout change) has ended.
export function scrollSettled(page: Page): Promise<number> {
  return page.evaluate(
    () =>
      new Promise<number>((resolve) => {
        let last = Math.round(scrollY)
        let steady = 0
        const tick = (): void => {
          const now = Math.round(scrollY)
          steady = now === last ? steady + 1 : 0
          last = now
          if (steady >= 3) resolve(now)
          else requestAnimationFrame(tick)
        }
        requestAnimationFrame(tick)
      }),
  )
}
