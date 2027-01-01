// Runs after `vite build` (see the "build" script in package.json). The admin has no `not-allowed`
// cursor: disabled controls show the default cursor. This reads the built stylesheets and fails
// when a rule still sets that cursor. It also checks that the larger touch areas (the rules that use
// `--touch-target`) exist and apply to a coarse pointer only.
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

const normalizeSelector = (selector: string): string => selector.replaceAll(WHITESPACE, ' ').trim()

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

const COARSE_MEDIA = /^@media\s*\(\s*pointer\s*:\s*coarse\s*\)$/
const TOUCH_TARGET = /--touch-target/

export type TouchTargetRules = { coarse: string[]; other: string[] }

// The selectors of the rules that use `--touch-target`, split by whether a `(pointer: coarse)`
// media query encloses them. Walks the braces: the text before a
// brace is the selector or at-rule, and a block with no block inside is a rule with declarations.
export function findTouchTargetRules(css: string): TouchTargetRules {
  const result: TouchTargetRules = { coarse: [], other: [] }
  const open: { prelude: string; start: number; nested: boolean }[] = []
  let start = 0
  for (let i = 0; i < css.length; i++) {
    const ch = css[i]
    if (ch === '{') {
      const parent = open.at(-1)
      if (parent) parent.nested = true
      open.push({ prelude: normalizeSelector(css.slice(start, i)), start: i + 1, nested: false })
      start = i + 1
    } else if (ch === '}') {
      const block = open.pop()
      start = i + 1
      if (!block || block.nested || !TOUCH_TARGET.test(css.slice(block.start, i))) continue
      const inCoarse = open.some((ancestor) => COARSE_MEDIA.test(ancestor.prelude))
      result[inCoarse ? 'coarse' : 'other'].push(block.prelude)
    }
  }
  return result
}

export function checkTouchTargetCss(files: readonly CssFile[]): string[] {
  const perFile = files.map(({ name, css }) => ({ name, rules: findTouchTargetRules(css) }))
  const outside = perFile.flatMap(({ name, rules }) =>
    rules.other.length === 0
      ? []
      : [`${name} applies the larger touch area outside \`@media (pointer: coarse)\` in: ${rules.other.join(', ')}.`],
  )
  const missing = perFile.every(({ rules }) => rules.coarse.length === 0)
    ? ['No stylesheet has the touch-area rules inside `@media (pointer: coarse)` (tokens.css, "Touch screens").']
    : []
  return [...missing, ...outside]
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
