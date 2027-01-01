import type { Locator, Page } from '@playwright/test'
import { ITEM_ID, PRODUCTS, ROLE_ID, USER_ID } from './mockData'

// One thing a person can open: a page, or a dialog, menu or state on it. `opened` names what must
// be visible once the scenario ran; a scenario that opened nothing fails before it is measured.
export type Scenario = {
  name: string
  url: string
  open?: (page: Page) => Promise<void>
  opened: (page: Page) => Locator
  // Only exists when the navigation is a drawer: widths up to 767.
  phoneOnly?: boolean
}

export type ScenarioGroup = { name: string; authenticated: boolean; scenarios: Scenario[] }

const LIST = `/collections/${PRODUCTS}`
const EDIT = `${LIST}/${ITEM_ID}`
// A control that is cut off or covered cannot be clicked; the click is then sent to it directly, so the
// scenario still opens what it names and the reach check reports the control itself.
async function press(target: Locator): Promise<void> {
  try {
    await target.click({ timeout: CLICK_TIMEOUT_MS })
  } catch {
    await target.dispatchEvent('click')
  }
}
const CLICK_TIMEOUT_MS = 2500
const click = (page: Page, name: RegExp) => press(page.getByRole('button', { name }).first())
const heading = (name: RegExp | string) => (page: Page) => page.getByRole('heading', { name }).first()
const dialog = (name: RegExp | string) => (page: Page) => page.getByRole('dialog', { name })
const menu = (page: Page) => page.getByRole('menu')
const command = (page: Page, cmd: string) => press(page.locator(`[data-cmd=${cmd}]`).first())
const firstTile = (page: Page) => page.locator('.media-tile').first()

async function openAccountMenu(page: Page): Promise<void> {
  await click(page, /account menu/i)
}

async function openHistory(page: Page): Promise<void> {
  await click(page, /^history$/i)
  await page.locator('.rev-item').first().waitFor()
}

async function selectFirstTile(page: Page): Promise<void> {
  await firstTile(page).click({ modifiers: ['ControlOrMeta'] })
}

const auth: Scenario[] = [
  {
    name: 'login',
    url: '/login',
    opened: (page) => page.getByRole('button', { name: /Company Single Sign-On Provider/ }),
  },
]

const shell: Scenario[] = [
  { name: 'dashboard', url: '/', opened: heading('Dashboard') },
  { name: 'userMenu', url: '/', open: openAccountMenu, opened: menu },
  {
    name: 'changePassword',
    url: '/',
    open: async (page) => {
      await openAccountMenu(page)
      await page.getByRole('menuitem', { name: /change password/i }).click()
    },
    opened: dialog(/change password/i),
  },
  {
    name: 'sidebar',
    url: '/',
    phoneOnly: true,
    open: (page) => click(page, /open navigation menu/i),
    opened: dialog(/./),
  },
  { name: 'settings', url: '/settings', opened: heading('Site Settings') },
  { name: 'notFound', url: '/nope/x', opened: heading('Page not found') },
]

const list: Scenario[] = [
  { name: 'list', url: LIST, opened: (page) => page.getByText('Name 1').first() },
  {
    name: 'listFilter',
    url: LIST,
    open: (page) => click(page, /add condition/i),
    opened: (page) => page.getByRole('button', { name: /clear conditions/i }),
  },
  {
    name: 'listColumns',
    url: LIST,
    open: (page) => click(page, /^columns/i),
    opened: (page) => page.getByRole('menu').or(page.getByRole('dialog')),
  },
  {
    name: 'trash',
    url: LIST,
    open: (page) => click(page, /^trash$/i),
    opened: (page) => page.getByText(/viewing the trash/i),
  },
  {
    name: 'createUser',
    url: '/collections/user',
    open: (page) => click(page, /^new/i),
    opened: dialog(/new user/i),
  },
]

const edit: Scenario[] = [
  { name: 'create', url: `${LIST}/new`, opened: (page) => page.getByRole('button', { name: /^save$/i }) },
  { name: 'edit', url: EDIT, opened: (page) => page.getByRole('button', { name: /^save$/i }) },
  {
    name: 'history',
    url: EDIT,
    open: openHistory,
    opened: dialog(/revision history/i),
  },
  {
    name: 'historyDetail',
    url: EDIT,
    open: async (page) => {
      await openHistory(page)
      await page.locator('.rev-item').first().click()
    },
    opened: (page) => page.getByRole('button', { name: /revert to this revision/i }),
  },
  {
    name: 'confirmDelete',
    url: EDIT,
    open: (page) => click(page, /^delete$/i),
    opened: (page) => page.getByRole('alertdialog'),
  },
  {
    name: 'link',
    url: EDIT,
    open: (page) => command(page, 'link'),
    opened: dialog(/link settings/i),
  },
  {
    name: 'tableMenu',
    url: EDIT,
    open: (page) => command(page, 'table'),
    opened: (page) => page.getByText(/custom size/i),
  },
  {
    name: 'filePick',
    url: EDIT,
    open: (page) => click(page, /select files/i),
    opened: dialog(/select files/i),
  },
  { name: 'roleEdit', url: `/collections/role/${ROLE_ID}`, opened: (page) => page.getByText('Permissions').first() },
  { name: 'userEdit', url: `/collections/user/${USER_ID}`, opened: (page) => page.getByText('API access token').first() },
]

const media: Scenario[] = [
  { name: 'media', url: '/media', opened: (page) => page.locator('.media-tile').first() },
  {
    name: 'mediaListView',
    url: '/media',
    open: (page) => press(page.getByLabel(/list view/i).first()),
    opened: (page) => page.getByRole('columnheader', { name: 'Name' }),
  },
  {
    name: 'mediaDetail',
    url: '/media',
    open: (page) => press(firstTile(page)),
    opened: dialog(/file details/i),
  },
  {
    name: 'mediaUpload',
    url: '/media',
    open: (page) => click(page, /^upload/i),
    opened: dialog(/upload files/i),
  },
  {
    name: 'mediaNewFolder',
    url: '/media',
    open: (page) => click(page, /new folder/i),
    opened: dialog(/new folder/i),
  },
  {
    name: 'mediaSelected',
    url: '/media',
    open: selectFirstTile,
    opened: (page) => page.getByText(/1 selected/i),
  },
  {
    name: 'mediaMove',
    url: '/media',
    open: async (page) => {
      await selectFirstTile(page)
      await page.locator('[data-test=selection-move]').click()
    },
    opened: dialog(/move to/i),
  },
]

export const GROUPS: ScenarioGroup[] = [
  { name: 'auth', authenticated: false, scenarios: auth },
  { name: 'shell', authenticated: true, scenarios: shell },
  { name: 'list', authenticated: true, scenarios: list },
  { name: 'edit', authenticated: true, scenarios: edit },
  { name: 'media', authenticated: true, scenarios: media },
]

export { EDIT, LIST }
