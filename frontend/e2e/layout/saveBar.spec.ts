import type { Locator, Page } from '@playwright/test'
import { expect, sizeName, test, type Size } from './layoutTest'
import { en } from './labels'
import { openEdit as openEditor, openPage, sizeOf } from './helpers'
import { EDIT, LIST } from './scenarios'
import { ROLE_ID, USER_ID } from './mockData'

// Below 768px the Save button of the create and edit pages is pinned to the bottom of the screen in
// a bar; from 768px it stays in the page header.
const PHONES = [sizeOf(320), sizeOf(375), sizeOf(667)]
const WIDER = [sizeOf(768), sizeOf(1280)]

const BAR = '[data-save-bar]'
const TOPBAR = 'header.sticky'
const USER_EDIT = `/collections/user/${USER_ID}`
const ROLE_EDIT = `/collections/role/${ROLE_ID}`

type Box = { top: number; bottom: number; left: number; right: number }
const rectOf = (locator: Locator): Promise<Box> =>
  locator.evaluate((el) => {
    const b = el.getBoundingClientRect()
    return { top: b.top, bottom: b.bottom, left: b.left, right: b.right }
  })

// The last panel of the user and role pages is a permission table, and the user page ends with the
// access token. Each comes from a request of its own, and the page is taller when it is in.
async function expectPanelsIn(page: Page, url: string): Promise<void> {
  if (url === ROLE_EDIT || url === USER_EDIT) {
    await expect(page.getByRole('columnheader', { name: en.rbac.colDelete })).toBeVisible()
  }
  if (url === USER_EDIT) await expect(page.getByText(en.accessToken.neverUsed)).toBeVisible()
}

// The page with its bar, stylesheets, fonts and panels in; the content page also waits for its editor.
async function openEdit(page: Page, url = EDIT): Promise<void> {
  if (url === EDIT) await openEditor(page)
  else await openPage(page, url)
  await expect(page.locator(BAR)).toBeVisible()
  await expect(page.getByRole('textbox').first()).toBeVisible()
  await expectPanelsIn(page, url)
}

const scrollTo = (page: Page, where: 'top' | 'middle' | 'end'): Promise<void> =>
  page.evaluate((w) => {
    const max = document.documentElement.scrollHeight - innerHeight
    window.scrollTo(0, w === 'top' ? 0 : w === 'middle' ? max / 2 : max)
  }, where)

// What answers at the centre of the element: the element itself, something inside it, or a label for it.
const answersAtCentre = (locator: Locator): Promise<boolean> =>
  locator.evaluate((el) => {
    const b = el.getBoundingClientRect()
    const hit = document.elementFromPoint(b.left + b.width / 2, b.top + b.height / 2)
    return hit !== null && (el.contains(hit) || hit.contains(el))
  })

// The last field and the lowest thing the page has (the last panel, the end of the relations) end above the
// bar, and the bottom edge of each answers to itself, not to the bar.
async function expectEndClearOfBar(page: Page, url: string): Promise<void> {
  await openEdit(page, url)
  await scrollTo(page, 'end')
  const found = await page.evaluate(() => {
    const inside = [...document.querySelectorAll('[data-slot=sidebar-inset] *')].filter((el) => !el.closest('[data-save-bar]') && el.getBoundingClientRect().height > 0)
    const fields = inside.filter((el) => el.matches('input, textarea, [contenteditable=true], [role=combobox]') && getComputedStyle(el).visibility !== 'hidden')
    const lowest = inside.reduce((a, b) => (b.getBoundingClientRect().bottom > a.getBoundingClientRect().bottom ? b : a))
    const barTop = document.querySelector('[data-save-bar]')!.getBoundingClientRect().top
    const measure = (el: Element | undefined) => {
      if (!el) return null
      const box = el.getBoundingClientRect()
      const under = document.elementFromPoint(box.left + Math.min(box.width, 20) / 2 + 1, box.bottom - 2)
      return { bottom: box.bottom, barTop, coveredByBar: under?.closest('[data-save-bar]') != null }
    }
    return { field: measure(fields.at(-1)), lowest: measure(lowest) }
  })
  for (const [what, m] of Object.entries(found)) {
    expect.soft(m, `${url}: the ${what} exists`).not.toBeNull()
    if (!m) continue
    expect.soft(m.bottom, `${url}: the ${what} ends above the bar`).toBeLessThanOrEqual(m.barTop + 1)
    expect.soft(m.coveredByBar, `${url}: the bottom edge of the ${what} is not under the bar`).toBe(false)
  }
}

