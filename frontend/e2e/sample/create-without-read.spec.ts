import { test, expect } from '../fixtures'
import { type Page } from '@playwright/test'
import { e2ePassword } from '../credentials'

// Live gate: a create by an account that may write a collection but not read it. The list is closed to
// that account, so the form stays, emptied, and says the item was created.
//
// COLLECTION CHOICE: `tag`, the Blog sample's one-field collection, so the spec needs no other seed row and
// no relation read. The `core` project has no comparable collection to create without leaving data in a shared
// framework table. The role, the account and the tag are stamped, created through the API and purged in `finally`.

const EMAIL = process.env.E2E_EMAIL ?? 'admin@admin.com'
const PASSWORD = e2ePassword()
const STAMP = `${process.env.E2E_STAMP ?? 'e2e'}-${Date.now()}`
// localhost (not 127.0.0.1) so page.request carries the app's auth cookie.
const API = process.env.E2E_API ?? 'http://localhost:5221'
const CSRF = { 'X-Struo-CSRF': '1' }

async function login(page: Page, email: string, password: string): Promise<void> {
  await page.goto('/')
  await expect(page).toHaveURL(/\/login$/)
  await page.fill('input[type="email"]', email)
  await page.fill('input[type="password"]', password)
  await page.click('button[type="submit"]')
  await expect(page).toHaveURL(/\/$/)
}

test('a create without read access stays on an emptied form, says it was created and sends nothing twice', async ({ page, browser }) => {
  const purge: string[] = []
  const writerContext = await browser.newContext()
  try {
    await login(page, EMAIL, PASSWORD)
    const role = await page.request.post(`${API}/api/items/role`, { data: { name: `e2e-write-only-${STAMP}` }, headers: CSRF })
    expect(role.status()).toBe(201)
    const roleId = String((await role.json()).data.id)
    purge.push(`/api/items/role/${roleId}?purge=true`)
    const grant = await page.request.put(`${API}/api/roles/${roleId}/permissions`, {
      data: [{ collection: 'tag', canRead: false, canWrite: true, canDelete: false }], headers: CSRF,
    })
    expect(grant.ok(), `PUT permissions -> ${grant.status()}`).toBeTruthy()
    const email = `e2e-write-only-${STAMP}@struo.test`
    const password = `Wo-${STAMP}-pw`
    const user = await page.request.post(`${API}/api/users`, { data: { email, password }, headers: CSRF })
    expect(user.status()).toBe(201)
    const userId = String((await user.json()).data.id)
    purge.push(`/api/items/user/${userId}?purge=true`)
    const assign = await page.request.put(`${API}/api/items/user/${userId}`, { data: { roles: [roleId] }, headers: CSRF })
    expect(assign.ok(), `PUT roles -> ${assign.status()}`).toBeTruthy()

    const writer = await writerContext.newPage()
    await writer.addInitScript(() => { try { localStorage.setItem('struo.uiLocale', 'en') } catch { /* ignore */ } })
    await login(writer, email, password)
    await writer.goto('/collections/tag/new')
    const name = writer.locator('[data-field-key="name"] input')
    await name.fill(`e2e-wo-tag-${STAMP}`)
    const posts: string[] = []
    writer.on('request', (r) => { if (r.method() === 'POST' && r.url().includes('/api/items/tag')) posts.push(r.postData() ?? '') })
    const [created] = await Promise.all([
      writer.waitForResponse((r) => r.request().method() === 'POST' && r.url().includes('/api/items/tag')),
      writer.getByRole('button', { name: 'Save', exact: true }).click(),
    ])
    expect(created.status()).toBe(201)
    purge.push(`/api/items/tag/${String((await created.json()).data.id)}?purge=true`)

    await expect(writer.getByText('The item was created. The form is empty for the next one.')).toBeVisible()
    await expect(writer).toHaveURL(/\/collections\/tag\/new$/)
    await expect(writer.getByRole('heading', { level: 1 })).toHaveText('New Tag')
    await expect(writer.getByRole('heading', { level: 1 })).toBeFocused()
    await expect(name).toHaveValue('')

    // Leaving raises no unsaved-changes prompt.
    await writer.getByRole('link', { name: 'Dashboard' }).click()
    await expect(writer).toHaveURL(/\/$/)
    await expect(writer.getByRole('alertdialog')).toHaveCount(0)
    expect(posts).toHaveLength(1)
  } finally {
    await writerContext.close()
    for (const path of purge.reverse()) await page.request.delete(`${API}${path}`, { headers: CSRF }).catch(() => undefined)
  }
})
