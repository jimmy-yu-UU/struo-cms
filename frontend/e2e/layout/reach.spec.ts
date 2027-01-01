import { expect, test, type Page } from '@playwright/test'
import { reach, unloadedStylesheets } from './reach'

// `reach` is the yardstick of the layout suite, so it is checked on small pages whose answer is known.
test.use({ viewport: { width: 400, height: 300 } })

const problemsFor = async (page: Page, html: string) => {
  await page.setContent(`<body style="margin:0">${html}</body>`)
  return reach(page)
}

const reports = (problems: string[], kind: string, text?: string) =>
  problems.some((line) => line.startsWith(kind) && (text === undefined || line.includes(text)))

test.describe('reach reports', () => {
  test('a page wider than the window', async ({ page }) => {
    const problems = await problemsFor(page, '<div style="width:900px;height:20px">wide</div><button>Save</button>')
    expect(reports(problems, 'PAGE 900/400')).toBe(true)
  })

  test('a button clipped by a box that hides its overflow', async ({ page }) => {
    const problems = await problemsFor(
      page,
      '<div style="overflow:hidden;width:150px"><div style="width:400px"><button style="margin-left:120px">Delete</button></div></div>',
    )
    expect(reports(problems, 'CUT', 'Delete')).toBe(true)
  })

  test('a button outside the window with nothing to scroll it into view', async ({ page }) => {
    const problems = await problemsFor(page, '<button style="position:fixed;left:380px;top:10px;width:80px">Far</button>')
    expect(reports(problems, 'CUT', 'Far')).toBe(true)
  })

  test('a popover outside the window sideways and downwards', async ({ page }) => {
    const sideways = await problemsFor(page, '<div role="menu" style="position:fixed;top:10px;left:300px;width:200px;height:50px">Menu</div>')
    expect(reports(sideways, 'DIALOG-X')).toBe(true)
    const downwards = await problemsFor(page, '<div role="menu" style="position:fixed;top:250px;left:10px;width:200px;height:200px">Menu</div>')
    expect(reports(downwards, 'DIALOG-Y')).toBe(true)
  })

  test('a dialog taller than the window even though it scrolls itself', async ({ page }) => {
    const html = '<div role="dialog" style="position:fixed;top:0;left:10px;width:300px;height:600px;overflow-y:auto"><div style="height:900px"><button>Save</button></div></div>'
    expect(reports(await problemsFor(page, html), 'DIALOG-Y')).toBe(true)
  })

  test('a control below the fold of a dialog that hides its overflow', async ({ page }) => {
    const html = '<div role="dialog" style="position:fixed;top:0;left:10px;width:300px;height:100px;overflow:hidden"><div style="height:400px"><button style="margin-top:250px">Save</button></div></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Save')).toBe(true)
  })

  test('a scroller wider than the box that clips it', async ({ page }) => {
    const html = '<div style="overflow:hidden;width:300px"><div style="overflow-x:auto;width:900px"><button style="margin-left:500px">Inside</button></div></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Inside')).toBe(true)
  })

  test('a hidden box inside a narrower clipping box', async ({ page }) => {
    const html = '<div style="overflow:hidden;width:200px"><div style="overflow:hidden;width:500px"><button style="margin-left:300px">Deep</button></div></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Deep')).toBe(true)
  })

  test('a button clipped on its left edge', async ({ page }) => {
    const html = '<div style="overflow:hidden;width:200px;margin-left:100px"><div style="margin-left:-80px"><button>Left</button></div></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Left')).toBe(true)
  })

  test('menu items, options and h3 headings that are cut off', async ({ page }) => {
    const box = (inner: string) => `<div style="overflow:hidden;width:150px">${inner}</div>`
    const item = await problemsFor(page, box('<div role="menuitem" style="margin-left:120px;width:100px">Item</div>'))
    expect(reports(item, 'CUT', 'Item')).toBe(true)
    const option = await problemsFor(page, box('<div role="option" style="margin-left:120px;width:100px">Choice</div>'))
    expect(reports(option, 'CUT', 'Choice')).toBe(true)
    const title = await problemsFor(page, box('<h3 style="margin-left:120px;width:100px">Title</h3>'))
    expect(reports(title, 'CUT', 'Title')).toBe(true)
  })

  test('an expanded sidebar with a cut control', async ({ page }) => {
    const html = '<div data-slot="sidebar" data-state="expanded" style="overflow:hidden;width:100px"><button style="margin-left:150px">Nav</button></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Nav')).toBe(true)
  })

  test('a folded sidebar rail with controls below its fold', async ({ page }) => {
    const rail = (height: number) =>
      `<div data-slot="sidebar" data-state="collapsed" style="position:fixed;left:0;top:0;width:48px;height:${height}px;overflow:hidden"><button style="display:block">One</button><button style="display:block;margin-top:180px">Last</button></div>`
    expect(reports(await problemsFor(page, rail(120)), 'CUT', 'Last')).toBe(true)
  })

  test('a content box squeezed to zero width or to zero height without a closed marker', async ({ page }) => {
    const narrow = await problemsFor(page, '<div style="overflow:hidden;width:0"><button>Squeezed</button></div>')
    expect(reports(narrow, 'CUT', 'Squeezed')).toBe(true)
    const flat = await problemsFor(page, '<div style="overflow:hidden;height:0"><button>Flat</button></div>')
    expect(reports(flat, 'CUT', 'Flat')).toBe(true)
  })

  test('a full-size box marked closed whose control an outer box cuts off', async ({ page }) => {
    // Reka marks the trigger of a closed menu with data-state=closed; the box is on the page all the same.
    const html = '<div style="overflow:hidden;width:150px"><div data-state="closed" style="overflow-x:auto;width:400px"><button style="margin-left:250px">Trigger</button></div></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Trigger')).toBe(true)
  })

  test('a scroller squeezed to zero size', async ({ page }) => {
    const html = '<div style="overflow-x:auto;width:0"><button>Gone</button></div>'
    expect(reports(await problemsFor(page, html), 'CUT', 'Gone')).toBe(true)
  })

  test('a control before the start of its scroller, which no scroll position reaches', async ({ page }) => {
    const before = '<div style="overflow-x:auto;width:200px"><div style="position:relative;left:-100px"><button>Lost</button></div></div>'
    expect(reports(await problemsFor(page, before), 'CUT', 'Lost')).toBe(true)
    const above = '<div style="overflow-y:auto;height:100px"><div style="position:relative;top:-60px"><button>Up</button></div></div>'
    expect(reports(await problemsFor(page, above), 'CUT', 'Up')).toBe(true)
    const rtl = '<div dir="rtl" style="overflow-x:auto;width:200px"><div style="position:relative;left:150px"><button>Right</button></div></div>'
    expect(reports(await problemsFor(page, rtl), 'CUT', 'Right')).toBe(true)
  })
})

