import type { Page } from '@playwright/test'

// Smallest area a fingertip can count on, and the smaller of the two that a dialog's close button has.
export const MIN_TARGET = 24
export const MIN_CLOSE_TARGET = 40

// The layers that lie over the page: dialogs, menus, popovers, and the editor's slash menu (a listbox that is
// not part of a popover). Only the top one is measured while it is open: what it covers is not reachable.
const LAYERS = '[role=dialog],[role=alertdialog],[role=menu],[data-reka-popper-content-wrapper],[role=listbox]:not([data-reka-popper-content-wrapper] *)'
const CONTROLS = [
  'button', '[role=button]', '[role=checkbox]', '[role=radio]', '[role=switch]', '[role=menuitemcheckbox]',
  'input[type=checkbox]', 'input[type=radio]', '[data-resize-handle]',
].join(',')

// Runs inside the page, so it uses nothing from this module. For every control a person could tap,
// follows `elementFromPoint` outward from its centre along both axes and measures how far the
// control answers. A label that activates the control counts as part of it. Returns one entry per
// control that answers less than it should, or whose own centre answers to something else.
function findSmallTargets({ minTarget, minClose, layerSelector, controlSelector }: { minTarget: number; minClose: number; layerSelector: string; controlSelector: string }): string[] {
  const SEARCH = 60
  const layers = [
    ...document.querySelectorAll(layerSelector),
  ].filter((el) => {
    const box = el.getBoundingClientRect()
    return box.width > 1 && box.height > 1 && getComputedStyle(el).visibility !== 'hidden'
  })
  const root: ParentNode = layers.at(-1) ?? document
  const selector = controlSelector

  const describe = (el: Element): string => {
    const name = (el.getAttribute('aria-label') || el.textContent || el.getAttribute('title') || '').trim().replaceAll(/\s+/g, ' ').slice(0, 24)
    const kind = el.getAttribute('data-slot') || el.getAttribute('role') || el.getAttribute('data-resize-handle') || el.localName
    return `${el.localName}[${kind}]"${name}"`
  }
  const notTappable = (el: Element): boolean =>
    !!el.closest('[hidden],[inert],[aria-hidden=true]') ||
    getComputedStyle(el).visibility === 'hidden' ||
    el.getClientRects().length === 0 ||
    // A disabled control takes no touch at all.
    el.matches(':disabled,[aria-disabled=true],[data-disabled]') ||
    // The cells of the table size grid are one target: a finger drags across them.
    el.matches('[role=gridcell]')
  // The hit counts for `el` when it is the control, something inside it or a label that activates it.
  const answers = (el: Element, hit: Element | null): boolean => {
    if (!hit) return false
    if (el.contains(hit)) return true
    const label = hit.closest('label')
    return !!label && (label.control === el || label.contains(el))
  }
  const isClose = (el: Element): boolean =>
    getComputedStyle(el).position === 'absolute' && !!el.parentElement?.matches('[role=dialog],[role=alertdialog]') && !!el.querySelector('.sr-only')

  const run = (el: Element, x: number, y: number, dx: number, dy: number): number => {
    let n = 0
    while (n < SEARCH && answers(el, document.elementFromPoint(x + dx * (n + 1), y + dy * (n + 1)))) n++
    return n
  }

  const problems: string[] = []
  for (const el of root.querySelectorAll(selector)) {
    if (notTappable(el)) continue
    el.scrollIntoView({ block: 'center', inline: 'center' })
    const box = el.getBoundingClientRect()
    const x = box.left + box.width / 2
    const y = box.top + box.height / 2
    const name = describe(el)
    const size = `${Math.round(box.width)}x${Math.round(box.height)}`
    if (box.width <= 1 || box.height <= 1) {
      problems.push(`${name} has no size (${size})`)
      continue
    }
    const hit = document.elementFromPoint(x, y)
    if (!answers(el, hit)) {
      problems.push(`${name} ${size} centre answers to ${hit ? describe(hit) : 'nothing'}`)
      continue
    }
    // The extent is measured from the centre; a hit area is judged by the run through the centre on
    // each axis, in whole pixels (the centre pixel counts once).
    const width = run(el, x, y, -1, 0) + run(el, x, y, 1, 0) + 1
    const height = run(el, x, y, 0, -1) + run(el, x, y, 0, 1) + 1
    // Nothing beside the control may take a point inside its own box.
    const stolen = [0.25, 0.75].flatMap((fx) => [0.25, 0.75].map((fy) => [box.left + box.width * fx, box.top + box.height * fy] as const))
      .filter(([px, py]) => !answers(el, document.elementFromPoint(px, py)))
    if (stolen.length > 0) problems.push(`${name} ${size} loses ${stolen.length} of 4 inner points to a neighbour`)
    const need = isClose(el) ? minClose : minTarget
    // The run counts whole pixels from a centre that can sit between two, so it may be one short.
    if (width < need - 1 || height < need - 1) problems.push(`${name} ${size} answers ${width}x${height}, needs ${need}`)
  }
  return problems
}

