<script setup lang="ts">
import type { Component } from 'vue'
import type { ActionContext } from '../../lib/extensions'

defineProps<{ dialog: { component: Component; context: ActionContext; key: number } | null }>()
const emit = defineEmits<{ close: [] }>()
</script>

<template>
  <component
    :is="dialog.component"
    v-if="dialog"
    :key="dialog.key"
    :open="true"
    :context="dialog.context"
    @update:open="(open: boolean) => !open && emit('close')"
  />
</template>
