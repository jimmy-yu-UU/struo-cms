<script setup lang="ts">
import { ref, computed, onMounted, watch, nextTick } from 'vue'
import { useI18n } from 'vue-i18n'
import { useToast } from '@/composables/useToast'
import { Button } from '@/components/ui/button'
import { Checkbox } from '@/components/ui/checkbox'
import { useSchemaStore } from '../../stores/schemaStore'
import { useAuthStore } from '../../stores/authStore'
import { rbacApi, type RolePermissionEntry } from '../../api/rbacApi'
import { ApiError, traceIdDetail } from '../../api/apiClient'
import { GOVERNED_JUNCTIONS } from '../../lib/frameworkCollections'
import { createLatestWins } from '../../lib/latestWins'

// The Role form's permission matrix — one row per collection, read/write/delete grants,
// saved as a full-replace PUT independent from the generic form's save.
// createMode buffers grants locally (no GET, no own Save button) — ItemFormView's create
// submit reads currentEntries() and PUTs them itself once the role exists.
// `readonly` shows the grants without letting them change (a caller who can read roles but not write them).
// `version` is the role's version as the form holds it: a save sends it and reports the new one through
// `saved`; a 409 VERSION_CONFLICT is reported through `conflict`, for the form's own conflict handling.
// `busy` greys the matrix and its Save while the form saves, so two saves never carry the same version.
const props = withDefaults(defineProps<{
  roleId: string; isSuperAdminRole: boolean; createMode?: boolean; readonly?: boolean; version?: number
  busy?: boolean
}>(), {
  createMode: false, readonly: false, version: undefined, busy: false,
})
const emit = defineEmits<{ saved: [version: number]; conflict: [] }>()

const { t } = useI18n()
const toast = useToast()
const schema = useSchemaStore()
const auth = useAuthStore()

type Grant = { read: boolean; write: boolean; delete: boolean }
const grants = ref<Record<string, Grant>>({})
const baseline = ref('{}')
const loading = ref(true)
const loadFailed = ref(false)
const saving = ref(false)
const failureEl = ref<HTMLElement | null>(null)
const titleEl = ref<HTMLElement | null>(null)

// Every collection is a row — including hidden ones (grants on `file` etc. still matter for
// API consumers) — except the hidden junctions, which follow the collection that owns them. A
// collection a fork marks AdminOnly keeps Read grantable; its writes stay super-admin-only.
const rows = computed(() =>
  schema.collections.filter((c) => !GOVERNED_JUNCTIONS.includes(c.name)).sort(
    (a, b) => (a.group ?? '').localeCompare(b.group ?? '') || a.label.localeCompare(b.label),
  ),
)

// A row with nothing granted is the same state as no row, so ticking and unticking a box is no change.
function granted(source: Record<string, Grant>): string {
  return JSON.stringify(Object.entries(source)
    .filter(([, g]) => g.read || g.write || g.delete)
    .sort(([x], [y]) => x.localeCompare(y)))
}
const dirty = computed(() => granted(grants.value) !== granted(JSON.parse(baseline.value) as Record<string, Grant>))
const saveLabel = computed(() => (saving.value ? t('rbac.saving') : t('rbac.save')))

function grantFor(name: string): Grant {
  return grants.value[name] ?? { read: false, write: false, delete: false }
}

// A caller who is not a super-admin may turn a flag on only where they hold it themselves. A flag that is on
// in the stored grants stays operable so it can be turned off, and keeps being operable once turned off
// in the unsaved form so the click can be undone.
const storedGrants = computed(() => JSON.parse(baseline.value) as Record<string, Grant>)
function ceilingBlocked(name: string, key: keyof Grant): boolean {
  const user = auth.user
  if (!user || user.isSuperAdmin) return false
  return !storedGrants.value[name]?.[key] && user.permissions?.[name]?.[key] !== true
}
const ceilingHintId = (name: string, key: keyof Grant) => `grant-ceiling-${name}-${key}`
const describedBy = (name: string, key: keyof Grant) => (ceilingBlocked(name, key) ? ceilingHintId(name, key) : undefined)

function toggle(name: string, key: keyof Grant, value: boolean): void {
  // The save's response replaces the grants, so a change made while it runs would be lost.
  if (saving.value || props.busy) return
  // Immutable update: fresh record per change.
  grants.value = { ...grants.value, [name]: { ...grantFor(name), [key]: value } }
}

function fold(entries: RolePermissionEntry[]): Record<string, Grant> {
  const next: Record<string, Grant> = {}
  for (const e of entries) next[e.collection] = { read: e.canRead, write: e.canWrite, delete: e.canDelete }
  return next
}

const loadGuard = createLatestWins()

