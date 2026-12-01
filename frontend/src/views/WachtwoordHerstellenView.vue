<script setup lang="ts">
/**
 * Het scherm achter de link uit de herstelmail.
 *
 * De sleutel staat in de adresbalk. Die sturen we mee met het nieuwe wachtwoord, en de server
 * controleert hem. Lukt dat, dan zijn we meteen ingelogd en hoeft de bewoner niet nóg een scherm
 * door.
 */
import { computed, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { wachtwoordHerstellen } from '@/api/client'
import { useAuthStore } from '@/stores/auth'

const route = useRoute()
const router = useRouter()
const auth = useAuthStore()

const token = computed(() => (typeof route.query.token === 'string' ? route.query.token : ''))

const wachtwoord = ref('')
const herhaling = ref('')
const bezig = ref(false)
const fout = ref('')

const MINIMUM = 8

async function opslaan() {
  if (wachtwoord.value.length < MINIMUM) {
    fout.value = `Kies een wachtwoord van minstens ${MINIMUM} tekens.`
    return
  }
  if (wachtwoord.value !== herhaling.value) {
    fout.value = 'De twee wachtwoorden zijn niet hetzelfde.'
    return
  }
  fout.value = ''
  bezig.value = true
  try {
    const antwoord = await wachtwoordHerstellen(token.value, wachtwoord.value)
    auth.zetSessie(antwoord)
    router.replace(auth.isAdmin ? '/portal/beheer' : '/portal')
  } catch (e: unknown) {
    const bericht = e instanceof Error ? e.message : ''
    fout.value = bericht || 'Deze herstellink werkt niet meer. Vraag een nieuwe aan.'
  } finally {
    bezig.value = false
  }
}
</script>

<template>
  <section class="wz-section">
    <div class="wz-wrap smal">
      <h1>Nieuw wachtwoord kiezen</h1>

      <template v-if="!token">
        <p class="wz-lead">
          Deze link is niet compleet. Vraag een nieuwe aan, dan sturen we je opnieuw een mail.
        </p>
        <p><RouterLink to="/wachtwoord-vergeten">Nieuwe link aanvragen</RouterLink></p>
      </template>

      <form v-else novalidate @submit.prevent="opslaan">
        <div class="wz-field">
          <label for="wh-nieuw">Nieuw wachtwoord</label>
          <input
            id="wh-nieuw"
            v-model="wachtwoord"
            type="password"
            autocomplete="new-password"
            autofocus
          />
          <small>Minstens {{ MINIMUM }} tekens.</small>
        </div>

        <div class="wz-field">
          <label for="wh-herhaal">Nog een keer</label>
          <input id="wh-herhaal" v-model="herhaling" type="password" autocomplete="new-password" />
        </div>

        <p v-if="fout" class="fout">{{ fout }}</p>

        <button type="submit" class="wz-btn wz-btn--primary" :disabled="bezig">
          {{ bezig ? 'Even geduld…' : 'Opslaan en inloggen' }}
        </button>
      </form>

      <p class="klein">
        <RouterLink to="/portal/login">Terug naar inloggen</RouterLink>
      </p>
    </div>
  </section>
</template>

<style scoped>
.smal {
  max-width: 52ch;
  display: grid;
  gap: 16px;
}
form {
  display: grid;
  gap: 16px;
}
.wz-field {
  display: grid;
  gap: 6px;
}
.wz-field input {
  padding: 10px 12px;
  border: 1px solid var(--wz-line);
  border-radius: 8px;
  font: inherit;
  background: var(--wz-surface);
  color: inherit;
}
.wz-field small {
  color: var(--wz-text-soft);
}
.fout {
  color: var(--wz-danger, #b4232a);
  margin: 0;
}
.klein {
  color: var(--wz-text-soft);
  font-size: 0.9rem;
  margin-top: 8px;
}
</style>
