import { expect, type Locator, type Page } from '@playwright/test'
import { en, OFFERS_LANGUAGE_CHOICE } from './labels'
import { ITEM_ID, PRODUCTS, ROLE_ID, USER_ID } from './mockData'

// Reports something that is wrong with the way the scenario had to be opened.
export type Note = (problem: string) => void

// One thing a person can open: a page, or a dialog, menu or state on it. `ready` waits for the page
// to show its data; `opened` names what must be visible after `open` ran. A scenario that does not
// get that far fails before anything is measured.
export type Scenario = {
  name: string
  url: string
  ready: (page: Page) => Promise<void>
  open?: (page: Page, note: Note) => Promise<void>
  opened: (page: Page) => Locator
  // Only exists where the navigation is a drawer: widths up to 768.
  drawerOnly?: boolean
}

export type ScenarioGroup = { name: string; scenarios: Scenario[] }

const CLICK_TIMEOUT_MS = 2500
const LIST = `/collections/${PRODUCTS}`
const EDIT = `${LIST}/${ITEM_ID}`

// A control that is cut off or covered cannot be clicked. The scenario goes on, so the rest of the
// page is measured, but the refusal is reported: a person could not open it either.
async function press(target: Locator, note: Note): Promise<void> {
  try {
    await target.click({ timeout: CLICK_TIMEOUT_MS })
  } catch {
    note(`opener not clickable: ${target}`)
    await target.dispatchEvent('click')
  }
}

const click = (page: Page, name: RegExp, note: Note) => press(page.getByRole('button', { name }).first(), note)
const heading = (name: RegExp | string) => (page: Page) => page.getByRole('heading', { name }).first()
const dialog = (name: RegExp | string) => (page: Page) => page.getByRole('dialog', { name })
const menu = (page: Page) => page.getByRole('menu')
const command = (page: Page, cmd: string, note: Note) => press(page.locator(`[data-cmd=${cmd}]`).first(), note)
const firstTile = (page: Page) => page.locator('.media-tile').first()
const selectButton = (page: Page) => page.getByRole('button', { name: en.media.selectMode, exact: true })

// The page is ready when every one of these is shown.
const showing =
  (...targets: Array<(page: Page) => Locator>) =>
  async (page: Page): Promise<void> => {
    for (const target of targets) await expect(target(page)).toBeVisible()
  }

// The editor and its toolbar load lazily; its buttons are missing from a page measured too early.
async function editorReady(page: Page): Promise<void> {
  await expect(page.locator('[contenteditable=true]').first()).toBeVisible()
  await expect(page.locator('[data-cmd]').first()).toBeVisible()
}

async function editLoaded(page: Page): Promise<void> {
  await editorReady(page)
  await expect(page.getByRole('textbox', { name: /field name/i }).first()).toHaveValue('Name 1')
}

const rows = showing((page) => page.getByText('Name 1').first(), (page) => page.getByText('Name 3').first())
const tiles = showing((page) => page.getByText('notes.txt').first(), (page) => page.locator('.media-tile').first())
const accountMenu = showing((page) => page.getByRole('button', { name: /account menu/i }))
const saveButton = (page: Page) => page.getByRole('button', { name: /^save$/i })

async function openHistory(page: Page, note: Note): Promise<void> {
  await click(page, /^history$/i, note)
  await page.locator('.rev-item').first().waitFor()
}

// The end of a long page, where the Save bar of the narrow layouts sits over what the page ends with.
async function scrollToEnd(page: Page): Promise<void> {
  await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
}

async function selectFirstTile(page: Page): Promise<void> {
  await firstTile(page).click({ modifiers: ['ControlOrMeta'] })
}

const languageSelect = (page: Page) => page.getByRole('combobox', { name: en.lang.label })

const auth: Scenario[] = [
  {
    name: 'login',
    url: '/login',
    ready: showing((page) => page.getByRole('button', { name: /^sign in$/i })),
    opened: (page) => page.getByRole('button', { name: /Company Single Sign-On Provider/ }),
  },
  {
    name: 'loginError',
    url: '/login?error=external_login_failed',
    ready: showing((page) => page.getByRole('alert')),
    opened: OFFERS_LANGUAGE_CHOICE ? languageSelect : (page) => page.getByRole('alert'),
  },
  // The select exists from two interface languages on.
  ...(OFFERS_LANGUAGE_CHOICE
    ? [
        {
          name: 'loginLanguage',
          url: '/login',
          ready: showing(languageSelect),
          open: (page: Page, note: Note) => press(languageSelect(page), note),
          opened: (page: Page) => page.getByRole('option').first(),
        },
      ]
    : []),
]

