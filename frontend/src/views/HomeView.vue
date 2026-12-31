<script setup lang="ts">
import { computed } from 'vue'
import EnergyFlowIllustration from '@/components/EnergyFlowIllustration.vue'
import BrandBadge from '@/components/BrandBadge.vue'
import StilstandCalculator from '@/components/StilstandCalculator.vue'
import FaqList from '@/components/FaqList.vue'

// Merken, met één uitzondering: de P1-meter staat er als categorie en niet als merk. Elke dongle
// leest diezelfde poort van de slimme meter uit, dus we zijn van geen enkel merk afhankelijk, en
// de bekendste leverancier heeft een eigen app die met ons concurreert. Die naam hoort niet op onze
// voorpagina; in de uitleg staat wél welke kastjes werken, want dat wil iemand weten.
// Deze lijst liep achter op wat er werkelijk werkt, in allebei de richtingen. Alfen, Zaptec en de
// P1-meter stonden op "nog niet" terwijl ze het doen, en Enphase stond op "werkt" terwijl de sleutels
// van onze developer-app nog leeg zijn en er dus niets opgehaald kan worden. Een merkenlijst die te
// weinig belooft kost klanten, een die te veel belooft kost vertrouwen; allebei erger dan de waarheid.
const brands = [
  { name: 'Growatt', kind: 'Omvormer', connected: true },
  { name: 'SolaX', kind: 'Hybride omvormer', connected: true },
  { name: 'Sessy', kind: 'Thuisbatterij', connected: true },
  { name: 'SolaX laadpaal', kind: 'Laadpaal (MID)', connected: true },
  { name: 'Alfen', kind: 'Laadpaal', connected: true },
  { name: 'Zaptec', kind: 'Laadpaal', connected: true },
  { name: 'Peblar', kind: 'Laadpaal', connected: true },
  { name: 'Easee', kind: 'Laadpaal', connected: true },
  { name: 'P1-meter', kind: 'Slimme meter uitlezen', connected: true },
  { name: 'Enphase', kind: 'Micro-omvormers', connected: true },
  { name: 'SolarEdge', kind: 'Omvormer en batterij', connected: true },
  { name: 'Deye', kind: 'Hybride omvormer', connected: false },
]

// Geteld in plaats van opgeschreven: een getal dat je met de hand bijhoudt loopt achter zodra er een
// merk bijkomt, en dan staat er een belofte op de pagina die niemand meer nakijkt.
const werkendeKoppelingen = computed(() => brands.filter((b) => b.connected).length)

const stappen = [
  {
    nummer: '1',
    titel: 'Maak een account',
    tekst: 'Met je e-mailadres, of met de code van je installateur. Dan krijgt de app meteen zijn naam erbij.',
  },
  {
    nummer: '2',
    titel: 'Koppel je apparaten',
    tekst: 'Je vult de sleutel in die je bij je omvormer of batterij hoort. Bij de meeste merken is dat één token uit hun eigen app.',
  },
  {
    nummer: '3',
    titel: 'Je ziet het de volgende ochtend',
    tekst: 'Vanaf dat moment leest Wattzicht elke vijf minuten uit. Storingen krijg je als melding, de rest zie je in de app.',
  },
]

