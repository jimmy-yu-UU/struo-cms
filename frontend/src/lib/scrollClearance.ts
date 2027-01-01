// How far the page keeps a caret or a revealed element from the top and bottom of the window: the page's
// own scroll padding (tokens.css: below the top bar, above the Save bar while it is pinned). Read when asked,
// so the bottom is 0 while there is no bar. Shaped for ProseMirror's `scrollThreshold` and `scrollMargin`.
function scrollPadding(side: 'Top' | 'Bottom'): number {
  const value = getComputedStyle(document.documentElement)[`scrollPadding${side}`]
  return Number.parseFloat(value) || 0
}

// The height in the window that must stay free of clearance, so a short window (a phone with the keyboard
// open) does not ask for more clearance than it has room for.
const MIN_FREE_HEIGHT = 48

function bottomClearance(): number {
  const bottom = scrollPadding('Bottom')
  const height = globalThis.visualViewport?.height
  if (height === undefined) return bottom
  return Math.max(0, Math.min(bottom, height - scrollPadding('Top') - MIN_FREE_HEIGHT))
}

export const scrollClearance = {
  get top(): number { return scrollPadding('Top') },
  get bottom(): number { return bottomClearance() },
  left: 0,
  right: 0,
}
