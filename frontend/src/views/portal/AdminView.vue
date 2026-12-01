<script setup lang="ts">
/**
 * Beheerpaneel van Wattzicht zelf.
 *
 * Het installateursportal laat één bedrijf zijn eigen klanten zien. Dit scherm doet het omgekeerde:
 * de hele keten in één beeld. Het is opgezet rond de vragen die er voor Wattzicht echt toe doen, in
 * die volgorde: wat kan ik factureren, wie moet ik bellen, en welke koppeling moet ik bouwen.
 *
 * Die laatste vraag was eerder niet te beantwoorden en is de belangrijkste van de drie. Welk merk er
 * bij klanten hangt bepaalt wat je als volgende bouwt, en een merk waar vijf apparaten op een fout
 * staan is dringender dan een merk uit een marktonderzoek.
 *
 * Bewust één pagina met blokken en geen rij tabbladen: zolang er een handvol installateurs is, is
 * scrollen sneller dan klikken.
 */
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import DataTable from 'primevue/datatable'
import Column from 'primevue/column'
import InputText from 'primevue/inputtext'
import Message from 'primevue/message'
import Skeleton from 'primevue/skeleton'
import Tag from 'primevue/tag'
import Dialog from 'primevue/dialog'
import StatTile from '@/components/StatTile.vue'
import {
  getAdminOverview,
  getAdminStatus,
  getAdminFeedback,
  behandelFeedback,
  getAdminHouseholds,
  getAdminAccessLog,
  getAdminLeads,
  getAdminOnleesbaar,
  getAdminHousehold,
  refreshAdminHousehold,
  setInstallerApproval,
  type AdminInstaller,
  type AdminOverview,
  type Systeemstatus,
  type FeedbackRij,
  type AdminHousehold,
  type AdminAccessLogRow,
  type AdminLead,
  type AdminOnleesbaar,
  type AdminHouseholdDetail,
} from '@/api/client'
import { euro, relativeTime } from '@/utils/format'

const overview = ref<AdminOverview | null>(null)
const households = ref<AdminHousehold[]>([])
const log = ref<AdminAccessLogRow[]>([])
const leads = ref<AdminLead[]>([])
const onleesbaar = ref<AdminOnleesbaar[]>([])

/** Welke regel openstaat; de tekst van een nota is te lang om standaard te tonen. */
const openTekst = ref<string | null>(null)
const loading = ref(true)
const error = ref<string | null>(null)
const search = ref('')
const installerFilter = ref<string | null>(null)

/** Alleen de klanten waar iets te doen is: geen apparaat, of een apparaat dat hapert. */
const alleenActie = ref(false)

/** Welke aanmelding op dit moment wordt goedgekeurd, zodat alleen die knop op "bezig" staat. */
const bezigMet = ref<string | null>(null)

/** Installateurs die zich aanmeldden en nog wachten. Hun code werkt pas na goedkeuring. */
const aanmeldingen = computed(() => (overview.value?.installers_ ?? []).filter((i) => !i.approvedAt))

async function zetGoedkeuring(installer: AdminInstaller, goedgekeurd: boolean) {
  bezigMet.value = installer.id
  error.value = null
  try {
    const bijgewerkt = await setInstallerApproval(installer.id, goedgekeurd)
    const lijst = overview.value?.installers_
    if (lijst) {
      const plek = lijst.findIndex((i) => i.id === bijgewerkt.id)
      if (plek >= 0) lijst[plek] = bijgewerkt
    }
    if (overview.value) {
      overview.value.pendingInstallers = lijst?.filter((i) => !i.approvedAt).length ?? 0
    }
  } catch (e) {
    error.value = e instanceof Error ? e.message : 'Dat lukte niet.'
  } finally {
    bezigMet.value = null
  }
}

const zichtbaar = computed(() => {
  const term = search.value.trim().toLowerCase()
  return households.value.filter((h) => {
    if (installerFilter.value && h.installerId !== installerFilter.value) return false
    if (alleenActie.value && !teDoen(h)) return false
    if (!term) return true
    return (
      h.name.toLowerCase().includes(term) ||
      (h.city ?? '').toLowerCase().includes(term) ||
      h.installerName.toLowerCase().includes(term)
    )
  })
})

const gefilterdOp = computed(
  () => overview.value?.installers_.find((i) => i.id === installerFilter.value)?.name ?? null,
)

/** Merken die bij klanten hangen terwijl wij ze niet kunnen uitlezen: dat is verloren data. */
const merkenZonderKoppeling = computed(() => (overview.value?.brands ?? []).filter((b) => !b.supported))

/** Een huishouden waar iets aan hapert: een apparaat met een fout of een openstaande melding. */
function hapert(h: AdminHousehold) {
  return h.devicesWithProblem > 0 || h.openAlerts > 0
}

/** Waar valt werk te verzetten: nog niets gekoppeld, of het hapert. */
function teDoen(h: AdminHousehold) {
  return h.devices === 0 || hapert(h)
}

function statusVan(h: AdminHousehold) {
  if (h.devices === 0) return { tekst: 'niets gekoppeld', ernst: 'warn' as const }
  if (hapert(h)) {
    return { tekst: `${h.devicesWithProblem} fout, ${h.openAlerts} melding(en)`, ernst: 'bad' as const }
  }
  if (!h.lastSeen) return { tekst: 'wacht op eerste meting', ernst: 'warn' as const }
  return { tekst: 'in orde', ernst: 'ok' as const }
}