export function smallTargets(page: Page): Promise<string[]> {
  return page.evaluate(findSmallTargets, { minTarget: MIN_TARGET, minClose: MIN_CLOSE_TARGET, layerSelector: LAYERS, controlSelector: CONTROLS }).then((list) => [...new Set(list)])
}

// Runs inside the page. Resolves once the fonts are loaded, no finite animation runs and the boxes of the
// layers and controls, and the scroll position, are the same on three frames in a row: the page is in its end
// state, not between two. Gives up with the state it last saw, so a page that never settles is a failure.
function untilLayoutHolds({ layers, controls, frames, limit }: { layers: string; controls: string; frames: number; limit: number }): Promise<string> {
  const snapshot = (): string => {
    const boxes = [...document.querySelectorAll(`${layers},${controls}`)].map((el) => {
      const b = el.getBoundingClientRect()
      return `${el.localName}:${Math.round(b.left * 10)},${Math.round(b.top * 10)},${Math.round(b.width * 10)},${Math.round(b.height * 10)}`
    })
    const running = document.getAnimations().filter((a) => a.effect?.getComputedTiming().iterations !== Infinity && a.playState === 'running').length
    return `${scrollX},${scrollY};animations ${running};${boxes.join('|')}`
  }
  return new Promise((resolve) => {
    let previous = ''
    let same = 0
    let count = 0
    const tick = (): void => {
      const now = snapshot()
      same = now === previous && now.includes('animations 0;') ? same + 1 : 0
      previous = now
      if (same >= frames) return resolve('')
      if (++count > limit) return resolve(`the page did not settle: ${now.slice(0, 300)}`)
      requestAnimationFrame(tick)
    }
    document.fonts.ready.then(() => requestAnimationFrame(tick))
  })
}

// Waits for the end state before the page is measured; fails, naming the state, when there is none.
export async function untilSettled(page: Page): Promise<void> {
  const problem = await page.evaluate(untilLayoutHolds, { layers: LAYERS, controls: CONTROLS, frames: 3, limit: 600 })
  if (problem) throw new Error(problem)
}

// Which coarse-pointer queries the engine answers for this page: the primary pointer (the image
// handles) and any pointer (everything else).
export function coarseQueries(page: Page): Promise<{ primary: boolean; any: boolean }> {
  return page.evaluate(() => ({
    primary: matchMedia('(pointer: coarse)').matches,
    any: matchMedia('(any-pointer: coarse)').matches,
  }))
}

// Runs inside the page. For the close button of the open dialog or sheet, finds the area that answers
// to it and lists what of the title and the first field that area covers beyond the button's own box.
function closeAreaConflicts(): string[] {
  const layers = [...document.querySelectorAll('[role=dialog],[role=alertdialog]')]
  const layer = layers.at(-1)
  const close = layer && [...layer.children].find((el) => el.matches('button') && el.getClientRects().length > 0 && el.querySelector(':scope > .sr-only'))
  if (!layer || !close) return ['no close button']
  const box = close.getBoundingClientRect()
  const cx = box.left + box.width / 2
  const cy = box.top + box.height / 2
  const reach = 40
  const hits = (x: number, y: number): boolean => close.contains(document.elementFromPoint(x, y))
  let left = cx, right = cx, top = cy, bottom = cy
  for (let dx = -reach; dx <= reach; dx++) {
    for (let dy = -reach; dy <= reach; dy++) {
      if (!hits(cx + dx, cy + dy)) continue
      left = Math.min(left, cx + dx); right = Math.max(right, cx + dx)
      top = Math.min(top, cy + dy); bottom = Math.max(bottom, cy + dy)
    }
  }
  const area = new DOMRect(left, top, right - left + 1, bottom - top + 1)
  const meets = (r: DOMRect): boolean => r.width > 0 && r.height > 0 && r.left < area.right && r.right > area.left && r.top < area.bottom && r.bottom > area.top
  const beyondButton = (r: DOMRect): boolean => meets(r) && !(r.left >= box.left && r.right <= box.right && r.top >= box.top && r.bottom <= box.bottom)
  const problems: string[] = []
  const title = layer.querySelector('[data-slot$=title],h1,h2,h3')
  if (title) {
    const range = document.createRange()
    range.selectNodeContents(title)
    if ([...range.getClientRects()].some(beyondButton)) problems.push('covers the title text')
  }
  const field = layer.querySelector('input:not([type=hidden]),textarea,select,[contenteditable=true]')
  if (field && beyondButton(field.getBoundingClientRect())) problems.push('covers the first field')
  // One pixel of slack, as in the run above.
  if (area.width < 39 || area.height < 39) problems.push(`area ${area.width}x${area.height}, needs 40`)
  return problems
}

export function closeConflicts(page: Page): Promise<string[]> {
  return page.evaluate(closeAreaConflicts)
}
