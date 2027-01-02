<script setup lang="ts">
/** Het beginscherm van een bewoner op de website: wat er nu gebeurt, wat het opleverde en wat er gekoppeld is. */
import { computed, onBeforeUnmount, onMounted, ref } from 'vue'
import {
  ApiError,
  bevestigingOpnieuw,
  getDashboard,
  getMe,
  getMyDevices,
  type Dashboard,
  type DeviceSummary,
  type Me,
} from '@/api/client'
import { dateTime, euro, kwh, relativeTime, watt } from '@/utils/format'

const ik = ref<Me | null>(null)
const cijfers = ref<Dashboard | null>(null)
const apparaten = ref<DeviceSummary[]>([])
const laden = ref(true)
const fout = ref(false)

async function haalOp() {
  try {
    const [d, a] = await Promise.all([getDashboard(), getMyDevices()])
    cijfers.value = d
    apparaten.value = a
    fout.value = false
  } catch {
    fout.value = true
  } finally {
    laden.value = false
  }
}

let klok: ReturnType<typeof setInterval> | undefined
onMounted(async () => {
  getMe()
    .then((m) => (ik.value = m))
    .catch(() => {
      /* dan zonder naam */
    })
  klok = setInterval(() => {
    if (!document.hidden) haalOp()
  }, 60_000)
  await haalOp()
})
onBeforeUnmount(() => clearInterval(klok))

const live = computed(() => cijfers.value?.live)
// Zonder meting geen getal: 0 W zou iets beweren wat we niet weten.
const nu = computed(() => {
  const l = live.value
  if (!l?.updatedAt) return []
  const rij = [
    { naam: 'Zon', waarde: watt(l.pvPowerW), uitleg: l.pvPowerW > 20 ? 'je panelen leveren' : 'geen opwek', kleur: 'solar' },
  ]
  if (l.hasLoadData) rij.push({ naam: 'Huis', waarde: watt(l.loadPowerW), uitleg: 'verbruikt nu', kleur: 'home' })
  if (l.hasGridData) {
    const uitleg = l.gridPowerW < -20 ? 'je levert terug' : l.gridPowerW > 20 ? 'je neemt af' : 'in balans'
    rij.push({ naam: 'Net', waarde: watt(l.gridPowerW), uitleg, kleur: 'grid' })
  }
  if (l.hasBattery) {
    const uitleg = l.batteryPowerW < -20 ? 'laadt op' : l.batteryPowerW > 20 ? 'levert aan huis' : 'in rust'
    rij.push({ naam: 'Batterij', waarde: l.batterySoc == null ? watt(l.batteryPowerW) : `${Math.round(l.batterySoc)}%`, uitleg, kleur: 'battery' })
  }
  if (l.hasCharger) {
    rij.push({ naam: 'Laadpaal', waarde: watt(l.chargerPowerW), uitleg: l.chargerPowerW > 20 ? 'auto laadt' : 'laadt niet', kleur: 'charger' })
  }
  return rij
})
const perioden = computed(() =>
  cijfers.value
    ? [
        { naam: 'Vandaag', d: cijfers.value.today },
        { naam: 'Deze maand', d: cijfers.value.thisMonth },
        { naam: 'Dit jaar', d: cijfers.value.thisYear },
      ]
    : [],
)
const meldingen = computed(() => cijfers.value?.alerts.filter((a) => !a.resolvedAt) ?? [])

const mailStand = ref<'' | 'bezig' | 'verstuurd' | 'wacht'>('')
async function stuurOpnieuw() {
  mailStand.value = 'bezig'
  try {
    await bevestigingOpnieuw()
    mailStand.value = 'verstuurd'
  } catch (e) {
    mailStand.value = e instanceof ApiError && e.status === 429 ? 'wacht' : ''
  }
}
</script>

