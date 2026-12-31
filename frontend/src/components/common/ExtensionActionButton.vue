<script setup lang="ts">
import { computed, useId, type Component } from 'vue'
import { useI18n } from 'vue-i18n'
import { Button } from '@/components/ui/button'
import { resolveLabel, type ExtensionLabel } from '../../lib/extensions'

const props = defineProps<{
  action: { id: string; label: ExtensionLabel; icon?: Component }
  busy?: boolean
  disabled?: boolean
  hint?: string
  iconOnly?: boolean
}>()
const emit = defineEmits<{ trigger: [] }>()

const { locale } = useI18n()
const label = computed(() => resolveLabel(props.action.label, locale.value))
const hintId = `ext-hint-${useId()}`
const hinted = computed(() => props.disabled === true && props.hint !== undefined)

// Greyed, default cursor and no hover highlight, so it reads as non-interactive while it stays focusable.
const busyClass = computed(() => [
  'opacity-50 cursor-default',
  props.iconOnly
    ? 'hover:bg-transparent hover:text-inherit dark:hover:bg-transparent'
    : 'hover:bg-background hover:text-foreground dark:hover:bg-input/30',
])

// A busy button stays focusable, so it is not `disabled`; the click is dropped here.
function onClick(): void {
  if (!props.busy) emit('trigger')
}
</script>

<template>
  <span v-if="hinted" class="inline-flex" :title="hint">
    <Button
      type="button"
      :variant="iconOnly ? 'ghost' : 'outline'"
      :size="iconOnly ? 'icon' : 'default'"
      :data-testid="`ext-${action.id}`"
      :title="iconOnly ? label : undefined"
      :aria-label="iconOnly ? label : undefined"
      :aria-describedby="hintId"
      disabled
    >
      <component :is="action.icon" v-if="action.icon" class="size-4" aria-hidden="true" />
      <template v-if="!iconOnly">{{ label }}</template>
    </Button>
    <span :id="hintId" class="sr-only">{{ hint }}</span>
  </span>
  <Button
    v-else
    type="button"
    :variant="iconOnly ? 'ghost' : 'outline'"
    :size="iconOnly ? 'icon' : 'default'"
    :data-testid="`ext-${action.id}`"
    :title="iconOnly ? label : undefined"
    :aria-label="iconOnly ? label : undefined"
    :aria-busy="busy ? 'true' : undefined"
    :aria-disabled="busy ? 'true' : undefined"
    :class="busy ? busyClass : undefined"
    :disabled="disabled"
    @click="onClick"
  >
    <component :is="action.icon" v-if="action.icon" class="size-4" aria-hidden="true" />
    <template v-if="!iconOnly">{{ label }}</template>
  </Button>
</template>
