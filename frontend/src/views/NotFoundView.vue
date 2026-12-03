<script setup lang="ts">
import { useRouter } from 'vue-router'
import { useI18n } from 'vue-i18n'
import { Button } from '@/components/ui/button'
import PageHeader from '../components/common/PageHeader.vue'

const router = useRouter()
const { t } = useI18n()

function onBack(): void {
  void router.push({ name: 'dashboard' })
}
</script>

<template>
  <section class="grid justify-items-start gap-3">
    <PageHeader :title="t('notFound.title')" />
    <p class="text-muted-foreground">{{ t('notFound.body') }}</p>
    <Button type="button" variant="outline" @click="onBack">{{ t('notFound.back') }}</Button>
  </section>
</template>