const shell: Scenario[] = [
  { name: 'dashboard', url: '/', ready: accountMenu, opened: heading(en.dashboard.title) },
  { name: 'userMenu', url: '/', ready: accountMenu, open: (page, note) => click(page, /account menu/i, note), opened: menu },
  {
    name: 'changePassword',
    url: '/',
    ready: accountMenu,
    open: async (page, note) => {
      await click(page, /account menu/i, note)
      await page.getByRole('menuitem', { name: /change password/i }).click()
    },
    opened: (page) => dialog(/change password/i)(page).getByLabel(/current password/i),
  },
  {
    name: 'sidebar',
    url: '/',
    drawerOnly: true,
    ready: accountMenu,
    open: (page, note) => click(page, /open navigation menu/i, note),
    opened: (page) => page.getByRole('dialog').getByText(en.media.title),
  },
  {
    name: 'settings',
    url: '/settings',
    ready: showing((page) => page.getByLabel(/site name/i)),
    opened: heading('Site Settings'),
  },
  { name: 'notFound', url: '/nope/x', ready: accountMenu, opened: heading(en.notFound.title) },
]

const list: Scenario[] = [
  { name: 'list', url: LIST, ready: rows, opened: (page) => page.getByRole('table') },
  {
    name: 'listFilter',
    url: LIST,
    ready: rows,
    open: (page, note) => click(page, /add condition/i, note),
    opened: (page) => page.getByRole('button', { name: /clear conditions/i }),
  },
  {
    name: 'listColumns',
    url: LIST,
    ready: rows,
    open: (page, note) => click(page, /^columns/i, note),
    opened: (page) => page.getByRole('menuitemcheckbox').first(),
  },
  {
    name: 'trash',
    url: LIST,
    ready: rows,
    open: (page, note) => click(page, /^trash$/i, note),
    opened: (page) => page.getByText(/viewing the trash/i),
  },
  {
    name: 'createUser',
    url: '/collections/user',
    ready: showing((page) => page.getByText('user1@example.com').first()),
    open: (page, note) => click(page, /^new/i, note),
    opened: (page) => dialog(/new user/i)(page).getByLabel(/^email/i),
  },
]

const edit: Scenario[] = [
  { name: 'create', url: `${LIST}/new`, ready: editorReady, opened: saveButton },
  { name: 'edit', url: EDIT, ready: editLoaded, opened: saveButton },
  { name: 'editEnd', url: EDIT, ready: editLoaded, open: scrollToEnd, opened: saveButton },
  {
    name: 'history',
    url: EDIT,
    ready: editLoaded,
    open: openHistory,
    opened: dialog(/revision history/i),
  },
  {
    name: 'historyDetail',
    url: EDIT,
    ready: editLoaded,
    open: async (page, note) => {
      await openHistory(page, note)
      await page.locator('.rev-item').first().click()
    },
    opened: (page) => page.getByRole('button', { name: /revert to this revision/i }),
  },
  {
    name: 'confirmDelete',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => click(page, /^delete$/i, note),
    opened: (page) => page.getByRole('alertdialog'),
  },
  {
    name: 'link',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => command(page, 'link', note),
    opened: (page) => dialog(/link settings/i)(page).getByLabel(/link url/i),
  },
  {
    name: 'tableMenu',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => command(page, 'table', note),
    opened: (page) => page.getByText(/custom size/i),
  },
  {
    name: 'colorMenu',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => command(page, 'color', note),
    opened: (page) => page.locator('[data-cmd=colorClear]'),
  },
  {
    name: 'headingMenu',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => command(page, 'headings', note),
    opened: (page) => page.locator('[data-cmd=h2]'),
  },
  {
    name: 'slashMenu',
    url: EDIT,
    ready: editLoaded,
    open: async (page) => {
      await page.locator('[contenteditable=true]').first().click()
      await page.keyboard.press('ControlOrMeta+End')
      await page.keyboard.press('Enter')
      await page.keyboard.type('/')
    },
    opened: (page) => page.getByRole('listbox', { name: /insert block/i }),
  },
  {
    name: 'tableCustomSize',
    url: EDIT,
    ready: editLoaded,
    open: async (page, note) => {
      await command(page, 'table', note)
      await page.getByText(/custom size/i).click()
    },
    opened: (page) => dialog(/insert table/i)(page).getByRole('spinbutton').first(),
  },
]

