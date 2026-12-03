<script setup lang="ts">
import { computed } from 'vue'
import { useI18n } from 'vue-i18n'
import DatePicker from '@/components/form/DatePicker.vue'
import { Input } from '@/components/ui/input'
import {
  dayToLocalDate, localDateToDay, parseDateValue, parseTimeValue, serializeDateValue, serializeTimeValue,
} from '../../lib/dateFields'
import type { FieldMeta } from '../../types/schema'

const props = defineProps<{ field: FieldMeta; modelValue: unknown; disabled?: boolean }>()
// FieldInput dispatches id, aria-invalid and aria-describedby as plain attributes onto whatever this
// component renders as its root. Disabling automatic fallthrough and re-binding `$attrs` by hand
// keeps them landing on the real control that ItemForm's <FieldLabel :for> pairs with.
defineOptions({ inheritAttrs: false })
const emit = defineEmits<{ (e: 'update:modelValue', v: unknown): void }>()
const { t } = useI18n()

const interfaceName = computed(() => props.field.interface)
const timeOnly = computed(() => props.field.interface === 'time')
const isDateTime = computed(() => props.field.interface === 'dateTime')
const withTime = computed(() => isDateTime.value || timeOnly.value)
const showDate = computed(() => !timeOnly.value)

// aria-label overrides element contents, the same convention form/DatePicker.vue's trigger uses.
// A dateTime field renders both controls, so the time input's accessible name must say something
// distinct or a screen reader announces two controls under the identical name once both carry a
// value; the qualifier comes from fields.timePart so it is localised like every other
// user-facing string, rather than English text spliced onto field.label regardless of UI locale.
// A time-only field renders nothing else to disambiguate from, so it keeps the plain field label.
const timeAriaLabel = computed(() =>
  isDateTime.value ? `${props.field.label} ${t('fields.timePart')}` : props.field.label,
)

// A dateTime model is a Date once a save round-trips through the API, or an ISO string on the very
// first load of an existing item (the API's raw JSON); an unparsable string, or the registry's
// default empty value (''), renders as no value rather than throwing. A date or time model is
// always the wire string (lib/dateFields.ts), so an untouched value is sent back exactly as loaded.
const current = computed<Date | null>(() => {
  const v = props.modelValue
  if (interfaceName.value === 'date') {
    const day = parseDateValue(v)
    return day ? dayToLocalDate(day) : null
  }
  if (v instanceof Date) return v
  if (typeof v === 'string' && v !== '') {
    const d = new Date(v)
    return Number.isNaN(d.getTime()) ? null : d
  }
  return null
})

// <input type="time"> speaks "HH:mm"; a null value must render as an empty string, not "null".
const timeText = computed(() => {
  if (timeOnly.value) return parseTimeValue(props.modelValue) ?? ''
  const d = current.value
  if (!d) return ''
  return `${String(d.getHours()).padStart(2, '0')}:${String(d.getMinutes()).padStart(2, '0')}`
})

function atMidnight(d: Date): Date {
  return new Date(d.getFullYear(), d.getMonth(), d.getDate(), 0, 0, 0, 0)
}

function onDate(v: Date | null): void {
  if (interfaceName.value === 'date') {
    emit('update:modelValue', v ? serializeDateValue(localDateToDay(v)) : null)
    return
  }
  emit('update:modelValue', v)
}

function onTime(raw: string): void {
  if (timeOnly.value) {
    emit('update:modelValue', serializeTimeValue(raw))
    return
  }
  if (raw !== '') {
    const [h, m] = raw.split(':').map((n) => Number.parseInt(n, 10))
    const base = current.value ?? new Date()
    emit('update:modelValue', new Date(base.getFullYear(), base.getMonth(), base.getDate(), h, m, 0, 0))
    return
  }
  // Clearing the time on a dateTime field keeps the date the user chose in `current`; dropping it
  // because an unrelated control went blank would be a surprising side effect, so it falls to
  // midnight instead of null.
  emit('update:modelValue', current.value ? atMidnight(current.value) : null)
}
</script>

<template>
  <div class="flex flex-wrap items-center gap-2">
    <DatePicker
      v-if="showDate"
      v-bind="$attrs"
      :model-value="current"
      :disabled="disabled"
      :label="field.label"
      @update:model-value="onDate"
    />
    <Input
      v-if="withTime"
      v-bind="showDate ? {} : $attrs"
      type="time"
      :model-value="timeText"
      :disabled="disabled"
      :aria-label="timeAriaLabel"
      class="w-[130px]"
      @update:model-value="(v) => onTime(String(v ?? ''))"
    />
  </div>
</template>
