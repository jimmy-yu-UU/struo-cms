import { writeFileSync } from 'node:fs'
import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test } from './layoutTest'
import { settled, unloadedStylesheets } from './reach'
import { AUTH_GROUP, EDIT, GROUPS, type Scenario } from './scenarios'
import { closeConflicts, coarseQueries, smallTargets, untilSettled } from './touchProbe'

// Every control a finger can reach answers to an area a finger can hit, and its own centre answers
// to it. Only touch screens are measured: the larger areas exist for a coarse pointer (`any-pointer: coarse`
// for most rules, `pointer: coarse` for the image handles).
const TOUCH_SIZES = SIZES.filter((size) => size.touch)
const DRAWER_MAX_WIDTH = 768

// Where a run writes what it measured, when asked: one line per control below its limit.
const REPORT = process.env.TOUCH_REPORT

async function open(page: Page, scenario: Scenario): Promise<void> {
  await page.goto('about:blank')
  await page.goto(scenario.url)
  await scenario.ready(page)
  await scenario.open?.(page, () => undefined)
  await expect(scenario.opened(page)).toBeVisible()
  await settled(page)
  // A page measured without its styles gives findings that mean nothing; say which file is missing.
  expect(await unloadedStylesheets(page), 'every stylesheet loaded').toEqual([])
  await untilSettled(page)
}

// The larger areas exist for a coarse pointer only (`any-pointer: coarse`; the image handles need
// `pointer: coarse`), so the engine must report both with touch emulation. Chromium, Firefox and WebKit
// do; an engine that stops doing so fails here instead of measuring a page without the rules. A
// laptop with a touch screen and a mouse reports `any-pointer: coarse` and `pointer: fine`; the
// browsers cannot emulate that pair, so the rules of that case are read through the first query alone.
async function expectCoarse(page: Page): Promise<void> {
  expect(await coarseQueries(page), 'the engine reports a coarse pointer').toEqual({ primary: true, any: true })
}

for (const size of TOUCH_SIZES) {
  test.describe(`${sizeName(size)} touch targets`, () => {
    test.use({ size })
    test.setTimeout(120_000)

    for (const group of [AUTH_GROUP, ...GROUPS]) {
      test.describe(group.name, () => {
        test.use({ mockOptions: { authenticated: group !== AUTH_GROUP } })

        test(`touch targets: ${group.name}`, async ({ page, browserName }) => {
          const found: string[] = []
          for (const scenario of group.scenarios) {
            if (scenario.drawerOnly && size.width > DRAWER_MAX_WIDTH) continue
            await test.step(scenario.name, async () => {
              await open(page, scenario)
              await expectCoarse(page)
              const small = await smallTargets(page)
              found.push(...small.map((line) => `${scenario.name}: ${line}`))
            })
          }
          if (REPORT) writeFileSync(`${REPORT}.${browserName}.${sizeName(size)}.${group.name}.txt`, found.join('\n'))
          expect(found, 'every control answers to an area a finger can hit').toEqual([])
        })
      })
    }
  })
}

// The editor's image handles: a finger can grab them, and the image itself can still be tapped.
const LARGE_IMAGE = 96
// Share of a small image that answers to the image, not to a handle, by the image's width. At 24px the
// seven handles of 10px that stay take much of what is left.
const FREE_SHARE: Record<number, number> = { 24: 0.4, 32: 0.5, 40: 0.5 }

async function selectImage(page: Page, width: number): Promise<void> {
  await page.goto(EDIT)
  await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
  await expect(page.locator('[data-cmd]').first()).toBeVisible()
  await page.addStyleTag({ content: `.ProseMirror img { width: ${width}px; }` })
  await page.locator('.ProseMirror p').first().click()
  await page.locator('[data-cmd=image]').first().click()
  await page.getByRole('dialog').locator('.media-tile').first().click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await page.locator('.ProseMirror img').click()
  await expect(page.locator('[data-resize-handle="bottom-right"]')).toBeVisible()
  await expectCoarse(page)
}

// The share of the image's points, and whether every handle's own centre, that answer as they should.
function imageAnswers(page: Page): Promise<{ free: number; centre: string | undefined; lostCentres: string[] }> {
  return page.evaluate(() => {
    const img = document.querySelector('.ProseMirror img')!
    img.scrollIntoView({ block: 'center' })
    const box = img.getBoundingClientRect()
    let free = 0
    let total = 0
    for (let x = box.left + 0.5; x < box.right; x++) {
      for (let y = box.top + 0.5; y < box.bottom; y++) {
        total++
        if (document.elementFromPoint(x, y) === img) free++
      }
    }
    const lostCentres = [...document.querySelectorAll<HTMLElement>('[data-resize-handle]')].flatMap((handle) => {
      const r = handle.getBoundingClientRect()
      return document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2) === handle ? [] : [handle.dataset.resizeHandle ?? '']
    })
    return { free: free / total, centre: document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2)?.localName, lostCentres }
  })
}