// ---- Wat kan er beter ------------------------------------------------------
// Opmerkingen van bewoners en installateurs. Nieuw staat bovenaan en de rest eronder, want dit is
// een werklijst en geen archief.
//
// Terugkoppelen zit bewust in dezelfde handeling als het zetten van de status, en niet in een
// losse knop ernaast. Feedback die in een put valt krijg je een keer: wie hoort dat zijn punt is
// opgepakt schrijft het volgende ook op, en wie nooit iets hoort schrijft nooit meer iets. Een
// losse knop is een knop die je vergeet.
const feedback = ref<FeedbackRij[]>([])
const feedbackBezig = ref<string | null>(null)
const feedbackNotitie = ref<Record<string, string>>({})

/** Alleen wat nog open staat; afgehandelde punten blijven onderaan staan. */
const feedbackOpen = computed(() => feedback.value.filter((f) => f.status === 'Nieuw'))
const feedbackRest = computed(() => feedback.value.filter((f) => f.status !== 'Nieuw'))

const FEEDBACK_SOORT: Record<string, string> = {
  Beter: 'Kan beter',
  Fout: 'Klopt niet',
  Idee: 'Mist',
  Goed: 'Bevalt',
}

const FEEDBACK_STATUS: Record<string, string> = {
  Nieuw: 'Nieuw',
  Opgepakt: 'Opgepakt',
  Gedaan: 'Gedaan',
  NietGedaan: 'Niet gedaan',
}

async function zetFeedback(rij: FeedbackRij, status: string) {
  if (feedbackBezig.value) return
  feedbackBezig.value = rij.id
  try {
    const bij = await behandelFeedback(rij.id, {
      status,
      notitie: feedbackNotitie.value[rij.id] ?? rij.notitie,
      // Alleen mailen als hij daarom vroeg. Zonder adres is er niets om heen te sturen.
      koppelTerug: !!rij.email,
    })
    Object.assign(rij, bij)
  } catch (e) {
    error.value = e instanceof Error ? e.message : 'Opslaan is niet gelukt.'
  } finally {
    feedbackBezig.value = null
  }
}

// ---- Systeemstatus ---------------------------------------------------------
// Dit blok staat bovenaan omdat een achtergrondtaak die omvalt zich nooit meldt. Een fout komt nog
// in het logboek, maar stilte niet, en bij Wattzicht is stilte een gat in iemands grafiek dat niet
// meer terugkomt. Apart ophalen van de rest: dit ververst zichzelf elke vijf minuten, en een trage
// statuscontrole mag de cijfers eronder niet ophouden.
const status = ref<Systeemstatus | null>(null)
const statusOpen = ref(true)

/** Rijen gegroepeerd onder hun kopje, in de volgorde waarin de server ze stuurt. */
const statusGroepen = computed(() => {
  const rijen = status.value?.rijen ?? []
  const namen: string[] = []
  for (const r of rijen) if (!namen.includes(r.groep)) namen.push(r.groep)
  return namen.map((naam) => ({ naam, rijen: rijen.filter((r) => r.groep === naam) }))
})

/** Wat er dichtgeklapt op de balk staat, zodat je niet hoeft te openen om te weten of het goed is. */
const statusSamenvatting = computed(() => {
  const rijen = status.value?.rijen ?? []
  if (!rijen.length) return 'wordt opgehaald'
  const rood = rijen.filter((r) => r.staat === 'bad').length
  const oranje = rijen.filter((r) => r.staat === 'warn' || r.staat === 'unknown').length
  if (rood) return `${rood} storing${rood === 1 ? '' : 'en'}${oranje ? `, ${oranje} let op` : ''}`
  if (oranje) return `${oranje} let op, verder groen`
  return `alles groen (${rijen.length})`
})

const statusStip = computed(() =>
  status.value?.geheel === 'bad' ? '🔴' : status.value?.geheel === 'ok' ? '🟢' : '🟠',
)

async function laadStatus() {
  status.value = await getAdminStatus()
}

let statusTimer: number | undefined
onMounted(() => {
  laadStatus().catch(() => {})
  statusTimer = window.setInterval(() => laadStatus().catch(() => {}), 5 * 60 * 1000)
})
onBeforeUnmount(() => {
  if (statusTimer) window.clearInterval(statusTimer)
})

async function load() {
  loading.value = true
  error.value = null
  try {
    const [o, h, l, d, n, f] = await Promise.all([
      getAdminOverview(),
      getAdminHouseholds(),
      getAdminAccessLog(),
      getAdminLeads(),
      getAdminOnleesbaar(),
      getAdminFeedback(),
    ])
    overview.value = o
    households.value = h
    log.value = l
    leads.value = d
    onleesbaar.value = n
    feedback.value = f
  } catch (e) {
    error.value = e instanceof Error ? e.message : 'Laden is niet gelukt.'
  } finally {
    loading.value = false
  }
}
// ---- Eén klant openen ------------------------------------------------------
// De tabel liet alleen zien dát er iets haperde, nooit wat. Voor support is juist dat de vraag:
// wie is het, hoe bereik ik hem, welk apparaat geeft welke fout. Daarom een venster boven de lijst
// in plaats van een eigen pagina: je wilt na het bellen zo terug naar de rij eronder.
const klant = ref<AdminHouseholdDetail | null>(null)
const klantOpen = ref(false)
const klantLaadt = ref(false)
const klantFout = ref<string | null>(null)
const uitlezen = ref(false)
const uitleesBericht = ref<string | null>(null)

async function openKlant(id: string) {
  klantOpen.value = true
  klantLaadt.value = true
  klantFout.value = null
  klant.value = null
  uitleesBericht.value = null
  try {
    klant.value = await getAdminHousehold(id)
  } catch (e) {
    klantFout.value = e instanceof Error ? e.message : 'Laden is niet gelukt.'
  } finally {
    klantLaadt.value = false
  }
}

