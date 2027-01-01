<script setup lang="ts">
import { useI18n } from 'vue-i18n'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useUiLanguageOptions } from '@/composables/useUiLanguageOptions'

// `always` keeps the select at every width, for a page with no account menu (the login page).
defineProps<{ always?: boolean }>()
// Tells the page whether the list is open, so it can keep from taking the focus off it.
const emit = defineEmits<{ 'open-change': [open: boolean] }>()

const { t } = useI18n()
const { options, switchable, current, choose } = useUiLanguageOptions()
</script>

<template>
  <!-- One enabled locale means nothing to switch; the control is omitted entirely.
       Hidden at 520px and below by a utility on the trigger; UserMenu offers the same choice
       at 520px and below, so exactly one of the two is available at any width. The login page
       has no account menu and passes `always`. -->
  <Select v-if="switchable" :model-value="current" :aria-label="t('lang.label')" @update:model-value="choose" @update:open="emit('open-change', $event)">
    <SelectTrigger :class="['w-36', !always && '[@media(max-width:520px)]:hidden']" :aria-label="t('lang.label')">
      <SelectValue />
    </SelectTrigger>
    <SelectContent>
      <SelectItem v-for="o in options" :key="o.value" :value="o.value">{{ o.label }}</SelectItem>
    </SelectContent>
  </Select>
</template>
