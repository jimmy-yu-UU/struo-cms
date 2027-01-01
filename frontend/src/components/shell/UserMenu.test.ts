import { describe, it, expect, beforeEach, afterEach, vi } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import UserMenu from './UserMenu.vue'
import ChangePasswordDialog from '../account/ChangePasswordDialog.vue'
import { useAuthStore } from '../../stores/authStore'
import { i18n } from '../../i18n'
import { ApiError, apiClient } from '../../api/apiClient'
import { useSchemaStore } from '../../stores/schemaStore'
import { useUiLocaleStore } from '../../stores/uiLocaleStore'

const push = vi.fn()
vi.mock('vue-router', () => ({ useRouter: () => ({ push }) }))

function mountMenu(errorHandler?: (err: unknown) => void) {
  // reka-ui's DropdownMenu portal is itself named "Teleport" -- see vitest.setup.ts for why
  // this stub configuration is required.
  return mount(UserMenu, {
    global: {
      plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true,
      config: errorHandler ? { errorHandler } : {},
    },
  })
}

async function openMenu(wrapper: ReturnType<typeof mountMenu>) {
  await wrapper.find('button').trigger('click')
  await flushPromises()
}

describe('UserMenu', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    i18n.global.locale.value = 'zh-TW'
  })

  // Redundant with the global restoreMocks configured in vite.config.ts, and kept only because
  // removing it here alone would leave the many other test files that do the same thing
  // inconsistent -- that sweep is registered as its own follow-up.
  afterEach(() => {
    vi.restoreAllMocks()
  })

  it('shows the super-admin role label', () => {
    const auth = useAuthStore()
    // A distinct name (not name/email absent) so displayName !== roleLabel — otherwise this
    // assertion would still pass even if the role <span> were deleted outright, since
    // displayName falls back to roleLabel when both name and email are missing.
    auth.user = { id: 'u1', name: '陳雅婷', isSuperAdmin: true, permissions: {} }
    const wrapper = mountMenu()
    const text = wrapper.find('button').text()
    expect(text).toContain('陳雅婷')
    expect(text).toContain('超級管理員')
  })

  // WCAG 2.5.3: no aria-label, so the name is the visible name and role followed by the
  // screen-reader-only purpose, and the visible text is only visually hidden on narrow screens.
  it.each([
    ['zh-TW', '陳雅婷', '超級管理員', '，帳戶選單'],
    ['en', 'Amy Chen', 'Super Admin', ', account menu'],
  ] as const)('names the account button from its visible text plus the purpose in %s', (locale, name, role, hint) => {
    i18n.global.locale.value = locale
    useAuthStore().user = { id: 'u1', name, isSuperAdmin: true, permissions: {} }
    const button = mountMenu().get('button')
    expect(button.attributes('aria-label')).toBeUndefined()
    expect(button.text()).toBe(`${name}${role}${hint}`)
    expect(button.find('.sr-only').text()).toBe(hint)
    const label = button.findAll('span').find((s) => s.text().includes(role) && s.classes().includes('grid'))
    expect(label?.classes()).toContain('max-[1023px]:sr-only')
    expect(label?.classes()).not.toContain('max-[1023px]:hidden')
  })

  it('shows the member role label for a non-super-admin', () => {
    const auth = useAuthStore()
    auth.user = { id: 'u2', name: '王小明', isSuperAdmin: false, permissions: {} }
    const wrapper = mountMenu()
    const text = wrapper.find('button').text()
    expect(text).toContain('王小明')
    expect(text).toContain('一般使用者')
  })

  it('shows the user name (fallback email) next to the avatar', () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', email: 'a@b.c', name: '陳雅婷', isSuperAdmin: true, permissions: {} }
    const wrapper = mountMenu()
    const text = wrapper.find('button').text()
    expect(text).toContain('陳雅婷')
    expect(text).not.toContain('a@b.c')
  })

  it('falls back to email when name is missing', () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', email: 'a@b.c', name: null, isSuperAdmin: false, permissions: {} }
    const wrapper = mountMenu()
    expect(wrapper.find('button').text()).toContain('a@b.c')
  })

  it('the logout menu item logs out and routes to login', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    const logoutSpy = vi.spyOn(auth, 'logout').mockResolvedValue()
    const wrapper = mountMenu()

    await openMenu(wrapper)
    const item = wrapper.findAll('[role="menuitem"]').find((el) => el.text().includes('登出'))
    expect(item).toBeDefined()
    await item!.trigger('click')
    await flushPromises()

    expect(logoutSpy).toHaveBeenCalledOnce()
    expect(push).toHaveBeenCalledWith({ name: 'login' })
  })

  async function clickLogout(errorHandler?: (err: unknown) => void) {
    const wrapper = mountMenu(errorHandler)
    await openMenu(wrapper)
    const item = wrapper.findAll('[role="menuitem"]').find((el) => el.text().includes('登出'))
    await item!.trigger('click')
    await flushPromises()
  }

  it('logout resets the per-user stores and shows no warning on success', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.spyOn(auth, 'logout').mockResolvedValue()
    const schema = useSchemaStore()
    schema.loaded = true
    await clickLogout()
    expect(schema.loaded).toBe(false)
    expect(push).toHaveBeenCalledWith({ name: 'login' })
  })

  it('a 401 from the logout request is a silent success that still ends on login', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.spyOn(apiClient, 'post').mockRejectedValue(new ApiError(401, 'no session'))
    await clickLogout()
    expect(auth.user).toBeNull()
    expect(push).toHaveBeenCalledWith({ name: 'login' })
  })

  it('a server failure sends the user to login with a logout-incomplete reason and resets the stores', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.spyOn(auth, 'logout').mockRejectedValue(new ApiError(500, 'boom'))
    const schema = useSchemaStore()
    schema.loaded = true
    await clickLogout()
    expect(push).toHaveBeenCalledWith({ name: 'login', query: { reason: 'logout-incomplete' } })
    expect(schema.loaded).toBe(false)
  })

  it('a network failure also ends on login with the logout-incomplete reason', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.spyOn(auth, 'logout').mockRejectedValue(new TypeError('Failed to fetch'))
    await clickLogout()
    expect(push).toHaveBeenCalledWith({ name: 'login', query: { reason: 'logout-incomplete' } })
  })

  it('resets the stores even when the login navigation throws', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.spyOn(auth, 'logout').mockResolvedValue()
    const schema = useSchemaStore()
    schema.loaded = true
    push.mockRejectedValueOnce(new Error('chunk load failed'))
    const handled = vi.fn()
    await clickLogout(handled)
    expect(handled).toHaveBeenCalled()
    expect(schema.loaded).toBe(false)
    expect(auth.skipsLeaveGuards).toBe(false)
  })

  it('keeps the leave-guard bypass up until the login navigation settles, then clears it', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'u1', isSuperAdmin: true, permissions: {} }
    vi.spyOn(apiClient, 'post').mockResolvedValue(undefined)
    let during: boolean | undefined
    push.mockImplementation(async () => { during = auth.skipsLeaveGuards })
    await clickLogout()
    expect(during).toBe(true)
    expect(auth.skipsLeaveGuards).toBe(false)
  })

  it('offers a change-password item that opens the dialog for the signed-in user', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'me', email: 'me@x', isSuperAdmin: false, permissions: {} }
    const wrapper = mountMenu()

    await openMenu(wrapper)
    const item = wrapper.findAll('[role="menuitem"]').find((el) => el.text().includes('變更密碼'))
    expect(item).toBeDefined()
    await item!.trigger('click')
    await flushPromises()

    const dialog = wrapper.findComponent(ChangePasswordDialog)
    expect(dialog.exists()).toBe(true)
    expect(dialog.props('open')).toBe(true)
    expect(dialog.props('targetUserId')).toBe('me')
  })

  it('does not render the change-password item when there is no signed-in user', async () => {
    const auth = useAuthStore()
    auth.user = null
    const wrapper = mountMenu()

    await openMenu(wrapper)
    const item = wrapper.findAll('[role="menuitem"]').find((el) => el.text().includes('變更密碼'))
    expect(item).toBeUndefined()
    expect(wrapper.findComponent(ChangePasswordDialog).exists()).toBe(false)
  })
})

