<script setup lang="ts">
/**
 * Eén inlogpagina voor iedereen. Eerder had de installateur een eigen scherm en zat het inloggen van de bewoner verstopt
 * onder "Apparaten koppelen"; wie op de verkeerde plek begon kwam in een portal terecht dat niet van hem was.
 * Je rol komt uit het antwoord van de server, dus niemand hoeft van tevoren te zeggen wat hij is.
 */
import { ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

const auth = useAuthStore()
const route = useRoute()
const router = useRouter()

const email = ref('')
const wachtwoord = ref('')
const zichtbaar = ref(false)
auth.error = null

async function inloggen() {
  if (!email.value.trim() || !wachtwoord.value) {
    auth.error = 'Vul je e-mailadres en wachtwoord in.'
    return
  }
  if (!(await auth.login(email.value.trim(), wachtwoord.value))) return
  // Alleen een pad op onze eigen site, anders kan een link iemand na het inloggen ergens anders heen sturen.
  const terug = route.query.redirect
  const naar = typeof terug === 'string' && /^\/(?![/\\])/.test(terug) ? terug : auth.startpagina
  await router.replace(naar)
}
</script>

<template>
  <section class="wz-section">
    <div class="wz-wrap inlog">
      <h1>Inloggen</h1>
      <p class="wz-lead">Voor thuis en voor installateurs. Je komt vanzelf op de goede plek uit.</p>

      <form class="wz-panel inlog__kaart" novalidate @submit.prevent="inloggen">
        <div class="wz-field">
          <label for="i-email">E-mailadres</label>
          <input
            id="i-email" v-model="email" type="email" autocomplete="username" autofocus
            :aria-describedby="auth.error ? 'i-fout' : undefined"
          />
        </div>
        <div class="wz-field">
          <div class="inlog__rij">
            <label for="i-wachtwoord">Wachtwoord</label>
            <button type="button" class="inlog__toon" :aria-pressed="zichtbaar" aria-controls="i-wachtwoord" @click="zichtbaar = !zichtbaar">
              {{ zichtbaar ? 'Verberg' : 'Toon' }}
            </button>
          </div>
          <input id="i-wachtwoord" v-model="wachtwoord" :type="zichtbaar ? 'text' : 'password'" autocomplete="current-password" />
        </div>

        <p v-if="auth.error" id="i-fout" class="inlog__fout" role="alert">{{ auth.error }}</p>

        <button type="submit" class="wz-btn wz-btn--primary" :disabled="auth.busy">
          {{ auth.busy ? 'Even geduld…' : 'Inloggen' }}
        </button>
        <RouterLink to="/wachtwoord-vergeten" class="inlog__link">Wachtwoord vergeten?</RouterLink>
      </form>

      <p class="inlog__onder">Nog geen account? <RouterLink to="/aanmelden">Maak er gratis een aan</RouterLink>.</p>
      <p class="inlog__onder inlog__zacht">
        Log je in de app in met Google of Apple? Dat kan hier nog niet, open dan <RouterLink to="/app">de app</RouterLink>.
      </p>
    </div>
  </section>
</template>

<style scoped>
.inlog {
  max-width: 30rem;
}
.inlog h1 {
  margin-bottom: 12px;
}
.inlog__kaart {
  display: grid;
  gap: 16px;
  padding: 24px;
  margin-top: 24px;
}
.inlog__rij {
  display: flex;
  align-items: center;
  justify-content: space-between;
}
.inlog input {
  width: 100%;
  min-height: 48px;
  padding: 0.7rem 0.85rem;
  font: inherit;
  color: var(--wz-text);
  border: 1px solid var(--wz-line-strong);
  border-radius: var(--wz-radius-input);
  background: var(--wz-bg);
}
.inlog input:focus-visible {
  outline: none;
  border-color: var(--wz-accent-500);
  box-shadow: var(--wz-focus-ring);
}
.inlog__toon {
  min-height: 32px;
  padding: 0 4px;
  border: 0;
  background: none;
  font: inherit;
  font-size: 0.9rem;
  color: var(--wz-text-soft);
  text-decoration: underline;
  cursor: pointer;
}
.inlog__fout {
  margin: 0;
  padding: 12px 14px;
  border-radius: var(--wz-radius-input);
  background: var(--wz-error-bg);
  color: var(--wz-error-text);
}
.inlog__kaart .wz-btn {
  justify-content: center;
  min-height: 48px;
}
.inlog__link {
  justify-self: center;
  padding: 8px;
  color: var(--wz-text);
}
.inlog__onder {
  margin: 18px 0 0;
  text-align: center;
}
.inlog__onder a {
  color: var(--wz-text);
  font-weight: 600;
}
.inlog__zacht {
  font-size: 0.92rem;
  color: var(--wz-text-soft);
}
</style>