async function nuUitlezen() {
  const id = klant.value?.id
  if (!id || uitlezen.value) return
  uitlezen.value = true
  uitleesBericht.value = null
  try {
    const r = await refreshAdminHousehold(id)
    uitleesBericht.value = r.message
    // Opnieuw ophalen: de foutmelding bij het apparaat is net bijgewerkt.
    klant.value = await getAdminHousehold(id)
  } catch (e) {
    uitleesBericht.value = e instanceof Error ? e.message : 'Uitlezen is niet gelukt.'
  } finally {
    uitlezen.value = false
  }
}

/** Alle mailadressen van de bewoners, voor één mailto-link. */
const klantMail = computed(() => (klant.value?.bewoners ?? []).map((b) => b.email).join(','))

onMounted(load)
</script>

<template>
  <section class="admin">
    <header class="admin__head">
      <h1>Beheer</h1>
      <p>De hele keten: installateurs, hun klanten en wat daar hangt.</p>
    </header>

    <Message v-if="error" severity="error" :closable="false">{{ error }}</Message>

    <!--
      Systeemstatus. Bewust het eerste blok en bewust buiten de v-if op `loading`: of de boel nog
      draait is de vraag die je als eerste stelt, ook als de cijfers eronder nog aan het laden zijn.
    -->
    <section v-if="status" class="stat" :class="`stat--${status.geheel}`">
      <button class="stat__head" type="button" @click="statusOpen = !statusOpen">
        <span class="stat__caret">{{ statusOpen ? '▾' : '▸' }}</span>
        <b>{{ statusStip }} Systeemstatus</b>
        <span class="stat__chip">{{ statusSamenvatting }}</span>
        <span class="stat__when">gecontroleerd {{ relativeTime(status.gecontroleerdUtc) }}</span>
      </button>
      <div v-show="statusOpen" class="stat__body">
        <div v-for="g in statusGroepen" :key="g.naam" class="stat__groep">
          <div class="stat__groep-titel">{{ g.naam }}</div>
          <div class="stat__grid">
            <div
              v-for="r in g.rijen"
              :key="r.sleutel"
              class="stat__rij"
              :class="`stat__rij--${r.staat}`"
              :title="r.wat"
            >
              <span class="stat__stip"></span>
              <span class="stat__label">{{ r.label }}</span>
              <span class="stat__detail">{{ r.detail }}</span>
            </div>
          </div>
        </div>
        <p class="stat__voet">
          Groen draait zoals het hoort. Oranje vraagt aandacht maar houdt niets tegen. Rood betekent
          dat er nu geen data binnenkomt.
        </p>
      </div>
    </section>

    <div v-if="loading" class="admin__tiles">
      <Skeleton v-for="n in 6" :key="n" height="88px" />
    </div>

    <template v-else-if="overview">
      <!-- Wat er te factureren valt en waar werk ligt -->
      <div class="admin__tiles">
        <StatTile
          label="Installateurs betalen ons"
          :value="euro(overview.monthlyRevenueEur)"
          :hint="`${overview.billableHouseholds} boven de eerste ${overview.freeHouseholdsPerInstaller} gratis, ${euro(overview.pricePerHouseholdEur)} per klant`"
        />
        <StatTile
          label="Actieve klanten"
          :value="String(overview.activeHouseholds)"
          :hint="`van ${overview.households} aangemeld`"
        />
        <StatTile
          label="Niets gekoppeld"
          :value="String(overview.householdsWithoutDevice)"
          hint="account gemaakt, verder niets"
        />
        <StatTile
          label="Hapert"
          :value="String(overview.devicesWithProblem + overview.devicesSilent24h)"
          :hint="`${overview.devicesWithProblem} met fout, ${overview.devicesSilent24h} een etmaal stil`"
        />
        <StatTile
          label="Nieuw deze week"
          :value="String(overview.newLast7Days)"
          :hint="`${overview.newLast30Days} in dertig dagen`"
        />
        <StatTile
          label="App op de telefoon"
          :value="String(overview.appInstalls)"
          :hint="`${overview.appInstallsAndroid} Android, ${overview.appInstallsIos} iPhone`"
        />
        <StatTile
          label="Accounts"
          :value="String(overview.accounts)"
          hint="bewoners, installateurs en beheer"
        />
        <StatTile
          label="Demo-aanvragen"
          :value="String(overview.openLeads)"
          hint="installateurs die zich meldden"
        />
      </div>

      <!--
        Wat bewoners beter vinden kunnen. Staat boven de cijfers over klanten, want dit is het enige
        blok op deze pagina waar iemand iets van jou verwacht.
      -->
      <template v-if="feedback.length">
        <h2>Wat kan er beter ({{ feedbackOpen.length }} nieuw)</h2>
        <p class="admin__hint">
          Opmerkingen uit de app. Zet je een punt op opgepakt, gedaan of niet gedaan, dan krijgt de
          afzender daar bericht over, mits hij daarom vroeg. Dat is wat mensen een tweede keer laat
          schrijven.
        </p>
        <div class="fb">
          <article
            v-for="r in [...feedbackOpen, ...feedbackRest]"
            :key="r.id"
            class="fb__kaart"
            :class="{ 'fb__kaart--af': r.status !== 'Nieuw' }"
          >
            <header class="fb__kop">
              <span class="fb__soort" :class="`fb__soort--${r.soort.toLowerCase()}`">
                {{ FEEDBACK_SOORT[r.soort] ?? r.soort }}
              </span>
              <span class="fb__status">{{ FEEDBACK_STATUS[r.status] ?? r.status }}</span>
              <span class="fb__meta">{{ relativeTime(r.createdAt) }}</span>
            </header>

            <p class="fb__tekst">{{ r.tekst }}</p>

            <p class="fb__meta">
              <span v-if="r.woning">{{ r.woning }}</span>
              <span v-if="r.scherm"> · scherm {{ r.scherm }}</span>
              <span v-if="r.appVersie"> · {{ r.appVersie }} ({{ r.platform }})</span>
              <span v-if="r.taal !== 'nl'"> · taal {{ r.taal }}</span>
              <span v-if="r.email"> · wil bericht op {{ r.email }}</span>
              <span v-else> · wil geen bericht</span>
              <span v-if="r.teruggekoppeldAt"> · bericht gestuurd {{ relativeTime(r.teruggekoppeldAt) }}</span>
            </p>

            <input
              v-model="feedbackNotitie[r.id]"
              class="fb__notitie"
              type="text"
              :placeholder="r.notitie ?? 'Notitie voor jezelf, komt niet bij de afzender'"
            />

            <div class="fb__knoppen">
              <button type="button" :disabled="feedbackBezig === r.id" @click="zetFeedback(r, 'Opgepakt')">
                Opgepakt
              </button>
              <button type="button" :disabled="feedbackBezig === r.id" @click="zetFeedback(r, 'Gedaan')">
                Gedaan
              </button>
              <button type="button" :disabled="feedbackBezig === r.id" @click="zetFeedback(r, 'NietGedaan')">
                Niet gedaan
              </button>
            </div>
          </article>
        </div>
      </template>

      <!-- Aanmeldingen die wachten: dit is het enige blok met een knop, dus het staat bovenaan -->
      <template v-if="aanmeldingen.length">
        <h2>Aanmeldingen die wachten</h2>
        <p class="admin__hint">
          Deze bedrijven meldden zich via de site aan. Ze kunnen inloggen en hun logo invullen, maar hun
          code werkt nog niet bij het aanmelden van bewoners. Dat gaat open als je goedkeurt.
        </p>
        <DataTable :value="aanmeldingen" data-key="id" class="admin__table">
          <Column field="name" header="Bedrijf" />
          <Column field="contactPerson" header="Contactpersoon" />
          <Column header="Contact">
            <template #body="{ data }">
              <a v-if="data.contactEmail" :href="`mailto:${data.contactEmail}`">{{ data.contactEmail }}</a>
              <span v-if="data.phone"> · {{ data.phone }}</span>
            </template>
          </Column>
          <Column field="city" header="Plaats" />
          <Column field="customerCount" header="Klanten (opgave)" />
          <Column field="slug" header="Code" />
          <Column header="Aangemeld">
            <template #body="{ data }">{{ relativeTime(data.createdAt) }}</template>
          </Column>
          <Column header="">
            <template #body="{ data }">
              <button
                type="button"
                class="admin__knop"
                :disabled="bezigMet === data.id"
                @click="zetGoedkeuring(data, true)"
              >
                {{ bezigMet === data.id ? 'Bezig…' : 'Goedkeuren' }}
              </button>
            </template>
          </Column>
        </DataTable>
      </template>

      <!-- Abonnementen van bewoners -->
      <h2>Wat bewoners kozen</h2>
      <div class="trechter">
        <div class="trechter__stap">
          <strong>{{ overview.planViaInstaller }}</strong>
          <span>via hun installateur</span>
        </div>
        <div class="trechter__stap">
          <strong>{{ overview.planMonthly }}</strong>
          <span>per maand</span>
        </div>
        <div class="trechter__stap">
          <strong>{{ overview.planYearly }}</strong>
          <span>per jaar</span>
        </div>
      </div>
      <p class="admin__hint">
        Dit is de keuze die ze bij het aanmelden maakten. Er wordt nog niets afgeschreven: er is geen
        betaalpartij aangesloten, dus van bewoners komt vandaag geen euro binnen.
      </p>

      <!-- De trechter: aanmelden is nog geen werkende koppeling -->
      <h2>Van aanmelding tot data</h2>
      <div class="trechter">
        <div class="trechter__stap">
          <strong>{{ overview.households }}</strong>
          <span>aangemeld</span>
        </div>
        <div class="trechter__stap">
          <strong>{{ overview.activeHouseholds }}</strong>
          <span>iets gekoppeld</span>
        </div>
        <div class="trechter__stap">
          <strong>{{ overview.householdsWithDataToday }}</strong>
          <span>data in de laatste 24 uur</span>
        </div>
      </div>
      <p class="admin__hint">
        Het gat tussen de eerste en de tweede stap is de bellijst: die mensen hebben een account en
        verder niets. Het gat tussen de tweede en de derde is techniek die het niet doet.
      </p>

      <!-- Welke merken hangen er echt -->
      <h2>Merken bij klanten</h2>
      <Message v-if="merkenZonderKoppeling.length" severity="warn" :closable="false">
        Bij klanten hangt
        {{ merkenZonderKoppeling.map((b) => `${b.brand} (${b.devices})`).join(', ') }}
        zonder dat wij het kunnen uitlezen. Die data komt nu nergens binnen.
      </Message>
      <DataTable :value="overview.brands ?? []" class="admin__table" data-key="brand">
        <Column field="brand" header="Merk" sortable />
        <Column field="devices" header="Apparaten" sortable />
        <Column field="households" header="Bij klanten" sortable />
        <Column header="Hapert">
          <template #body="{ data }">
            <span :class="{ admin__bad: data.withProblem > 0 }">{{ data.withProblem }}</span>
          </template>
        </Column>
        <Column header="Koppeling">
          <template #body="{ data }">
            <Tag
              :severity="data.supported ? 'success' : 'warning'"
              :value="data.supported ? 'gebouwd' : 'nog niet gebouwd'"
            />
          </template>
        </Column>
      </DataTable>
      <p class="admin__hint">
        Hier staat welke koppeling je als volgende bouwt. Een merk met veel apparaten die falen gaat
        voor een merk dat nog nergens hangt.
      </p>

      <!-- Per installateur -->
      <h2>Installateurs</h2>
      <DataTable
        :value="overview.installers_"
        data-key="id"
        class="admin__table"
        selection-mode="single"
        @row-click="(e: any) => (installerFilter = installerFilter === e.data.id ? null : e.data.id)"
      >
        <Column field="name" header="Bedrijf" sortable />
        <Column field="households" header="Klanten" sortable />
        <Column field="activeHouseholds" header="Actief" sortable />
        <Column header="Niets gekoppeld">
          <template #body="{ data }">
            <span :class="{ admin__warn: data.householdsWithoutDevice > 0 }">
              {{ data.householdsWithoutDevice }}
            </span>
          </template>
        </Column>
        <Column field="newLast30Days" header="Nieuw (30d)" sortable />
        <Column header="Mag meekijken">
          <template #body="{ data }">{{ data.householdsWithAccess }} van {{ data.households }}</template>
        </Column>
        <Column field="devices" header="Apparaten" sortable />
        <Column header="Hapert">
          <template #body="{ data }">
            <span :class="{ admin__bad: data.devicesWithProblem > 0 }">{{ data.devicesWithProblem }}</span>
          </template>
        </Column>
        <Column header="Laatste data">
          <template #body="{ data }">
            {{ data.lastDataAt ? relativeTime(data.lastDataAt) : 'nog nooit' }}
          </template>
        </Column>
        <Column header="Betaalt ons p/m" sortable field="monthlyRevenueEur">
          <template #body="{ data }">
            {{ euro(data.monthlyRevenueEur) }}
            <span v-if="data.billableHouseholds === 0" class="admin__zacht">(nog gratis)</span>
          </template>
        </Column>
        <Column header="Goedgekeurd">
          <template #body="{ data }">
            <Tag
              :severity="data.approvedAt ? 'success' : 'warning'"
              :value="data.approvedAt ? 'ja' : 'wacht'"
            />
            <button
              type="button"
              class="admin__knop admin__knop--zacht"
              :disabled="bezigMet === data.id"
              @click.stop="zetGoedkeuring(data, !data.approvedAt)"
            >
              {{ data.approvedAt ? 'Intrekken' : 'Goedkeuren' }}
            </button>
          </template>
        </Column>
      </DataTable>
      <p class="admin__hint">
        Klik op een bedrijf om de klantenlijst hieronder te filteren. De bedragen zijn wat de
        installateur aan ons betaalt, twee euro per actieve klant boven de eerste vijftig gratis.
        Een installateur verdient niets aan Wattzicht.
      </p>
    </template>

    <!-- Klanten -->
    <h2>
      Klanten
      <span v-if="gefilterdOp" class="admin__zacht">van {{ gefilterdOp }}</span>
    </h2>
    <div class="admin__filters">
      <InputText v-model="search" placeholder="Zoek op naam, plaats of installateur…" class="admin__search" />
      <label class="admin__vink">
        <input v-model="alleenActie" type="checkbox" />
        Alleen waar werk ligt
      </label>
      <button v-if="installerFilter" type="button" class="admin__link" @click="installerFilter = null">
        Filter op bedrijf weghalen
      </button>
    </div>
    <p class="admin__hint">Klik op een regel om de klant te openen: contact, apparaten en wat er misgaat.</p>
    <DataTable
      :value="zichtbaar"
      :loading="loading"
      data-key="id"
      class="admin__table admin__table--klik"
      :rows="25"
      paginator
      selection-mode="single"
      @row-select="openKlant($event.data.id)"
    >
      <Column field="name" header="Klant" sortable />
      <Column field="installerName" header="Installateur" sortable />
      <Column field="city" header="Plaats" sortable />
      <Column field="devices" header="Apparaten" sortable />
      <Column header="Status">
        <template #body="{ data }">
          <span
            :class="{
              admin__bad: statusVan(data).ernst === 'bad',
              admin__warn: statusVan(data).ernst === 'warn',
            }"
          >
            {{ statusVan(data).tekst }}
          </span>
        </template>
      </Column>
      <Column header="Laatste data">
        <template #body="{ data }">{{ data.lastSeen ? relativeTime(data.lastSeen) : 'nog nooit' }}</template>
      </Column>
      <Column header="Sinds">
        <template #body="{ data }">{{ relativeTime(data.createdAt) }}</template>
      </Column>
      <Column header="Meekijken">
        <template #body="{ data }">{{ data.installerAccessGranted ? 'ja' : 'nee' }}</template>
      </Column>
    </DataTable>

    <!-- Demo-aanvragen -->
    <h2>Demo-aanvragen</h2>
    <p class="admin__hint">
      Installateurs die het formulier op de site invulden. Hier kwamen ze eerder nergens aan: ze gingen
      de database in en niemand kreeg bericht.
    </p>
    <DataTable :value="leads" :loading="loading" data-key="id" class="admin__table" :rows="15" paginator>
      <Column header="Wanneer">
        <template #body="{ data }">{{ relativeTime(data.createdAt) }}</template>
      </Column>
      <Column field="company" header="Bedrijf" sortable />
      <Column field="name" header="Naam" />
      <Column header="Contact">
        <template #body="{ data }">
          <a :href="`mailto:${data.email}`">{{ data.email }}</a>
          <span v-if="data.phone"> · {{ data.phone }}</span>
        </template>
      </Column>
      <Column field="customerCount" header="Klanten" sortable />
      <Column field="source" header="Vanaf" />
      <Column header="Status">
        <template #body="{ data }">
          <Tag
            :severity="data.isCustomer ? 'success' : 'info'"
            :value="data.isCustomer ? 'al klant' : 'nabellen'"
          />
        </template>
      </Column>
    </DataTable>

    <!-- Nota's die we niet konden lezen -->
    <h2>Niet gelezen documenten ({{ onleesbaar.length }})</h2>
    <p class="admin__hint">
      Bewoners die een nota uploadden waar wij niets uit haalden. Elke leverancier schrijft zijn
      overzicht anders, dus hier staat het werk: open de tekst, kijk hoe die leverancier het
      opschrijft en voeg het formaat toe. Een lege tekst betekent een scan of een foto zonder
      tekstlaag. Deze regels verdwijnen dertig dagen na de upload vanzelf.
    </p>
    <DataTable :value="onleesbaar" :loading="loading" class="admin__table" :rows="10" paginator>
      <Column header="Wanneer">
        <template #body="{ data }">{{ relativeTime(data.createdAt) }}</template>
      </Column>
      <Column field="fileName" header="Bestand" />
      <Column header="Tekst">
        <template #body="{ data }">
          <span v-if="!data.text">geen tekstlaag (scan of foto)</span>
          <button v-else class="admin__link" type="button" @click="openTekst = openTekst === data.id ? null : data.id">
            {{ openTekst === data.id ? 'verbergen' : `tonen (${data.text.length} tekens)` }}
          </button>
          <pre v-if="openTekst === data.id" class="admin__tekst">{{ data.text }}</pre>
        </template>
      </Column>
    </DataTable>

    <!-- Logboek -->
    <h2>Wie keek er bij wie</h2>
    <p class="admin__hint">
      Elke keer dat een installateur een klant opent of op afstand iets doet, staat het hier. Handig als
      een klant vraagt wie er bij zijn gegevens is geweest.
    </p>
    <DataTable :value="log" :loading="loading" class="admin__table" :rows="15" paginator>
      <Column header="Wanneer">
        <template #body="{ data }">{{ relativeTime(data.at) }}</template>
      </Column>
      <Column field="installerName" header="Installateur" />
      <Column field="householdName" header="Klant" />
      <Column field="action" header="Actie" />
    </DataTable>

    <!-- Eén klant: alles wat je nodig hebt om hem te bellen of zijn storing te duiden -->
    <Dialog
      v-model:visible="klantOpen"
      modal
      dismissable-mask
      :header="klant?.name ?? 'Klant'"
      class="klant"
      :style="{ width: '46rem', maxWidth: '95vw' }"
    >
      <Skeleton v-if="klantLaadt" height="18rem" />
      <Message v-else-if="klantFout" severity="error" :closable="false">{{ klantFout }}</Message>

      <template v-else-if="klant">
        <div class="klant__kop">
          <div>
            <p class="klant__plaats">
              {{ [klant.postalCode, klant.city].filter(Boolean).join(' ') || 'geen adres ingevuld' }}
            </p>
            <p class="admin__zacht">
              Klant van {{ klant.installerName }} · aangemeld {{ relativeTime(klant.createdAt) }} ·
              taal {{ klant.taal }} · plan {{ klant.plan ?? 'onbekend' }}
            </p>
          </div>
          <div class="klant__acties">
            <a v-if="klantMail" class="admin__knop" :href="`mailto:${klantMail}`">Mailen</a>
            <button type="button" class="admin__knop" :disabled="uitlezen" @click="nuUitlezen">
              {{ uitlezen ? 'Bezig…' : 'Nu uitlezen' }}
            </button>
          </div>
        </div>

        <Message v-if="uitleesBericht" severity="info" :closable="false">{{ uitleesBericht }}</Message>

        <div class="klant__cijfers">
          <div><strong>{{ klant.apparaten.length }}</strong><span>apparaten</span></div>
          <div><strong>{{ klant.metingenLaatste24Uur }}</strong><span>metingen (24 uur)</span></div>
          <div>
            <strong>{{ klant.lastSeen ? relativeTime(klant.lastSeen) : 'nooit' }}</strong>
            <span>laatste data</span>
          </div>
          <div><strong>{{ klant.installerAccessGranted ? 'ja' : 'nee' }}</strong><span>meekijken</span></div>
        </div>

        <h3>Bewoners</h3>
        <p v-if="!klant.bewoners.length" class="admin__zacht">Geen account aan deze woning gekoppeld.</p>
        <ul v-else class="klant__lijst">
          <li v-for="b in klant.bewoners" :key="b.email">
            <a :href="`mailto:${b.email}`">{{ b.email }}</a>
            <span class="admin__zacht">
              · {{ b.rol }} · {{ b.emailBevestigd ? 'bevestigd' : 'nog niet bevestigd' }}
              · sinds {{ relativeTime(b.createdAt) }}
            </span>
          </li>
        </ul>

        <h3>Apparaten</h3>
        <p v-if="!klant.apparaten.length" class="admin__zacht">
          Niets gekoppeld. Dit is een account en verder niets; hier valt te bellen.
        </p>
        <ul v-else class="klant__lijst">
          <li v-for="a in klant.apparaten" :key="a.id">
            <strong>{{ a.merk }}</strong> {{ a.naam }}
            <span class="admin__zacht">
              · {{ a.type }}<template v-if="a.externalId"> · {{ a.externalId }}</template>
              · {{ a.lastSeen ? relativeTime(a.lastSeen) : 'nog nooit data' }}
            </span>
            <p v-if="a.lastError" class="admin__bad klant__fout">{{ a.lastError }}</p>
          </li>
        </ul>

        <h3>Openstaande meldingen</h3>
        <p v-if="!klant.meldingen.length" class="admin__zacht">Geen.</p>
        <ul v-else class="klant__lijst">
          <li v-for="(m, i) in klant.meldingen" :key="i">
            <strong>{{ m.apparaat }}</strong> {{ m.bericht }}
            <span class="admin__zacht">· {{ m.type }} · sinds {{ relativeTime(m.since) }}</span>
          </li>
        </ul>

        <h3>Installateur</h3>
        <p>
          {{ klant.installerName }}
          <span v-if="klant.installerEmail" class="admin__zacht">
            · <a :href="`mailto:${klant.installerEmail}`">{{ klant.installerEmail }}</a>
          </span>
          <span v-if="klant.installerPhone" class="admin__zacht"> · {{ klant.installerPhone }}</span>
        </p>
      </template>
    </Dialog>
  </section>