// jsdom's matchMedia answers false to everything; this one answers for the phone-width query and can change.
type Listener = (event: { matches: boolean }) => void
function controlPhoneWidth(initial: boolean): (matches: boolean) => void {
  let matches = initial
  const listeners = new Set<Listener>()
  vi.spyOn(window, 'matchMedia').mockImplementation((query: string) => ({
    get matches() { return query === PHONE_QUERY && matches },
    media: query,
    addEventListener: (_: string, fn: Listener) => listeners.add(fn),
    removeEventListener: (_: string, fn: Listener) => listeners.delete(fn),
    addListener: (fn: Listener) => listeners.add(fn),
    removeListener: (fn: Listener) => listeners.delete(fn),
  }) as unknown as MediaQueryList)
  return (next) => { matches = next; listeners.forEach((fn) => fn({ matches })) }
}
const PHONE_QUERY = '(max-width: 520px)'

describe('UserMenu interface language', () => {
  let setPhone: (matches: boolean) => void
  beforeEach(() => {
    setPhone = controlPhoneWidth(true)
    setActivePinia(createPinia())
    vi.clearAllMocks()
    localStorage.clear()
    i18n.global.locale.value = 'zh-TW'
    useUiLocaleStore().apply('zh-TW')
    useAuthStore().user = { id: 'u1', name: '陳雅婷', isSuperAdmin: true, permissions: {} }
  })

  const group = (wrapper: ReturnType<typeof mountMenu>) => wrapper.find('[role="group"][aria-label="介面語言"]')

  it('offers a labelled radio group of the enabled languages, the current one checked', async () => {
    const wrapper = mountMenu()
    await openMenu(wrapper)
    const radios = group(wrapper).findAll('[role="menuitemradio"]')
    expect(radios.map((r) => r.text())).toEqual(['繁體中文', 'English'])
    expect(radios.map((r) => r.attributes('aria-checked'))).toEqual(['true', 'false'])
    expect(wrapper.text()).toContain('介面語言')
  })

  it('is not rendered above 520px, where the top-bar select is the control', async () => {
    setPhone(false)
    const wrapper = mountMenu()
    await openMenu(wrapper)
    expect(wrapper.find('[data-slot="ui-language-menu"]').exists()).toBe(false)
    expect(wrapper.findAll('[role="menuitemradio"]')).toHaveLength(0)
  })

  it('follows a resize across the boundary with the menu open', async () => {
    const wrapper = mountMenu()
    await openMenu(wrapper)
    expect(wrapper.findAll('[role="menuitemradio"]')).toHaveLength(2)
    setPhone(false)
    await flushPromises()
    expect(wrapper.findAll('[role="menuitemradio"]')).toHaveLength(0)
    setPhone(true)
    await flushPromises()
    expect(wrapper.findAll('[role="menuitemradio"]')).toHaveLength(2)
  })

  it('choosing a language calls uiLocale.set and changes the catalog', async () => {
    const spy = vi.spyOn(useUiLocaleStore(), 'set')
    const wrapper = mountMenu()
    await openMenu(wrapper)
    const en = group(wrapper).findAll('[role="menuitemradio"]').find((r) => r.text() === 'English')
    await en!.trigger('click')
    await flushPromises()
    expect(spy).toHaveBeenCalledWith('en')
    expect(i18n.global.locale.value).toBe('en')
  })

  it('is absent with a single enabled language', async () => {
    useUiLocaleStore().enabled = ['zh-TW']
    const wrapper = mountMenu()
    await openMenu(wrapper)
    expect(wrapper.find('[data-slot="ui-language-menu"]').exists()).toBe(false)
    expect(wrapper.findAll('[role="menuitemradio"]')).toHaveLength(0)
  })

  it('lists every language of a fork with more than two', async () => {
    useUiLocaleStore().enabled = ['zh-TW', 'en', 'fr' as never]
    i18n.global.mergeLocaleMessage('zh-TW', { lang: { fr: 'Français' } })
    const wrapper = mountMenu()
    await openMenu(wrapper)
    expect(group(wrapper).findAll('[role="menuitemradio"]').map((r) => r.text())).toEqual(['繁體中文', 'English', 'Français'])
  })
})
