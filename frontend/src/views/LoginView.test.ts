import { describe, it, expect, vi, beforeEach } from 'vitest'
import { mount, flushPromises } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import LoginView from './LoginView.vue'
import { useAuthStore, SessionNotKeptError } from '../stores/authStore'
import { useAppConfigStore } from '../stores/appConfigStore'
import { useUiLocaleStore } from '../stores/uiLocaleStore'
import { i18n } from '../i18n'
import { ApiError } from '../api/apiClient'

const { push, replace, route } = vi.hoisted(() => ({
  push: vi.fn(),
  replace: vi.fn(),
  route: { query: {} as Record<string, unknown> },
}))
vi.mock('vue-router', () => ({ useRouter: () => ({ push, replace }), useRoute: () => route }))

const BACKSLASH = String.fromCharCode(92)
const MS = { id: 'microsoft', displayName: 'Microsoft 365', icon: 'microsoft' }
const GOOGLE = { id: 'google', displayName: 'Google', icon: 'google' }
const setProviders = (...p: { id: string; displayName: string; icon: string | null }[]) => {
  useAppConfigStore().oidcProviders = p
}
const mountLogin = () => mount(LoginView, { global: { plugins: [i18n] } })

describe('LoginView', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.clearAllMocks()
    route.query = {}
    i18n.global.locale.value = 'zh-TW'
  })

  it('renders the configured brand name', () => {
    useAppConfigStore().brandName = 'Acme Docs'
    const wrapper = mountLogin()
    expect(wrapper.text()).toContain('Acme Docs')
    // jsdom never applies <style scoped>, so this is the only guard on the subtitle's font-weight:
    // font-medium is what carries the 500 weight it needs. BrandMark also renders a <span> (its
    // logoless fallback initial) as an earlier sibling inside .brand, so the subtitle is the last.
    const brandSpans = wrapper.findAll('.brand span')
    expect(brandSpans.at(-1)?.classes()).toEqual(
      expect.arrayContaining(['text-xs', 'font-medium', 'text-muted-foreground']),
    )
  })

  it('calls authStore.login and navigates on success', async () => {
    const store = useAuthStore()
    const loginSpy = vi.spyOn(store, 'login').mockResolvedValue()
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(loginSpy).toHaveBeenCalledWith('a@b.com', 'pw')
    expect(push).toHaveBeenCalledWith({ name: 'dashboard' })
  })

  it('names the lost session and leaves the form usable', async () => {
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockRejectedValue(new SessionNotKeptError())
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.find('[role="alert"]').text()).toBe(i18n.global.t('login.sessionNotKept'))
    expect(wrapper.find('button[type="submit"]').attributes('disabled')).toBeUndefined()
    expect(push).not.toHaveBeenCalled()
  })

  it('a second submit while a sign-in is in flight sends no second login', async () => {
    const store = useAuthStore()
    let release!: () => void
    const loginSpy = vi.spyOn(store, 'login').mockImplementation(() => new Promise<void>((r) => { release = r }))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await wrapper.find('form').trigger('submit.prevent')
    expect(loginSpy).toHaveBeenCalledTimes(1)
    release()
    await new Promise((r) => setTimeout(r, 0))
  })

  it('a second submit after the sign-in resolved but before the navigation settled sends no second login', async () => {
    const store = useAuthStore()
    const loginSpy = vi.spyOn(store, 'login').mockResolvedValue()
    let settleNavigation!: () => void
    push.mockImplementationOnce(() => new Promise<void>((resolve) => { settleNavigation = resolve }))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(push).toHaveBeenCalledTimes(1)
    await wrapper.find('form').trigger('submit.prevent')
    expect(loginSpy).toHaveBeenCalledTimes(1)
    settleNavigation()
    await new Promise((r) => setTimeout(r, 0))
  })

  it.each([
    ['rejects', () => push.mockRejectedValueOnce(new Error('navigation failed'))],
    ['resolves with a failure', () => push.mockResolvedValueOnce({ type: 4 })],
  ])('does not report a failed sign-in, nor sign in again, when the navigation %s', async (_label, arrange) => {
    const store = useAuthStore()
    const loginSpy = vi.spyOn(store, 'login').mockResolvedValue()
    arrange()
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(replace).toHaveBeenCalledExactlyOnceWith({ name: 'dashboard' })
    expect(wrapper.find('[role="alert"]').exists()).toBe(false)
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(loginSpy).toHaveBeenCalledTimes(1)
  })

  it('says the user is signed in, and stays closed, when no page can be opened', async () => {
    const store = useAuthStore()
    const loginSpy = vi.spyOn(store, 'login').mockResolvedValue()
    push.mockRejectedValueOnce(new Error('navigation failed'))
    replace.mockRejectedValueOnce(new Error('navigation failed'))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.find('[role="alert"]').text()).toBe(i18n.global.t('login.signedInNotOpened'))
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(loginSpy).toHaveBeenCalledTimes(1)
  })

  it('shows an error message when login fails', async () => {
    // A plain (non-ApiError) rejection is not one auth.login actually produces in practice — it
    // always throws ApiError, since it goes through apiClient — but it is still the fallback branch
    // of loginErrorMessage's instanceof check, so it must never surface the raw Error.message
    // (the server's prose is deliberately never displayed on this page any more).
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockRejectedValue(new Error('Invalid credentials.'))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('bad')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.text()).toContain('登入失敗，請稍後再試。') // t('login.failed'), the generic fallback
    expect(wrapper.text()).not.toContain('Invalid credentials.')
  })

  // ---- localized auth-failure mapping (machine-readable error.code, never the server's prose) ----

  it('shows a localized message for UNAUTHORIZED instead of the server prose', async () => {
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockRejectedValue(new ApiError(401, 'Invalid credentials.', 'UNAUTHORIZED'))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('bad')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.text()).toContain('電子郵件或密碼不正確。') // t('login.invalidCredentials')
    expect(wrapper.text()).not.toContain('Invalid credentials.') // never the server's raw prose
  })

  it('shows the deactivated-account message for ACCOUNT_INACTIVE', async () => {
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockRejectedValue(new ApiError(401, 'Account is deactivated.', 'ACCOUNT_INACTIVE'))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.text()).toContain('此帳號已停用，請聯絡管理者。') // t('login.accountInactive')
    expect(wrapper.text()).not.toContain('Account is deactivated.')
  })

  it('shows the wait time for TOO_MANY_REQUESTS', async () => {
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockRejectedValue(new ApiError(429, 'x', 'TOO_MANY_REQUESTS', undefined, 45))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    // t('errors.tooManyRequestsWithWait', { seconds: 45 }) — proves retryAfterSeconds reached the
    // message, not just the generic (no-wait) tooManyRequests text.
    expect(wrapper.text()).toContain('嘗試次數過多，請於 45 秒後再試。')
  })

  it('falls back to login.failed for an unrecognised failure', async () => {
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockRejectedValue(new ApiError(500, 'Something broke.', 'INTERNAL_SERVER_ERROR'))
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.text()).toContain('登入失敗，請稍後再試。') // t('login.failed')
    expect(wrapper.text()).not.toContain('Something broke.')
  })

  it('shows the localized sentence for DATABASE_UNAVAILABLE, with the wait when there is one', async () => {
    const store = useAuthStore()
    const login = vi.spyOn(store, 'login')
    login.mockRejectedValue(new ApiError(503, 'The database is temporarily unavailable.', 'DATABASE_UNAVAILABLE', undefined, 7))
    const wrapper = mountLogin()
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.find('[role="alert"]').text()).toBe('資料庫暫時無法使用，請於 7 秒後再試。')
    login.mockRejectedValue(new ApiError(503, 'The database is temporarily unavailable.', 'DATABASE_UNAVAILABLE'))
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
    expect(wrapper.find('[role="alert"]').text()).toBe('資料庫暫時無法使用，請稍後再試。')
    wrapper.unmount()
  })

  it.each([
    ['a refused sign-in', new ApiError(401, 'x', 'UNAUTHORIZED')],
    ['a rate-limited sign-in', new ApiError(429, 'x', 'TOO_MANY_REQUESTS', undefined, 3)],
    ['an unavailable database', new ApiError(503, 'x', 'DATABASE_UNAVAILABLE')],
    ['an unrecognised failure', new Error('boom')],
  ])('puts the focus on the error message after %s', async (_name, failure) => {
    vi.spyOn(useAuthStore(), 'login').mockRejectedValue(failure)
    const wrapper = mount(LoginView, { global: { plugins: [i18n] }, attachTo: document.body })
    try {
      await wrapper.find('form').trigger('submit.prevent')
      await new Promise((r) => setTimeout(r, 0))
      const alert = wrapper.find('[role="alert"]')
      expect(alert.attributes('tabindex')).toBe('-1')
      expect(document.activeElement).toBe(alert.element)
    } finally {
      wrapper.unmount()
    }
  })

  // ---- external-login failure redirected here by the API as /login?error=<code> ----

  it.each([
    ['external_login_failed', '外部登入失敗，請再試一次。'],
    ['external_login_denied', '外部登入已取消或遭拒絕。'],
    ['external_login_NoEmail', '外部帳號未提供電子郵件，無法登入。'],
    ['external_login_EmailNotVerified', '外部帳號的電子郵件尚未驗證，無法登入。'],
    ['external_login_DomainNotAllowed', '此電子郵件網域不在允許的範圍內。'],
    ['external_login_TenantNotAllowed', '此組織租用戶不在允許的範圍內。'],
    ['external_login_Inactive', '此帳號已停用，請聯絡管理者。'],
    ['external_login_SuperAdminNotAllowed', '此帳號未開放外部登入，請改用密碼登入或聯絡管理者。'],
  ])('shows the localized message for ?error=%s', async (code, message) => {
    route.query = { error: code }
    const wrapper = mountLogin()
    await wrapper.vm.$nextTick()
    expect(wrapper.find('[role="alert"]').text()).toBe(message)
  })

  it('shows the same messages in English', async () => {
    i18n.global.locale.value = 'en'
    route.query = { error: 'external_login_denied' }
    const wrapper = mountLogin()
    await wrapper.vm.$nextTick()
    expect(wrapper.find('[role="alert"]').text()).toBe('External sign-in was cancelled or refused.')
  })

  it('falls back to a generic message for an unknown ?error= code (even an inherited property name) and never echoes it', async () => {
    route.query = { error: 'constructor' }
    const wrapper = mountLogin()
    await wrapper.vm.$nextTick()
    expect(wrapper.find('[role="alert"]').text()).toBe('外部登入失敗，請再試一次。')
    expect(wrapper.html()).not.toContain('constructor')
  })

  it('removes the error query param after showing it so a refresh does not repeat it', async () => {
    route.query = { error: 'external_login_failed' }
    mountLogin()
    expect(replace).toHaveBeenCalledWith({ name: 'login' })
  })

  it('shows no alert and leaves the URL alone without ?error=', () => {
    const wrapper = mountLogin()
    expect(wrapper.find('[role="alert"]').exists()).toBe(false)
    expect(replace).not.toHaveBeenCalled()
  })

  it('hides the SSO button when oidc is disabled', () => {
    setProviders()
    const wrapper = mountLogin()
    expect(wrapper.find('[data-test="sso"]').exists()).toBe(false)
    expect(wrapper.find('[role="separator"]').exists()).toBe(false)
  })

  it('lets a long SSO provider name wrap inside the card', () => {
    setProviders(MS)
    const sso = mountLogin().get('[data-test="sso"]')
    expect(sso.classes()).toEqual(expect.arrayContaining(['h-auto', 'min-h-9', 'whitespace-normal']))
  })

  it('shows the SSO button and navigates on click when oidc is enabled', async () => {
    setProviders(MS)
    const original = window.location
    Object.defineProperty(window, 'location', { configurable: true, value: { href: '', origin: 'http://localhost' } })
    try {
      const wrapper = mountLogin()
      const sso = wrapper.find('[data-test="sso"]')
      expect(sso.exists()).toBe(true)
      await sso.trigger('click')
      expect(window.location.href).toBe('/api/auth/login/oidc/microsoft?returnUrl=/')
    } finally {
      Object.defineProperty(window, 'location', { configurable: true, value: original })
    }
  })

  it('ignores the click of a provider whose id the path helper refuses', async () => {
    setProviders({ id: '..', displayName: 'Broken', icon: null })
    const original = window.location
    Object.defineProperty(window, 'location', { configurable: true, value: { href: '', origin: 'http://localhost' } })
    try {
      const handled: unknown[] = []
      const wrapper = mount(LoginView, { global: { plugins: [i18n], config: { errorHandler: (e: unknown) => { handled.push(e) } } } })
      await wrapper.find('[data-test="sso"]').trigger('click')
      expect(handled).toEqual([])
      expect(window.location.href).toBe('')
    } finally {
      Object.defineProperty(window, 'location', { configurable: true, value: original })
    }
  })

  it('renders one stacked button per provider in config order with localized text', () => {
    setProviders(GOOGLE, MS)
    const w = mountLogin()
    const btns = w.findAll('[data-test="sso"]')
    expect(btns.map((b) => b.attributes('data-provider'))).toEqual(['google', 'microsoft'])
    expect(btns.map((b) => b.text())).toEqual(['使用 Google 登入', '使用 Microsoft 365 登入'])
    expect(btns.every((b) => b.classes().includes('w-full'))).toBe(true)
    expect(btns[0].element.parentElement).toBe(btns[1].element.parentElement)
    expect(btns[0].element.parentElement!.classList.contains('grid')).toBe(true)
  })

  it('uses the English template when the locale is en', () => {
    i18n.global.locale.value = 'en'
    setProviders(MS)
    expect(mountLogin().find('[data-test="sso"]').text()).toBe('Sign in with Microsoft 365')
  })

  it('draws each provider icon from the registry and falls back for an unknown one', () => {
    setProviders(MS, GOOGLE, { id: 'acme', displayName: 'Acme', icon: 'acme-logo' }, { id: 'bare', displayName: 'Bare', icon: '' })
    const btns = mountLogin().findAll('[data-test="sso"]')
    expect(btns.every((b) => b.find('svg').attributes('aria-hidden') === 'true')).toBe(true)
    expect(btns[0].findAll('rect')).toHaveLength(4)
    expect(btns[1].findAll('path')).toHaveLength(4)
    expect(btns[2].find('svg').classes()).toContain('lucide-key-round')
    expect(btns[3].find('svg').classes()).toContain('lucide-key-round')
  })

  it('falls back to the key icon when the API sends a null icon', () => {
    setProviders({ id: 'bare', displayName: 'Bare', icon: null })
    const btn = mountLogin().find('[data-test="sso"]')
    expect(btn.find('svg').classes()).toContain('lucide-key-round')
  })

  it('sends each button to its own provider with the same validated returnUrl', async () => {
    setProviders(MS, GOOGLE)
    route.query = { redirect: '/collections/article?page=2' }
    const original = window.location
    Object.defineProperty(window, 'location', { configurable: true, value: { href: '', origin: 'http://localhost' } })
    try {
      const btns = mountLogin().findAll('[data-test="sso"]')
      await btns[1].trigger('click')
      expect(window.location.href).toBe('/api/auth/login/oidc/google?returnUrl=/collections/article%3Fpage%3D2')
      await btns[0].trigger('click')
      expect(window.location.href).toBe('/api/auth/login/oidc/microsoft?returnUrl=/collections/article%3Fpage%3D2')
    } finally {
      Object.defineProperty(window, 'location', { configurable: true, value: original })
    }
  })

  it('renders the vendored input and the shared PasswordInput', () => {
    const w = mountLogin()
    // Two native inputs, both from ui/input: the email field and PasswordInput's inner control.
    expect(w.findAll('[data-slot="input"]')).toHaveLength(2)
    expect(w.findComponent({ name: 'PasswordInput' }).exists()).toBe(true)
    // Identity guard: a hand-rolled <button> would satisfy a role- or text-based check just as
    // well, so the assertion targets data-slot="button" — ui/button's own hook, which its
    // underlying reka Primitive renders unconditionally. Counting those hooks is therefore blind
    // to the rendered text but not to the rendered element. Without OIDC there are two: the submit
    // button and the PasswordInput toggle.
    expect(w.findAll('[data-slot="button"]')).toHaveLength(2)
  })

  it('renders one data-slot="button" hook per SSO provider on top of the two base ones', () => {
    setProviders(MS, GOOGLE)
    const w = mountLogin()
    // submit + two SSO + the PasswordInput toggle.
    expect(w.findAll('[data-slot="button"]')).toHaveLength(4)
  })

  it('keeps the label associations and forwards id/autocomplete/required through PasswordInput', () => {
    const w = mountLogin()
    // PasswordInput has inheritAttrs: false and forwards $attrs to the inner input, so `id`,
    // `autocomplete` and `required` reach the native control and the <label for> keeps working.
    expect(w.find('input[type="email"]').attributes('id')).toBe('lg-email')
    const pw = w.find('input[type="password"]')
    expect(pw.attributes('id')).toBe('lg-pw')
    expect(pw.attributes('autocomplete')).toBe('current-password')
    expect(pw.attributes('required')).toBeDefined()
  })

  it('types every in-form button so only the submit button submits', () => {
    setProviders(MS)
    const w = mountLogin()
    const types = w.findAll('form button').map((b) => b.attributes('type'))
    // ui/button injects no type and a bare <button> defaults to type="submit"; exactly one control
    // in this form may submit it. This also guards the SSO button and the PasswordInput toggle,
    // both of which live inside this <form>: either one silently losing its type="button" would
    // push this count to two.
    expect(types.filter((t) => t === 'submit')).toHaveLength(1)
    expect(types.every((t) => t === 'submit' || t === 'button')).toBe(true)
  })

  it('swaps the submit label while the request is in flight, then swaps back', async () => {
    const store = useAuthStore()
    let release!: () => void
    vi.spyOn(store, 'login').mockReturnValue(new Promise<void>((r) => { release = r }))
    const w = mountLogin()
    const submitBtn = () => w.find('button[type="submit"]')
    expect(submitBtn().text()).toBe('登入')
    await w.find('form').trigger('submit.prevent')
    // ui/button has no loading prop, so the in-flight state is a label swap plus :disabled.
    expect(submitBtn().text()).toBe('登入中…')
    expect(submitBtn().attributes('disabled')).toBeDefined()
    release()
    await new Promise((r) => setTimeout(r, 0))
    expect(submitBtn().text()).toBe('登入')
    expect(submitBtn().attributes('disabled')).toBeUndefined()
  })

  // ---- ?redirect= and the session-expired notice -------------------------------

  async function submitLogin() {
    const store = useAuthStore()
    vi.spyOn(store, 'login').mockResolvedValue()
    const wrapper = mountLogin()
    await wrapper.find('input[type="email"]').setValue('a@b.com')
    await wrapper.find('input[type="password"]').setValue('pw')
    await wrapper.find('form').trigger('submit.prevent')
    await new Promise((r) => setTimeout(r, 0))
  }

  it('returns to a same-origin ?redirect= path after password sign-in', async () => {
    route.query = { redirect: '/collections/article/5?tab=2' }
    await submitLogin()
    expect(push).toHaveBeenCalledWith('/collections/article/5?tab=2')
  })

  it.each([['//evil.example'], ['/' + BACKSLASH + 'evil.example'],['https://evil.example'], ['']])(
    'ignores the unsafe ?redirect=%j and lands on the dashboard',
    async (bad) => {
      route.query = { redirect: bad }
      await submitLogin()
      expect(push).toHaveBeenCalledWith({ name: 'dashboard' })
    },
  )

  it('passes the validated redirect to SSO as an encoded returnUrl', async () => {
    setProviders(MS)
    route.query = { redirect: '/collections/article?page=2&q=a' }
    const original = window.location
    Object.defineProperty(window, 'location', { configurable: true, value: { href: '', origin: 'http://localhost' } })
    try {
      const wrapper = mountLogin()
      await wrapper.find('[data-test="sso"]').trigger('click')
      expect(window.location.href).toBe('/api/auth/login/oidc/microsoft?returnUrl=/collections/article%3Fpage%3D2%26q%3Da')
    } finally {
      Object.defineProperty(window, 'location', { configurable: true, value: original })
    }
  })

  it('passes returnUrl=/ to SSO when the redirect is unsafe', async () => {
    setProviders(MS)
    route.query = { redirect: '//evil.example' }
    const original = window.location
    Object.defineProperty(window, 'location', { configurable: true, value: { href: '', origin: 'http://localhost' } })
    try {
      const wrapper = mountLogin()
      await wrapper.find('[data-test="sso"]').trigger('click')
      expect(window.location.href).toBe('/api/auth/login/oidc/microsoft?returnUrl=/')
    } finally {
      Object.defineProperty(window, 'location', { configurable: true, value: original })
    }
  })

  it('shows the session-expired notice for ?reason=expired and keeps the redirect in the URL', async () => {
    route.query = { reason: 'expired', redirect: '/collections/article/5' }
    const wrapper = mountLogin()
    await wrapper.vm.$nextTick()
    expect(wrapper.find('output.notice').text()).toBe('登入已逾時，請重新登入。')
    expect(wrapper.find('[role="alert"]').exists()).toBe(false)
    expect(replace).toHaveBeenCalledWith({ name: 'login', query: { redirect: '/collections/article/5' } })
  })

  it('shows the logout-incomplete notice for ?reason=logout-incomplete', async () => {
    route.query = { reason: 'logout-incomplete' }
    const wrapper = mountLogin()
    await wrapper.vm.$nextTick()
    expect(wrapper.find('output.notice').text()).toContain('伺服器未能確認')
    expect(replace).toHaveBeenCalledWith({ name: 'login' })
  })

  it('keeps the redirect when an ?error= code is cleared from the URL', () => {
    route.query = { error: 'external_login_failed', redirect: '/media' }
    mountLogin()
    expect(replace).toHaveBeenCalledWith({ name: 'login', query: { redirect: '/media' } })
  })

  it('shows no notice for an unknown ?reason= value', () => {
    route.query = { reason: 'whatever' }
    const wrapper = mountLogin()
    expect(wrapper.find('output.notice').exists()).toBe(false)
  })

  describe('interface language', () => {
    // reka-ui's Select portals its list; the stub keeps the options in the wrapper.
    const mountWithSelect = (options: { attachTo?: HTMLElement } = {}) => mount(LoginView, {
      global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
      ...options,
    })
    const combobox = (w: ReturnType<typeof mountWithSelect>) => w.find('[role="combobox"]')
    async function choose(w: ReturnType<typeof mountWithSelect>, label: string) {
      await combobox(w).trigger('pointerdown')
      await flushPromises()
      const option = w.findAll('[role="option"]').find((o) => o.text() === label)
      expect(option).toBeDefined()
      await option!.trigger('pointerup')
      await flushPromises()
    }
    const submitWith = async (w: ReturnType<typeof mountWithSelect>) => {
      await w.find('form').trigger('submit.prevent')
      await new Promise((r) => setTimeout(r, 0))
    }

    beforeEach(() => {
      localStorage.clear()
      useUiLocaleStore().apply('zh-TW')
    })

    it('offers one control named by lang.label when several languages are enabled', () => {
      const wrapper = mountWithSelect()
      try {
        const boxes = wrapper.findAll('[role="combobox"]')
        expect(boxes).toHaveLength(1)
        expect(boxes[0].attributes('aria-label')).toBe('介面語言')
        // Shown at every width: the top bar's hide-below-520px rule does not apply here.
        expect(boxes[0].classes()).not.toContain('[@media(max-width:520px)]:hidden')
      } finally {
        wrapper.unmount()
      }
    })

    it('offers no control with one enabled language', () => {
      useUiLocaleStore().enabled = ['zh-TW']
      const wrapper = mountWithSelect()
      try {
        expect(wrapper.find('[role="combobox"]').exists()).toBe(false)
      } finally {
        wrapper.unmount()
      }
    })

    it('comes after the form, so the form keeps the first tab stops', () => {
      const wrapper = mountWithSelect()
      try {
        const form = wrapper.find('form').element
        const box = combobox(wrapper).element
        expect(form.compareDocumentPosition(box) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
        expect(form.contains(box)).toBe(false)
      } finally {
        wrapper.unmount()
      }
    })

    it('saves the choice, changes the page text and keeps what was typed', async () => {
      const set = vi.spyOn(useUiLocaleStore(), 'set')
      const wrapper = mountWithSelect()
      try {
        await wrapper.find('input[type="email"]').setValue('a@b.com')
        await wrapper.find('input[type="password"]').setValue('secret')
        await choose(wrapper, 'English')
        expect(set).toHaveBeenCalledWith('en')
        expect(wrapper.find('button[type="submit"]').text()).toBe('Sign in')
        expect(wrapper.find('label[for="lg-email"]').text()).toBe('Email')
        expect((wrapper.find('input[type="email"]').element as HTMLInputElement).value).toBe('a@b.com')
        expect((wrapper.find('input[type="password"]').element as HTMLInputElement).value).toBe('secret')
      } finally {
        wrapper.unmount()
      }
    })

    it.each([
      ['wrong password', new ApiError(401, 'x', 'UNAUTHORIZED'), '電子郵件或密碼不正確。', 'Email or password is incorrect.'],
      ['a deactivated account', new ApiError(401, 'x', 'ACCOUNT_INACTIVE'), '此帳號已停用，請聯絡管理者。', 'This account has been deactivated. Please contact an administrator.'],
      ['too many attempts with a wait', new ApiError(429, 'x', 'TOO_MANY_REQUESTS', undefined, 45), '嘗試次數過多，請於 45 秒後再試。', 'Too many attempts. Please try again in 45 seconds.'],
      ['too many attempts without a wait', new ApiError(429, 'x', 'TOO_MANY_REQUESTS'), '嘗試次數過多，請稍後再試。', 'Too many attempts. Please try again later.'],
      ['an unavailable database with a wait', new ApiError(503, 'x', 'DATABASE_UNAVAILABLE', undefined, 7), '資料庫暫時無法使用，請於 7 秒後再試。', 'The database is temporarily unavailable. Please try again in 7 seconds.'],
      ['an unavailable database', new ApiError(503, 'x', 'DATABASE_UNAVAILABLE'), '資料庫暫時無法使用，請稍後再試。', 'The database is temporarily unavailable. Please try again later.'],
      ['an unrecognised failure', new Error('boom'), '登入失敗，請稍後再試。', 'Login failed. Please try again.'],
    ])('a message from %s changes language with the page', async (_name, failure, zh, en) => {
      vi.spyOn(useAuthStore(), 'login').mockRejectedValue(failure)
      const wrapper = mountWithSelect()
      try {
        await submitWith(wrapper)
        expect(wrapper.find('[role="alert"]').text()).toBe(zh)
        await choose(wrapper, 'English')
        expect(wrapper.find('[role="alert"]').text()).toBe(en)
        await choose(wrapper, '繁體中文')
        expect(wrapper.find('[role="alert"]').text()).toBe(zh)
      } finally {
        wrapper.unmount()
      }
    })

    it('shows the same message for a wrong password and an unknown account in either language', async () => {
      const wrapper = mountWithSelect()
      try {
        const texts: string[] = []
        for (const label of ['English', '繁體中文']) {
          await choose(wrapper, label)
          vi.spyOn(useAuthStore(), 'login').mockRejectedValue(new ApiError(401, 'Invalid credentials.', 'UNAUTHORIZED'))
          await submitWith(wrapper)
          texts.push(wrapper.find('[role="alert"]').text())
          vi.spyOn(useAuthStore(), 'login').mockRejectedValue(new ApiError(401, 'No such account.', 'UNAUTHORIZED'))
          await submitWith(wrapper)
          texts.push(wrapper.find('[role="alert"]').text())
        }
        expect(texts[0]).toBe(texts[1])
        expect(texts[2]).toBe(texts[3])
        expect(texts.join(' ')).not.toMatch(/Invalid credentials\.|No such account\./)
      } finally {
        wrapper.unmount()
      }
    })

    it('an SSO error from ?error= changes language with the page; an unknown code keeps the generic message', async () => {
      route.query = { error: 'external_login_denied' }
      const wrapper = mountWithSelect()
      try {
        await flushPromises()
        expect(wrapper.find('[role="alert"]').text()).toBe('外部登入已取消或遭拒絕。')
        await choose(wrapper, 'English')
        expect(wrapper.find('[role="alert"]').text()).toBe('External sign-in was cancelled or refused.')
      } finally {
        wrapper.unmount()
      }
      route.query = { error: 'nonsense' }
      const other = mountWithSelect()
      try {
        await flushPromises()
        await choose(other, 'English')
        expect(other.find('[role="alert"]').text()).toBe('External sign-in failed. Please try again.')
        expect(other.text()).not.toContain('nonsense')
      } finally {
        other.unmount()
      }
    })

    it.each([
      ['expired', '登入已逾時，請重新登入。', 'Your session has expired. Please sign in again.'],
    ])('the ?reason=%s notice changes language with the page', async (reason, zh, en) => {
      route.query = { reason }
      const wrapper = mountWithSelect()
      try {
        await flushPromises()
        expect(wrapper.find('output.notice').text()).toBe(zh)
        await choose(wrapper, 'English')
        expect(wrapper.find('output.notice').text()).toBe(en)
      } finally {
        wrapper.unmount()
      }
    })

    it('the logout-incomplete notice changes language with the page', async () => {
      route.query = { reason: 'logout-incomplete' }
      const wrapper = mountWithSelect()
      try {
        await flushPromises()
        const zh = wrapper.find('output.notice').text()
        await choose(wrapper, 'English')
        expect(wrapper.find('output.notice').text()).not.toBe(zh)
        expect(wrapper.find('output.notice').text()).toBe(i18n.global.t('user.logoutIncomplete'))
      } finally {
        wrapper.unmount()
      }
    })

    it('does not move the focus to the message again when only the language changes', async () => {
      vi.spyOn(useAuthStore(), 'login').mockRejectedValue(new ApiError(401, 'x', 'UNAUTHORIZED'))
      const wrapper = mountWithSelect({ attachTo: document.body })
      try {
        await submitWith(wrapper)
        const alert = wrapper.find('[role="alert"]').element as HTMLElement
        expect(document.activeElement).toBe(alert)
        const focus = vi.spyOn(alert, 'focus')
        const email = wrapper.find('input[type="email"]').element as HTMLInputElement
        email.focus()
        await choose(wrapper, 'English')
        expect(focus).not.toHaveBeenCalled()
        expect(document.activeElement).not.toBe(alert)
      } finally {
        wrapper.unmount()
      }
    })

    it('leaves the focus in an open language list when a sign-in fails', async () => {
      vi.spyOn(useAuthStore(), 'login').mockRejectedValue(new ApiError(401, 'x', 'UNAUTHORIZED'))
      const wrapper = mountWithSelect({ attachTo: document.body })
      try {
        await combobox(wrapper).trigger('pointerdown')
        await flushPromises()
        expect(combobox(wrapper).attributes('aria-expanded')).toBe('true')
        const focus = vi.spyOn(HTMLElement.prototype, 'focus')
        await submitWith(wrapper)
        expect(wrapper.find('[role="alert"]').exists()).toBe(true)
        expect(focus.mock.contexts).not.toContain(wrapper.find('[role="alert"]').element)
      } finally {
        wrapper.unmount()
      }
    })

    it('gives the message the focus when the language list closes after a sign-in failed behind it', async () => {
      vi.spyOn(useAuthStore(), 'login').mockRejectedValue(new ApiError(401, 'x', 'UNAUTHORIZED'))
      const wrapper = mountWithSelect({ attachTo: document.body })
      try {
        await combobox(wrapper).trigger('pointerdown')
        await flushPromises()
        await submitWith(wrapper)
        const alert = wrapper.find('[role="alert"]').element as HTMLElement
        expect(document.activeElement).not.toBe(alert)
        await choose(wrapper, 'English')
        await flushPromises()
        expect(document.activeElement).toBe(alert)
      } finally {
        wrapper.unmount()
      }
    })

    it('a language chosen while a sign-in is running does not cancel it', async () => {
      let release!: () => void
      const login = vi.spyOn(useAuthStore(), 'login').mockImplementation(() => new Promise<void>((r) => { release = r }))
      const wrapper = mountWithSelect()
      try {
        await wrapper.find('form').trigger('submit.prevent')
        await choose(wrapper, 'English')
        expect(wrapper.find('button[type="submit"]').text()).toBe('Signing in…')
        release()
        await new Promise((r) => setTimeout(r, 0))
        expect(login).toHaveBeenCalledTimes(1)
        expect(push).toHaveBeenCalledWith({ name: 'dashboard' })
      } finally {
        wrapper.unmount()
      }
    })
  })
})