</template>

<style scoped>
.admin__table--klik :deep(tbody tr) {
  cursor: pointer;
}
.klant__kop {
  display: flex;
  flex-wrap: wrap;
  gap: 1rem;
  justify-content: space-between;
  align-items: flex-start;
  margin-bottom: 1rem;
}
.klant__plaats {
  font-weight: 600;
  margin: 0 0 0.15rem;
}
.klant__acties {
  display: flex;
  gap: 0.5rem;
}
.klant__cijfers {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(8rem, 1fr));
  gap: 0.75rem;
  margin: 1rem 0 0.5rem;
}
.klant__cijfers div {
  background: var(--wz-surface-2, rgba(0, 0, 0, 0.03));
  border-radius: 10px;
  padding: 0.6rem 0.75rem;
}
.klant__cijfers strong {
  display: block;
  font-size: 1.05rem;
}
.klant__cijfers span {
  font-size: 0.8rem;
  opacity: 0.7;
}
.klant__lijst {
  list-style: none;
  margin: 0 0 0.5rem;
  padding: 0;
  display: grid;
  gap: 0.5rem;
}
.klant__lijst li {
  border-bottom: 1px solid var(--wz-line);
  padding-bottom: 0.5rem;
}
.klant__fout {
  margin: 0.25rem 0 0;
  font-size: 0.85rem;
}