test.describe('reach accepts', () => {
  test('a wide table in its own scroller', async ({ page }) => {
    const cells = Array.from({ length: 8 }, (_, i) => `<td style="width:100px"><button>Row ${i}</button></td>`).join('')
    const html = `<div style="overflow-x:auto;width:380px"><table style="width:900px"><tr>${cells}</tr></table></div>`
    expect(await problemsFor(page, html)).toEqual([])
  })

  test('content below the window that scrolling reaches', async ({ page }) => {
    const html = '<div style="height:2000px">tall</div><button>Bottom</button><h2>Footer heading</h2>'
    expect(await problemsFor(page, html)).toEqual([])
  })

  test('a dialog inside the window that scrolls inside itself', async ({ page }) => {
    const html = '<div role="dialog" style="position:fixed;top:10px;left:10px;width:300px;height:200px;overflow-y:auto"><div style="height:900px"><button>Save</button><button style="margin-top:600px">Last</button></div></div>'
    expect(await problemsFor(page, html)).toEqual([])
  })

  test('a scroller inside a clipping box that is wide enough', async ({ page }) => {
    const html = '<div style="overflow:hidden;width:380px"><div style="overflow-x:auto;width:300px"><div style="width:900px"><button style="margin-left:700px">Far</button></div></div></div>'
    expect(await problemsFor(page, html)).toEqual([])
  })

  test('a folded sidebar rail that fits its window', async ({ page }) => {
    const html = '<div data-slot="sidebar" data-state="collapsed" style="position:fixed;left:0;top:0;width:48px;height:250px;overflow:hidden"><button style="display:block">One</button><button style="display:block">Two</button></div>'
    expect(await problemsFor(page, html)).toEqual([])
  })

  test('controls in a panel marked closed or hidden, and in a one pixel box', async ({ page }) => {
    const html =
      '<div data-state="closed" style="overflow:hidden;height:0"><button>Away</button></div>' +
      '<div hidden style="display:block;overflow:hidden;height:0"><button>Hidden</button></div>' +
      '<div style="overflow:hidden;position:absolute;width:1px;height:1px"><button>Skip</button></div>'
    expect(await problemsFor(page, html)).toEqual([])
  })

  test('a control scrolled past in its scroller, in both directions of text', async ({ page }) => {
    const box = (dir: string) => `<div dir="${dir}" class="s" style="overflow-x:auto;width:200px"><div style="width:900px"><button style="margin-left:400px;margin-right:400px">Item</button></div></div>`
    await page.setContent(`<body style="margin:0">${box('ltr')}${box('rtl')}</body>`)
    await page.evaluate(() => {
      const [ltr, rtl] = document.querySelectorAll('.s')
      ltr.scrollLeft = 450
      rtl.scrollLeft = -450
    })
    expect(await reach(page)).toEqual([])
  })
})

test.describe('unloadedStylesheets', () => {
  // The page and its stylesheet share an origin, as the admin's do.
  const html = '<head><link rel="stylesheet" href="/site.css"></head><body>x</body>'
  const serve = async (page: Page, css: (route: import('@playwright/test').Route) => Promise<void>) => {
    await page.route('http://styles.test/**', (route) =>
      route.request().url().endsWith('/site.css') ? css(route) : route.fulfill({ contentType: 'text/html', body: html }),
    )
    await page.goto('http://styles.test/page').catch(() => undefined)
  }

  test('lists a stylesheet whose request failed', async ({ page }) => {
    await serve(page, (route) => route.abort())
    expect(await unloadedStylesheets(page)).toEqual(['http://styles.test/site.css'])
  })

  test('lists nothing when the stylesheet loaded', async ({ page }) => {
    await serve(page, (route) => route.fulfill({ contentType: 'text/css', body: 'body { color: red }' }))
    await page.waitForLoadState('load')
    expect(await unloadedStylesheets(page)).toEqual([])
  })
})
