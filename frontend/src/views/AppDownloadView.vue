<script setup lang="ts">
import { RouterLink } from 'vue-router'
import PhonePreview from '@/components/PhonePreview.vue'

import { APP_STORE_URL, PLAY_STORE_URL } from '@/utils/winkels'

const guides = [
  {
    brand: 'Growatt',
    kind: 'Omvormer',
    connected: true,
    steps: [
      'Open de ShinePhone-app en ga naar Ik → API Token.',
      'Maak een token aan en kopieer die.',
      'Plak de token in Wattzicht bij Apparaat toevoegen → Growatt.',
    ],
  },
  {
    brand: 'SolaX',
    kind: 'Omvormer en batterij',
    connected: true,
    steps: [
      'Log in op solaxcloud.com en ga naar Service → API. Kopieer je TokenID.',
      'Zoek het registratienummer (10 tekens) op de wifi-stick aan je omvormer.',
      'Vul beide in bij Apparaat toevoegen → SolaX. Heb je een hybride, dan verschijnt je batterij er automatisch bij.',
      'SolaX-laadpaal? Kies SolaX laadpaal en vul hetzelfde TokenID plus het serienummer van de laadpaal in.',
    ],
  },
  {
    brand: 'Sessy',
    kind: 'Thuisbatterij',
    connected: true,
    steps: [
      'Zoek de gebruikersnaam en het wachtwoord op de sticker van je Sessy-dongle.',
      'Vul ze in bij Apparaat toevoegen → Sessy.',
      'Je batterij verschijnt binnen vijf minuten met laadstatus.',
    ],
  },
  {
    brand: 'Alfen',
    kind: 'Laadpaal',
    connected: true,
    steps: [
      'Dit gaat via de app, want een Alfen leest alleen uit op je eigen netwerk.',
      'Tik in de app op Zoek mijn laadpaal, of vul het IP-adres van de paal in.',
      'Vul het installateurswachtwoord in dat op de sticker in de paal staat.',
      'Hangt je paal bij 50five, E-Flux of de lease, dan zit die partij ertussen en lukt het niet.',
    ],
  },
  {
    brand: 'Zaptec',
    kind: 'Laadpaal',
    connected: true,
    steps: [
      'Log in met je eigen Zaptec-account bij Apparaat toevoegen → Zaptec.',
      'Je palen verschijnen in de lijst; kies de jouwe.',
      'Vanaf dat moment komen je laadsessies binnen, ook die van eerder deze maand.',
    ],
  },
  {
    brand: 'Peblar',
    kind: 'Laadpaal',
    connected: true,
    steps: [
      'Ook deze leest de app lokaal uit, dus je telefoon moet op dezelfde wifi zitten.',
      'Maak in het webscherm van de paal een API-token aan.',
      'Vul het IP-adres van de paal en dat token in bij Apparaat toevoegen → Peblar.',
    ],
  },
  {
    brand: 'Enphase',
    kind: 'Micro-omvormers',
    connected: true,
    steps: [
      'Wij lezen de IQ Gateway in je meterkast uit, niet de cloud van Enphase.',
      'Tik op Zoek mijn gateway op wifi; de app vindt het adres zelf.',
      'Haal één keer een token op bij Enphase (de app opent de juiste pagina) en plak dat erin.',
    ],
  },
  {
    brand: 'SolarEdge',
    kind: 'Omvormer en batterij',
    connected: true,
    steps: [
      'Log in op het SolarEdge-monitoringportaal en ga naar Beheer, tabblad Sitetoegang.',
      'Maak daar een API-sleutel aan. Zie je dat tabblad niet, vraag je installateur dan om eigenaarsrechten.',
      'Vul de sleutel in bij Apparaat toevoegen → SolarEdge.',
    ],
  },
  {
    brand: 'Easee',
    kind: 'Laadpaal',
    connected: true,
    steps: ['Log in met je eigen Easee-account bij Apparaat toevoegen → Easee.', 'Je palen verschijnen in de lijst; kies de jouwe.'],
  },
  {
    brand: 'P1-meter',
    kind: 'Slimme meter uitlezen',
    connected: true,
    steps: [
      'Een dongle in de P1-poort van je slimme meter laat zien wat je van het net haalt en teruglevert.',
      'De app zoekt de dongle zelf op je wifi; je hoeft geen IP-adres op te zoeken.',
      'Nu met HomeWizard; andere kastjes komen erbij.',
    ],
  },
  {
    brand: 'Deye / Solarman',
    kind: 'Hybride omvormer',
    connected: false,
    steps: ['Koppeling via je Solarman-account.', 'Hier zijn we nog mee bezig.'],
  },
]
</script>

