<script setup lang="ts">
import { computed, ref } from 'vue'
import { useI18n } from 'vue-i18n'
import { useMediaQuery } from '@vueuse/core'
import { useRouter } from 'vue-router'
import { KeyRound, LogOut, User } from '@lucide/vue'
import {
  DropdownMenu, DropdownMenuContent, DropdownMenuItem,
  DropdownMenuLabel, DropdownMenuRadioGroup, DropdownMenuRadioItem, DropdownMenuSeparator, DropdownMenuTrigger,
} from '@/components/ui/dropdown-menu'
import { useUiLanguageOptions } from '@/composables/useUiLanguageOptions'
import ChangePasswordDialog from '@/components/account/ChangePasswordDialog.vue'
import { useAuthStore } from '@/stores/authStore'
import { resetSessionStores } from '@/stores/resetSessionStores'

const auth = useAuthStore()
const router = useRouter()
const { t } = useI18n()

const { options: languageOptions, switchable: languageSwitchable, current: currentLanguage, choose: chooseLanguage } =
  useUiLanguageOptions()

// The top bar's language select is hidden at this width and below; the menu offers the choice instead.
const phoneWidth = useMediaQuery('(max-width: 520px)')

const passwordDialogOpen = ref(false)

const roleLabel = computed(() => (auth.user?.isSuperAdmin ? t('user.superAdmin') : t('user.member')))
const displayName = computed(() => auth.user?.name || auth.user?.email || roleLabel.value)

async function onLogout(): Promise<void> {
  // Always ends on the login page: a failed server-side sign-out is reported there (the toaster
  // lives in the app shell and is gone by then), not trapped in.
  let incomplete = false
  try {
    await auth.logout()
  } catch {
    incomplete = true
  }
  try {
    await router.push(incomplete ? { name: 'login', query: { reason: 'logout-incomplete' } } : { name: 'login' })
  } finally {
    resetSessionStores()
    auth.endLogout()
  }
}
</script>

<template>
  <DropdownMenu>
    <DropdownMenuTrigger as-child>
      <button
        type="button"
        class="flex items-center gap-2.5 rounded-full py-1 pl-1 pr-2.5 hover:bg-accent"
      >
        <span class="grid size-8 place-items-center rounded-full border border-border bg-background text-muted-foreground">
          <User class="size-4" aria-hidden="true" />
        </span>
        <span class="grid text-left leading-tight max-[1023px]:sr-only">
          <b class="text-[0.83rem]">{{ displayName }}</b>
          <span class="text-[0.7rem] text-muted-foreground">{{ roleLabel }}</span>
        </span>
        <span class="sr-only">{{ t('user.accountMenuHint') }}</span>
      </button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="end" class="max-w-[calc(100vw-1rem)]">
      <DropdownMenuLabel class="grid gap-0.5">
        <b class="text-sm">{{ displayName }}</b>
        <span v-if="auth.user?.email && auth.user?.name" class="text-xs font-normal text-muted-foreground">
          {{ auth.user.email }}
        </span>
      </DropdownMenuLabel>
      <DropdownMenuSeparator />
      <!-- 520px and below only: the top bar's language select is hidden there, so the same choice is
           offered here. Rendered (not hidden) so that above 520px it takes no part in the menu's keyboard
           order; exactly one of the two controls is available at any width. -->
      <div v-if="languageSwitchable && phoneWidth" data-slot="ui-language-menu">
        <DropdownMenuLabel class="text-xs font-normal text-muted-foreground">
          {{ t('lang.label') }}
        </DropdownMenuLabel>
        <DropdownMenuRadioGroup
          :model-value="currentLanguage"
          :aria-label="t('lang.label')"
          @update:model-value="chooseLanguage"
        >
          <DropdownMenuRadioItem v-for="o in languageOptions" :key="o.value" :value="o.value" class="[overflow-wrap:anywhere]">
            {{ o.label }}
          </DropdownMenuRadioItem>
        </DropdownMenuRadioGroup>
        <DropdownMenuSeparator />
      </div>
      <!-- Self-service password change lives here, not on the User edit form: that form needs read
           on `user`, which no ordinary role is normally granted, and its reset action needs write
           on `user` (ItemFormView.vue). This dropdown is the only route every signed-in user reliably
           has to change their own password. A future "tidy" that moves this onto the User form would
           silently remove that route for everyone without those grants. -->
      <DropdownMenuItem v-if="auth.user" @select="passwordDialogOpen = true">
        <KeyRound class="size-4" aria-hidden="true" />
        {{ t('password.changeTitle') }}
      </DropdownMenuItem>
      <DropdownMenuItem @select="onLogout">
        <LogOut class="size-4" aria-hidden="true" />
        {{ t('common.logout') }}
      </DropdownMenuItem>
    </DropdownMenuContent>
  </DropdownMenu>
  <!-- Second root node: TheTopbar mounts <UserMenu /> with no class/attrs bound, so the
       attribute-inheritance warning a single-root parent would trigger does not apply here. -->
  <ChangePasswordDialog
    v-if="auth.user"
    v-model:open="passwordDialogOpen"
    :target-user-id="auth.user.id"
  />
</template>