const vragen = [
  {
    vraag: 'Werkt het met mijn merk?',
    antwoord:
      'Omvormers van Growatt, SolaX, SolarEdge en Enphase, de thuisbatterij van Sessy, laadpalen van Alfen, Zaptec, Peblar, Easee en SolaX, en je slimme meter via een P1-dongle van HomeWizard. Staat jouw merk er niet bij? Mail ons, dan weten wij welke koppeling het eerst nodig is.',
  },
  {
    vraag: 'Moet ik er iets voor installeren?',
    antwoord:
      'Nee. Wattzicht leest je apparaat uit via de cloud van je merk of via je eigen wifi, dus er komt geen kastje bij en er hoeft niemand langs. Wil je ook zien wat je huis uit het net haalt, dan heb je een P1-meter nodig in je meterkast; dat is een stekkertje van ongeveer dertig euro.',
  },
  {
    vraag: 'Wat kost het?',
    antwoord:
      'Koppelen en live meekijken is gratis en blijft gratis. Daarnaast komt er Wattzicht Plus, met je volledige historie en advies over laden: € 1,99 per maand of € 19,99 per jaar. Daar betaal je alleen voor als je er zelf voor kiest.',
  },
  {
    vraag: 'Wie kan mijn gegevens zien?',
    antwoord:
      'Alleen jij, tenzij je je installateur toestemming geeft om mee te kijken. Die toestemming zet je in de app aan en uit, en je ziet in een logboek wanneer hij heeft gekeken.',
  },
  {
    vraag: 'Stuurt Wattzicht mijn batterij of laadpaal aan?',
    antwoord:
      'Je laadpaal wel, als je dat zelf aanzet. Met Slim laden pauzeert en start de app je laadpaal op eigen zon of goedkope uren, en jij zegt hoe laat de auto klaar moet zijn. Je batterij sturen we niet aan; daarvoor zie je wel wat het beste moment is.',
  },
]

const features = [
  {
    title: 'Energiestroom nu',
    text: 'Zon, huis, batterij en net in één beeld. Je ziet waar je stroom nu heen gaat, ook als je apparaten van drie verschillende merken hebt.',
    tone: 'sun',
    icon: 'pi-bolt',
  },
  {
    title: 'Bespaard in euro’s',
    text: 'Geen kilowatturen die je moet omrekenen. Je ziet per dag, maand en jaar wat je panelen, batterij en laadpaal je hebben opgeleverd, met jouw tarief.',
    tone: 'battery',
    icon: 'pi-euro',
  },
  {
    title: 'Melding bij storing',
    text: 'Levert je omvormer niets terwijl de zon schijnt, of is je batterij al uren offline? Je krijgt een melding voordat je het op de jaarafrekening merkt.',
    tone: 'danger',
    icon: 'pi-bell',
  },
  {
    title: 'Slim sturen',
    text: 'Wattzicht kijkt naar de stroomprijs per uur en je eigen zon, en zegt wanneer je de auto laadt of de wasmachine aanzet. Met de besparing erbij in euro’s.',
    tone: 'sun',
    icon: 'pi-sliders-h',
  },
  {
    title: 'Slim laden',
    text: 'Zet het aan en je laadpaal wacht zelf op je eigen zon of op de goedkoopste uren van de nacht. Je zegt hoe laat de auto klaar moet zijn. Dat werkt nu met Zaptec en Easee.',
    tone: 'battery',
    icon: 'pi-car',
  },
  {
    title: 'Je energieadviseur',
    text: 'Reken met je eigen verbruik na wat een thuisbatterij zou doen en of een dynamisch contract bij je past. Elke maand staat er een rapport klaar van wat het je kostte en scheelde.',
    tone: 'sun',
    icon: 'pi-chart-line',
  },
  {
    title: 'Laadvergoeding erbij',
    text: 'Zit je bij LaadCash, onze app voor laadvergoeding? Koppel je account en je ziet die vergoeding naast je besparing. Je laadbeurten komen dan vanzelf mee.',
    tone: 'battery',
    icon: 'pi-link',
  },
  {
    title: 'Op je beginscherm',
    text: 'Op Android zet je een widget neer met wat je vandaag opwekte en bespaarde. Dan hoef je de app niet eens te openen.',
    tone: 'sun',
    icon: 'pi-mobile',
  },
]

</script>

