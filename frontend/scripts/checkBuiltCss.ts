// Runs after `vite build` (see the "build" script in package.json). The admin has no `not-allowed`
// cursor: disabled controls show the default cursor. This reads the built stylesheets and fails
// when a rule still sets that cursor. It also checks that the larger touch areas (the rules that use
// `--touch-target`) exist, name the expected controls and apply to a coarse pointer only.
import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

export type CssFile = { name: string; css: string }

const NOT_ALLOWED = /cursor\s*:\s*not-allowed/i
const WHITESPACE = /\s+/g
const ASSETS_DIR = fileURLToPath(new URL('../dist/assets', import.meta.url))

// vue-sonner's stylesheet sets this cursor on a disabled toast button. tokens.css overrides that
// rule with a more specific selector, so the declaration is present in the build but never wins.
const OVERRIDDEN_BY_TOKENS = new Set(['[data-sonner-toast][data-styled=true] [data-disabled=true]'])

const QUOTES = /["']/g

const collapseSpaces = (text: string): string => text.replaceAll(WHITESPACE, ' ').trim()

// An unminified build writes `[data-slot="checkbox"]` where the minified one writes `[data-slot=checkbox]`;
// a selector is compared without its quotes.
const normalizeSelector = (selector: string): string => collapseSpaces(selector).replaceAll(QUOTES, '')

// Selectors of the rules that declare the not-allowed cursor. Each chunk ends at a closing brace;
// the text after its last opening brace is the declaration block, and the selector sits between
// the opening brace before that one (an enclosing @media or @layer) and it.
export function findNotAllowedRules(css: string): string[] {
  return css
    .split('}')
    .flatMap((chunk) => {
      const open = chunk.lastIndexOf('{')
      if (open < 0 || !NOT_ALLOWED.test(chunk.slice(open + 1))) return []
      const selectorStart = open === 0 ? 0 : chunk.lastIndexOf('{', open - 1) + 1
      return [normalizeSelector(chunk.slice(selectorStart, open))]
    })
}

export function checkBuiltCss(files: readonly CssFile[], assetsDir: string): string[] {
  if (files.length === 0) {
    return [`No stylesheet found in ${assetsDir}. Run \`vite build\` first; this check reads its output.`]
  }
  return files.flatMap(({ name, css }) => {
    const offenders = findNotAllowedRules(css).filter((selector) => !OVERRIDDEN_BY_TOKENS.has(selector))
    return offenders.length === 0
      ? []
      : [
          `${name} sets \`cursor: not-allowed\` in: ${offenders.join(', ')}. ` +
            'Disabled controls use the default cursor; remove the utility from first-party code, ' +
            'or list the variant in the `@source not inline(...)` line of src/assets/tokens.css. ' +
            'For a rule of a third-party stylesheet, override it in tokens.css and list its selector ' +
            'in OVERRIDDEN_BY_TOKENS.',
        ]
  })
}

const TOUCH_TARGET = /--touch-target/
const COARSE_CONDITION = /\(\s*(?:any-)?pointer\s*:\s*coarse\s*\)/
const AFTER_SELECTOR = /:{1,2}after$/
const SIZED_BY_TOUCH_TARGET = /min-width\s*:\s*var\(--touch-target\)/
// What the touch rules must name.
const EXPECTED_SELECTORS = [
  '[data-slot=checkbox]',
  '[data-slot=radio-group-item]',
  '[data-slot=switch]',
  '[data-touch-target]',
  '[data-resize-handle]',
]

export type TouchRule = { selector: string; declarations: string }
export type TouchTargetRules = { coarse: TouchRule[]; other: TouchRule[] }

// A media query that applies to a coarse pointer only: every comma-separated alternative holds a
// `(pointer: coarse)` or `(any-pointer: coarse)` condition and is not negated.
function isCoarseMedia(prelude: string): boolean {
  if (!/^@media\b/i.test(prelude)) return false
  return prelude
    .slice('@media'.length)
    .split(',')
    .every((alternative) => COARSE_CONDITION.test(alternative) && !/\bnot\b/i.test(alternative))
}

type Block = { prelude: string; selector: string; own: string; start: number }

// A nested selector is written against its parent: `&` stands for it.
function resolveSelector(prelude: string, parent: Block | undefined): string {
  if (!parent || parent.prelude.startsWith('@')) return prelude
  return prelude.includes('&') ? prelude.replaceAll('&', parent.selector) : `${parent.selector} ${prelude}`
}

// The rules that use `--touch-target`, split by whether a coarse-pointer media query encloses them.
// Walks the braces: the text before a brace is the selector or at-rule, and the declarations of a
// block are what sits in it outside its own nested blocks.
export function findTouchTargetRules(css: string): TouchTargetRules {
  const result: TouchTargetRules = { coarse: [], other: [] }
  const open: Block[] = []
  let start = 0
  for (let i = 0; i < css.length; i++) {
    const ch = css[i]
    if (ch === '{') {
      const prelude = normalizeSelector(css.slice(start, i))
      open.push({ prelude, selector: resolveSelector(prelude, open.at(-1)), own: '', start: i + 1 })
      start = i + 1
    } else if (ch === ';') {
      const block = open.at(-1)
      if (block) block.own += css.slice(start, i + 1)
      start = i + 1
    } else if (ch === '}') {
      const block = open.pop()
      if (block) block.own += css.slice(start, i)
      start = i + 1
      if (!block || block.prelude.startsWith('@') || !TOUCH_TARGET.test(block.own)) continue
      const rule = { selector: block.selector, declarations: collapseSpaces(block.own) }
      result[open.some((ancestor) => isCoarseMedia(ancestor.prelude)) ? 'coarse' : 'other'].push(rule)
    }
  }
  return result
}

// The `::after` rules inside the coarse blocks that size the area with the custom property.
function coarseAreaSelectors(rules: readonly TouchRule[]): string {
  return rules
    .filter((rule) => AFTER_SELECTOR.test(rule.selector) && SIZED_BY_TOUCH_TARGET.test(rule.declarations))
    .map((rule) => rule.selector)
    .join(',')
}

export function checkTouchTargetCss(files: readonly CssFile[]): string[] {
  const perFile = files.map(({ name, css }) => ({ name, rules: findTouchTargetRules(css) }))
  const outside = perFile.flatMap(({ name, rules }) =>
    rules.other.length === 0
      ? []
      : [
          `${name} applies the larger touch area outside a coarse-pointer media query (\`pointer: coarse\` or \`any-pointer: coarse\`) in: ` +
            `${rules.other.map((rule) => rule.selector).join(', ')}.`,
        ],
  )
  const coarse = perFile.flatMap(({ rules }) => rules.coarse)
  if (coarse.length === 0) {
    return ['No stylesheet has the touch-area rules inside a coarse-pointer media query (`pointer: coarse` or `any-pointer: coarse`; tokens.css, "Touch screens").', ...outside]
  }
  const areas = coarseAreaSelectors(coarse)
  if (areas === '') {
    return [
      'The touch-area rules have no `::after` rule with `min-width: var(--touch-target)` inside ' +
        'a coarse-pointer media query (tokens.css, "Touch screens").',
      ...outside,
    ]
  }
  const missing = EXPECTED_SELECTORS.filter((selector) => !areas.includes(selector))
  const unnamed = missing.length === 0 ? [] : [`The touch-area \`::after\` rules lack: ${missing.join(', ')}.`]
  return [...unnamed, ...outside]
}

function readBuiltCss(dir: string): CssFile[] {
  if (!existsSync(dir)) return []
  return readdirSync(dir)
    .filter((name) => name.endsWith('.css'))
    .map((name) => ({ name, css: readFileSync(join(dir, name), 'utf8') }))
}

function main(): void {
  const files = readBuiltCss(ASSETS_DIR)
  const errors = [...checkBuiltCss(files, ASSETS_DIR), ...(files.length === 0 ? [] : checkTouchTargetCss(files))]
  if (errors.length > 0) {
    for (const error of errors) console.error(error)
    process.exitCode = 1
  }
}

if (import.meta.main) main()
