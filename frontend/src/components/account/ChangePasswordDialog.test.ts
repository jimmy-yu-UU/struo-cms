import { beforeEach, describe, expect, it, vi } from 'vitest'
import { flushPromises, mount } from '@vue/test-utils'
import { createPinia, setActivePinia } from 'pinia'
import { createI18n } from 'vue-i18n'
import ChangePasswordDialog from './ChangePasswordDialog.vue'
import { usersApi } from '@/api/usersApi'
import { ApiError } from '@/api/apiClient'
import { useAuthStore } from '@/stores/authStore'
import { useAppConfigStore } from '@/stores/appConfigStore'
import en from '@/locales/en'
import zhTW from '@/locales/zh-TW'

// Mocked the same way MediaDetailDialog.test.ts mocks it: useToast's real backend is vue-sonner,
// which has no jsdom-friendly surface worth exercising here -- only the { severity, summary }
// shape this component hands it matters.
const toastAdd = vi.fn()
vi.mock('@/composables/useToast', () => ({ useToast: () => ({ add: toastAdd }) }))

const i18n = createI18n({ legacy: false, locale: 'en', fallbackLocale: 'en', messages: { en } })

// Mirrors vue-i18n's own {token} interpolation well enough to build the exact expected string from
// the real locale module, so these assertions fail if en.ts's wording changes without also breaking
// if the {min}/{seconds} placeholder happens to move around in the sentence.
function interpolate(template: string, params: Record<string, unknown>): string {
  return template.replace(/\{(\w+)\}/g, (_, key: string) => String(params[key]))
}

function mountDialog(targetUserId: string) {
  return mount(ChangePasswordDialog, {
    props: { open: true, targetUserId },
    global: {
      plugins: [i18n],
      // reka's DialogPortal is itself named Teleport and collides with VTU's own `teleport` stub,
      // which would otherwise drop the whole dialog body -- same fix as MediaDetailDialog.test.ts.
      stubs: { teleport: true },
      renderStubDefaultSlot: true,
    },
  })
}

// The DOM order of the password <input>s is stable and asserted on directly (current, then new,
// then confirm, current only present in self mode) rather than by some other selector, matching the
// index-based convention MediaDetailDialog.test.ts already uses for its own Input fields.
async function fillAndSubmit(w: ReturnType<typeof mountDialog>, values: string[]): Promise<void> {
  const inputs = w.findAll('input')
  for (let i = 0; i < values.length; i++) await inputs[i].setValue(values[i])
  await w.get('form').trigger('submit')
  await flushPromises()
}