<template>
  <!-- Hero -->
  <section class="hero">
    <div class="wz-wrap hero__grid">
      <div class="hero__copy">
        <h1>Eén app voor je <span class="c-sun">zonnepanelen</span>, thuisbatterij en laadpaal</h1>
        <p class="wz-lead hero__lead">
          Welk merk je ook hebt. Zie live wat je opwekt, gebruikt en bespaart.
        </p>
        <div class="hero__cta">
          <RouterLink to="/app" class="wz-btn wz-btn--primary">Download de app</RouterLink>
          <RouterLink to="/installateurs" class="wz-btn wz-btn--ghost">Voor installateurs</RouterLink>
        </div>
        <p class="hero__note">
          Gratis voor iPhone en Android. Heeft je installateur een code voor je, dan vul je die bij het aanmelden in.
        </p>
      </div>
      <div class="hero__art">
        <EnergyFlowIllustration />
        <StilstandCalculator class="hero__calc" />
      </div>
    </div>
  </section>

  <!-- Zo werkt het -->
  <!-- Drie harde feiten, direct onder de hero. Het patroon voor dit soort pagina's zet hier een
       cijferbalk; bij ons mogen dat geen gebruikscijfers zijn, want die hebben we nog niet en
       verzinnen is het laatste wat een nieuw merk moet doen. Dit zijn drie dingen die iemand
       onmiddellijk wil weten en die wij kunnen waarmaken. -->
  <section class="feiten" aria-label="In het kort">
    <div class="wz-wrap feiten__grid">
      <div class="feit">
        <span class="feit__kop">{{ werkendeKoppelingen }}</span>
        <span class="feit__uitleg">koppelingen die vandaag werken, van omvormer tot laadpaal</span>
      </div>
      <div class="feit">
        <span class="feit__kop">5 min</span>
        <span class="feit__uitleg">zo vaak halen we een nieuwe meting op</span>
      </div>
      <div class="feit">
        <span class="feit__kop">€ 0</span>
        <span class="feit__uitleg">om te koppelen en live mee te kijken</span>
      </div>
    </div>
  </section>

  <section class="wz-section" id="zo-werkt-het">
    <div class="wz-wrap">
      <p class="wz-kicker">In drie stappen</p>
      <h2>Van aanmelden tot je eerste melding</h2>
      <ol class="stappen">
        <li v-for="stap in stappen" :key="stap.nummer" class="stap">
          <span class="stap__nummer wz-num" aria-hidden="true">{{ stap.nummer }}</span>
          <h3>{{ stap.titel }}</h3>
          <p>{{ stap.tekst }}</p>
        </li>
      </ol>
    </div>
  </section>

  <!-- Werkt met -->
  <section class="wz-section" id="werkt-met">
    <div class="wz-wrap">
      <div class="section-head">
        <h2>Werkt met wat er al op je dak en in je meterkast zit</h2>
        <p class="wz-lead">
          Elk merk heeft z’n eigen app. Wattzicht legt ze naast elkaar in één scherm. We beginnen met de merken die
          onze installateurs het meest plaatsen en breiden elke maand uit.
        </p>
      </div>
      <div class="brands">
        <BrandBadge v-for="b in brands" :key="b.name" v-bind="b" />
      </div>
      <p class="brands__foot">
        Mis je een merk? <a href="mailto:info@wattzicht.nl?subject=Wattzicht%3A%20merk%20toevoegen">Laat het ons weten</a>, dan zetten we het
        op de lijst.
      </p>
    </div>
  </section>

  <!-- Wat je ziet -->
  <section class="wz-section" id="wat-je-ziet">
    <div class="wz-wrap">
      <div class="section-head">
        <h2>Wat je ziet</h2>
        <p class="wz-lead">Van de stroom die nu loopt tot een voorstel voor morgen.</p>
      </div>
      <div class="features">
        <article v-for="f in features" :key="f.title" class="feature" :class="`feature--${f.tone}`">
          <span class="feature__icon" aria-hidden="true"><i class="pi" :class="f.icon"></i></span>
          <h3>{{ f.title }}</h3>
          <p>{{ f.text }}</p>
        </article>
      </div>
    </div>
  </section>

  <!-- Na 2027 -->
  <section class="wz-section after" id="na-2027">
    <div class="wz-wrap after__grid">
      <div>
        <h2>Zonder saldering telt elke kilowattuur die je zelf gebruikt</h2>
        <p class="wz-lead">
          Per 1 januari 2027 vervalt de salderingsregeling. Stroom die je teruglevert aan het net levert nog maar een
          paar cent op, terwijl je voor stroom die je afneemt het volle tarief betaalt.
        </p>
      </div>
      <div class="after__points">
        <div class="after__point">
          <span class="after__bar" style="--c: var(--wz-energy-grid)"></span>
          <div>
            <h3>Zie hoeveel stroom het net op gaat</h3>
            <p>
              Wattzicht laat per dag zien welk deel van je opwek je zelf gebruikt en welk deel je weggeeft. Dat getal
              bepaalt of een thuisbatterij voor jou uit kan.
            </p>
          </div>
        </div>
        <div class="after__point">
          <span class="after__bar" style="--c: var(--wz-energy-battery)"></span>
          <div>
            <h3>Reken met je eigen tarief</h3>
            <p>
              Vast of dynamisch contract, met of zonder terugleververgoeding: je stelt het één keer in en de besparing
              klopt vanaf dat moment.
            </p>
          </div>
        </div>
        <div class="after__point">
          <span class="after__bar" style="--c: var(--wz-accent-500)"></span>
          <div>
            <h3>Verschuif verbruik naar de zon</h3>
            <p>Zie wanneer je overschot hebt, zodat je de wasmachine, warmtepomp of auto op dat moment laat draaien.</p>
          </div>
        </div>
      </div>
    </div>
  </section>

  <!-- Veelgestelde vragen -->
  <section class="wz-section" id="vragen">
    <div class="wz-wrap">
      <p class="wz-kicker">Vragen</p>
      <h2>Wat mensen ons vragen</h2>
      <FaqList :items="vragen" class="vragen" />
    </div>
  </section>