// Resolves with whether the grants were read. A failed read drops the unsaved ticks back to the last state
// the server gave, so the form's Save cannot send grants the failure sentence has taken off the screen.
// A read that a later one replaced resolves true: it failed nothing the user is looking at.
async function load(): Promise<boolean> {
  const token = loadGuard.next()
  loading.value = true
  loadFailed.value = false
  try {
    const next = fold(await rbacApi.getRolePermissions(props.roleId))
    if (!loadGuard.isCurrent(token)) return true
    grants.value = next
    baseline.value = JSON.stringify(next)
    return true
  } catch {
    if (!loadGuard.isCurrent(token)) return true
    grants.value = JSON.parse(baseline.value) as Record<string, Grant>
    loadFailed.value = true
    return false
  } finally {
    if (loadGuard.isCurrent(token)) loading.value = false
  }
}

// A super-admin role holds no grants of its own: drop the buffer, and any load still in flight.
function clearGrants(): void {
  loadGuard.next()
  grants.value = {}
  baseline.value = '{}'
  loading.value = false
  loadFailed.value = false
}

// Brings the matrix in line with the role it is given. Create mode has no role yet to read. Resolves with
// whether the matrix now shows the role's grants.
function sync(): Promise<boolean> {
  if (props.createMode) { loading.value = false; return Promise.resolve(true) }
  if (props.isSuperAdminRole) { clearGrants(); return Promise.resolve(true) }
  return load()
}

// The failure sentence takes focus when the caller's own action (Reload latest) is what met the failure.
async function focusFailure(): Promise<void> {
  await nextTick()
  failureEl.value?.focus()
}

// The Retry button leaves the page with the failure sentence. When that dropped focus to <body>, the matrix
// title takes it once the grants are read, and the new failure sentence does when they are not.
async function retry(): Promise<void> {
  const read = await load()
  await nextTick()
  if (document.activeElement !== document.body) return
  if (read) titleEl.value?.focus()
  else failureEl.value?.focus()
}

// Shared fold from the live `grants` buffer down to the non-all-false wire entries — used
// by both save() (edit mode) and currentEntries() (create mode) so they cannot drift apart.
function foldEntries(): RolePermissionEntry[] {
  return Object.entries(grants.value)
    .filter(([, g]) => g.read || g.write || g.delete)
    .map(([collection, g]) => ({
      collection, canRead: g.read, canWrite: g.write, canDelete: g.delete,
    }))
}

// Returns whether the save succeeded so the parent form's Save can flush this matrix as
// part of one submit and stay on the page when the PUT fails (its own error toast still fires, except
// for a version conflict, which the form reports itself). The form passes the version it holds as
// `version`, since a prop it has just changed only arrives after the next render.
// A save asked for while another is in flight joins that one instead of sending a second PUT.
let inFlightSave: Promise<boolean> | null = null

// Resolves with the outcome of the save in flight, or true when none is.
function whenSaved(): Promise<boolean> {
  return inFlightSave ?? Promise.resolve(true)
}

function save(version?: number): Promise<boolean> {
  if (loading.value || loadFailed.value) return Promise.resolve(false)
  inFlightSave ??= putGrants(version ?? props.version).finally(() => { inFlightSave = null })
  return inFlightSave
}

async function putGrants(version: number | undefined): Promise<boolean> {
  saving.value = true
  try {
    const saved = await rbacApi.putRolePermissions(props.roleId, foldEntries(), version)
    grants.value = fold(saved.entries)
    baseline.value = JSON.stringify(grants.value)
    if (saved.version !== undefined) emit('saved', saved.version)
    toast.add({ severity: 'success', summary: t('rbac.saved'), life: 3000 })
    return true
  } catch (e) {
    if (e instanceof ApiError && e.status === 409 && e.code === 'VERSION_CONFLICT') emit('conflict')
    else toast.add({ severity: 'error', summary: t('rbac.saveFailed'), detail: traceIdDetail(e), life: 5000 })
    return false
  } finally {
    saving.value = false
  }
}

// Create-mode buffer read — ItemFormView calls this after the role is created to PUT the
// grants the user staged before the role existed.
function currentEntries(): RolePermissionEntry[] {
  return foldEntries()
}

// After ItemFormView flushes the create-mode buffer (PUT succeeded, or there
// was nothing to PUT), the live `grants` must be re-baselined here too — otherwise `dirty` stays
// true forever (create mode's baseline never moves off '{}') and the unified leave guard in
// ItemFormView keeps firing "Unsaved changes" even immediately after a successful save.
function markFlushed(): void {
  baseline.value = JSON.stringify(grants.value)
}

onMounted(() => { void sync() })
watch([() => props.roleId, () => props.isSuperAdminRole], () => { void sync() })

