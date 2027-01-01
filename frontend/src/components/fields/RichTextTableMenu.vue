<script setup lang="ts">
import { computed, ref, watch, type ComponentPublicInstance } from 'vue'
import { useI18n } from 'vue-i18n'
import { Table } from '@lucide/vue'
import { Button } from '@/components/ui/button'
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover'
import { Separator } from '@/components/ui/separator'
import RichTextTableGrid from './RichTextTableGrid.vue'
import { IN_TABLE_ACTIONS, DESTRUCTIVE_TABLE_ACTIONS, type TableAction } from './richTextTableActions'

defineOptions({ name: 'RichTextTableMenu' })

// `inTable`: the caret is in a table, so the popover lists that table's actions (the same list as the
// context menu) instead of the insert grid.
const props = defineProps<{ disabled?: boolean; inTable?: boolean }>()
const emit = defineEmits<{
  (e: 'insert', size: { rows: number; cols: number; withHeaderRow: boolean }): void
  // Carries this popover's own trigger button so RichTextInput can restore focus to it when the
  // dialog this opens is cancelled -- see onCustomSize below.
  (e: 'customSize', restoreFocusTo: HTMLElement | null): void
  (e: 'tableAction', action: TableAction): void
}>()

const { t } = useI18n()
const open = ref(false)
const triggerRef = ref<ComponentPublicInstance | null>(null)

// The grid path is opinionated: a CMS table almost always wants a header row. The dialog path is
// where that becomes a choice.
function onPick(size: { rows: number; cols: number }): void {
  emit('insert', { ...size, withHeaderRow: true })
  open.value = false
}

// One separator, before the first destructive action; the destructive actions are contiguous.
const actionEntries = computed(() => IN_TABLE_ACTIONS.map((action, i) => ({
  action,
  separated: DESTRUCTIVE_TABLE_ACTIONS.has(action) && !DESTRUCTIVE_TABLE_ACTIONS.has(IN_TABLE_ACTIONS[i - 1]!),
})))

// What the open popover shows. It follows `inTable` only while open: the list must not turn into the
// insert grid during the moment it takes to close after an action that removed the table.
const contentInTable = ref(props.inTable)
watch(() => props.inTable, (value) => { if (open.value) contentInTable.value = value })
watch(open, (isOpen) => { if (isOpen) contentInTable.value = props.inTable })
// A popover that is open when the editor turns read-only must not stay usable.
watch(() => props.disabled, (disabled) => { if (disabled) open.value = false })

const triggerLabel = computed(() => t(props.inTable ? 'fields.richtext.tableActions' : 'fields.richtext.table'))

// Set for the custom-size path and for a table action, checked and cleared by
// onPopoverCloseAutoFocus -- never for onPick's own close, where restoring focus to this popover's
// own trigger button is exactly the correct, wanted behaviour.
let suppressCloseAutoFocus = false

// Hands the trigger button over with the event: suppressCloseAutoFocus above means this popover
// will not put focus back on it, and the "Custom size..." button that holds focus now unmounts
// with the popover -- so without this the dialog's cancel has nothing to restore to.
function onCustomSize(): void {
  suppressCloseAutoFocus = true
  const el: unknown = triggerRef.value?.$el
  emit('customSize', el instanceof HTMLElement ? el : null)
  open.value = false
}

// The action has already put focus and the selection back in the editor (RichTextInput's
// onTableAction), so the next action applies to the same cell; the trigger must not take focus.
function onAction(action: TableAction): void {
  suppressCloseAutoFocus = true
  emit('tableAction', action)
  open.value = false
}

// Unless prevented, reka's popover refocuses its own trigger on close. On the custom-size path
// that lands after RichTextInput has already blurred focus and opened the size dialog, putting
// focus back inside the dialog's aria-hidden background.
function onPopoverCloseAutoFocus(event: Event): void {
  if (!suppressCloseAutoFocus) return
  suppressCloseAutoFocus = false
  event.preventDefault()
}
</script>

<template>
  <Popover v-model:open="open">
    <PopoverTrigger as-child>
      <!-- type="button" is explicit even though PopoverTrigger (as-child) merges its own
           type="button" onto what it wraps: this sits inside ItemForm.vue's <form>, so the Button
           does not rely on the merge behaviour of the component wrapping it. -->
      <Button ref="triggerRef" type="button" variant="ghost" size="icon" data-cmd="table" :disabled="disabled"
        :aria-label="triggerLabel" :title="triggerLabel">
        <Table />
      </Button>
    </PopoverTrigger>
    <PopoverContent class="max-h-(--reka-popover-content-available-height) overflow-y-auto flex w-auto flex-col gap-1 p-2" @close-auto-focus="onPopoverCloseAutoFocus">
      <template v-if="contentInTable">
        <template v-for="entry in actionEntries" :key="entry.action">
          <Separator v-if="entry.separated" class="my-1" />
          <button type="button" :data-cmd="`table-${entry.action}`"
            class="rounded px-2.5 py-1.5 text-left text-sm hover:bg-accent hover:text-accent-foreground"
            @click="onAction(entry.action)">{{ t(`fields.richtext.${entry.action}`) }}</button>
        </template>
      </template>
      <template v-else>
        <RichTextTableGrid @pick="onPick" />
        <button type="button" data-cmd="tableCustomSize"
          class="rounded px-2.5 py-1.5 text-left text-sm hover:bg-accent hover:text-accent-foreground"
          @click="onCustomSize">{{ t('fields.richtext.customSize') }}</button>
      </template>
    </PopoverContent>
  </Popover>
</template>