.admin__link {
  background: none;
  border: 0;
  padding: 0;
  color: var(--p-primary-color, #0a7);
  cursor: pointer;
  text-decoration: underline;
}
.admin__tekst {
  margin: 0.5rem 0 0;
  max-height: 20rem;
  overflow: auto;
  white-space: pre-wrap;
  font-size: 0.8rem;
  background: rgba(0, 0, 0, 0.04);
  padding: 0.6rem;
  border-radius: 6px;
}
.admin__head h1 {
  margin: 0;
}
.admin__head p {
  margin: 4px 0 18px;
  color: var(--wz-text-soft, #94a3b8);
}
.admin__tiles {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(170px, 1fr));
  gap: 12px;
  margin-bottom: 26px;
}
.admin h2 {
  margin: 28px 0 10px;
}
.admin__table {
  font-size: 0.92rem;
}
.admin__filters {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 14px;
  margin-bottom: 10px;
}
.admin__search {
  width: 100%;
  max-width: 420px;
}
.admin__vink {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 0.9rem;
}
.admin__link {
  background: none;
  border: 0;
  padding: 0;
  font: inherit;
  color: inherit;
  text-decoration: underline;
  cursor: pointer;
  opacity: 0.8;
}
/* Een echte knop, niet een klikbare div: toetsenbord, focus en schermlezer werken dan gewoon. */
.admin__knop {
  min-height: 36px;
  padding: 7px 14px;
  border-radius: 999px;
  border: 1.5px solid var(--wz-accent-500, #f5c518);
  background: var(--wz-accent-500, #f5c518);
  color: var(--wz-navy-900, #0a2540);
  font: inherit;
  font-weight: 700;
  font-size: 0.86rem;
  cursor: pointer;
  transition: filter 150ms ease;
}
.admin__knop:hover:not(:disabled) {
  filter: brightness(1.08);
}
.admin__knop:disabled {
  opacity: 0.6;
  cursor: default;
}
.admin__knop--zacht {
  margin-left: 8px;
  background: none;
  border-color: var(--wz-line-strong, #2e4573);
  color: inherit;
  font-weight: 600;
}

@media (prefers-reduced-motion: reduce) {
  .admin__knop {
    transition: none;
  }
}

.admin__hint {
  color: var(--wz-text-soft, #94a3b8);
  font-size: 0.88rem;
  margin: 8px 0 0;
}
.admin__zacht {
  color: var(--wz-text-soft, #94a3b8);
  font-weight: 400;
  font-size: 0.88em;
}
.admin__bad {
  color: #f97316;
  font-weight: 600;
}
.admin__warn {
  color: #eab308;
  font-weight: 600;
}

/* De trechter: drie getallen naast elkaar, geen grafiek. Met drie stappen leest een rij sneller. */
.trechter {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
  gap: 12px;
}
.trechter__stap {
  padding: 14px 16px;
  border-radius: 12px;
  background: rgb(255 255 255 / 0.04);
  border: 1px solid rgb(255 255 255 / 0.08);
  display: flex;
  flex-direction: column;
  gap: 2px;
}
.trechter__stap strong {
  font-size: 1.6rem;
  line-height: 1.1;
}
.trechter__stap span {
  color: var(--wz-text-soft, #94a3b8);
  font-size: 0.86rem;
}

/* ---- Systeemstatus -------------------------------------------------------
   Drie kleuren met een vaste betekenis: groen draait, oranje vraagt aandacht, rood betekent geen
   data. De kleur zit op de rand van het blok en op de stip per rij, niet op de achtergrond: een
   blok met een rode vulling leest als een foutmelding, en dit is een overzicht. */
.stat {
  border: 1px solid var(--wz-border, rgba(0, 0, 0, 0.12));
  border-left-width: 4px;
  border-radius: 12px;
  margin-bottom: 1.25rem;
  background: var(--wz-surface, transparent);
}
.stat--ok {
  border-left-color: #16a34a;
}
.stat--warn,
.stat--unknown {
  border-left-color: #f59e0b;
}
.stat--bad {
  border-left-color: #dc2626;
}
.stat__head {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.6rem;
  width: 100%;
  padding: 0.7rem 0.9rem;
  background: none;
  border: 0;
  font: inherit;
  color: inherit;
  text-align: left;
  cursor: pointer;
}
.stat__caret {
  opacity: 0.6;
}
.stat__chip {
  font-size: 0.8rem;
  padding: 0.1rem 0.5rem;
  border-radius: 999px;
  background: var(--wz-surface-2, rgba(0, 0, 0, 0.06));
}
.stat__when {
  margin-left: auto;
  font-size: 0.78rem;
  opacity: 0.6;
}
.stat__body {
  padding: 0 0.9rem 0.8rem;
}
.stat__groep-titel {
  font-size: 0.78rem;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  opacity: 0.6;
  margin: 0.5rem 0 0.35rem;
}
.stat__grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(19rem, 1fr));
  gap: 0.3rem 1.25rem;
}
.stat__rij {
  display: flex;
  align-items: baseline;
  gap: 0.5rem;
  padding: 0.22rem 0;
  font-size: 0.86rem;
}
.stat__stip {
  flex: none;
  width: 0.55rem;
  height: 0.55rem;
  border-radius: 50%;
  background: #94a3b8;
}
.stat__rij--ok .stat__stip {
  background: #16a34a;
}
.stat__rij--warn .stat__stip,
.stat__rij--unknown .stat__stip {
  background: #f59e0b;
}
.stat__rij--bad .stat__stip {
  background: #dc2626;
}
.stat__label {
  flex: none;
  font-weight: 600;
}
.stat__detail {
  opacity: 0.75;
}
/* Een rode rij mag opvallen zonder dat de rest schreeuwt. */
.stat__rij--bad .stat__detail {
  opacity: 1;
  color: #dc2626;
}
.stat__voet {
  margin: 0.8rem 0 0;
  font-size: 0.78rem;
  opacity: 0.6;
}

/* ---- Wat kan er beter ----------------------------------------------------
   Kaarten en geen tabel. De tekst is het belangrijkste veld en die past niet in een kolom; in een
   tabel lees je de helft van een opmerking en dat is precies het stuk waar het om gaat. */
.fb {
  display: grid;
  gap: 0.75rem;
  margin-bottom: 1.5rem;
}
.fb__kaart {
  border: 1px solid var(--wz-border, rgba(0, 0, 0, 0.12));
  border-radius: 12px;
  padding: 0.85rem 1rem;
}
/* Afgehandelde punten blijven staan maar vragen geen aandacht meer. */
.fb__kaart--af {
  opacity: 0.6;
}
.fb__kop {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.6rem;
  margin-bottom: 0.4rem;
}
.fb__soort {
  font-size: 0.75rem;
  font-weight: 600;
  padding: 0.1rem 0.5rem;
  border-radius: 999px;
  background: var(--wz-surface-2, rgba(0, 0, 0, 0.06));
}
.fb__soort--fout {
  background: rgba(220, 38, 38, 0.15);
}
.fb__soort--goed {
  background: rgba(22, 163, 74, 0.15);
}
.fb__status {
  font-size: 0.78rem;
  opacity: 0.75;
}
.fb__tekst {
  margin: 0 0 0.4rem;
  white-space: pre-wrap;
}
.fb__meta {
  margin: 0;
  font-size: 0.78rem;
  opacity: 0.65;
}
.fb__notitie {
  width: 100%;
  margin: 0.6rem 0 0.5rem;
  padding: 0.4rem 0.6rem;
  border: 1px solid var(--wz-border, rgba(0, 0, 0, 0.12));
  border-radius: 8px;
  background: transparent;
  color: inherit;
  font: inherit;
}
.fb__knoppen {
  display: flex;
  flex-wrap: wrap;
  gap: 0.4rem;
}
.fb__knoppen button {
  padding: 0.3rem 0.7rem;
  border: 1px solid var(--wz-border, rgba(0, 0, 0, 0.12));
  border-radius: 8px;
  background: transparent;
  color: inherit;
  font: inherit;
  font-size: 0.82rem;
  cursor: pointer;
}
.fb__knoppen button:disabled {
  opacity: 0.5;
  cursor: default;
}

/* Op een telefoon is een brede tabel onleesbaar; laat hem scrollen in plaats van de pagina
   zijwaarts te laten uitrekken. */
@media (max-width: 760px) {
  .admin__table {
    display: block;
    overflow-x: auto;
  }
  .stat__rij {
    flex-wrap: wrap;
  }
  .stat__when {
    margin-left: 0;
    flex-basis: 100%;
  }
}
</style>
