<script setup lang="ts">
import { computed } from 'vue'
import { storeToRefs } from 'pinia'
import { brandLogoSrc } from '@/lib/brandLogo'
import { useAppConfigStore } from '@/stores/appConfigStore'

const { brandLogoUrl, brandInitial } = storeToRefs(useAppConfigStore())
const logoSrc = computed(() => brandLogoSrc(brandLogoUrl.value))
</script>

<template>
  <img
    v-if="logoSrc"
    class="size-8 flex-none rounded-md object-contain"
    :src="logoSrc"
    alt=""
  />
  <span
    v-else
    class="grid size-8 flex-none place-items-center rounded-md bg-primary text-[1.05rem] font-bold text-primary-foreground"
  >
    {{ brandInitial }}
  </span>
</template>
