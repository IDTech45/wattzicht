<script setup lang="ts">
/**
 * Wachtwoord vergeten: één veld, en daarna altijd hetzelfde antwoord.
 *
 * Dat laatste is met opzet. Zou hier "dit adres kennen we niet" staan, dan is dit formulier een
 * manier om uit te zoeken wie er klant is bij ons. Dus: adres ingevuld, mail onderweg als het
 * bestaat, punt.
 */
import { ref } from 'vue'
import { wachtwoordVergeten } from '@/api/client'

const email = ref('')
const bezig = ref(false)
const verstuurd = ref(false)
const fout = ref('')

async function versturen() {
  if (!email.value.includes('@')) {
    fout.value = 'Vul je e-mailadres in.'
    return
  }
  fout.value = ''
  bezig.value = true
  try {
    await wachtwoordVergeten(email.value.trim())
    verstuurd.value = true
  } catch {
    // Ook een mislukte aanroep geeft hetzelfde scherm. De bewoner kan er niets mee, en het
    // verschil zou alsnog verklappen of het adres bestaat.
    verstuurd.value = true
  } finally {
    bezig.value = false
  }
}
</script>

<template>
  <section class="wz-section">
    <div class="wz-wrap smal">
      <h1>Wachtwoord vergeten</h1>

      <template v-if="!verstuurd">
        <p class="wz-lead">
          Vul je e-mailadres in. Bestaat er een account met dat adres, dan sturen we je een link
          waarmee je een nieuw wachtwoord kiest.
        </p>

        <form novalidate @submit.prevent="versturen">
          <div class="wz-field">
            <label for="wv-email">E-mailadres</label>
            <input id="wv-email" v-model="email" type="email" autocomplete="username" autofocus />
          </div>

          <p v-if="fout" class="fout">{{ fout }}</p>

          <button type="submit" class="wz-btn wz-btn--primary" :disabled="bezig">
            {{ bezig ? 'Even geduld…' : 'Stuur me een link' }}
          </button>
        </form>
      </template>

      <template v-else>
        <p class="wz-lead">
          Als er een account bij dit adres hoort, staat er nu een mail onderweg met een link om je
          wachtwoord opnieuw in te stellen.
        </p>
        <p>
          De link werkt twee uur en kan één keer gebruikt worden. Zie je hem niet, kijk dan ook even
          in je ongewenste post.
        </p>
        <p>
          Heb je je met Google of Apple aangemeld? Dan heeft je account geen wachtwoord. Je krijgt dan
          een mail die uitlegt hoe je wel binnenkomt: kies in de app "Doorgaan met Google" of "Doorgaan met Apple".
        </p>
      </template>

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
