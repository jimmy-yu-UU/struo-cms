import type { Page } from '@playwright/test'

// Runs inside the page, so it uses nothing from this module. Returns one line per problem; an
// empty list means everything a person needs can be reached by scrolling or tapping.
function findUnreachable(): string[] {
  const doc = document.documentElement
  const width = doc.clientWidth
  const height = window.innerHeight
  const problems: string[] = []
  const tolerance = 1

  if (doc.scrollWidth > width + tolerance) problems.push(`PAGE ${doc.scrollWidth}/${width}`)

  const isShown = (el: Element): boolean => {
    const style = getComputedStyle(el)
    const box = el.getBoundingClientRect()
    return box.width > 1 && box.height > 1 && style.visibility !== 'hidden' && style.opacity !== '0'
  }
  const scrolls = (overflow: string): boolean => /auto|scroll/.test(overflow)
  // The nearest ancestor that scrolls along the axis; a fixed ancestor ends the search because the
  // page cannot scroll it.
  const scroller = (el: Element, axis: 'x' | 'y'): Element | null => {
    for (let parent = el.parentElement; parent; parent = parent.parentElement) {
      const style = getComputedStyle(parent)
      if (scrolls(axis === 'x' ? style.overflowX : style.overflowY)) return parent
      if (style.position === 'fixed') return null
    }
    return null
  }
  const label = (el: Element): string =>
    (el.getAttribute('aria-label') || el.textContent || el.getAttribute('placeholder') || el.className || '')
      .toString()
      .trim()
      .replaceAll(/\s+/g, ' ')
      .slice(0, 28)
  const span = (box: DOMRect): string => `${Math.round(box.left)}..${Math.round(box.right)}`

  const layers = [
    ...document.querySelectorAll('[role=dialog],[role=alertdialog],[role=menu],[data-reka-popper-content-wrapper]'),
  ].filter(isShown)
  for (const layer of layers) {
    const box = layer.getBoundingClientRect()
    if (box.left < -tolerance || box.right > width + tolerance) problems.push(`DIALOG-X ${span(box)}/${width}`)
    const outsideY = box.top < -tolerance || box.bottom > height + tolerance
    if (outsideY && !scroller(layer, 'y') && !scrolls(getComputedStyle(layer).overflowY)) {
      problems.push(`DIALOG-Y ${Math.round(box.top)}..${Math.round(box.bottom)}/${height}`)
    }
  }

  // Inside an open layer only the layer matters; the page behind it is covered.
  const root: ParentNode = layers.at(-1) ?? document
  const reachable = [
    ...root.querySelectorAll(
      'button,a[href],input:not([type=hidden]),textarea,select,[role=checkbox],[role=radio],[role=tab],[contenteditable=true],h1,h2,label',
    ),
  ].filter(isShown)
  const sidebarIsBehind = !(root instanceof Element && root.matches('[role=dialog]'))
  const cut: string[] = []
  for (const el of reachable) {
    if (sidebarIsBehind && el.closest('[data-slot=sidebar]')) continue
    const box = el.getBoundingClientRect()
    if ((box.right > width + tolerance || box.left < -tolerance) && !scroller(el, 'x')) {
      cut.push(`${label(el)}(${span(box)})`)
      continue
    }
    // Clipped by an ancestor that hides its overflow and does not scroll.
    for (let parent = el.parentElement; parent; parent = parent.parentElement) {
      const overflow = getComputedStyle(parent).overflowX
      if (scrolls(overflow)) break
      if (/hidden|clip/.test(overflow)) {
        if (box.right > parent.getBoundingClientRect().right + 2) cut.push(`${label(el)}[in ${String(parent.className).slice(0, 18)}]`)
        break
      }
    }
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
export async function reach(page: Page): Promise<string[]> {
  await settled(page)
  return page.evaluate(findUnreachable)
}
