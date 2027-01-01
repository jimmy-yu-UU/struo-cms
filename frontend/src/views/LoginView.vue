<script setup lang="ts">
import { computed, nextTick, onMounted, ref, useTemplateRef, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import { storeToRefs } from 'pinia'
import { Input } from '@/components/ui/input'
import { Button } from '@/components/ui/button'
import PasswordInput from '@/components/form/PasswordInput.vue'
import { useAuthStore, SessionNotKeptError } from '../stores/authStore'
import { useAppConfigStore } from '../stores/appConfigStore'
import { apiClient, ApiError } from '../api/apiClient'
import { fixedMessageFor } from '../api/errorCodeMessage'
import { apiPath, withRawQuery } from '../api/apiPath'
import { tooManyRequestsMessage, type LocalizedMessage } from '@/lib/apiErrorMessage'
import { encodeRedirectParam, safeRedirect, ssoReturnUrl } from '@/lib/safeRedirect'
import { resolveSsoIcon } from '@/lib/ssoIcons'
import { navigationCompleted } from '@/lib/navigation'
import BrandMark from '../components/shell/BrandMark.vue'
import UiLanguageSwitcher from '../components/shell/UiLanguageSwitcher.vue'

const email = ref('')
const password = ref('')
// What to say, not the sentence: the text is worded on every render, so it follows the interface
// language when that changes while the message is on screen.
const error = ref<LocalizedMessage | null>(null)
const notice = ref<LocalizedMessage | null>(null)
const submitting = ref(false)
// True while the language list is open: a failed sign-in leaves the focus in it.
const languageOpen = ref(false)
const errorEl = useTemplateRef<HTMLElement>('alertEl')
// Signed in, but no page could be opened: signing in again would only repeat the request.
const signedIn = ref(false)

const auth = useAuthStore()
const router = useRouter()
const route = useRoute()
const { t } = useI18n()
const appConfig = useAppConfigStore()
const { brandName, oidcProviders } = storeToRefs(appConfig)

// Read once: clearing the notice params below rewrites the query, and sign-in must still return here.
const redirectTarget = safeRedirect(route.query.redirect)

const submitLabel = computed(() => (submitting.value ? t('login.submitting') : t('login.submit')))
const worded = (message: LocalizedMessage | null): string => (message ? t(message.key, message.params ?? {}) : '')
const errorText = computed(() => worded(error.value))
const noticeText = computed(() => worded(notice.value))

async function onSubmit() {
  if (submitting.value || signedIn.value) return
  error.value = null
  submitting.value = true
  try {
    await auth.login(email.value, password.value)
  } catch (e) {
    await showError(loginErrorMessage(e))
    submitting.value = false
    return
  }
  // Held until the (lazily loaded) page has settled, so a second submit cannot sign in again.
  try {
    await openApp()
  } finally {
    submitting.value = false
  }
}

// A navigation that does not complete is not a failed sign-in: the dashboard is tried next, and when
// no page opens the form stays closed with a message.
async function openApp(): Promise<void> {
  if (await navigationCompleted(() => router.push(redirectTarget ?? { name: 'dashboard' }))) return
  signedIn.value = true
  if (await navigationCompleted(() => router.replace({ name: 'dashboard' }))) return
  await showError({ key: 'login.signedInNotOpened' })
}

// The submit button is disabled while the request runs, which drops the focus onto the page; the
// message is where it lands once the failure is shown. Only a message that appears takes the focus: a change
// of interface language rewords the one on screen and leaves the focus where the person put it. While the
// language list is open it keeps the focus, and the message takes it when the list closes: it sits behind
// the list, where a screen reader does not announce it.
let focusMessageWhenListCloses = false

async function showError(message: LocalizedMessage): Promise<void> {
  error.value = message
  await nextTick()
  if (languageOpen.value) focusMessageWhenListCloses = true
  else errorEl.value?.focus()
}

watch(languageOpen, async (open) => {
  if (open || !focusMessageWhenListCloses) return
  focusMessageWhenListCloses = false
  await nextTick()
  errorEl.value?.focus()
})

// The server's prose is English-only and deliberately vague, so it is never displayed: map the
// machine-readable code to a localized sentence and keep the server message as a last resort.
// UNAUTHORIZED covers both "wrong password" and "no such account" — that pair must stay
// indistinguishable (the account-enumeration surface), so they share one message here by design;
// a future maintainer should not "improve" this by splitting them back apart.
function loginErrorMessage(e: unknown): LocalizedMessage {
  if (e instanceof SessionNotKeptError) return { key: 'login.sessionNotKept' }
  if (!(e instanceof ApiError)) return { key: 'login.failed' }
  switch (e.code) {
    case 'UNAUTHORIZED': return { key: 'login.invalidCredentials' }
    case 'ACCOUNT_INACTIVE': return { key: 'login.accountInactive' }
    case 'DATABASE_UNAVAILABLE': return fixedMessageFor(e.code, e.retryAfterSeconds) ?? { key: 'login.failed' }
    case 'TOO_MANY_REQUESTS': return tooManyRequestsMessage(e)
    default: return { key: 'login.failed' }
  }
}

// The API ends a failed or refused external sign-in with /login?error=<code>. The code is looked up,
// never displayed: an unknown value gets the generic message. Inactive reuses the password-login text.
const SSO_ERROR_KEYS: Record<string, string> = {
  external_login_failed: 'login.ssoFailed',
  external_login_denied: 'login.ssoDenied',
  external_login_NoEmail: 'login.ssoNoEmail',
  external_login_EmailNotVerified: 'login.ssoEmailNotVerified',
  external_login_DomainNotAllowed: 'login.ssoDomainNotAllowed',
  external_login_TenantNotAllowed: 'login.ssoTenantNotAllowed',
  external_login_SuperAdminNotAllowed: 'login.ssoSuperAdminNotAllowed',
  external_login_Inactive: 'login.accountInactive',
}

// Why the browser was sent here: ?reason=expired after a 401 ended a signed-in session,
// ?reason=logout-incomplete when the server could not confirm a sign-out. Unknown values are ignored.
const REASON_NOTICE_KEYS: Record<string, string> = {
  expired: 'login.sessionExpired',
  'logout-incomplete': 'user.logoutIncomplete',
}

function showReasonNotice(): boolean {
  const reason = route.query.reason
  if (typeof reason !== 'string' || !Object.hasOwn(REASON_NOTICE_KEYS, reason)) return false
  notice.value = { key: REASON_NOTICE_KEYS[reason] }
  return true
}

onMounted(() => {
  const code = route.query.error
  const hasReason = showReasonNotice()
  if (code === undefined && !hasReason) return
  if (code !== undefined) {
    const key = typeof code === 'string' && Object.hasOwn(SSO_ERROR_KEYS, code) ? SSO_ERROR_KEYS[code] : undefined
    error.value = { key: key ?? 'login.ssoFailed' }
  }
  // Drop the one-shot params so a refresh does not show the message again; the redirect stays.
  void router.replace(redirectTarget ? { name: 'login', query: { redirect: redirectTarget } } : { name: 'login' })
})

function onSso(providerId: string) {
  let target: string
  try {
    target = apiClient.urlFor(apiPath('auth', 'login', 'oidc', providerId))
  } catch {
    // An id the path helper refuses names no provider endpoint: the click does nothing.
    return
  }
  const returnUrl = encodeRedirectParam(ssoReturnUrl(apiClient.urlFor(''), redirectTarget ?? '/', window.location.origin))
  window.location.href = withRawQuery(target, `returnUrl=${returnUrl}`)
}
</script>

<template>
  <div class="login-wrap">
    <div class="login-card rounded-xl">
      <div class="brand">
        <BrandMark />
        <b>{{ brandName }}</b>
        <span class="text-xs font-medium text-muted-foreground">{{ t('login.subtitle') }}</span>
      </div>

      <form class="login-form" @submit.prevent="onSubmit">
        <div class="field">
          <label for="lg-email" class="text-xs font-medium text-muted-foreground">{{ t('login.email') }}</label>
          <Input
            id="lg-email"
            v-model="email"
            type="email"
            autocomplete="username"
            required
            autofocus
          />
        </div>

        <div class="field">
          <label for="lg-pw" class="text-xs font-medium text-muted-foreground">{{ t('login.password') }}</label>
          <!-- No class here: PasswordInput has inheritAttrs: false, so a class would land on the
               inner input rather than the wrapper the show/hide toggle positions against. The
               wrapper is a block div in a grid cell and the vendored input is already w-full, so
               nothing is needed. id/autocomplete/required do reach the native input via $attrs. -->
          <PasswordInput
            id="lg-pw"
            v-model="password"
            autocomplete="current-password"
            required
          />
        </div>

        <Button type="submit" class="w-full" :disabled="submitting || signedIn">{{ submitLabel }}</Button>

        <output v-if="noticeText" class="notice block text-muted-foreground">{{ noticeText }}</output>
        <p v-if="errorText" ref="alertEl" class="error" role="alert" tabindex="-1">{{ errorText }}</p>

        <template v-if="oidcProviders.length > 0">
          <div class="divider text-muted-foreground" role="separator" :aria-label="t('login.or')">{{ t('login.or') }}</div>
          <div class="grid grid-cols-[minmax(0,1fr)] gap-2">
            <Button
              v-for="provider in oidcProviders"
              :key="provider.id"
              type="button"
              variant="secondary"
              class="sso-btn h-auto min-h-9 w-full whitespace-normal"
              data-test="sso"
              :data-provider="provider.id"
              @click="onSso(provider.id)"
            >
              <component :is="resolveSsoIcon(provider.icon)" class="size-[17px]" />
              <span>{{ t('login.ssoProvider', { name: provider.displayName }) }}</span>
            </Button>
          </div>
        </template>
      </form>
    </div>
    <div class="login-language">
      <div class="login-language-control">
        <UiLanguageSwitcher always @open-change="languageOpen = $event" />
      </div>
    </div>
  </div>
</template>

<style scoped>
.login-wrap {
  min-height: 100dvh;
  display: flex;
  flex-direction: column;
  align-items: center;
  padding: 24px;
  background: var(--bg);
}
/* An empty space above and the language control below share what the card leaves over, so the card
   stays centred. The control never shrinks below its own height: a window too short for both lifts the
   card only as far as needed, and then the page scrolls. */
.login-wrap::before {
  content: '';
  flex: 1 1 0;
}
.login-language {
  flex: 1 1 0;
}
.login-language-control {
  padding-top: 16px;
}
.login-card {
  flex: none;
  width: min(420px, 100%);
  padding: 40px 36px 32px;
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 26px;
  background: var(--surface);
  border: 1px solid var(--border);
  box-shadow: var(--shadow-2);
}
.brand {
  display: flex;
  align-items: center;
  justify-content: center;
  gap: 10px;
}
.brand b {
  font-size: 1.05rem;
  letter-spacing: -0.01em;
  color: var(--fg);
}
.login-form {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 18px;
}
.field {
  display: grid;
  grid-template-columns: minmax(0, 1fr);
  gap: 6px;
}
.divider {
  display: flex;
  align-items: center;
  gap: 14px;
  font-size: 0.8rem;
  white-space: nowrap;
}
.divider::before,
.divider::after {
  content: '';
  flex: 1;
  height: 1px;
  background: var(--border);
}
.notice {
  font-size: 0.85rem;
  margin: 0;
}
.error {
  color: var(--danger);
  font-size: 0.85rem;
  margin: 0;
}
</style>
