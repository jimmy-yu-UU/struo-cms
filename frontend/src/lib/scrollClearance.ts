// How far the page keeps a caret or a revealed element from the top and bottom of the window: the page's
// own scroll padding (tokens.css: below the top bar, above the Save bar while it is pinned). Read when asked,
// so the bottom is 0 while there is no bar. Shaped for ProseMirror's `scrollThreshold` and `scrollMargin`.
function scrollPadding(side: 'Top' | 'Bottom'): number {
  const value = getComputedStyle(document.documentElement)[`scrollPadding${side}`]
  return Number.parseFloat(value) || 0
}

export const scrollClearance = {
  get top(): number { return scrollPadding('Top') },
  get bottom(): number { return scrollPadding('Bottom') },
  left: 0,
  right: 0,
}
