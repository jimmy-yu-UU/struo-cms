// @vitest-environment node
import { describe, it, expect } from 'vitest'
import { checkBuiltCss, checkTouchTargetCss, findTouchTargetRules, findNotAllowedRules } from '../scripts/checkBuiltCss.ts'

const ESCAPED = String.raw`.disabled\:cursor-not-allowed:disabled`
const SONNER = '[data-sonner-toast][data-styled=true] [data-disabled=true]'
const ASSETS = 'dist/assets'

describe('findNotAllowedRules', () => {
  it('finds a minified declaration', () => {
    expect(findNotAllowedRules('.a{cursor:not-allowed}')).toEqual(['.a'])
  })

  it('finds spaced, upper-case and important declarations', () => {
    const css = '.a { cursor : not-allowed } .b{CURSOR: Not-Allowed !important} .c{cursor:not-allowed;color:red}'
    expect(findNotAllowedRules(css)).toEqual(['.a', '.b', '.c'])
  })

  it('reports the rule inside a media query or layer', () => {
    expect(findNotAllowedRules('@layer utilities{@media (min-width:1px){.x:disabled{cursor:not-allowed}}}')).toEqual([
      '.x:disabled',
    ])
  })

  it('ignores other cursors and the word in a selector or another property', () => {
    const css = '.cursor-not-allowed{cursor:default}.b{cursor:pointer}.c{content:"cursor:no"}.d{--x:not-allowed}'
    expect(findNotAllowedRules(css)).toEqual([])
  })

  it('ignores an empty or rule-less string', () => {
    expect(findNotAllowedRules('')).toEqual([])
  })
})

describe('checkBuiltCss', () => {
  it('fails when there is no stylesheet, naming the directory to build', () => {
    const errors = checkBuiltCss([], ASSETS)
    expect(errors).toHaveLength(1)
    expect(errors[0]).toContain(ASSETS)
    expect(errors[0]).toContain('vite build')
  })

  it('passes a stylesheet without the cursor', () => {
    expect(checkBuiltCss([{ name: 'index.css', css: '.a{cursor:pointer}' }], ASSETS)).toEqual([])
  })

  it('names the file and the selector of every offending rule', () => {
    const errors = checkBuiltCss(
      [
        { name: 'ok.css', css: '.a{color:red}' },
        { name: 'bad.css', css: `${ESCAPED}{cursor:not-allowed}` },
      ],
      ASSETS,
    )
    expect(errors).toHaveLength(1)
    expect(errors[0]).toContain('bad.css')
    expect(errors[0]).toContain(ESCAPED)
    expect(errors[0]).toContain('tokens.css')
  })

  it('accepts the third-party toast rule that tokens.css overrides, in any spacing', () => {
    const css = `${SONNER}{cursor:not-allowed}`
    expect(checkBuiltCss([{ name: 'vendor.css', css }], ASSETS)).toEqual([])
    expect(checkBuiltCss([{ name: 'vendor.css', css: css.replace('] [', ']   [') }], ASSETS)).toEqual([])
  })

  it('accepts the same rule with quoted attribute values, as an unminified build writes it', () => {
    const quoted = `${SONNER.replaceAll('=true', '="true"')}{cursor:not-allowed}`
    expect(checkBuiltCss([{ name: 'vendor.css', css: quoted }], ASSETS)).toEqual([])
    expect(findNotAllowedRules(`[data-x='a b']{cursor:not-allowed}`)).toEqual(['[data-x=a b]'])
  })
})

const AFTER = 'min-width:var(--touch-target);min-height:var(--touch-target)'
const SELECTORS = ['[data-slot=checkbox]', '[data-slot=radio-group-item]', '[data-slot=switch]', '[data-touch-target]', '[data-resize-handle]']
const ALL_AFTER = `${SELECTORS.join(',')}`
const rule = (selector: string, body = AFTER): string => `${selector}:after{content:"";${body}}`
const GOOD = `@layer base{@media (any-pointer:coarse){${rule(ALL_AFTER)}}}`

