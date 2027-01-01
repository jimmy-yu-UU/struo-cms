import type { Locator, Page } from '@playwright/test'
import { expect, SIZES, sizeName, test, type Size } from './layoutTest'
import { sizeOf } from './helpers'
import { en, HAS_TRADITIONAL_CHINESE, OFFERS_LANGUAGE_CHOICE, UI_LOCALES } from './labels'

const NEEDS_CHINESE = 'this build does not offer Traditional Chinese'
// One interface language means the build has no language control to measure.
test.skip(!OFFERS_LANGUAGE_CHOICE, 'this build offers one interface language, so it has no language control')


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
        const select = page.getByRole('combobox', { name: en.lang.label })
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
      // The Chinese labels below exist only in a build that offers Traditional Chinese.
      test.skip(!HAS_TRADITIONAL_CHINESE, NEEDS_CHINESE)
      await page.goto('/')
      await page.getByRole('button', { name: /account menu/i }).click()
      const group = page.getByRole('group', { name: en.lang.label })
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
      const items = page.getByRole('group', { name: en.lang.label }).getByRole('menuitemradio')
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
    const select = await page.getByRole('combobox', { name: en.lang.label }).isVisible()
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
    expect(await available(page)).toEqual({ select: false, radios: UI_LOCALES.length })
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

// The login page has no account menu: its select is shown at every width, below the card.
const box = async (locator: Locator) => (await locator.boundingBox())!

async function expectBelowCardInsideWindow(page: Page, size: Size): Promise<void> {
  const select = page.getByRole('combobox', { name: en.lang.label })
  await expect(select).toBeVisible()
  await select.scrollIntoViewIfNeeded()
  const card = await box(page.locator('.login-card'))
  const control = await box(select)
  expect(control.y, 'below the card').toBeGreaterThanOrEqual(card.y + card.height)
  expect(control.x).toBeGreaterThanOrEqual(0)
  expect(control.x + control.width).toBeLessThanOrEqual(size.width)
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)
  expect(overflow, 'the page does not scroll sideways').toBeLessThanOrEqual(0)
  // The centre of the control answers to the control itself, not to something laid over it.
  const covered = await select.evaluate((el) => {
    const r = el.getBoundingClientRect()
    const hit = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)
    return !hit || !el.contains(hit)
  })
  expect(covered, 'nothing covers the control').toBe(false)
}

const signInAs = async (page: Page, button: string) => {
  await page.getByLabel(/^(email|電子郵件)/i).fill('someone@example.com')
  await page.locator('#lg-pw').fill('a-password')
  await page.getByRole('button', { name: button, exact: true }).click()
}

const choose = async (page: Page, name: string) => {
  await page.getByRole('combobox', { name: /Interface language|介面語言/ }).click()
  await page.getByRole('option', { name }).click()
}

test.describe('the interface language on the login page', () => {
  for (const size of SIZES) {
    test.describe(sizeName(size), () => {
      test.use({ size, mockOptions: { authenticated: false, loginFails: true } })

      test('the control is reachable and clear of the card, also with a message shown', async ({ page }) => {
        await page.goto('/login')
        await expect(page.getByRole('button', { name: /Company Single Sign-On Provider/ })).toBeVisible()
        await expectBelowCardInsideWindow(page, size)
        await signInAs(page, en.login.submit)
        await expect(page.getByRole('alert')).toHaveText(en.login.invalidCredentials)
        await expectBelowCardInsideWindow(page, size)
        await page.getByRole('combobox', { name: en.lang.label }).click()
        await expect(page.getByRole('option').first()).toBeVisible()
        const list = await box(page.getByRole('listbox'))
        expect(list.x).toBeGreaterThanOrEqual(-1)
        expect(list.x + list.width).toBeLessThanOrEqual(size.width + 1)
      })

      test('a message changes language with the page and does not take the focus again', async ({ page }) => {
        // The Chinese labels below exist only in a build that offers Traditional Chinese.
        test.skip(!HAS_TRADITIONAL_CHINESE, NEEDS_CHINESE)
        await page.goto('/login')
        await signInAs(page, en.login.submit)
        const alert = page.getByRole('alert')
        await expect(alert).toBeFocused()
        await choose(page, '繁體中文')
        await expect(alert).toHaveText('電子郵件或密碼不正確。')
        await expect(alert).not.toBeFocused()
        await expect(page.getByLabel(/^電子郵件/)).toHaveValue('someone@example.com')
        await expect(page.locator('#lg-pw')).toHaveValue('a-password')
      })
    })
  }

  test.describe('1280x800', () => {
    test.use({ size: sizeOf(1280), mockOptions: { authenticated: false } })

    test('the card stays in the middle of the window', async ({ page }) => {
      await page.goto('/login')
      await expect(page.getByRole('combobox', { name: en.lang.label })).toBeVisible()
      const card = await box(page.locator('.login-card'))
      expect(Math.abs(card.y + card.height / 2 - 400)).toBeLessThanOrEqual(1)
    })
  })

  test.describe('375x667', () => {
    test.use({ size: sizeOf(375), mockOptions: { authenticated: false } })

    test('Traditional Chinese applies at once, survives a reload and is the language after signing in', async ({ page }) => {
      // The Chinese labels below exist only in a build that offers Traditional Chinese.
      test.skip(!HAS_TRADITIONAL_CHINESE, NEEDS_CHINESE)
      await page.goto('/login')
      await choose(page, '繁體中文')
      await expect(page.locator('html')).toHaveAttribute('lang', 'zh-TW')
      await expect(page.getByRole('button', { name: '登入', exact: true })).toBeVisible()
      await page.reload()
      await expect(page.locator('html')).toHaveAttribute('lang', 'zh-TW')
      await expect(page.getByRole('button', { name: '登入', exact: true })).toBeVisible()
      await signInAs(page, '登入')
      await expect(page.getByRole('heading', { name: '儀表板' }).first()).toBeVisible()
      await expect(page.locator('html')).toHaveAttribute('lang', 'zh-TW')
    })

    test('a sign-in that fails behind the open list gives its message the focus when the list closes', async ({ page }) => {
      let release!: () => void
      const gate = new Promise<void>((resolve) => { release = resolve })
      await page.route((url) => url.pathname === '/api/auth/login', async (route) => {
        await gate
        await route.fulfill({ status: 401, json: { success: false, error: { code: 'UNAUTHORIZED', message: 'x' } } })
      })
      await page.goto('/login')
      await signInAs(page, en.login.submit)
      await page.getByRole('combobox', { name: en.lang.label }).click()
      await expect(page.getByRole('listbox')).toBeVisible()
      release()
      // While the list is open the page behind it is hidden from the accessibility tree, so the message is found by its role attribute.
      const message = page.locator('[role=alert]')
      await expect(message).toHaveText(en.login.invalidCredentials)
      await expect(message, 'the list still holds the focus').not.toBeFocused()
      await page.keyboard.press('Escape')
      await expect(page.getByRole('listbox')).toBeHidden()
      await expect(message).toBeFocused()
    })

    test('the control takes the focus after the form, and the email field keeps the autofocus', async ({ page }) => {
      await page.goto('/login')
      await expect(page.getByLabel(/^email/i)).toBeFocused()
      await page.getByRole('button', { name: /Company Single Sign-On Provider/ }).focus()
      await page.keyboard.press('Tab')
      await expect(page.getByRole('combobox', { name: en.lang.label })).toBeFocused()
    })
  })
})