test.describe('the Save bar on phones', () => {
  for (const size of PHONES) {
    test.describe(sizeName(size), () => {
      test.use({ size })

      test('Save is on screen and answers at every scroll position', async ({ page }) => {
        await openEdit(page)
        const save = page.locator(BAR).getByRole('button', { name: /^save$/i })
        for (const where of ['top', 'middle', 'end'] as const) {
          await scrollTo(page, where)
          const box = await rectOf(save)
          expect.soft(box.top, `${where}: Save starts inside the window`).toBeGreaterThanOrEqual(0)
          expect.soft(box.bottom, `${where}: Save ends inside the window`).toBeLessThanOrEqual(size.height)
          expect.soft(await answersAtCentre(save), `${where}: Save answers at its centre`).toBe(true)
        }
      })

      test('the bar sits at the bottom edge, opaque, with one Save button in the page', async ({ page }) => {
        await openEdit(page)
        expect(await page.getByRole('button', { name: /^save$/i }).count()).toBe(1)
        const style = await page.locator(BAR).evaluate((el) => {
          const s = getComputedStyle(el)
          return { position: s.position, bottom: el.getBoundingClientRect().bottom, bg: s.backgroundColor, top: s.borderTopWidth }
        })
        expect(style.position).toBe('fixed')
        expect(style.bottom).toBe(size.height)
        expect(style.bg).not.toMatch(/rgba\(.*, 0\)|transparent/)
        expect(style.top).not.toBe('0px')
      })

      test('no ancestor breaks position: fixed', async ({ page }) => {
        await openEdit(page)
        const breaking = await page.locator(BAR).evaluate((el) => {
          const found: string[] = []
          for (let node = el.parentElement; node; node = node.parentElement) {
            const s = getComputedStyle(node)
            const props: Array<[string, string]> = [
              ['transform', s.transform], ['translate', s.translate], ['rotate', s.rotate], ['scale', s.scale],
              ['filter', s.filter], ['backdrop-filter', s.backdropFilter], ['perspective', s.perspective],
              ['contain', s.contain], ['container-type', s.containerType], ['content-visibility', s.contentVisibility],
              ['will-change', /transform|filter|perspective|contain/.test(s.willChange) ? s.willChange : 'auto'],
            ]
            for (const [name, value] of props) {
              if (!['none', 'normal', 'auto', 'visible', ''].includes(value)) found.push(`${node.localName}.${name}=${value}`)
            }
          }
          return found
        })
        expect(breaking).toEqual([])
      })

      for (const [name, url] of [['edit', EDIT], ['user', USER_EDIT], ['role', ROLE_EDIT]]) {
        test(`the last field and the last panel of the ${name} page scroll fully clear of the bar`, async ({ page }) => {
          await expectEndClearOfBar(page, url)
        })
      }

      test.describe('with permission tables that arrive late', () => {
        test.use({ mockOptions: { slowPermissions: 1200 } })

        for (const [name, url] of [['user', USER_EDIT], ['role', ROLE_EDIT]]) {
          test(`the ${name} page is complete when it is opened and still ends clear of the bar`, async ({ page }) => {
            await openEdit(page, url)
            await expect(page.getByRole('columnheader', { name: en.rbac.colDelete }), 'the permission table is in').toBeVisible({ timeout: 1 })
            await expectEndClearOfBar(page, url)
          })
        }
      })

      test('a field reached with Tab is covered by neither bar', async ({ page }) => {
        await openEdit(page)
        await page.getByRole('heading', { level: 1 }).first().focus()
        const covered: string[] = []
        for (let i = 0; i < 60; i++) {
          await page.keyboard.press('Tab')
          const found = await page.evaluate(({ bar, top }) => {
            const el = document.activeElement
            if (!el || el === document.body) return null
            const b = el.getBoundingClientRect()
            const barBox = document.querySelector(bar)!.getBoundingClientRect()
            const topBox = document.querySelector(top)!.getBoundingClientRect()
            // A box taller than the room between the bars cannot be clear of both.
            const room = barBox.top - topBox.bottom
            const inside = (box: DOMRect, root: Element) => !root.contains(el) && b.height <= room && b.bottom > box.top + 1 && b.top < box.bottom - 1 && b.width > 0
            const label = `${el.localName}${el.getAttribute('aria-label') ? `[${el.getAttribute('aria-label')}]` : ''}`
            if (inside(barBox, document.querySelector(bar)!)) return `${label} under the bar`
            // A textarea that grows with its text is placed by the browser; it is left out of the top bar check.
            if (el.localName !== 'textarea' && inside(topBox, document.querySelector(top)!)) return `${label} under the top bar`
            return null
          }, { bar: BAR, top: TOPBAR })
          if (found) covered.push(`#${i} ${found}`)
        }
        expect(covered).toEqual([])
      })

      test('leaving the page takes the reserved space with it', async ({ page }) => {
        await openEdit(page)
        const reserved = () => page.evaluate(() => getComputedStyle(document.body).paddingBottom)
        expect(await reserved()).not.toBe('0px')
        await page.getByRole('button', { name: /back to list/i }).click()
        await expect(page).toHaveURL(/\/collections\/probe_products$/)
        await expect(page.locator(BAR)).toHaveCount(0)
        expect(await reserved()).toBe('0px')
        expect(await page.evaluate(() => getComputedStyle(document.documentElement).scrollPaddingBottom)).toBe('auto')
      })

      test.describe('read only', () => {
        test.use({ mockOptions: { readOnly: true } })

        test('no bar and no reserved space on the create and edit pages', async ({ page }) => {
          for (const url of [`${LIST}/new`, EDIT]) {
            await page.goto(url)
            await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
            await page.waitForLoadState('networkidle')
            expect(await page.locator(BAR).count(), `${url}: no bar`).toBe(0)
            expect(await page.getByRole('button', { name: /^save$/i }).count()).toBe(0)
            expect(await page.evaluate(() => getComputedStyle(document.body).paddingBottom), `${url}: no space`).toBe('0px')
          }
        })
      })

      test('an unknown collection has no bar', async ({ page }) => {
        await page.goto('/collections/nothing/new')
        await expect(page.getByRole('heading', { name: /not found/i })).toBeVisible()
        expect(await page.locator(BAR).count()).toBe(0)
        expect(await page.evaluate(() => getComputedStyle(document.body).paddingBottom)).toBe('0px')
      })
    })
  }
})

