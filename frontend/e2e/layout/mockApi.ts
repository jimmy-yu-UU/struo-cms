import type { Page, Request, Route } from '@playwright/test'
import {
  CATEGORIES,
  PRODUCTS,
  SCHEMA,
  extraCollections,
  SELF_ID,
  files,
  folders,
  guid,
  languages,
  LONG_CHIP_LABEL,
  product,
  revisions,
  type Json,
} from './mockData'

export type MockOptions = {
  // Signed in unless false: /auth/me then answers 401, as on the login page. A successful
  // POST /auth/login signs the page in from then on.
  authenticated?: boolean
  // POST /auth/login answers 401 UNAUTHORIZED instead of signing in.
  loginFails?: boolean
  // Read-only permissions for every collection, for a user who is not a super-admin.
  readOnly?: boolean
  // Enabled content languages, 1 to 6.
  contentLocales?: number
  // The admin UI language the SPA starts in (a key of its locale catalog).
  uiLocale?: string
  // Further collections in the sidebar, 0 or more.
  extraCollections?: number
  // Long names, JSON lines, table cells and URLs in the content. On by default.
  longContent?: boolean
  // Saving an item is refused, with an error on the sixth language, one on a field without input and
  // a long message without a break.
  rejectSave?: boolean
  // Fields that a refused save names, each with a message of its own, instead of the default ones.
  rejectFields?: string[]
  // The products collection has a label without a break.
  longLabel?: boolean
  // Deleting an item fails with a long message without a break.
  rejectDelete?: boolean
  // The permission tables of the role and user pages are answered after this many milliseconds.
  slowPermissions?: number
}

export type MockHandle = {
  // Every /api request the mock had no answer for; a test asserts this stays empty.
  readonly unmatched: string[]
  // The updates of a file or a folder the page sent, in order: `PUT <collection>/<id>` and the body.
  readonly updates: Array<{ target: string; body: unknown }>
}

// Where files and folders were moved to, so the lists answer with what a person would see after a move.
type Placement = { files: Map<string, string | null>; folders: Map<string, string | null> }

const ONE_PIXEL_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==',
  'base64',
)

type Context = {
  options: Required<MockOptions>
  path: string
  // The `search` parameter of a list request, lower case; empty when there is none.
  search: string
  method: string
  body: unknown
  updates: MockHandle['updates']
  placed: Placement
  // Set by a successful sign-in.
  session: { signedIn: boolean }
}

function ok(route: Route, data: unknown, meta?: Json): Promise<void> {
  return route.fulfill({ status: 200, json: { success: true, data, meta } })
}

function schemaOf(options: Required<MockOptions>): Json[] {
  const base = options.longLabel ? SCHEMA.map((c) => (c.name === PRODUCTS ? { ...c, label: LONG_LABEL } : c)) : SCHEMA
  return [...base, ...extraCollections(options.extraCollections)]
}

const LONG_LABEL = 'Catalogue_of_products_'.repeat(5)
const LONG_MESSAGE = 'The_value_is_refused_because_'.repeat(5)

function refusedDelete(route: Route): Promise<void> {
  return route.fulfill({ status: 400, json: { success: false, error: { code: 'BAD_REQUEST', message: LONG_MESSAGE } } })
}

function rejection(route: Route, fields: string[]): Promise<void> {
  return route.fulfill({
    status: 422,
    json: {
      success: false,
      error: {
        code: 'VALIDATION_ERROR',
        message: LONG_MESSAGE,
        details: fields.length > 0
          ? fields.map((field) => ({ field, message: `The ${field} field is refused.`, kind: 'invalid' }))
          : [
              { field: 'name', locale: 'es', message: LONG_MESSAGE, kind: 'invalid' },
              { field: 'unknown_field', message: LONG_MESSAGE, kind: 'invalid' },
            ],
      },
    },
  })
}

function grants(options: Required<MockOptions>): Record<string, Json> {
  const readOnly = options.readOnly
  return Object.fromEntries(
    schemaOf(options).map((c) => [String(c.name), { read: true, write: !readOnly, delete: !readOnly }]),
  )
}

function currentUser(options: Required<MockOptions>): Json {
  return {
    id: SELF_ID,
    email: 'someone.with.a.long.address@example.com',
    name: 'Some One',
    isSuperAdmin: !options.readOnly,
    permissions: options.readOnly ? grants(options) : {},
  }
}

function appConfig(): Json {
  return {
    oidcProviders: [{ id: 'company', displayName: 'Company Single Sign-On Provider', icon: null }],
    brandName: 'Brand Name',
    brandLogoUrl: null,
    passwordMinLength: 8,
  }
}