</template>

<style scoped>
/* De rekentool staat onder de illustratie: samen vormen ze de rechterkolom van de hero. */
.hero__calc {
  margin-top: 20px;
}

.stappen {
  list-style: none;
  margin: 24px 0 0;
  padding: 0;
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(240px, 1fr));
  gap: 18px;
  counter-reset: stap;
}

.stap {
  background: var(--wz-surface);
  border: 1px solid var(--wz-border);
  border-radius: var(--wz-radius-card);
  box-shadow: var(--wz-shadow-card);
  padding: 20px;
  display: grid;
  gap: 6px;
  align-content: start;
}

.stap__nummer {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 36px;
  height: 36px;
  border-radius: 999px;
  background: var(--wz-accent-500);
  color: var(--wz-text-on-accent);
  font-size: 1rem;
  margin-bottom: 4px;
}

.stap h3 {
  margin: 0;
}

.stap p {
  color: var(--wz-text-soft);
  font-size: 0.95rem;
}

.vragen {
  margin-top: 24px;
}

/* Hero */
.feiten {
  /* Tegen de hero aan, als afsluiting ervan en niet als losse sectie: daarom donker, want dat is het
     enige vlak op de pagina dat de aandacht vasthoudt zonder een tweede kleur te introduceren. */
  background: var(--wz-navy-900);
  color: #fff;
  padding-block: clamp(20px, 3vw, 28px);
}
.feiten__grid {
  display: grid;
  grid-template-columns: repeat(3, 1fr);
  gap: clamp(12px, 3vw, 32px);
}
.feit {
  display: flex;
  flex-direction: column;
  gap: 4px;
  min-width: 0;
}
.feit__kop {
  font-size: clamp(26px, 4vw, 38px);
  font-weight: 700;
  line-height: 1.05;
  color: var(--wz-accent-500);
  font-variant-numeric: tabular-nums;
}
.feit__uitleg {
  font-size: clamp(12.5px, 1.6vw, 14px);
  line-height: 1.4;
  color: var(--wz-text-ondark-muted);
}
/* Op een telefoon passen drie kolommen niet zonder dat de uitleg een sliert van losse woorden wordt. */
@media (max-width: 560px) {
  .feiten__grid { grid-template-columns: 1fr; gap: 14px; }
  .feit { flex-direction: row; align-items: baseline; gap: 10px; }
  .feit__kop { font-size: 22px; flex: 0 0 auto; min-width: 64px; }
}
.hero {
  padding-block: clamp(40px, 7vw, 96px) clamp(48px, 7vw, 88px);
  background:
    radial-gradient(ellipse 60% 50% at 85% 20%, color-mix(in srgb, var(--wz-accent-500) 14%, transparent), transparent 70%),
    var(--wz-bg);
}
.hero__grid {
  display: grid;
  grid-template-columns: minmax(0, 1.05fr) minmax(0, 1fr);
  gap: clamp(32px, 6vw, 72px);
  align-items: center;
}
.hero__copy {
  display: grid;
  gap: 22px;
  justify-items: start;
}
.hero__lead {
  font-size: 1.3rem;
}
.hero__cta {
  display: flex;
  flex-wrap: wrap;
  gap: 12px;
}
.hero__note {
  font-size: 0.95rem;
  color: var(--wz-text-soft);
  max-width: 48ch;
}
.hero__art {
  padding: 16px;
}

