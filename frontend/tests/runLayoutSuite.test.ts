// @vitest-environment node
import { describe, it, expect } from 'vitest'
import { playwrightArguments } from '../scripts/runLayoutSuite.ts'

describe('playwrightArguments', () => {
  it('runs every layout project when none is named', () => {
    expect(playwrightArguments([])).toEqual(['--project=layout-*'])
    expect(playwrightArguments(['--reporter=list'])).toEqual(['--project=layout-*', '--reporter=list'])
  })

  it('leaves the choice to a project that is named, in either spelling', () => {
    expect(playwrightArguments(['--project=layout-webkit', '--reporter=list'])).toEqual(['--project=layout-webkit', '--reporter=list'])
    expect(playwrightArguments(['--project', 'layout-firefox'])).toEqual(['--project', 'layout-firefox'])
  })
})
