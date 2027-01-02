<script setup lang="ts">
/**
 * Aanmelden, voor bewoners en voor installateurs.
 *
 * Twee doelgroepen op één pagina, met de keuze vooraf in plaats van twee kolommen naast elkaar: een
 * bewoner en een installateur vullen bijna niets hetzelfde in, en alles tegelijk tonen maakt het
 * formulier dubbel zo lang voor beide. Daarom eerst de vraag wie je bent, daarna alleen jouw velden.
 *
 * Over de foutmeldingen: elke fout staat onder het veld waar hij bij hoort en is daaraan gekoppeld met
 * aria-describedby, met daarbovenop een samenvatting die de focus krijgt na een mislukte verzending.
 * Een rode rand of een melding bovenaan alleen laat iemand met een schermlezer zoeken naar wat er mis
 * is, en bij een formulier van acht velden is dat precies het moment waarop mensen afhaken.
 */
import { computed, nextTick, ref } from 'vue'
import { useRouter } from 'vue-router'
import { ApiError, register, registerInstaller } from '@/api/client'
import { useAuthStore } from '@/stores/auth'

const router = useRouter()
const auth = useAuthStore()

type Rol = 'bewoner' | 'installateur'
const rol = ref<Rol | null>(null)

const bezig = ref(false)
const fouten = ref<Record<string, string>>({})
const algemeneFout = ref<string | null>(null)
const samenvatting = ref<HTMLElement | null>(null)

// Bewoner
const email = ref('')
const wachtwoord = ref('')
const woningnaam = ref('')
const installateurscode = ref('')

// Installateur
const bedrijf = ref('')
const contactpersoon = ref('')
const plaats = ref('')
const telefoon = ref('')
const aantalKlanten = ref<string>('')

const heeftFouten = computed(() => Object.keys(fouten.value).length > 0 || !!algemeneFout.value)

function kies(nieuweRol: Rol) {
  rol.value = nieuweRol
  fouten.value = {}
  algemeneFout.value = null
}

/** Zet de focus op de samenvatting, zodat ook zonder muis duidelijk is wat er mis is. */
async function meldFouten() {
  await nextTick()
  samenvatting.value?.focus()
}

function verwerkFout(e: unknown) {
  fouten.value = {}
  algemeneFout.value = null

  if (e instanceof ApiError && e.status === 400 && e.body && typeof e.body === 'object') {
    const body = e.body as { errors?: Record<string, string[]> }
    if (body.errors) {
      for (const [veld, meldingen] of Object.entries(body.errors)) {
        fouten.value[veld.charAt(0).toLowerCase() + veld.slice(1)] = meldingen[0]
      }
      return
    }
  }

  if (e instanceof ApiError && e.status === 409) {
    fouten.value.email = 'Er bestaat al een account met dit e-mailadres. Log in in plaats van aanmelden.'
    return
  }

  algemeneFout.value = e instanceof Error ? e.message : 'Aanmelden is niet gelukt.'
}

async function meldBewonerAan() {
  bezig.value = true
  try {
    const res = await register({
      email: email.value.trim(),
      password: wachtwoord.value,
      householdName: woningnaam.value.trim(),
      installerSlug: installateurscode.value.trim() || undefined,
    })
    auth.zetSessie({ ...res, role: res.role ?? 'Resident' })
    await router.push('/mijn')
  } catch (e) {
    verwerkFout(e)
    await meldFouten()
  } finally {
    bezig.value = false
  }
}

async function meldInstallateurAan() {
  bezig.value = true
  try {
    const aantal = aantalKlanten.value.trim()
    const res = await registerInstaller({
      company: bedrijf.value.trim(),
      contactPerson: contactpersoon.value.trim(),
      email: email.value.trim(),
      password: wachtwoord.value,
      phone: telefoon.value.trim() || undefined,
      city: plaats.value.trim() || undefined,
      customerCount: aantal ? Number(aantal) : undefined,
    })
    auth.zetSessie({ ...res, role: res.role ?? 'Installer' })
    await router.push('/portal')
  } catch (e) {
    verwerkFout(e)
    await meldFouten()
  } finally {
    bezig.value = false
  }
}
</script>

