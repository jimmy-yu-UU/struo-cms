<script setup lang="ts">
import { computed } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import {
  Breadcrumb, BreadcrumbItem, BreadcrumbLink, BreadcrumbList,
  BreadcrumbPage, BreadcrumbSeparator,
} from '@/components/ui/breadcrumb'
import { useSchemaStore } from '@/stores/schemaStore'
import { buildBreadcrumb } from '@/lib/buildBreadcrumb'

const route = useRoute()
const router = useRouter()
const schema = useSchemaStore()
const { t } = useI18n()

// lib/buildBreadcrumb.ts is untouched — only the rendering changes.
const crumbs = computed(() =>
  buildBreadcrumb(
    { name: route.name as string, params: route.params as Record<string, string> },
    schema.collections,
    t,
  ),
)

// BreadcrumbLink renders an <a>. Its default navigation would cancel a router.push that is
// suspended on the unsaved-changes leave guard — the user's "Yes" would then target an
// already-aborted navigation.
// A click that asks for a new tab or window (modifier key, non-primary button) is left to the browser,
// which opens the crumb's real address.
type CrumbTarget = NonNullable<ReturnType<typeof buildBreadcrumb>[number]['to']>

function go(event: MouseEvent, to: CrumbTarget): void {
  if (event.button !== 0 || event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return
  event.preventDefault()
  void router.push(to)
}
</script>

<template>
  <Breadcrumb class="mb-3.5" :aria-label="t('breadcrumb.label')">
    <BreadcrumbList>
      <template v-for="(crumb, index) in crumbs" :key="index">
        <BreadcrumbItem>
          <BreadcrumbLink v-if="crumb.to" :href="router.resolve(crumb.to).href" @click="go($event, crumb.to)">
            {{ crumb.label }}
          </BreadcrumbLink>
          <BreadcrumbPage v-else>{{ crumb.label }}</BreadcrumbPage>
        </BreadcrumbItem>
        <BreadcrumbSeparator v-if="index < crumbs.length - 1" />
      </template>
    </BreadcrumbList>
  </Breadcrumb>
</template>
