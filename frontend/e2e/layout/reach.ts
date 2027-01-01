import type { Page } from '@playwright/test'

// Runs inside the page, so it uses nothing from this module. Returns one line per problem; an
// empty list means everything a person needs can be reached by scrolling or tapping.
function findUnreachable(): string[] {
  const doc = document.documentElement
  const width = doc.clientWidth
  const height = window.innerHeight
  const problems: string[] = []
  const tolerance = 1
  const clipTolerance = 2

  if (doc.scrollWidth > width + tolerance) problems.push(`PAGE ${doc.scrollWidth}/${width}`)

  type Axis = 'x' | 'y'
  const isShown = (el: Element): boolean => {
    const style = getComputedStyle(el)
    const box = el.getBoundingClientRect()
    return box.width > 1 && box.height > 1 && style.visibility !== 'hidden' && style.opacity !== '0'
  }
  const scrolls = (overflow: string): boolean => /auto|scroll/.test(overflow)
  const overflowOf = (style: CSSStyleDeclaration, axis: Axis): string => (axis === 'x' ? style.overflowX : style.overflowY)
  const edges = (box: DOMRect, axis: Axis): [number, number] => (axis === 'x' ? [box.left, box.right] : [box.top, box.bottom])
  const sticksOut = (inner: DOMRect, outer: DOMRect, axis: Axis, slack: number): boolean => {
    const [start, end] = edges(inner, axis)
    const [outerStart, outerEnd] = edges(outer, axis)
    return start < outerStart - slack || end > outerEnd + slack
  }
  const isPage = (el: Element): boolean => el === doc || el === document.body
  // The nearest ancestor that scrolls along the axis; a fixed ancestor ends the search because the
  // page cannot scroll it.
  const scroller = (el: Element, axis: Axis): Element | null => {
    for (let parent = el.parentElement; parent && !isPage(parent); parent = parent.parentElement) {
      const style = getComputedStyle(parent)
      if (scrolls(overflowOf(style, axis))) return parent
      if (style.position === 'fixed') return null
    }
    return null
  }
  const fieldName = (el: Element): string => (el.matches('input,textarea,select') ? `${el.localName}#${el.id || el.getAttribute('name') || ''}` : '')
  const label = (el: Element): string =>
    (el.getAttribute('aria-label') || el.textContent || el.getAttribute('placeholder') || fieldName(el) || el.className || '')
      .toString()
      .trim()
      .replaceAll(/\s+/g, ' ')
      .slice(0, 28)
  const span = (box: DOMRect): string => `${Math.round(box.left)}..${Math.round(box.right)}`

  // A box with nothing on the page: one pixel on both axes, marked hidden or inert, or marked closed
  // and flat on at least one axis (a collapsed panel). A box that is merely marked closed but has its
  // size is on the page: Reka puts that marker on visible triggers whose menu is closed. A content
  // box squeezed to nothing on one axis only, without a marker, is a layout fault and is not exempt.
  const foldedAway = (box: Element, boxRect: DOMRect): boolean =>
    (boxRect.width <= 1 && boxRect.height <= 1) ||
    box.matches('[hidden],[inert]') ||
    (box.matches('[data-state=closed]') && (boxRect.width <= 1 || boxRect.height <= 1))

  // Where the element would sit with its scroller at the start position. A scroller reaches
  // everything from there to its far end, so only a position before the start edge, which no scroll
  // offset brings into view, is lost. Right-to-left text starts at the right edge.
  const beforeStart = (box: DOMRect, scroller: Element, scrollerBox: DOMRect, axis: Axis): boolean => {
    const rtl = axis === 'x' && getComputedStyle(scroller).direction === 'rtl'
    const offset = axis === 'x' ? scroller.scrollLeft : scroller.scrollTop
    const [start, end] = edges(box, axis)
    const [scrollerStart, scrollerEnd] = edges(scrollerBox, axis)
    return rtl ? end + offset > scrollerEnd + clipTolerance : start + offset < scrollerStart - clipTolerance
  }

  // Follows the part of the element a person can get to along one axis. A scroller lets them reach
  // everything inside it, so from there on its own box is what the outer ancestors must show; a box
  // that hides its overflow must contain what is inside it. Returns where it is cut, or null.
  const clippedAlong = (el: Element, axis: Axis): string | null => {
    let box = el.getBoundingClientRect()
    let fixed = getComputedStyle(el).position === 'fixed'
    for (let parent = el.parentElement; parent && !isPage(parent); parent = parent.parentElement) {
      const style = getComputedStyle(parent)
      const overflow = overflowOf(style, axis)
      const parentBox = parent.getBoundingClientRect()
      const isClip = /hidden|clip/.test(overflow)
      if ((isClip || scrolls(overflow)) && foldedAway(parent, parentBox)) return null
      const name = `in ${String(parent.className).slice(0, 18)}`
      if (isClip && sticksOut(box, parentBox, axis, clipTolerance)) return name
      if (scrolls(overflow)) {
        const [start, end] = edges(parentBox, axis)
        if (end - start <= 1) return `squeezed ${name}`
        if (beforeStart(box, parent, parentBox, axis)) return `before the start of ${name}`
        if (sticksOut(box, parentBox, axis, clipTolerance)) box = parentBox
      }
      if (style.position === 'fixed') {
        fixed = true
        break
      }
    }
    if (axis === 'x' || fixed) {
      const viewport = new DOMRect(0, 0, width, height)
      if (sticksOut(box, viewport, axis, tolerance)) return 'outside the window'
    }
    return null
  }

  const layers = [
    ...document.querySelectorAll('[role=dialog],[role=alertdialog],[role=menu],[data-reka-popper-content-wrapper]'),
  ].filter(isShown)
  for (const layer of layers) {
    const box = layer.getBoundingClientRect()
    if (box.left < -tolerance || box.right > width + tolerance) problems.push(`DIALOG-X ${span(box)}/${width}`)
    // Only a scrolling ancestor brings a dialog into view; a dialog that scrolls inside itself is
    // still too tall for the window if its own box is.
    const outsideY = box.top < -tolerance || box.bottom > height + tolerance
    if (outsideY && !scroller(layer, 'y')) {
      problems.push(`DIALOG-Y ${Math.round(box.top)}..${Math.round(box.bottom)}/${height}`)
    }
  }

  // Inside an open layer only the layer matters; the page behind it is covered.
  const root: ParentNode = layers.at(-1) ?? document
  const reachable = [
    ...root.querySelectorAll(
      'button,a[href],input:not([type=hidden]),textarea,select,[role=checkbox],[role=radio],[role=tab],[role=menuitem],[role=option],[contenteditable=true],h1,h2,h3,label',
    ),
  ].filter(isShown)
  const cut: string[] = []
  for (const el of reachable) {
    const box = el.getBoundingClientRect()
    const where = clippedAlong(el, 'x') ?? clippedAlong(el, 'y')
    if (where) cut.push(`${label(el)}(${span(box)})[${where}]`)
  }
  if (cut.length > 0) problems.push(`CUT(${cut.length}) ${[...new Set(cut)].slice(0, 6).join(' | ')}`)
  return problems
}

// Waits until no animation is running, so a dialog that is still sliding in is measured in place.
export async function settled(page: Page): Promise<void> {
  await page.evaluate(async () => {
    // A looping animation (a spinner, a skeleton) never finishes and is not waited for.
    const finite = document.getAnimations().filter((a) => a.effect?.getComputedTiming().iterations !== Infinity)
    await Promise.all(finite.map((a) => a.finished.catch(() => undefined)))
  })
}

// One line per thing the current page does not let a person reach; empty when all is reachable.
// The stylesheets that did not load. `link.sheet` is set even when the request failed, so the rules
// are read: a sheet that failed has none, or cannot be read. A page measured without its styles
// gives findings that mean nothing.
export function unloadedStylesheets(page: Page): Promise<string[]> {
  return page.evaluate(() =>
    [...document.querySelectorAll<HTMLLinkElement>('link[rel=stylesheet]')]
      .filter((link) => {
        try {
          return !link.sheet || link.sheet.cssRules.length === 0
        } catch {
          return true
        }
      })
      .map((link) => link.href),
  )
}

export async function reach(page: Page): Promise<string[]> {
  await settled(page)
  return page.evaluate(findUnreachable)
}