<template>
  <main class="wz-section">
    <div class="wz-wrap aanmeld">
      <h1 id="aanmeld-titel">Aanmelden</h1>

      <!-- Stap 1: wie ben je -->
      <template v-if="!rol">
        <p class="wz-lead">
          Wattzicht is er voor twee soorten gebruikers. Kies wat bij je past, dan vul je alleen in wat
          voor jou nodig is.
        </p>

        <div class="keuze" role="group" aria-labelledby="aanmeld-titel">
          <button type="button" class="keuze__kaart" @click="kies('bewoner')">
            <span class="keuze__titel">Ik heb zonnepanelen, een batterij of een laadpaal</span>
            <span class="keuze__uitleg">
              Je ziet live wat je opwekt, gebruikt en bespaart. Welk merk je ook hebt.
            </span>
            <span class="keuze__prijs">Gratis</span>
          </button>

          <button type="button" class="keuze__kaart" @click="kies('installateur')">
            <span class="keuze__titel">Ik ben installateur</span>
            <span class="keuze__uitleg">
              Je klanten krijgen de app met jouw logo, en jij ziet in één scherm welke installatie
              aandacht nodig heeft.
            </span>
            <span class="keuze__prijs">Gratis tijdens de testfase</span>
          </button>
        </div>

        <p class="admin__hint">
          Heb je al een account?
          <RouterLink to="/inloggen">Inloggen</RouterLink>.
        </p>
      </template>

      <!-- Stap 2: het formulier -->
      <template v-else>
        <button type="button" class="terug" @click="rol = null">Andere keuze maken</button>

        <div
          v-if="heeftFouten"
          ref="samenvatting"
          class="samenvatting"
          role="alert"
          tabindex="-1"
          aria-labelledby="samenvatting-titel"
        >
          <h2 id="samenvatting-titel">Er moet nog iets aangepast worden</h2>
          <p v-if="algemeneFout">{{ algemeneFout }}</p>
          <ul v-if="Object.keys(fouten).length">
            <li v-for="(melding, veld) in fouten" :key="veld">
              <a :href="`#f-${veld}`">{{ melding }}</a>
            </li>
          </ul>
        </div>

        <!-- Bewoner -->
        <form
          v-if="rol === 'bewoner'"
          class="wz-panel kaart"
          novalidate
          @submit.prevent="meldBewonerAan"
        >
          <h2>Je gegevens</h2>

          <div class="veld">
            <label for="f-email">E-mailadres</label>
            <input
              id="f-email"
              v-model="email"
              type="email"
              autocomplete="username"
              :aria-invalid="!!fouten.email"
              :aria-describedby="fouten.email ? 'e-email' : undefined"
            />
            <p v-if="fouten.email" id="e-email" class="veld__fout">{{ fouten.email }}</p>
          </div>

          <div class="veld">
            <label for="f-password">Wachtwoord</label>
            <input
              id="f-password"
              v-model="wachtwoord"
              type="password"
              autocomplete="new-password"
              :aria-invalid="!!fouten.password"
              :aria-describedby="fouten.password ? 'e-password' : 'h-password'"
            />
            <p v-if="fouten.password" id="e-password" class="veld__fout">{{ fouten.password }}</p>
            <p v-else id="h-password" class="veld__hint">Minimaal acht tekens.</p>
          </div>

          <div class="veld">
            <label for="f-householdName">Naam van je woning</label>
            <input
              id="f-householdName"
              v-model="woningnaam"
              :aria-invalid="!!fouten.householdName"
              :aria-describedby="fouten.householdName ? 'e-householdName' : 'h-householdName'"
            />
            <p v-if="fouten.householdName" id="e-householdName" class="veld__fout">
              {{ fouten.householdName }}
            </p>
            <p v-else id="h-householdName" class="veld__hint">
              Alleen om je installatie een naam te geven, bijvoorbeeld Thuis.
            </p>
          </div>

          <div class="veld">
            <label for="f-installerSlug">Code van je installateur</label>
            <input
              id="f-installerSlug"
              v-model="installateurscode"
              :aria-invalid="!!fouten.installerSlug"
              :aria-describedby="fouten.installerSlug ? 'e-installerSlug' : 'h-installerSlug'"
            />
            <p v-if="fouten.installerSlug" id="e-installerSlug" class="veld__fout">
              {{ fouten.installerSlug }}
            </p>
            <p v-else id="h-installerSlug" class="veld__hint">
              Mag leeg. Heb je er een gekregen, dan ziet jouw installateur je installatie en krijgt de
              app zijn logo.
            </p>
          </div>

          <p class="veld__hint">Wattzicht zit in de testfase en alles is gratis. Er wordt niets afgeschreven.</p>

          <div class="acties">
            <button class="wz-btn wz-btn--primary" type="submit" :disabled="bezig">
              {{ bezig ? 'Bezig…' : 'Account aanmaken' }}
            </button>
            <RouterLink to="/inloggen" class="link">Ik heb al een account</RouterLink>
          </div>
        </form>

        <!-- Installateur -->
        <form v-else class="wz-panel kaart" novalidate @submit.prevent="meldInstallateurAan">
          <h2>Je bedrijf</h2>

          <div class="veld">
            <label for="f-company">Bedrijfsnaam</label>
            <input
              id="f-company"
              v-model="bedrijf"
              autocomplete="organization"
              :aria-invalid="!!fouten.company"
              :aria-describedby="fouten.company ? 'e-company' : undefined"
            />
            <p v-if="fouten.company" id="e-company" class="veld__fout">{{ fouten.company }}</p>
          </div>

          <div class="veld">
            <label for="f-contactPerson">Jouw naam</label>
            <input
              id="f-contactPerson"
              v-model="contactpersoon"
              autocomplete="name"
              :aria-invalid="!!fouten.contactPerson"
              :aria-describedby="fouten.contactPerson ? 'e-contactPerson' : undefined"
            />
            <p v-if="fouten.contactPerson" id="e-contactPerson" class="veld__fout">
              {{ fouten.contactPerson }}
            </p>
          </div>

          <div class="veld">
            <label for="f-email">E-mailadres</label>
            <input
              id="f-email"
              v-model="email"
              type="email"
              autocomplete="username"
              :aria-invalid="!!fouten.email"
              :aria-describedby="fouten.email ? 'e-email' : undefined"
            />
            <p v-if="fouten.email" id="e-email" class="veld__fout">{{ fouten.email }}</p>
          </div>

          <div class="veld">
            <label for="f-password">Wachtwoord</label>
            <input
              id="f-password"
              v-model="wachtwoord"
              type="password"
              autocomplete="new-password"
              :aria-invalid="!!fouten.password"
              :aria-describedby="fouten.password ? 'e-password' : 'h-password'"
            />
            <p v-if="fouten.password" id="e-password" class="veld__fout">{{ fouten.password }}</p>
            <p v-else id="h-password" class="veld__hint">Minimaal acht tekens.</p>
          </div>

          <div class="veld-rij">
            <div class="veld">
              <label for="f-city">Plaats <span class="veld__bij">(mag leeg)</span></label>
              <input id="f-city" v-model="plaats" autocomplete="address-level2" />
            </div>
            <div class="veld">
              <label for="f-phone">Telefoon <span class="veld__bij">(mag leeg)</span></label>
              <input id="f-phone" v-model="telefoon" type="tel" autocomplete="tel" />
            </div>
          </div>

          <div class="veld">
            <label for="f-customerCount">
              Aantal klanten met zonnepanelen <span class="veld__bij">(schatting, mag leeg)</span>
            </label>
            <input
              id="f-customerCount"
              v-model="aantalKlanten"
              type="number"
              min="0"
              inputmode="numeric"
              :aria-describedby="'h-customerCount'"
            />
            <p id="h-customerCount" class="veld__hint">
              Hiermee weten we welke merkkoppelingen voor jou het eerst nodig zijn.
            </p>
          </div>

          <p class="veld__hint">
            We zitten in de testfase, dus je betaalt niets. Na het aanmelden bekijken wij je bedrijf en zetten we
            je installateurscode open.
          </p>

          <div class="acties">
            <button class="wz-btn wz-btn--primary" type="submit" :disabled="bezig">
              {{ bezig ? 'Bezig…' : 'Bedrijf aanmelden' }}
            </button>
            <RouterLink to="/inloggen" class="link">Ik heb al een account</RouterLink>
          </div>
        </form>
      </template>
    </div>
  </main>