// The pickers of the edit page and the role and user pages. Each group is one test per size and
// engine, so they are kept short enough that a slow run or a lost request does not use up the time.
const fields: Scenario[] = [
  {
    name: 'selectList',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => press(page.getByRole('combobox', { name: /field sel/i }).first(), note),
    opened: (page) => page.getByRole('listbox'),
  },
  {
    name: 'datePicker',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => press(page.getByRole('button', { name: /field day/i }).first(), note),
    opened: (page) => page.locator('[data-slot=popover-content]').getByRole('button').first(),
  },
  {
    name: 'treeSelect',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => press(page.getByRole('button', { name: /tree/i }).first(), note),
    opened: (page) => page.getByRole('tree'),
  },
  {
    name: 'filePick',
    url: EDIT,
    ready: editLoaded,
    open: (page, note) => click(page, /select files/i, note),
    opened: (page) => dialog(/select files/i)(page).getByText('photo.png'),
  },
  {
    name: 'roleEdit',
    url: `/collections/role/${ROLE_ID}`,
    ready: showing((page) => page.getByRole('textbox').first(), (page) => page.getByRole('checkbox').first()),
    opened: (page) => page.getByText('Permissions').first(),
  },
  {
    name: 'userEdit',
    url: `/collections/user/${USER_ID}`,
    ready: showing((page) => page.getByRole('textbox').first(), (page) => page.getByText(/issued/i).first()),
    opened: (page) => page.getByText('API access token').first(),
  },
  {
    name: 'userEditEnd',
    url: `/collections/user/${USER_ID}`,
    ready: showing((page) => page.getByRole('textbox').first(), (page) => page.getByText(/issued/i).first()),
    open: scrollToEnd,
    opened: saveButton,
  },
  {
    name: 'roleEditEnd',
    url: `/collections/role/${ROLE_ID}`,
    ready: showing((page) => page.getByRole('textbox').first(), (page) => page.getByRole('checkbox').first()),
    open: scrollToEnd,
    opened: saveButton,
  },
]

const media: Scenario[] = [
  { name: 'media', url: '/media', ready: tiles, opened: firstTile },
  {
    name: 'mediaListView',
    url: '/media',
    ready: tiles,
    open: (page, note) => press(page.getByLabel(/list view/i).first(), note),
    opened: (page) => page.getByRole('columnheader', { name: en.media.colName }),
  },
  {
    name: 'confirmDeleteFolder',
    url: '/media',
    ready: tiles,
    open: async (page, note) => {
      await press(page.getByLabel(/list view/i).first(), note)
      await press(page.getByRole('button', { name: /delete folder/i }).first(), note)
    },
    opened: (page) => page.getByRole('alertdialog'),
  },
  {
    name: 'mediaDetail',
    url: '/media',
    ready: tiles,
    open: (page, note) => press(firstTile(page), note),
    opened: (page) => dialog(/file details/i)(page).getByLabel(/alt text/i),
  },
  {
    name: 'mediaUpload',
    url: '/media',
    ready: tiles,
    open: (page, note) => click(page, /^upload/i, note),
    opened: dialog(/upload files/i),
  },
  {
    name: 'mediaNewFolder',
    url: '/media',
    ready: tiles,
    open: (page, note) => click(page, /new folder/i, note),
    opened: (page) => dialog(/new folder/i)(page).getByLabel(/folder name/i),
  },
  {
    name: 'mediaSelected',
    url: '/media',
    ready: tiles,
    open: selectFirstTile,
    opened: (page) => page.getByText(/1 selected/i),
  },
  {
    name: 'mediaSelectMode',
    url: '/media',
    ready: tiles,
    open: async (page, note) => {
      await press(selectButton(page), note)
      await press(firstTile(page), note)
    },
    opened: (page) => page.getByText(/1 selected/i),
  },
  {
    name: 'mediaSelectModeList',
    url: '/media',
    ready: tiles,
    open: async (page, note) => {
      await press(page.getByLabel(/list view/i).first(), note)
      await press(selectButton(page), note)
      await press(page.locator('.media-list__row .media-list__open').last(), note)
    },
    opened: (page) => page.getByText(/1 selected/i),
  },
  {
    name: 'mediaMove',
    url: '/media',
    ready: tiles,
    open: async (page) => {
      await selectFirstTile(page)
      await page.locator('[data-test=selection-move]').click()
    },
    opened: (page) => page.locator('[data-test=move-option]').first(),
  },
]

export const GROUPS: ScenarioGroup[] = [
  { name: 'shell', scenarios: shell },
  { name: 'list', scenarios: list },
  { name: 'edit', scenarios: edit },
  { name: 'fields', scenarios: fields },
  { name: 'media', scenarios: media },
]

export const AUTH_GROUP: ScenarioGroup = { name: 'auth', scenarios: auth }

export { EDIT, LIST }