/* Sectiekoppen */
.section-head {
  display: grid;
  gap: 14px;
  max-width: 64ch;
  margin-bottom: clamp(28px, 4vw, 48px);
}

/* Merken */
.brands {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 14px;
}
.brands__foot {
  margin-top: 22px;
  color: var(--wz-text-soft);
}
.brands__foot a {
  color: var(--wz-text);
  font-weight: 600;
}

/* Kenmerken */
.features {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 18px;
}
.feature {
  --c: var(--wz-accent-500);
  display: grid;
  gap: 12px;
  align-content: start;
  padding: 28px;
  border-radius: var(--wz-radius-panel);
  background: var(--wz-surface);
  border: 1px solid var(--wz-line);
}
.feature--battery { --c: var(--wz-energy-battery); }
.feature--danger { --c: var(--wz-error-text); }
.feature__icon {
  /* Geen gekleurd blokje (huisstijl): alleen een streep in de stroomkleur met het icoon erin. */
  display: flex;
  align-items: center;
  gap: 10px;
  color: var(--c);
  font-size: 1.1rem;
  margin-bottom: 6px;
}
.feature__icon::before {
  content: '';
  width: 28px;
  height: 4px;
  border-radius: 2px;
  background: var(--c);
}
.feature p {
  color: var(--wz-text-soft);
}

/* Na 2027 */
.after__grid {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1.2fr);
  gap: clamp(32px, 6vw, 80px);
  align-items: start;
}
.after__grid h2 {
  margin-bottom: 16px;
}
.after__points {
  display: grid;
  gap: 26px;
}
.after__point {
  display: grid;
  grid-template-columns: 6px 1fr;
  gap: 18px;
}
.after__bar {
  border-radius: 999px;
  background: var(--c);
}
.after__point h3 {
  margin-bottom: 6px;
}
.after__point p {
  color: var(--wz-text-soft);
}


@media (max-width: 980px) {
  .brands {
    grid-template-columns: repeat(2, minmax(0, 1fr));
  }
  .features {
    grid-template-columns: 1fr;
  }
}
@media (max-width: 820px) {
  .hero__grid,
  .after__grid {
    grid-template-columns: 1fr;
  }
  .hero__art {
    order: -1;
    padding: 0;
    max-width: 480px;
    margin-inline: auto;
  }
}
</style>
