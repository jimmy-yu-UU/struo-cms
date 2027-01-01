import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test } from './layoutTest'
import { mockApi } from './mockApi'
import { reach } from './reach'
import { GROUPS, type Scenario } from './scenarios'

const PHONE_MAX_WIDTH = 767

// Opens the scenario and returns what a person could not reach; a scenario that cannot open what it
// names is reported as a failure of its own.
async function measure(page: Page, scenario: Scenario): Promise<string[]> {
  try {
    // Leaving the page first keeps an engine from treating a repeated address as a reload.
    await page.goto('about:blank')
    await page.goto(scenario.url)
    // A page is ready once it has loaded its chunks and data; a dialog is opened only then.
    if (scenario.open) {
      await page.waitForLoadState('networkidle')
      await scenario.open(page)
    }
    await expect(scenario.opened(page)).toBeVisible()
  } catch (error) {
    return [`did not open: ${String(error).split('\n').slice(0, 2).join(' ')}`]
  }
  return reach(page)
}

for (const size of SIZES) {
  test.describe(sizeName(size), () => {
    test.use({ size })
    test.setTimeout(90_000)

    for (const group of GROUPS) {
      test(`reach: ${group.name}`, async ({ page }) => {
        const mock = await mockApi(page, { authenticated: group.authenticated })
        const failures: string[] = []
        for (const scenario of group.scenarios) {
          if (scenario.phoneOnly && size.width > PHONE_MAX_WIDTH) continue
          const problems = await test.step(scenario.name, () => measure(page, scenario))
          failures.push(...problems.map((problem) => `${scenario.name}: ${problem}`))
        }
        expect.soft(failures, 'everything reachable').toEqual([])
        expect(mock.unmatched, 'every /api request has a mock').toEqual([])
      })
    }
  })
}
