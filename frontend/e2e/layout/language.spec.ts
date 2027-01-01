import { expect, SIZES, sizeName, test, type Size } from './layoutTest'

const sizeOf = (width: number): Size => SIZES.find((s) => s.width === width) ?? SIZES[0]

// The top bar's select is shown above 520px, the account menu's radio group at 520px and below; the
// two are never both available.
const selectIsShown = (width: number): boolean => width > 520

test.describe('the interface language', () => {
  for (const size of SIZES) {
    test.describe(sizeName(size), () => {
      test.use({ size })

      test('is changed from exactly one of the two controls', async ({ page }) => {
        await page.goto('/')
        const account = page.getByRole('button', { name: /account menu/i })
        await expect(account).toBeVisible()
        const select = page.getByRole('combobox', { name: 'Interface language' })
        await expect(select).toBeVisible({ visible: selectIsShown(size.width) })
        await account.click()
        const radios = page.getByRole('menuitemradio')
        await expect(page.getByRole('menu')).toBeVisible()
        await expect(radios.first()).toBeVisible({ visible: !selectIsShown(size.width) })
      })
    })
  }

  test.describe('375x667', () => {
    test.use({ size: sizeOf(375) })

    test('switches to Traditional Chinese from the account menu and the menu closes', async ({ page }) => {
      await page.goto('/')
      await page.getByRole('button', { name: /account menu/i }).click()
      const group = page.getByRole('group', { name: 'Interface language' })
      await expect(group.getByRole('menuitemradio', { name: 'English' })).toHaveAttribute('aria-checked', 'true')
      await group.getByRole('menuitemradio', { name: '繁體中文' }).click()
      await expect(page.getByRole('menu')).toBeHidden()
      await expect(page.locator('html')).toHaveAttribute('lang', 'zh-TW')
      await expect(page.getByRole('heading', { name: '儀表板' }).first()).toBeVisible()
      await page.getByRole('button', { name: /帳戶選單/ }).click()
      await expect(
        page.getByRole('group', { name: '介面語言' }).getByRole('menuitemradio', { name: '繁體中文' }),
      ).toHaveAttribute('aria-checked', 'true')
    })
  })

  test.describe('320x640', () => {
    test.use({ size: sizeOf(320) })

    // A fork with more languages and longer names: the menu stays inside the window and scrolls.
    test('a long list of long names stays inside the window', async ({ page }) => {
      await page.goto('/')
      await page.getByRole('button', { name: /account menu/i }).click()
      const items = page.getByRole('group', { name: 'Interface language' }).getByRole('menuitemradio')
      await expect(items.first()).toBeVisible()
      await items.first().evaluate((el) => {
        for (let i = 0; i < 6; i++) {
          const copy = el.cloneNode(true) as HTMLElement
          copy.lastChild!.textContent = `Language name number ${i} that is much longer than the menu`
          el.parentElement!.append(copy)
        }
      })
      // The popper follows the menu's growth on its next frame.
      await expect.poll(async () => {
        const b = await page.getByRole('menu').boundingBox()
        return b!.x + b!.width
      }).toBeLessThanOrEqual(321)
      const box = await page.getByRole('menu').boundingBox()
      expect(box!.x).toBeGreaterThanOrEqual(-1)
      expect(box!.x + box!.width).toBeLessThanOrEqual(321)
      expect(box!.y).toBeGreaterThanOrEqual(-1)
      expect(box!.y + box!.height).toBeLessThanOrEqual(641)
      const overflow = await page.getByRole('menu').evaluate((el) => el.scrollWidth - el.clientWidth)
      expect(overflow, 'no sideways scroll inside the menu').toBeLessThanOrEqual(1)
    })
  })
})

test.describe('1024x768', () => {
  test.use({ size: sizeOf(1024) })

  test('arrow keys in the account menu skip the language group that is not displayed', async ({ page }) => {
    await page.goto('/')
    await page.getByRole('button', { name: /account menu/i }).focus()
    await page.keyboard.press('Enter')
    await expect(page.getByRole('menu')).toBeVisible()
    for (let i = 0; i < 6; i++) {
      await page.keyboard.press('ArrowDown')
      const role = await page.evaluate(() => document.activeElement?.getAttribute('role'))
      expect(role).not.toBe('menuitemradio')
    }
  })
})

test.describe('the boundary at 520 and 521px', () => {
  test.use({ size: { width: 521, height: 800, touch: false } })

  const available = async (page: import('@playwright/test').Page) => {
    const select = await page.getByRole('combobox', { name: 'Interface language' }).isVisible()
    await page.getByRole('button', { name: /account menu/i }).click()
    await expect(page.getByRole('menu')).toBeVisible()
    const radios = await page.getByRole('menuitemradio').count()
    await page.keyboard.press('Escape')
    await expect(page.getByRole('menu')).toBeHidden()
    return { select, radios }
  }

  test('exactly one control at 521 and at 520, also after a resize', async ({ page }) => {
    await page.goto('/')
    await expect(page.getByRole('button', { name: /account menu/i })).toBeVisible()
    expect(await available(page)).toEqual({ select: true, radios: 0 })
    await page.setViewportSize({ width: 520, height: 800 })
    expect(await available(page)).toEqual({ select: false, radios: 2 })
    await page.setViewportSize({ width: 521, height: 800 })
    expect(await available(page)).toEqual({ select: true, radios: 0 })
  })

  test('Home moves to the first item of the account menu', async ({ page }) => {
    await page.goto('/')
    await page.getByRole('button', { name: /account menu/i }).focus()
    await page.keyboard.press('Enter')
    await expect(page.getByRole('menu')).toBeVisible()
    await page.keyboard.press('End')
    await page.keyboard.press('Home')
    await expect(page.getByRole('menuitem', { name: /change password/i })).toBeFocused()
  })
})