describe('findTouchTargetRules', () => {
  it('counts a rule inside a coarse-pointer media block, in a layer and minified', () => {
    expect(findTouchTargetRules(GOOD).other).toEqual([])
    expect(findTouchTargetRules(GOOD).coarse.map((r) => r.selector)).toEqual([`${ALL_AFTER}:after`])
  })

  it.each([
    '@media ( pointer : coarse )',
    '@media (any-pointer:coarse)',
    '@media (any-pointer:coarse) and (max-width:600px)',
    '@media screen and (pointer:coarse)',
    '@media only screen and (any-pointer:coarse) and (min-width:1px)',
    '@media (any-pointer:coarse),(pointer:coarse)',
  ])('reads %s as a coarse-pointer block', (media) => {
    expect(findTouchTargetRules(`${media}{.a{--touch-target:1.5rem}}`).coarse.map((r) => r.selector)).toEqual(['.a'])
  })

  it.each([
    '@media (pointer:fine)',
    '@media (min-width:1px)',
    '@media not all and (pointer:coarse)',
    '@media (pointer:coarse),(min-width:1px)',
    '@media print',
  ])('reads %s as outside', (media) => {
    expect(findTouchTargetRules(`${media}{.a{--touch-target:1.5rem}}`).other.map((r) => r.selector)).toEqual(['.a'])
  })

  it('reports a rule with no media query at all', () => {
    expect(findTouchTargetRules('.a{min-width:var(--touch-target)}').other.map((r) => r.selector)).toEqual(['.a'])
  })

  it('ignores rules that do not use the custom property', () => {
    expect(findTouchTargetRules('@media (pointer:coarse){.a{color:red}}.b{color:blue}')).toEqual({ coarse: [], other: [] })
  })

  it('reads a rule that has declarations and a nested rule', () => {
    const css = '@media (any-pointer:coarse){.a{--touch-target:1.5rem;position:relative;&:after{min-width:var(--touch-target)}}}'
    const { coarse } = findTouchTargetRules(css)
    const byName = Object.fromEntries(coarse.map((r) => [r.selector, r.declarations]))
    expect(Object.keys(byName).sort()).toEqual(['.a', '.a:after'])
    expect(byName['.a']).toContain('position:relative')
    expect(byName['.a:after']).toContain('min-width:var(--touch-target)')
  })
})

describe('checkTouchTargetCss', () => {
  it('passes the same rules with quoted attribute values', () => {
    const quoted = GOOD.replaceAll(/=([a-z-]+)\]/g, '="$1"]')
    expect(quoted).toContain('[data-slot="checkbox"]')
    expect(checkTouchTargetCss([{ name: 'index.css', css: quoted }])).toEqual([])
  })

  it('passes the rules inside the block, in one or several stylesheets', () => {
    expect(checkTouchTargetCss([{ name: 'index.css', css: GOOD }, { name: 'other.css', css: '.a{color:red}' }])).toEqual([])
    const split = `@media (any-pointer:coarse){${rule(SELECTORS.slice(0, 4).join(','))}}@media (pointer:coarse){${rule('[data-resize-handle]')}}`
    expect(checkTouchTargetCss([{ name: 'index.css', css: split }])).toEqual([])
  })

  it('fails when no stylesheet carries them', () => {
    const errors = checkTouchTargetCss([{ name: 'index.css', css: '.a{color:red}' }])
    expect(errors).toHaveLength(1)
    expect(errors[0]).toContain('pointer: coarse')
  })

  it('fails when the ::after rule is gone although the custom property is still declared', () => {
    const css = '@media (any-pointer:coarse){:is([data-slot=checkbox]){--touch-target:1.5rem;position:relative}}'
    const errors = checkTouchTargetCss([{ name: 'index.css', css }])
    expect(errors.join(' ')).toContain('::after')
  })

  it('fails when the ::after rule does not use the custom property for its size', () => {
    const css = `@media (any-pointer:coarse){${rule(ALL_AFTER, 'min-width:24px;--touch-target:1px')}}`
    expect(checkTouchTargetCss([{ name: 'index.css', css }]).join(' ')).toContain('min-width')
  })

  it.each(SELECTORS)('fails when %s has no rule', (selector) => {
    const rest = SELECTORS.filter((s) => s !== selector).join(',')
    const errors = checkTouchTargetCss([{ name: 'index.css', css: `@media (any-pointer:coarse){${rule(rest)}}` }])
    expect(errors.join(' ')).toContain(selector)
  })

  it('names the file and selector of a rule outside the block', () => {
    const errors = checkTouchTargetCss([{ name: 'index.css', css: `${GOOD}.x{--touch-target:1px}` }])
    expect(errors).toHaveLength(1)
    expect(errors[0]).toContain('index.css')
    expect(errors[0]).toContain('.x')
  })
})
