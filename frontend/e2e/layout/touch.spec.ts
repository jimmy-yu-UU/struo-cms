import { writeFileSync } from 'node:fs'
import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test } from './layoutTest'
import { settled } from './reach'
import { AUTH_GROUP, EDIT, GROUPS, type Scenario } from './scenarios'
import { closeConflicts, isCoarse, smallTargets } from './touchProbe'

// Every control a finger can reach answers to an area a finger can hit, and its own centre answers
// to it. Only touch screens are measured: the larger area exists for `pointer: coarse` alone.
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
}

// The larger area exists for `pointer: coarse` only, so the engine must report it with touch emulation.
// Chromium, Firefox and WebKit do; an engine that stops doing so fails here instead of measuring a page
// without the rules.
async function expectCoarse(page: Page): Promise<void> {
  expect(await isCoarse(page), 'the engine reports pointer: coarse').toBe(true)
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

// The editor's image handles: a finger can grab each one, and a small image can still be tapped.
test.describe('image resize handles on a touch screen', () => {
  test.use({ size: SIZES.find((size) => size.width === 375)! })

  test('the handles are large enough and leave the small image tappable', async ({ page }) => {
    await page.goto(EDIT)
    await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
    await expect(page.locator('[data-cmd]').first()).toBeVisible()
    await page.addStyleTag({ content: '.ProseMirror img { width: 64px; }' })
    await page.locator('.ProseMirror p').first().click()
    await page.locator('[data-cmd=image]').first().click()
    await page.getByRole('dialog').locator('.media-tile').first().click()
    await expect(page.getByRole('dialog')).toHaveCount(0)
    await page.locator('.ProseMirror img').click()
    await expect(page.locator('[data-resize-handle="bottom-right"]')).toBeVisible()
    await expectCoarse(page)
    const small = await smallTargets(page)
    expect(small.filter((line) => line.startsWith('div[')), 'the handles').toEqual([])
    const centreAnswers = await page.evaluate(() => {
      const img = document.querySelector('.ProseMirror img')!
      img.scrollIntoView({ block: 'center' })
      const box = img.getBoundingClientRect()
      return document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2)?.localName
    })
    expect(centreAnswers, 'the middle of the image is the image').toBe('img')
  })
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
