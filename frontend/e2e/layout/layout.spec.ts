import type { Page } from '@playwright/test'
import { expect, SIZES, sizeName, test } from './layoutTest'
import { reach, unloadedStylesheets } from './reach'
import { AUTH_GROUP, GROUPS, type Scenario } from './scenarios'

const DRAWER_MAX_WIDTH = 768

// Opens the scenario and returns what a person could not reach; a scenario that cannot open what it
// names is reported as a failure of its own.
async function measure(page: Page, scenario: Scenario): Promise<string[]> {
  const notes: string[] = []
  try {
    // Leaving the page first keeps an engine from treating a repeated address as a reload.
    await page.goto('about:blank')
    await page.goto(scenario.url)
    await scenario.ready(page)
    const unloaded = await unloadedStylesheets(page)
    if (unloaded.length > 0) return [`stylesheet did not load: ${unloaded.join(' ')}`]
    await scenario.open?.(page, (problem) => notes.push(problem))
    await expect(scenario.opened(page)).toBeVisible()
  } catch (error) {
    return [...notes, `did not open: ${String(error).split('\n').slice(0, 2).join(' ')}`]
  }
  return [...notes, ...(await reach(page))]
}

for (const size of SIZES) {
  test.describe(sizeName(size), () => {
    test.use({ size })
    test.setTimeout(90_000)

    for (const group of [AUTH_GROUP, ...GROUPS]) {
      test.describe(group.name, () => {
        // The login page is what a signed-out browser gets; every other group is signed in.
        test.use({ mockOptions: { authenticated: group !== AUTH_GROUP } })

        test(`reach: ${group.name}`, async ({ page }) => {
          const failures: string[] = []
          for (const scenario of group.scenarios) {
            if (scenario.drawerOnly && size.width > DRAWER_MAX_WIDTH) continue
            const problems = await test.step(scenario.name, () => measure(page, scenario))
            failures.push(...problems.map((problem) => `${scenario.name}: ${problem}`))
          }
          expect(failures, 'everything reachable').toEqual([])
        })
      })
    }
  })
}
