<script setup lang="ts">
import PasswordInput from '@/components/form/PasswordInput.vue'
import type { FieldMeta } from '../../types/schema'

defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
// FieldInput dispatches id, aria-invalid and aria-describedby as plain attributes; PasswordInput
// forwards its $attrs to the native input, so they land on the control the label points at.
defineOptions({ inheritAttrs: false })
const emit = defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()
</script>

<template>
  <PasswordInput
    v-bind="$attrs"
    :model-value="typeof modelValue === 'string' ? modelValue : ''"
    :disabled="disabled"
    :maxlength="field.maxLength ?? undefined"
    autocomplete="new-password"
    @update:model-value="(v) => emit('update:modelValue', v)"
  />
</template>