function placedFolders(placed: Placement): Json[] {
  return folders().map((f) => {
    const parentId = placed.folders.has(String(f.id)) ? placed.folders.get(String(f.id)) : f.parentId
    return { ...f, parentId, parent: parentId ? { id: parentId } : null }
  })
}

function itemList(name: string, long: boolean, placed: Placement): Json[] | undefined {
  switch (name) {
    case PRODUCTS:
      return [1, 2, 3].map((n) => product(n, long))
    case 'file':
      return files(long)
        .filter((f) => !placed.files.get(String(f.id)))
        .map((f) => ({ ...f, folderId: placed.files.get(String(f.id)) ?? f.folderId }))
    case 'mediaFolder':
      return placedFolders(placed)
    case 'user':
      return [1, 2].map((n) => ({ id: guid(n), version: 1, name: `User ${n}`, email: `user${n}@example.com` }))
    case CATEGORIES:
      return [...[1, 2, 3].map((n) => ({ id: guid(n), version: 1, name: `Row name ${n}` })), { id: guid(4), version: 1, name: LONG_CHIP_LABEL }]
    case 'role':
      return [1, 2, 3].map((n) => ({ id: guid(n), version: 1, name: `Row name ${n}` }))
    default:
      return undefined
  }
}

function itemOne(name: string, long: boolean): Json | undefined {
  switch (name) {
    case PRODUCTS:
      return product(1, long)
    case 'file':
      return files(long)[0]
    case 'role':
      return { id: guid(1), version: 1, name: 'editor' }
    case 'user':
      return { id: guid(1), version: 1, email: 'b@example.com', name: 'B', roles: [] }
    case CATEGORIES:
      return { id: guid(1), version: 1, name: 'Row name 1' }
    default:
      return undefined
  }
}

// A search for files matches any part of a file name, in any case.
const matchesSearch = (row: Json, search: string): boolean => search === '' || String(row.fileName).toLowerCase().includes(search)

function itemsAnswer(ctx: Context, segments: string[], route: Route): Promise<void> | undefined {
  const [, name, id] = segments
  const long = ctx.options.longContent
  if (ctx.method === 'PUT' && segments.length === 3 && (name === 'file' || name === 'mediaFolder')) {
    ctx.updates.push({ target: `${name}/${id}`, body: ctx.body })
    const { folderId, parentId } = (ctx.body ?? {}) as { folderId?: string | null; parentId?: string | null }
    if (name === 'file' && folderId !== undefined) ctx.placed.files.set(id, folderId)
    if (name === 'mediaFolder' && parentId !== undefined) ctx.placed.folders.set(id, parentId)
    return ok(route, { ...(ctx.body as Json), id }, { version: 2 })
  }
  if (ctx.method !== 'GET') return undefined
  if (segments.length === 2) {
    const rows = itemList(name, long, ctx.placed)?.filter((row) => name !== 'file' || matchesSearch(row, ctx.search))
    return rows ? ok(route, rows, { total: rows.length, version: 1 }) : undefined
  }
  if (segments.length === 3) {
    const row = itemOne(name, long)
    return row ? ok(route, { ...row, id }, { version: 1 }) : undefined
  }
  return undefined
}

function revisionAnswer(ctx: Context, segments: string[], route: Route): Promise<void> | undefined {
  if (ctx.method !== 'GET' || segments[0] !== 'items' || segments[1] !== PRODUCTS || segments[3] !== 'revisions') {
    return undefined
  }
  if (segments.length === 4) return ok(route, revisions())
  const snapshot = product(1, ctx.options.longContent)
  return ok(route, { ...revisions()[0], revisionNumber: Number(segments[4]), snapshot })
}

const afterDelay = (milliseconds: number, send: () => Promise<void>): Promise<void> =>
  milliseconds > 0 ? new Promise<void>((resolve) => setTimeout(resolve, milliseconds)).then(send) : send()

function accountAnswer(ctx: Context, segments: string[], route: Route): Promise<void> | undefined {
  const last = segments.at(-1)
  if (segments[0] === 'users' && last === 'access-token' && ctx.method === 'GET') {
    return ok(route, { hasToken: true, createdAt: '2027-01-01T10:00:00Z', lastUsedAt: null })
  }
  if (segments[0] === 'users' && last === 'access-token' && ctx.method === 'DELETE') {
    return route.fulfill({ status: 204 })
  }
  if (segments[0] === 'users' && last === 'effective-permissions') {
    return afterDelay(ctx.options.slowPermissions, () => ok(route, { isSuperAdmin: false, permissions: { [PRODUCTS]: { read: true, write: true, delete: false } } }))
  }
  if (segments[0] === 'roles' && last === 'permissions' && ctx.method === 'GET') {
    return afterDelay(ctx.options.slowPermissions, () => ok(route, [{ collection: PRODUCTS, canRead: true, canWrite: true, canDelete: false }]))
  }
  if (segments.join('/') === 'login-locks/query' && ctx.method === 'POST') {
    const emails = (ctx.body as { emails?: string[] } | null)?.emails?.length ?? 0
    return ok(route, Array.from({ length: emails }, () => ({ email: 'x', locked: false, retryAfterSeconds: 0, clearable: true })))
  }
  return undefined
}