test.describe('a refused save on phones', () => {
  for (const size of PHONES) {
    test.describe(sizeName(size), () => {
      test.use({ size, mockOptions: { rejectSave: true } })

      test('focus lands on the error or field, visible between the two bars', async ({ page }) => {
        await openEdit(page)
        await scrollTo(page, 'end')
        await page.locator(BAR).getByRole('button', { name: /^save$/i }).click()
        await expect(page.getByRole('alert').first()).toBeVisible()
        await expect.poll(() => page.evaluate(() => document.activeElement?.localName)).not.toBe('body')
        await expect.poll(async () => {
          const box = await page.evaluate(() => {
            const b = document.activeElement!.getBoundingClientRect()
            return { top: b.top, bottom: b.bottom }
          })
          const bar = await rectOf(page.locator(BAR))
          const top = await rectOf(page.locator(TOPBAR))
          return box.top >= top.bottom - 1 && box.bottom <= bar.top + 1
        }, 'focused element between the top bar and the Save bar').toBe(true)
        const { scrollWidth, clientWidth } = await page.evaluate(() => ({ scrollWidth: document.documentElement.scrollWidth, clientWidth: document.documentElement.clientWidth }))
        expect(scrollWidth).toBe(clientWidth)
      })

      test('the last message of the page ends above the bar', async ({ page }) => {
        await openEdit(page)
        await page.locator(BAR).getByRole('button', { name: /^save$/i }).click()
        await expect(page.getByRole('alert').first()).toBeVisible()
        // The page may still be growing as the messages settle; scroll again until it holds still.
        await expect.poll(async () => {
          await scrollTo(page, 'end')
          const bar = await rectOf(page.locator(BAR))
          const lowest = await page.evaluate(() =>
            Math.max(...[...document.querySelectorAll('[data-slot=sidebar-inset] *')].filter((el) => !el.closest('[data-save-bar]')).map((el) => el.getBoundingClientRect().bottom)))
          return lowest - bar.top
        }).toBeLessThanOrEqual(1)
      })
    })
  }
})