<template>
  <section class="top">
    <div class="wz-wrap top__grid">
      <div class="top__copy">
        <h1>Download de app</h1>
        <p class="wz-lead">
          Gratis voor iOS en Android. Heeft je installateur Wattzicht voor je klaargezet? Log dan in met het e-mailadres
          dat je van hen kreeg. Anders maak je zelf een account.
        </p>
        <div class="stores">
          <a :href="APP_STORE_URL" class="store" target="_blank" rel="noopener" aria-label="Download Wattzicht in de App Store">
            <i class="pi pi-apple" aria-hidden="true"></i>
            <span><small>Download in de</small><b>App Store</b></span>
          </a>
          <a :href="PLAY_STORE_URL" class="store" target="_blank" rel="noopener" aria-label="Download Wattzicht in Google Play">
            <i class="pi pi-google" aria-hidden="true"></i>
            <span><small>Ontdek het op</small><b>Google Play</b></span>
          </a>
        </div>
        <p class="top__note">
          Liever geen app? Je apparaten koppel je ook <RouterLink to="/koppelen">hier op de website</RouterLink>.
        </p>
      </div>
      <div class="top__phone">
        <PhonePreview />
      </div>
    </div>
  </section>

  <section class="wz-section">
    <div class="wz-wrap">
      <div class="head">
        <h2>Zo koppel je je apparaten</h2>
        <p class="wz-lead">
          Per merk is het net even anders. Je doet dit één keer; daarna leest Wattzicht elke vijf minuten je gegevens
          uit.
        </p>
      </div>
      <div class="guides">
        <article v-for="g in guides" :key="g.brand" class="guide wz-panel" :class="{ 'guide--soon': !g.connected }">
          <header class="guide__head">
            <div>
              <h3>{{ g.brand }}</h3>
              <span class="guide__kind">{{ g.kind }}</span>
            </div>
            <span class="guide__state">{{ g.connected ? 'Beschikbaar' : 'Binnenkort' }}</span>
          </header>
          <ol class="guide__steps">
            <li v-for="s in g.steps" :key="s">{{ s }}</li>
          </ol>
        </article>
      </div>
    </div>
  </section>
</template>

<style scoped>
.top {
  padding-block: clamp(40px, 7vw, 96px) clamp(40px, 6vw, 72px);
}
.top__grid {
  display: grid;
  grid-template-columns: minmax(0, 1.2fr) minmax(0, 0.8fr);
  gap: clamp(32px, 6vw, 72px);
  align-items: center;
}
.top__copy {
  display: grid;
  gap: 22px;
  justify-items: start;
}
.top__note {
  font-size: 0.95rem;
  color: var(--wz-text-soft);
  max-width: 50ch;
}
.stores {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
}
.store {
  display: inline-flex;
  align-items: center;
  gap: 12px;
  padding: 10px 20px 10px 16px;
  border-radius: 14px;
  background: var(--wz-text);
  color: var(--wz-navy-900);
  text-decoration: none;
  min-width: 190px;
  border: 1.5px solid transparent;
  transition: transform 120ms ease;
}
.store:hover {
  transform: translateY(-1px);
}
.store .pi {
  font-size: 1.6rem;
}
.store span {
  display: grid;
  line-height: 1.15;
}
.store small {
  font-size: 0.72rem;
  opacity: 0.8;
}
.store b {
  font-size: 1.15rem;
  font-weight: 700;
}

.head {
  display: grid;
  gap: 14px;
  max-width: 64ch;
  margin-bottom: clamp(24px, 4vw, 40px);
}
.guides {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(290px, 1fr));
  gap: 16px;
}
.guide {
  padding: 24px;
  display: grid;
  gap: 16px;
  align-content: start;
}
.guide--soon {
  background: transparent;
  border-style: dashed;
}
.guide__head {
  display: flex;
  justify-content: space-between;
  align-items: start;
  gap: 12px;
}
.guide__kind {
  font-size: 0.9rem;
  color: var(--wz-text-soft);
}
.guide__state {
  font-size: 0.8rem;
  font-weight: 700;
  padding: 4px 10px;
  border-radius: 999px;
  background: color-mix(in srgb, var(--wz-energy-battery) 16%, transparent);
  color: var(--wz-energy-battery);
  white-space: nowrap;
}
.guide--soon .guide__state {
  background: var(--wz-surface-2);
  color: var(--wz-text-soft);
}
.guide__steps {
  margin: 0;
  padding-left: 20px;
  display: grid;
  gap: 8px;
  color: var(--wz-text-soft);
}
.guide__steps li::marker {
  font-weight: 700;
  color: var(--wz-text);
}

@media (max-width: 820px) {
  .top__grid {
    grid-template-columns: 1fr;
  }
}
</style>