</template>

<style scoped>
.aanmeld {
  max-width: 46rem;
}

/* Stap 1: twee kaarten als knop. Een hele kaart aanklikbaar maken scheelt mistikken op een telefoon. */
.keuze {
  display: grid;
  gap: 14px;
  margin: 1.5rem 0;
}

.keuze__kaart {
  display: flex;
  flex-direction: column;
  gap: 6px;
  text-align: left;
  padding: 20px;
  min-height: 44px;
  border-radius: 16px;
  border: 1.5px solid var(--wz-line, #22365f);
  background: var(--wz-surface, #12234a);
  color: inherit;
  font: inherit;
  cursor: pointer;
  transition: border-color 150ms ease, background-color 150ms ease;
}

.keuze__kaart:hover {
  border-color: var(--wz-line-strong, #2e4573);
  background: var(--wz-surface-2, #172c5c);
}

.keuze__titel {
  font-weight: 700;
  font-size: 1.05rem;
}

.keuze__uitleg {
  color: var(--wz-text-soft, #9aa8c4);
  font-size: 0.92rem;
}

.keuze__prijs {
  margin-top: 4px;
  color: var(--wz-accent-500, #f5c518);
  font-weight: 600;
  font-size: 0.9rem;
}

.terug {
  background: none;
  border: 0;
  padding: 0 0 12px;
  font: inherit;
  color: var(--wz-text-soft, #9aa8c4);
  text-decoration: underline;
  cursor: pointer;
  min-height: 44px;
}

.kaart {
  padding: 1.5rem;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.kaart h2 {
  margin: 1rem 0 0.25rem;
  font-size: 1.05rem;
}

.kaart h2:first-child {
  margin-top: 0;
}

.veld {
  display: flex;
  flex-direction: column;
  gap: 5px;
  margin-top: 0.85rem;
}

.veld-rij {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(190px, 1fr));
  gap: 0 14px;
}

label {
  font-weight: 600;
  font-size: 0.92rem;
}

.veld__bij {
  font-weight: 400;
  color: var(--wz-text-soft, #9aa8c4);
}

input[type='email'],
input[type='password'],
input[type='tel'],
input[type='number'],
input:not([type]) {
  padding: 0.7rem 0.85rem;
  min-height: 44px;
  border-radius: 0.6rem;
  border: 1px solid var(--wz-line-strong, #2e4573);
  background: rgb(255 255 255 / 0.06);
  color: inherit;
  font: inherit;
  width: 100%;
}

input[aria-invalid='true'] {
  border-color: var(--wz-error-text, #ff6b6b);
}

.veld__hint {
  color: var(--wz-text-soft, #9aa8c4);
  font-size: 0.85rem;
  margin: 0;
}

.veld__fout {
  color: var(--wz-error-text, #ff6b6b);
  font-size: 0.85rem;
  margin: 0;
  font-weight: 600;
}

.acties {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 14px;
  margin-top: 1.5rem;
}

.link {
  background: none;
  border: 0;
  padding: 0;
  display: inline-flex;
  align-items: center;
  min-height: 44px;
  color: inherit;
  text-decoration: underline;
  cursor: pointer;
  font: inherit;
  opacity: 0.85;
}

.samenvatting {
  border: 1.5px solid var(--wz-error-text, #ff6b6b);
  border-radius: 12px;
  padding: 14px 16px;
  margin-bottom: 1rem;
}

.samenvatting h2 {
  margin: 0 0 6px;
  font-size: 1rem;
}

.samenvatting ul {
  margin: 0;
  padding-left: 1.1rem;
}



.admin__hint {
  color: var(--wz-text-soft, #9aa8c4);
  font-size: 0.9rem;
}

/* Wie beweging heeft uitgezet krijgt geen overgangen. */
@media (prefers-reduced-motion: reduce) {
  .keuze__kaart,
  .plan {
    transition: none;
  }
}
</style>