// The bar covers the lower part of a control near the end of the window. A press there must still reach
// the control: the page does not scroll between press and release.
const MOUSE_WINDOW: Size = { width: 700, height: 700, touch: false }

test.describe('a press on a control half under the bar', () => {
  for (const [how, size] of [['mouse', MOUSE_WINDOW], ['touch', sizeOf(375)]] as const) {
    test.describe(`${how} at ${sizeName(size)}`, () => {
      test.use({ size })

      test('toggles it and the page does not move', async ({ page }) => {
        await openEdit(page)
        const box = page.getByRole('checkbox').first()
        await box.scrollIntoViewIfNeeded()
        // Scroll until the control's centre is on the bar's top edge: its upper half shows, its lower half is covered.
        await page.evaluate(() => {
          const centre = document.querySelectorAll('[role=checkbox]')[0].getBoundingClientRect()
          const barTop = document.querySelector('[data-save-bar]')!.getBoundingClientRect().top
          window.scrollBy(0, centre.top + centre.height / 2 - barTop)
        })
        const at = await box.evaluate((el) => {
          const b = el.getBoundingClientRect()
          return { x: b.left + b.width / 2, y: b.top + b.height / 4, centre: b.top + b.height / 2, barTop: document.querySelector('[data-save-bar]')!.getBoundingClientRect().top, scrollY: window.scrollY }
        })
        expect(Math.abs(at.centre - at.barTop), 'half of the control is under the bar').toBeLessThan(3)
        const before = await box.getAttribute('aria-checked')
        if (how === 'touch') await page.touchscreen.tap(at.x, at.y)
        else await page.mouse.click(at.x, at.y)
        await expect(box).not.toHaveAttribute('aria-checked', before ?? '')
        expect(await page.evaluate(() => window.scrollY)).toBe(at.scrollY)
      })
    })
  }
})

test.describe('the caret in the editor', () => {
  test.use({ size: sizeOf(375) })

  test('stays above the bar after Enter at the end of the text', async ({ page }) => {
    await openEdit(page)
    const editor = page.locator('.ProseMirror').first()
    await editor.scrollIntoViewIfNeeded()
    await editor.click()
    await page.keyboard.press('ControlOrMeta+End')
    // Bring the end of the text to just above the bar, then add lines below it.
    await page.evaluate(() => {
      const last = document.querySelector('.ProseMirror')!.lastElementChild!.getBoundingClientRect()
      const barTop = document.querySelector('[data-save-bar]')!.getBoundingClientRect().top
      window.scrollBy(0, last.bottom - barTop + 4)
    })
    for (let i = 0; i < 3; i++) {
      await page.keyboard.press('Enter')
      await expect.poll(() => page.evaluate(() => {
        const node = getSelection()!.anchorNode
        const line = (node instanceof Element ? node : node!.parentElement)!.closest('p, li, h1, h2, h3, td')!.getBoundingClientRect()
        const barTop = document.querySelector('[data-save-bar]')!.getBoundingClientRect().top
        const topBar = document.querySelector('header.sticky')!.getBoundingClientRect().bottom
        return line.bottom <= barTop + 1 && line.top >= topBar - 1
      }), 'the new line is between the two bars').toBe(true)
    }
  })
})

test.describe('the message of a refused field', () => {
  for (const [size, field] of PHONES.flatMap((s) => ['num', 'body', 'json', 'spec11'].map((f) => [s, f] as const))) {
    test.describe(`${sizeName(size)} ${field}`, () => {
      test.use({ size, mockOptions: { rejectSave: true, rejectFields: [field] } })

      test('is visible between the two bars', async ({ page }) => {
        await openEdit(page)
        // The editor loads lazily; a save before it is there cannot focus it.
        await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
        await page.locator(BAR).getByRole('button', { name: /^save$/i }).click()
        const message = page.locator(`[data-field-key="${field}"] [role=alert]`).first()
        await expect(message).toBeVisible()
        await expect.poll(async () => {
          const box = await rectOf(message)
          const bar = await rectOf(page.locator(BAR))
          const top = await rectOf(page.locator(TOPBAR))
          const between = box.top >= top.bottom - 1 && box.bottom <= bar.top + 1
          return between ? 'between the bars' : `message ${box.top | 0}-${box.bottom | 0}, top bar ends ${top.bottom | 0}, Save bar starts ${bar.top | 0}`
        }, 'the message is between the top bar and the Save bar').toBe('between the bars')
        expect(await page.evaluate(() => document.activeElement?.closest('[data-field-key]')?.getAttribute('data-field-key'))).toBe(field)
      })
    })
  }
})