describe('ChangePasswordDialog', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    toastAdd.mockClear()
    const auth = useAuthStore()
    auth.user = { id: 'self-id', isSuperAdmin: false, permissions: {} }
    Object.defineProperty(navigator, 'clipboard', {
      value: { writeText: vi.fn().mockResolvedValue(undefined) },
      configurable: true,
    })
  })

  it('tells the user that a password change revokes the API token, in both modes', async () => {
    const self = mountDialog('self-id')
    await flushPromises()
    expect(self.text()).toContain(en.password.tokenRevokeNoteSelf)
    const other = mountDialog('someone-else')
    await flushPromises()
    expect(other.text()).toContain(en.password.tokenRevokeNote)
  })

  it('asks for the current password when the target is the signed-in user', async () => {
    const w = mountDialog('self-id')
    await flushPromises()
    const inputs = w.findAll('input')
    expect(inputs).toHaveLength(3)
    expect(inputs[0].attributes('autocomplete')).toBe('current-password')
    expect(w.text()).toContain(en.password.current)
  })

  it('associates every password label with its input by id', async () => {
    const w = mountDialog('self-id')
    await flushPromises()
    for (const [id, autocomplete] of [['cpd-current', 'current-password'], ['cpd-new', 'new-password'], ['cpd-confirm', 'new-password']] as const) {
      const input = w.find(`input#${id}`)
      expect(input.exists()).toBe(true)
      expect(input.attributes('autocomplete')).toBe(autocomplete)
      expect(w.find(`label[for="${id}"]`).exists()).toBe(true)
    }
  })

  it('keeps each password toggle out of its label and names it itself', async () => {
    const w = mountDialog('self-id')
    await flushPromises()
    for (const id of ['cpd-current', 'cpd-new', 'cpd-confirm']) {
      const label = w.get(`label[for="${id}"]`)
      expect(label.findAll('button, input')).toHaveLength(0)
      const input = w.get(`input#${id}`)
      const toggle = input.element.parentElement!.querySelector('button')!
      expect(toggle.getAttribute('aria-label')).toBe(en.login.showPassword)
      expect(toggle.closest('label')).toBeNull()
    }
  })

  it('asks for the current password when a super-admin opens their own row (isSelf never consults isSuperAdmin)', async () => {
    const auth = useAuthStore()
    auth.user = { id: 'self-id', isSuperAdmin: true, permissions: {} }
    const w = mountDialog('self-id')
    await flushPromises()
    const inputs = w.findAll('input')
    expect(inputs).toHaveLength(3)
    expect(inputs[0].attributes('autocomplete')).toBe('current-password')
    expect(w.text()).toContain(en.password.current)
  })

  it('does not ask for the current password when the target is someone else', async () => {
    const w = mountDialog('other-id')
    await flushPromises()
    const inputs = w.findAll('input')
    expect(inputs).toHaveLength(2)
    expect(inputs.some((i) => i.attributes('autocomplete') === 'current-password')).toBe(false)
    const buttons = w.findAll('button')
    expect(buttons.some((b) => b.text() === en.password.generate)).toBe(true)
  })

  it('blocks submit in self mode when the current password is left blank', async () => {
    // The endpoint rate-limits per authenticated user and treats a blank currentPassword
    // identically to a wrong one, so this must be caught locally rather than spent as one of a
    // small number of attempts.
    const spy = vi.spyOn(usersApi, 'changePassword')
    const w = mountDialog('self-id')
    await flushPromises()
    await fillAndSubmit(w, ['', 'newpassword1', 'newpassword1'])
    expect(spy).not.toHaveBeenCalled()
    expect(w.text()).toContain(en.password.currentRequired)
  })

  it('blocks submit when the two new-password fields differ', async () => {
    const spy = vi.spyOn(usersApi, 'changePassword')
    const w = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(w, ['abcdefgh', 'abcdefgi'])
    expect(spy).not.toHaveBeenCalled()
    expect(w.text()).toContain(en.password.mismatch)
  })

  it('blocks submit when the new password is shorter than passwordMinLength', async () => {
    const appConfig = useAppConfigStore()
    appConfig.passwordMinLength = 12
    const spy = vi.spyOn(usersApi, 'changePassword')
    const w = mountDialog('other-id')
    await flushPromises()
    const eleven = 'a'.repeat(11)
    await fillAndSubmit(w, [eleven, eleven])
    expect(spy).not.toHaveBeenCalled()
    expect(w.text()).toContain(interpolate(en.password.tooShort, { min: 12 }))
  })

  it('sends currentPassword in self mode and omits it in admin mode', async () => {
    const spy = vi.spyOn(usersApi, 'changePassword').mockResolvedValue(undefined)

    const wSelf = mountDialog('self-id')
    await flushPromises()
    await fillAndSubmit(wSelf, ['oldpassword1', 'newpassword1', 'newpassword1'])
    expect(spy).toHaveBeenCalledTimes(1)
    expect(spy.mock.calls[0][0]).toBe('self-id')
    // toStrictEqual (unlike toEqual/toHaveBeenCalledWith's non-strict `equals`) treats a key that is
    // absent as different from one present with value undefined, so this also proves currentPassword
    // is really there, not merely tolerated.
    expect(spy.mock.calls[0][1]).toStrictEqual({ newPassword: 'newpassword1', currentPassword: 'oldpassword1' })
    wSelf.unmount()

    spy.mockClear()
    const wAdmin = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(wAdmin, ['newpassword1', 'newpassword1'])
    expect(spy).toHaveBeenCalledTimes(1)
    const adminBody = spy.mock.calls[0][1]
    expect('currentPassword' in adminBody).toBe(false)
    expect(adminBody).toStrictEqual({ newPassword: 'newpassword1' })
  })

  it('puts INVALID_CURRENT_PASSWORD on the current-password field, not in a toast', async () => {
    vi.spyOn(usersApi, 'changePassword').mockRejectedValue(new ApiError(400, 'x', 'INVALID_CURRENT_PASSWORD'))
    const w = mountDialog('self-id')
    await flushPromises()
    await fillAndSubmit(w, ['wrongcurrent', 'newpassword1', 'newpassword1'])
    expect(w.text()).toContain(en.password.invalidCurrent)
    expect(toastAdd).not.toHaveBeenCalled()
  })

  it('puts a policy BAD_USER_INPUT on the new-password field', async () => {
    // BAD_USER_INPUT covers every PasswordPolicy.Validate rejection, not only "too short" -- e.g. a
    // too-long password, whose MaxLength policy value is deliberately never published to this
    // client (see PasswordPolicy.cs), so the server's own message is the only place that reason
    // lives. Asserting a fixed "too short" cause here regardless of the server's actual message
    // would be exactly the defect this test exists to catch: a wrong message next to a too-long
    // password. The field must show the server's own e.message, not a hardcoded assumed cause.
    const serverMessage = 'Password must be at most 128 characters.'
    vi.spyOn(usersApi, 'changePassword').mockRejectedValue(new ApiError(400, serverMessage, 'BAD_USER_INPUT'))
    const w = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(w, ['newpassword1', 'newpassword1'])
    expect(w.find('[role="alert"]').exists()).toBe(true)
    expect(w.text()).toContain(serverMessage)
    expect(toastAdd).not.toHaveBeenCalled()
  })

  it('falls back to the composed too-short message on a BAD_USER_INPUT with no server message', async () => {
    vi.spyOn(usersApi, 'changePassword').mockRejectedValue(new ApiError(400, '', 'BAD_USER_INPUT'))
    const w = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(w, ['newpassword1', 'newpassword1'])
    expect(w.text()).toContain(interpolate(en.password.tooShort, { min: 8 }))
  })

  it('shows NO_LOCAL_PASSWORD, FORBIDDEN and NOT_FOUND as toasts', async () => {
    const cases: Array<[string, string]> = [
      ['NO_LOCAL_PASSWORD', en.password.noLocalPassword],
      ['FORBIDDEN', en.password.forbidden],
      ['NOT_FOUND', en.password.notFound],
    ]
    for (const [code, message] of cases) {
      toastAdd.mockClear()
      vi.spyOn(usersApi, 'changePassword').mockRejectedValueOnce(new ApiError(400, 'x', code))
      const w = mountDialog('other-id')
      await flushPromises()
      await fillAndSubmit(w, ['newpassword1', 'newpassword1'])
      expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: message }))
      w.unmount()
    }
  })

  it('adds the trace id to the toast of a server fault', async () => {
    vi.spyOn(usersApi, 'changePassword').mockRejectedValue(new ApiError(500, 'x', 'INTERNAL_SERVER_ERROR', undefined, undefined, 'abc123'))
    const w = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(w, ['newpassword1', 'newpassword1'])
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ summary: en.password.failed, detail: 'Trace ID: abc123' }))
  })

  it('shows the wait time on a 429', async () => {
    vi.spyOn(usersApi, 'changePassword').mockRejectedValue(new ApiError(429, 'x', 'TOO_MANY_REQUESTS', undefined, 30))
    const w = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(w, ['newpassword1', 'newpassword1'])
    const expected = interpolate(en.errors.tooManyRequestsWithWait, { seconds: 30 })
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: expected }))
  })

  it('generates a password into the field and copies it to the clipboard', async () => {
    const w = mountDialog('other-id')
    await flushPromises()
    const generateButton = w.findAll('button').find((b) => b.text() === en.password.generate)
    expect(generateButton).toBeTruthy()
    await generateButton!.trigger('click')
    await flushPromises()
    const inputs = w.findAll('input')
    const newValue = (inputs[0].element as HTMLInputElement).value
    expect(newValue.length).toBeGreaterThanOrEqual(20)
    expect((inputs[1].element as HTMLInputElement).value).toBe(newValue)
    expect(navigator.clipboard.writeText).toHaveBeenCalledWith(newValue)
  })

  it('resets fields and errors when the dialog closes and reopens', async () => {
    // Named global constraint of this slice, and two later tasks mount this dialog -- a stale
    // attempt (typed passwords, a shown field error) must never survive a close/reopen cycle.
    vi.spyOn(usersApi, 'changePassword').mockRejectedValue(new ApiError(400, 'x', 'INVALID_CURRENT_PASSWORD'))
    const w = mountDialog('self-id')
    await flushPromises()
    await fillAndSubmit(w, ['wrongcurrent', 'newpassword1', 'newpassword1'])
    expect(w.text()).toContain(en.password.invalidCurrent)

    await w.setProps({ open: false })
    await w.setProps({ open: true })
    await flushPromises()

    const inputs = w.findAll('input')
    expect(inputs.map((i) => (i.element as HTMLInputElement).value)).toEqual(['', '', ''])
    expect(w.text()).not.toContain(en.password.invalidCurrent)
  })

  it('shows a toast when the clipboard write rejects, instead of failing silently', async () => {
    vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValue(new Error('denied'))
    const w = mountDialog('other-id')
    await flushPromises()
    const generateButton = w.findAll('button').find((b) => b.text() === en.password.generate)!
    await generateButton.trigger('click')
    await flushPromises()
    expect(toastAdd).toHaveBeenCalledWith(expect.objectContaining({ severity: 'error', summary: en.password.copyFailed }))
  })

  // reka points DialogContent's aria-describedby at a DialogDescription id whether or not one is
  // rendered, and warns on mount when nothing in the document carries that id -- so the warning is
  // not cosmetic: without a description, assistive tech follows a dangling reference. This dialog
  // is the one case where a description already existed (resetDescription, for the
  // admin-reset path) -- it was still v-if="!isSelf", so the self path (targetUserId === the
  // signed-in user, the default case in beforeEach) rendered no description at all and warned.
  //
  // Mounted attached, unlike every other test in this file, and that is load-bearing: reka resolves
  // the id with document.getElementById, which cannot see a detached wrapper. Mounted the usual way
  // this assertion fails whether or not the description exists, so it would prove nothing.
  it('renders a description in self mode too, so reka does not warn about a dangling aria-describedby', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    const container = document.body.appendChild(document.createElement('div'))
    const w = mount(ChangePasswordDialog, {
      props: { open: true, targetUserId: 'self-id' },
      global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
      attachTo: container,
    })
    await flushPromises()
    const messages = warn.mock.calls.map((c) => c.map(String).join(' '))
    expect(messages.filter((m) => m.includes('Missing `Description`'))).toEqual([])
    w.unmount()
    container.remove()
  })

  // The admin-reset path's own DialogDescription (resetDescription) had never been checked
  // against reka's actual warning under an attached mount -- this closes
  // that gap for the other branch of the v-if/v-else pair.
  it('renders a description in admin-reset mode too, so reka does not warn about a dangling aria-describedby', async () => {
    const warn = vi.spyOn(console, 'warn').mockImplementation(() => {})
    const container = document.body.appendChild(document.createElement('div'))
    const w = mount(ChangePasswordDialog, {
      props: { open: true, targetUserId: 'other-id' },
      global: { plugins: [i18n], stubs: { teleport: true }, renderStubDefaultSlot: true },
      attachTo: container,
    })
    await flushPromises()
    const messages = warn.mock.calls.map((c) => c.map(String).join(' '))
    expect(messages.filter((m) => m.includes('Missing `Description`'))).toEqual([])
    w.unmount()
    container.remove()
  })
})

