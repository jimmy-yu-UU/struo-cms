// @vitest-environment node
// The connection-error screen is shown from inside bootSession(), so the saved UI language has to be
// applied before it runs. main.ts executes on import, so its statement order is checked in the source.
import { describe, it, expect } from 'vitest'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'

const MAIN = readFileSync(fileURLToPath(new URL('../src/main.ts', import.meta.url)), 'utf8')

describe('main.ts boot order', () => {
  it('initialises the UI locale before bootSession runs', () => {
    const init = MAIN.indexOf('useUiLocaleStore(pinia).init()')
    const boot = MAIN.indexOf('await bootSession(')
    expect(init).toBeGreaterThan(-1)
    expect(boot).toBeGreaterThan(-1)
    expect(init).toBeLessThan(boot)
  })
})
