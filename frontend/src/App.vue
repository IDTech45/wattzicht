<script setup lang="ts">
import { computed, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import Toast from 'primevue/toast'
import SiteNav from '@/components/SiteNav.vue'
import SiteFooter from '@/components/SiteFooter.vue'
import { useAuthStore } from '@/stores/auth'

const route = useRoute()
const isPortal = computed(() => route.meta.layout === 'portal')

// Loopt je sessie af terwijl je op een pagina staat waar je ingelogd voor moet zijn, dan terug naar inloggen.
const router = useRouter()
const auth = useAuthStore()
watch(() => auth.isLoggedIn, (ja) => {
  if (!ja && (route.meta.requiresAuth || route.meta.bewoner)) {
    router.replace({ name: 'inloggen', query: { redirect: route.fullPath } })
  }
})
</script>

<template>
  <a class="skip" href="#inhoud">Naar de inhoud</a>
  <SiteNav v-if="!isPortal" />
  <main id="inhoud">
    <RouterView />
  </main>
  <SiteFooter v-if="!isPortal" />
  <Toast position="bottom-right" />
</template>

<style scoped>
.skip {
  position: absolute;
  left: 16px;
  top: -60px;
  z-index: 100;
  padding: 10px 14px;
  background: var(--wz-accent-500);
  color: var(--wz-navy-900);
  border-radius: var(--wz-radius-btn);
  font-weight: 600;
  text-decoration: none;
}
.skip:focus {
  top: 12px;
}
main {
  min-height: 60vh;
}
</style>