describe('ChangePasswordDialog under zh-TW', () => {
  const i18nZh = createI18n({ legacy: false, locale: 'zh-TW', fallbackLocale: 'en', messages: { en, 'zh-TW': zhTW } })

  function mountZh(targetUserId: string) {
    return mount(ChangePasswordDialog, {
      props: { open: true, targetUserId },
      global: { plugins: [i18nZh], stubs: { teleport: true }, renderStubDefaultSlot: true },
    })
  }

  beforeEach(() => {
    setActivePinia(createPinia())
    vi.restoreAllMocks()
    toastAdd.mockClear()
    useAuthStore().user = { id: 'self-id', isSuperAdmin: false, permissions: {} }
  })

  it('names the API access token in Chinese in the dialog notes and never mentions sessions', async () => {
    const other = mountZh('other-id')
    await flushPromises()
    expect(other.text()).toContain('變更密碼會撤銷此使用者的 API 存取權杖。')
    const self = mountZh('self-id')
    await flushPromises()
    expect(self.text()).toContain('變更密碼會撤銷您的 API 存取權杖。')
    for (const text of [zhTW.password.changed, zhTW.password.changedSelf, en.password.changed, en.password.changedSelf]) {
      expect(text.toLowerCase()).not.toContain('session')
      expect(text).not.toContain('工作階段')
    }
  })

  it('has the English success sentences for both variants', async () => {
    vi.spyOn(usersApi, 'changePassword').mockResolvedValue(undefined)
    const other = mountDialog('other-id')
    await flushPromises()
    await fillAndSubmit(other, ['newpassword1', 'newpassword1'])
    expect(toastAdd).toHaveBeenLastCalledWith(expect.objectContaining({ summary: en.password.changed }))
    const self = mountDialog('self-id')
    await flushPromises()
    await fillAndSubmit(self, ['oldpassword1', 'newpassword1', 'newpassword1'])
    expect(toastAdd).toHaveBeenLastCalledWith(expect.objectContaining({ summary: en.password.changedSelf }))
    expect(en.password.changed).not.toBe(en.password.changedSelf)
  })

  it('clears the typed passwords as soon as the dialog closes', async () => {
    const w = mountDialog('u2')
    const inputs = w.findAll('input')
    for (let i = 0; i < inputs.length; i++) await inputs[i].setValue('secret-value-123')
    const vm = w.vm as unknown as { currentPassword: string; newPassword: string; confirmPassword: string }
    expect(vm.newPassword).toBe('secret-value-123')
    await w.setProps({ open: false })
    expect([vm.currentPassword, vm.newPassword, vm.confirmPassword]).toEqual(['', '', ''])
  })
})