<template>
  <section class="wz-section mijn">
    <div class="wz-wrap">
      <header class="mijn__kop">
        <h1>{{ ik?.household?.name ?? 'Mijn woning' }}</h1>
        <p v-if="live?.updatedAt" class="mijn__zacht">Laatste meting {{ relativeTime(live.updatedAt) }}</p>
      </header>

      <div v-if="ik && !ik.emailVerified" class="mijn__let-op">
        <p>
          Bevestig je e-mailadres met de link in de mail die we naar {{ ik.email }} stuurden. Zonder bevestiging wordt je
          account na zeven dagen verwijderd.
        </p>
        <p v-if="mailStand === 'verstuurd'" role="status"><b>De mail is opnieuw verstuurd.</b></p>
        <p v-else-if="mailStand === 'wacht'" role="status">
          <b>We stuurden net al een mail. Probeer het over een paar minuten nog eens.</b>
        </p>
        <button v-else type="button" class="mijn__link" :disabled="mailStand === 'bezig'" @click="stuurOpnieuw">
          Stuur de mail opnieuw
        </button>
      </div>

      <p v-if="laden" class="mijn__zacht" role="status">Je cijfers worden opgehaald…</p>
      <div v-else-if="fout && !cijfers" class="wz-panel mijn__blok">
        <p>We konden je cijfers niet ophalen.</p>
        <button type="button" class="wz-btn wz-btn--ghost" @click="haalOp">Probeer opnieuw</button>
      </div>

      <div v-else-if="!apparaten.length" class="wz-panel mijn__leeg">
        <h2>Koppel je eerste apparaat</h2>
        <p>Kies je merk en vul de gegevens in. Daarna zie je hier wat je opwekt, gebruikt en bespaart.</p>
        <div class="mijn__knoppen">
          <RouterLink to="/koppelen" class="wz-btn wz-btn--primary">Apparaat koppelen</RouterLink>
          <RouterLink to="/app" class="wz-btn wz-btn--ghost">Liever in de app</RouterLink>
        </div>
        <p class="mijn__zacht">Alfen, Peblar en de P1-meter koppel je in de app, op je eigen wifi.</p>
      </div>

      <template v-else>
        <ul v-if="meldingen.length" class="mijn__meldingen">
          <li v-for="m in meldingen" :key="m.id">
            <b>{{ m.deviceName }}</b> {{ m.message }} <span>Sinds {{ dateTime(m.since) }}.</span>
          </li>
        </ul>

        <h2>Nu</h2>
        <p v-if="!nu.length" class="wz-panel mijn__blok">
          De eerste meting is nog niet binnen. Dat duurt meestal een paar minuten, bij Enphase een paar uur.
        </p>
        <div v-else class="mijn__nu">
          <div v-for="t in nu" :key="t.naam" class="tegel" :style="{ '--c': `var(--wz-energy-${t.kleur})` }">
            <span class="tegel__naam">{{ t.naam }}</span>
            <b class="wz-num">{{ t.waarde }}</b>
            <span class="tegel__uitleg">{{ t.uitleg }}</span>
          </div>
        </div>

        <h2>Opgewekt en bespaard</h2>
        <div class="mijn__perioden">
          <div v-for="p in perioden" :key="p.naam" class="wz-panel periode">
            <h3>{{ p.naam }}</h3>
            <b class="periode__euro wz-num">{{ euro(p.d.savedEur) }}</b>
            <span class="mijn__zacht">bespaard</span>
            <dl>
              <div><dt>Opgewekt</dt><dd>{{ kwh(p.d.pvKwh) }} kWh</dd></div>
              <div><dt>Zelf gebruikt</dt><dd>{{ kwh(p.d.selfUseKwh) }} kWh</dd></div>
              <div v-if="p.d.exportKwh"><dt>Teruggeleverd</dt><dd>{{ kwh(p.d.exportKwh) }} kWh</dd></div>
              <div v-if="p.d.chargedKwh"><dt>Auto geladen</dt><dd>{{ kwh(p.d.chargedKwh) }} kWh</dd></div>
            </dl>
          </div>
        </div>

        <div class="mijn__appkop">
          <h2>Je apparaten</h2>
          <RouterLink to="/koppelen" class="wz-btn wz-btn--ghost">Apparaat toevoegen</RouterLink>
        </div>
        <ul class="wz-panel mijn__apparaten">
          <li v-for="d in apparaten" :key="d.id">
            <div><b>{{ d.name || d.brand }}</b><span class="mijn__zacht">{{ d.brand }}</span></div>
            <span v-if="d.lastError" class="stand stand--fout">{{ d.lastError }}</span>
            <span v-else-if="d.lastSeen" class="stand">{{ relativeTime(d.lastSeen) }}</span>
            <span v-else class="stand">wacht op de eerste meting</span>
          </li>
        </ul>

        <p class="mijn__zacht mijn__app">
          Meldingen, grafieken per dag en advies staan in <RouterLink to="/app">de app</RouterLink>. Je logt daar in met
          hetzelfde account.
        </p>
      </template>
    </div>
  </section>
