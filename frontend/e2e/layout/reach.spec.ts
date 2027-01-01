import { expect, test, type Page } from '@playwright/test'
import { reach } from './reach'

// `reach` is the yardstick of the layout suite, so it is checked on small pages whose answer is known.
test.use({ viewport: { width: 400, height: 300 } })

const problemsFor = async (page: Page, html: string) => {
  await page.setContent(`<body style="margin:0">${html}</body>`)
  return reach(page)
}

test.describe('reach reports', () => {
  test('a page wider than the window', async ({ page }) => {
    const problems = await problemsFor(page, '<div style="width:900px;height:20px">wide</div><button>Save</button>')
    expect(problems.some((line) => line.startsWith('PAGE 900/400'))).toBe(true)
  })

  test('a button clipped by a box that hides its overflow', async ({ page }) => {
    const problems = await problemsFor(
      page,
      '<div style="overflow:hidden;width:150px"><div style="width:400px"><button style="margin-left:120px">Delete</button></div></div>',
    )
    expect(problems.some((line) => line.startsWith('CUT') && line.includes('Delete'))).toBe(true)
  })

  test('a button outside the window with nothing to scroll it into view', async ({ page }) => {
    const problems = await problemsFor(page, '<button style="position:fixed;left:380px;top:10px;width:80px">Far</button>')
    expect(problems.some((line) => line.startsWith('CUT') && line.includes('Far'))).toBe(true)
  })

  test('a popover outside the window sideways and downwards', async ({ page }) => {
    const sideways = await problemsFor(page, '<div role="menu" style="position:fixed;top:10px;left:300px;width:200px;height:50px">Menu</div>')
    expect(sideways.some((line) => line.startsWith('DIALOG-X'))).toBe(true)
    const downwards = await problemsFor(page, '<div role="menu" style="position:fixed;top:250px;left:10px;width:200px;height:200px">Menu</div>')
    expect(downwards.some((line) => line.startsWith('DIALOG-Y'))).toBe(true)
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

  test('a tall dialog that scrolls inside itself', async ({ page }) => {
    const html = '<div role="dialog" style="position:fixed;top:0;left:10px;width:300px;height:600px;overflow-y:auto"><div style="height:900px"><button>Save</button></div></div>'
    expect(await problemsFor(page, html)).toEqual([])
  })
})