test.describe('image resize handles on a touch screen', () => {
  test.use({ size: SIZES.find((size) => size.width === 375)! })

  test('every handle of an image is large enough and the middle of the image is the image', async ({ page }) => {
    await selectImage(page, LARGE_IMAGE)
    const small = await smallTargets(page)
    expect(small.filter((line) => line.startsWith('div[')), 'the handles').toEqual([])
    const answers = await imageAnswers(page)
    expect(answers.centre, 'the middle of the image is the image').toBe('img')
    expect(answers.lostCentres, 'a handle whose centre answers to another').toEqual([])
  })

  for (const [width, share] of Object.entries(FREE_SHARE).map(([w, v]) => [Number(w), v] as const)) {
    test(`a ${width}px image has its bottom-right handle enlarged and most of the image left to tap`, async ({ page }) => {
      await selectImage(page, width)
      const small = await smallTargets(page)
      expect(small.filter((line) => line.startsWith('div[bottom-right]')), 'the bottom-right handle').toEqual([])
      const answers = await imageAnswers(page)
      expect(answers.centre, 'the middle of the image is the image').toBe('img')
      expect(answers.free, 'the share of the image that answers as the image').toBeGreaterThanOrEqual(share)
      expect(answers.lostCentres, 'a handle whose centre answers to another').toEqual([])
    })
  }
})

// A close button's larger area keeps off the title and the first field.
const CLOSE_SCENARIOS = ['changePassword', 'link', 'createUser', 'history', 'filePick', 'mediaDetail', 'mediaUpload', 'mediaNewFolder', 'confirmDelete', 'sidebar']
for (const width of [320, 375]) {
  test.describe(`${width} close buttons`, () => {
    test.use({ size: SIZES.find((size) => size.width === width)! })
    test.setTimeout(120_000)

    test('the area around each close button leaves the title and the first field alone', async ({ page }) => {
      const found: string[] = []
      let measured = 0
      const scenarios = [AUTH_GROUP, ...GROUPS].flatMap((group) => group.scenarios).filter((s) => CLOSE_SCENARIOS.includes(s.name))
      for (const scenario of scenarios) {
        await test.step(scenario.name, async () => {
          await open(page, scenario)
          await expectCoarse(page)
          const conflicts = await closeConflicts(page)
          // A dialog without a close button (a confirmation) is not measured.
          if (!conflicts.includes('no close button')) measured++
          found.push(...conflicts.filter((line) => line !== 'no close button').map((line) => `${scenario.name}: ${line}`))
        })
      }
      expect(measured, 'the dialogs that have a close button').toBeGreaterThanOrEqual(6)
      expect(found).toEqual([])
    })
  })
}

// Only the close button is given the large area: an ordinary icon button that sits in the dialog box
// beside it keeps the area of a small control and takes no tap from the title or the field.
test.describe('an icon button that is not the close button', () => {
  test.use({ size: SIZES.find((size) => size.width === 375)! })

  test('does not cover the dialog', async ({ page }) => {
    const scenario = [AUTH_GROUP, ...GROUPS].flatMap((group) => group.scenarios).find((s) => s.name === 'mediaNewFolder')!
    await open(page, scenario)
    await expectCoarse(page)
    const covered = await page.evaluate(() => {
      const dialog = document.querySelector('[role=dialog]')!
      const extra = document.createElement('button')
      extra.type = 'button'
      extra.innerHTML = '<svg width="16" height="16"></svg><span class="sr-only">More</span>'
      dialog.prepend(extra)
      const field = dialog.querySelector('input')!.getBoundingClientRect()
      const title = dialog.querySelector('[data-slot$=title]')!.getBoundingClientRect()
      const at = (r: DOMRect, fx: number) => document.elementFromPoint(r.left + r.width * fx, r.top + r.height / 2)
      return [0.1, 0.5, 0.9].flatMap((fx) => [at(field, fx), at(title, fx)]).filter((hit) => extra.contains(hit)).length
    })
    expect(covered, 'points of the title and the field that answer to the icon button').toBe(0)
  })
})

// A chip with a long label cuts the label and keeps its remove button in view, with the full text in the title.
test.describe('chips with a long label', () => {
  test.use({ size: SIZES.find((size) => size.width === 320)! })

  test('cut the label, keep the remove button in the window and the text in the title', async ({ page }) => {
    await page.goto(EDIT)
    await expect(page.getByRole('textbox', { name: /field name/i }).first()).toHaveValue('Name 1')
    const remove = page.getByRole('button', { name: /^Remove A pasted sentence/ })
    await expect(remove).toHaveCount(2)
    for (const button of await remove.all()) {
      await button.scrollIntoViewIfNeeded()
      const box = (await button.boundingBox())!
      expect(box.x + box.width, 'the remove button ends inside the window').toBeLessThanOrEqual(320)
      const label = button.locator('xpath=preceding-sibling::span[1]')
      const cut = await label.evaluate((el) => ({ cut: el.scrollWidth > el.clientWidth, title: el.getAttribute('title'), text: el.textContent }))
      expect(cut.cut, 'the label is cut').toBe(true)
      expect(cut.title, 'the title holds the full text').toBe(cut.text)
    }
  })
})