</template>

<style scoped>
.mijn h2 {
  margin: 32px 0 12px;
  font-size: 1.3rem;
}
.mijn__kop {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: 4px 20px;
}
.mijn__kop h1,
.mijn__kop p {
  margin: 0;
}
.mijn__zacht {
  color: var(--wz-text-soft);
  font-size: 0.95rem;
}
.mijn__let-op {
  margin-top: 20px;
  padding: 14px 18px;
  border-radius: var(--wz-radius-card);
  background: var(--wz-warning-bg);
  color: var(--wz-warning-text);
  overflow-wrap: anywhere;
}
.mijn__let-op p {
  margin: 0 0 6px;
}
.mijn__link {
  min-height: 44px;
  padding: 0;
  border: 0;
  background: none;
  font: inherit;
  font-weight: 600;
  color: inherit;
  text-decoration: underline;
  cursor: pointer;
}
.mijn__blok {
  padding: 20px;
}
.mijn__leeg {
  display: grid;
  gap: 12px;
  margin-top: 24px;
  padding: 28px;
}
.mijn__leeg h2,
.mijn__leeg p {
  margin: 0;
}
.mijn__knoppen {
  display: flex;
  flex-wrap: wrap;
  gap: 10px;
}
.mijn__meldingen {
  display: grid;
  gap: 8px;
  margin: 20px 0 0;
  padding: 0;
  list-style: none;
}
.mijn__meldingen li {
  padding: 12px 16px;
  border-radius: var(--wz-radius-card);
  background: var(--wz-error-bg);
  color: var(--wz-error-text);
}
.mijn__nu {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(140px, 1fr));
  gap: 12px;
}
.tegel {
  display: grid;
  gap: 2px;
  padding: 16px 18px;
  border: 1px solid var(--wz-line);
  border-top: 4px solid var(--c);
  border-radius: var(--wz-radius-card);
  background: var(--wz-surface);
}
.tegel__naam {
  font-weight: 600;
}
.tegel b {
  font-size: 1.7rem;
  color: var(--wz-heading);
}
.tegel__uitleg {
  font-size: 0.9rem;
  color: var(--wz-text-soft);
}
.mijn__perioden {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(230px, 1fr));
  gap: 12px;
}
.periode {
  padding: 18px 20px;
}
.periode h3 {
  margin: 0 0 6px;
  font-size: 1rem;
}
.periode__euro {
  margin-right: 6px;
  font-size: 1.6rem;
  color: var(--wz-heading);
}
.periode dl {
  display: grid;
  gap: 6px;
  margin: 14px 0 0;
}
.periode dl div {
  display: flex;
  justify-content: space-between;
  gap: 12px;
}
.periode dt {
  color: var(--wz-text-soft);
}
.periode dd {
  margin: 0;
  font-weight: 600;
  font-variant-numeric: tabular-nums;
}
.mijn__appkop {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 0 16px;
  margin-top: 32px;
}
.mijn__appkop h2 {
  margin: 0 0 12px;
}
.mijn__appkop .wz-btn {
  margin-bottom: 12px;
}
.mijn__apparaten {
  margin: 0;
  padding: 4px 20px;
  list-style: none;
}
.mijn__apparaten li {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  gap: 4px 16px;
  padding: 14px 0;
  border-top: 1px solid var(--wz-divider);
}
.mijn__apparaten li:first-child {
  border-top: 0;
}
.mijn__apparaten .mijn__zacht {
  margin-left: 8px;
}
.stand {
  font-size: 0.92rem;
  color: var(--wz-text-soft);
}
.stand--fout {
  color: var(--wz-error-text);
}
.mijn__app {
  margin-top: 24px;
}
.mijn__app a {
  color: var(--wz-text);
  font-weight: 600;
}
</style>