// No route-leave guard here — ItemFormView owns ONE unified guard that also checks this
// matrix's `dirty` (via the exposed computed below). Two guards registered independently would
// fire sequentially on the same navigation, producing two identical "Unsaved changes" dialogs.
defineExpose({ toggle, save, whenSaved, saving, dirty, load, sync, reload: sync, focusFailure, currentEntries, markFlushed, saveLabel })
</script>

<template>
  <section class="permission-matrix">
    <h2 ref="titleEl" tabindex="-1" class="matrix-title">{{ t('rbac.matrixTitle') }}</h2>

    <p v-if="isSuperAdminRole" class="notice text-muted-foreground">{{ t('rbac.superAdminAll') }}</p>
    <div v-else-if="loadFailed" class="load-failure">
      <p ref="failureEl" tabindex="-1" role="alert" class="notice text-muted-foreground">{{ t('rbac.loadFailed') }}</p>
      <Button type="button" variant="outline" size="sm" @click="retry()">{{ t('common.retry') }}</Button>
    </div>
    <template v-else-if="!loading">
      <div class="matrix-scroll">
        <table class="matrix-table">
          <thead>
            <tr>
              <th class="col-name">{{ t('rbac.colCollection') }}</th>
              <th>{{ t('rbac.colRead') }}</th>
              <th>{{ t('rbac.colWrite') }}</th>
              <th>{{ t('rbac.colDelete') }}</th>
            </tr>
          </thead>
          <tbody>
            <tr v-for="c in rows" :key="c.name">
              <td class="col-name">{{ c.label }}</td>
              <td :title="ceilingBlocked(c.name, 'read') ? t('rbac.grantCeilingHint') : undefined">
                <Checkbox class="disabled:cursor-default" :model-value="grantFor(c.name).read" :disabled="readonly || saving || busy || ceilingBlocked(c.name, 'read')"
                          :aria-describedby="describedBy(c.name, 'read')"
                          :aria-label="`${c.label} — ${t('rbac.colRead')}`"
                          @update:model-value="(v) => toggle(c.name, 'read', !!v)" />
                <span v-if="ceilingBlocked(c.name, 'read')" :id="ceilingHintId(c.name, 'read')" class="sr-only">{{ t('rbac.grantCeilingHint') }}</span>
              </td>
              <td :title="c.adminOnly ? t('rbac.adminOnlyWriteHint') : ceilingBlocked(c.name, 'write') ? t('rbac.grantCeilingHint') : undefined">
                <Checkbox class="disabled:cursor-default" :model-value="grantFor(c.name).write" :disabled="!!c.adminOnly || readonly || saving || busy || ceilingBlocked(c.name, 'write')"
                          :aria-describedby="describedBy(c.name, 'write')"
                          :aria-label="`${c.label} — ${t('rbac.colWrite')}`"
                          @update:model-value="(v) => toggle(c.name, 'write', !!v)" />
                <span v-if="ceilingBlocked(c.name, 'write')" :id="ceilingHintId(c.name, 'write')" class="sr-only">{{ t('rbac.grantCeilingHint') }}</span>
              </td>
              <td :title="c.adminOnly ? t('rbac.adminOnlyWriteHint') : ceilingBlocked(c.name, 'delete') ? t('rbac.grantCeilingHint') : undefined">
                <Checkbox class="disabled:cursor-default" :model-value="grantFor(c.name).delete" :disabled="!!c.adminOnly || readonly || saving || busy || ceilingBlocked(c.name, 'delete')"
                          :aria-describedby="describedBy(c.name, 'delete')"
                          :aria-label="`${c.label} — ${t('rbac.colDelete')}`"
                          @update:model-value="(v) => toggle(c.name, 'delete', !!v)" />
                <span v-if="ceilingBlocked(c.name, 'delete')" :id="ceilingHintId(c.name, 'delete')" class="sr-only">{{ t('rbac.grantCeilingHint') }}</span>
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <div v-if="!createMode && !readonly" class="matrix-actions">
        <Button type="button" :disabled="!dirty || saving || busy" @click="save()">{{ saveLabel }}</Button>
      </div>
    </template>
  </section>
</template>

<style scoped>
.permission-matrix { display: grid; gap: 12px; }
.load-failure { display: flex; align-items: center; gap: 12px; }
.matrix-title { font-size: 1.05rem; font-weight: 600; margin: 0; }
.matrix-scroll { overflow-x: auto; position: relative; }
.matrix-table { border-collapse: collapse; min-width: 480px; }
.matrix-table th, .matrix-table td { padding: 8px 16px; text-align: center; border-bottom: 1px solid var(--border); }
.matrix-table .col-name { text-align: left; }
.matrix-actions { display: flex; justify-content: flex-end; }
</style>
