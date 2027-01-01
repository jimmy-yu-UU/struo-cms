<script setup lang="ts">
import { onMounted, watch } from 'vue'
import { useRoute } from 'vue-router'
import { useI18n } from 'vue-i18n'
import { SidebarInset, SidebarProvider } from '@/components/ui/sidebar'
import { Toaster } from '@/components/ui/sonner'
import { useSchemaStore } from '@/stores/schemaStore'
import { useSidebarShortcutGuard } from '@/composables/useSidebarShortcutGuard'
import { useToast } from '@/composables/useToast'
import extensions from '@/extensions'
import { unknownCollections } from '@/lib/extensions'
import TheTopbar from '@/components/shell/TheTopbar.vue'
import TheSidebar from '@/components/shell/TheSidebar.vue'
import AppBreadcrumb from '@/components/shell/AppBreadcrumb.vue'
import ConfirmHost from '@/components/shell/ConfirmHost.vue'

const schema = useSchemaStore()
const route = useRoute()
const { t } = useI18n()
const toast = useToast()

// In development, a registered action that names a missing collection is reported when the schema
// has loaded, because such an action would otherwise never appear.
function reportUnknownCollections(loaded: boolean): void {
  if (!import.meta.env.DEV || !loaded) return
  const unknown = unknownCollections(extensions, schema.raw.map((c) => c.name))
  if (unknown.length === 0) return
  const list = unknown.map((u) => `${u.id} → ${u.collection}`).join(', ')
  console.error('Extension actions name collections that do not exist: %s', list)
  toast.add({ severity: 'error', summary: t('extensions.unknownCollection', { list }) })
}

useSidebarShortcutGuard()
onMounted(() => {
  void schema.load()
  // Started after mount so the toaster is already listening, even when the schema was loaded earlier.
  watch(() => schema.loaded, reportUnknownCollections, { immediate: true })
})
</script>

<template>
  <SidebarProvider>
    <TheSidebar />
    <SidebarInset class="min-w-0">
      <TheTopbar />
      <!-- SidebarInset already renders the document's <main data-slot="sidebar-inset"> — a
           second nested <main> here would be invalid HTML and give screen readers two
           competing "main content" landmarks, so this is a plain <div>.
           No overflow-y-auto: SidebarInset (vendored, read-only) never gives this div a
           bounded height to scroll within (min-h-svh is a floor, not a cap), so that class
           was dead — scrolling genuinely happens at the document level; see TheTopbar's
           sticky header for how the topbar stays pinned through that. overflow-x-clip is
           real and stays: it bounds horizontal overflow regardless of vertical scroll model.
           SidebarInset is a flex item next to the sidebar gap; min-w-0 lets it shrink to the
           space left, so wide content cannot push the page wider than the window. -->
      <div class="min-w-0 flex-1 overflow-x-clip bg-card">
        <div class="px-7 pb-12 pt-6 max-[520px]:px-4 max-[520px]:pb-10 max-[520px]:pt-4">
          <AppBreadcrumb />
          <!-- Key on route.path so params-only navigations between records of the same route
               remount the view (init() re-runs, loads the target item); query changes
               (list page/sort) do not. -->
          <router-view :key="route.path" />
        </div>
      </div>
    </SidebarInset>

    <!-- The app's global outlets, mounted exactly once. -->
    <Toaster position="top-right" :container-aria-label="t('shell.notifications')" />
    <ConfirmHost />
  </SidebarProvider>
</template>
