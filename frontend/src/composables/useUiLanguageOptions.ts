import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import { useUiLocaleStore } from '@/stores/uiLocaleStore'
import { isUiLocale, type UiLocale } from '@/locales'

export interface UiLanguageOption {
  value: UiLocale
  label: string
}

// The interface languages both language controls (top-bar select, account-menu radio group) offer.
export function useUiLanguageOptions() {
  const uiLocale = useUiLocaleStore()
  const { t } = useI18n()

  const options = computed<UiLanguageOption[]>(
    () => uiLocale.enabled.map((value) => ({ value, label: t(`lang.${value}`) })),
  )
  const switchable = computed(() => options.value.length > 1)

  function choose(value: unknown): void {
    if (isUiLocale(value)) uiLocale.set(value)
  }

  return { options, switchable, current: computed(() => uiLocale.locale), choose }
}