test.describe('layers above the bar', () => {
  test.use({ size: sizeOf(375) })

  test('a dialog, a sheet and the navigation drawer are above the bar', async ({ page }) => {
    await openEdit(page)
    const barCentre = async () =>
      page.locator(BAR).evaluate((el) => {
        const b = el.getBoundingClientRect()
        const hit = document.elementFromPoint(b.left + b.width / 2, b.top + b.height / 2)
        return hit !== null && el.contains(hit)
      })
    expect(await barCentre(), 'the bar answers with nothing open').toBe(true)

    await page.locator('header.page-head').getByRole('button', { name: /^delete$/i }).click()
    await expect(page.getByRole('alertdialog')).toBeVisible()
    expect(await barCentre(), 'under the confirm dialog').toBe(false)
    await page.keyboard.press('Escape')
    await expect(page.getByRole('alertdialog')).toBeHidden()

    await page.getByRole('button', { name: /^history$/i }).click()
    await expect(page.getByRole('dialog', { name: /revision history/i })).toBeVisible()
    expect(await barCentre(), 'under the history drawer').toBe(false)
    await page.keyboard.press('Escape')
    await expect(page.getByRole('dialog', { name: /revision history/i })).toBeHidden()

    await page.getByRole('button', { name: /open navigation menu/i }).click()
    await expect(page.getByRole('dialog').getByText(en.media.title)).toBeVisible()
    expect(await barCentre(), 'under the navigation drawer').toBe(false)
  })

  test('a popover is stacked above the bar', async ({ page }) => {
    await openEdit(page)
    await page.getByRole('combobox', { name: /field sel/i }).first().click()
    const listbox = page.getByRole('listbox')
    await expect(listbox).toBeVisible()
    const z = await page.evaluate((bar) => {
      const layer = (document.querySelector('[role=listbox]')!.closest('[data-reka-popper-content-wrapper]') as HTMLElement)
      return { popup: Number.parseInt(getComputedStyle(layer).zIndex, 10), bar: Number.parseInt(getComputedStyle(document.querySelector(bar)!).zIndex, 10) }
    }, BAR)
    expect(z.popup).toBeGreaterThan(z.bar)
  })

  test('a toast and the bar never overlap', async ({ page }) => {
    for (const size of [sizeOf(375), sizeOf(667)]) {
      await page.setViewportSize({ width: size.width, height: size.height })
      await openEdit(page, USER_EDIT)
      await scrollTo(page, 'end')
      await page.getByRole('button', { name: /revoke/i }).first().click()
      await page.getByRole('alertdialog').getByRole('button').last().click()
      const toast = page.locator('[data-sonner-toast]').first()
      await expect(toast).toBeVisible()
      await expect.poll(async () => (await toast.boundingBox())?.y ?? Number.NEGATIVE_INFINITY).toBeGreaterThanOrEqual(-1)
      const a = await rectOf(toast)
      const b = await rectOf(page.locator(BAR))
      expect(a.bottom <= b.top || a.top >= b.bottom, `${size.width}x${size.height}: toast ${JSON.stringify(a)} bar ${JSON.stringify(b)}`).toBe(true)
      await expect(toast).toBeHidden({ timeout: 15_000 })
    }
  })
})

test.describe('the header from 768px', () => {
  for (const size of WIDER) {
    test.describe(sizeName(size), () => {
      test.use({ size })

      test('keeps Save in the page header with no bar and no reserved space', async ({ page }) => {
        await openEdit(page)
        const wrapper = await page.locator(BAR).evaluate((el) => ({
          display: getComputedStyle(el).display, inHeader: el.closest('header.page-head') !== null,
        }))
        expect(wrapper).toEqual({ display: 'contents', inHeader: true })
        const save = await rectOf(page.getByRole('button', { name: /^save$/i }))
        const title = await rectOf(page.getByRole('heading', { level: 1 }))
        expect(save.bottom).toBeLessThan(size.height / 2)
        expect(Math.abs(save.bottom - title.bottom)).toBeLessThan(40)
        expect(await page.evaluate(() => getComputedStyle(document.body).paddingBottom)).toBe('0px')
      })
    })
  }
})