function answer(ctx: Context, route: Route): Promise<void> | undefined {
  const segments = ctx.path.split('/').filter(Boolean)
  const key = `${ctx.method} ${ctx.path}`
  if (key === 'GET /config') return ok(route, appConfig())
  if (key === 'GET /languages') return ok(route, languages(ctx.options.contentLocales))
  if (key === 'GET /schema') return ok(route, schemaOf(ctx.options))
  if (key === 'POST /auth/login') {
    if (ctx.options.loginFails) {
      return route.fulfill({ status: 401, json: { success: false, error: { code: 'UNAUTHORIZED', message: 'Invalid credentials.' } } })
    }
    ctx.session.signedIn = true
    return ok(route, { id: SELF_ID })
  }
  if (key === 'GET /auth/me') {
    if (!ctx.options.authenticated && !ctx.session.signedIn) {
      return route.fulfill({ status: 401, json: { success: false, error: { code: 'UNAUTHENTICATED', message: 'Sign in' } } })
    }
    return ok(route, currentUser(ctx.options))
  }
  if (segments[0] === 'schema' && segments.length === 2) {
    const one = schemaOf(ctx.options).find((c) => c.name === segments[1])
    return one ? ok(route, one) : undefined
  }
  if (segments[0] === 'files' && segments[2] === 'content') {
    return route.fulfill({ status: 200, contentType: 'image/png', body: ONE_PIXEL_PNG })
  }
  if (ctx.method === 'PUT' && ctx.options.rejectSave && segments[0] === 'items' && segments[1] === PRODUCTS) return rejection(route, ctx.options.rejectFields)
  if (ctx.method === 'DELETE' && ctx.options.rejectDelete && segments[0] === 'items') return refusedDelete(route)
  if (segments[0] === 'items') return revisionAnswer(ctx, segments, route) ?? itemsAnswer(ctx, segments, route)
  return accountAnswer(ctx, segments, route)
}

// The JSON a request carries; null for no body or a body that is not JSON (an upload).
function jsonBody(request: Request): unknown {
  try {
    return request.postDataJSON()
  } catch {
    return null
  }
}

const DEFAULTS: Required<MockOptions> = {
  authenticated: true,
  loginFails: false,
  readOnly: false,
  contentLocales: 6,
  uiLocale: 'en',
  extraCollections: 0,
  longContent: true,
  rejectSave: false,
  rejectFields: [],
  longLabel: false,
  rejectDelete: false,
  slowPermissions: 0,
}

// Answers every /api request from fixed data, so no API, database or password is needed. A request
// without an answer gets a 404 and is listed in `unmatched`; so is an API request to another origin
// than `origin` (the admin's own), which would reach a real server if it were not mocked.
export async function mockApi(page: Page, given: MockOptions = {}, origin?: string): Promise<MockHandle> {
  const options = { ...DEFAULTS, ...given }
  const unmatched: string[] = []
  const updates: MockHandle['updates'] = []
  const placed: Placement = { files: new Map(), folders: new Map() }
  const session = { signedIn: false }
  await page.addInitScript((locale) => {
    try {
      // Only the first page of a test: a language chosen in the page must survive a reload.
      if (localStorage.getItem('struo.uiLocale') === null) localStorage.setItem('struo.uiLocale', locale)
    } catch {
      // about:blank has no storage; the app's own pages do.
    }
  }, options.uiLocale)
  // Only the API's own path: a dev server also serves source files such as /src/api/apiClient.ts.
  await page.route((url) => url.pathname.startsWith('/api/'), (route) => {
    const request = route.request()
    if (origin && new URL(request.url()).origin !== origin) {
      unmatched.push(`other origin: ${request.url()}`)
      return route.fulfill({ status: 404, json: { success: false, error: { code: 'NOT_FOUND', message: 'Wrong origin' } } })
    }
    const url = new URL(request.url())
    const ctx: Context = { options, path: url.pathname.slice('/api'.length), search: (url.searchParams.get('search') ?? '').trim().toLowerCase(), method: request.method(), body: jsonBody(request), updates, placed, session }
    const done = answer(ctx, route)
    if (done) return done
    unmatched.push(`${ctx.method} ${ctx.path}`)
    return route.fulfill({ status: 404, json: { success: false, error: { code: 'NOT_FOUND', message: 'No mock' } } })
  })
  return { unmatched, updates }
}
