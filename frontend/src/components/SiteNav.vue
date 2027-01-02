<script setup lang="ts">
import { ref, watch } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { thema, wisselThema } from '@/utils/thema'
import { useAuthStore } from '@/stores/auth'

const open = ref(false)
const route = useRoute()
const router = useRouter()
const auth = useAuthStore()
watch(() => route.fullPath, () => (open.value = false))

const links = [
  { to: '/', label: 'Voor thuis' },
  { to: '/installateurs', label: 'Voor installateurs' },
  { to: '/app', label: 'De app' },
]

async function uitloggen() {
  await router.push('/')
  auth.logout()
}
</script>

<template>
  <header class="nav">
    <div class="wz-wrap nav__bar">
      <RouterLink to="/" class="nav__brand" aria-label="Wattzicht, naar de homepage">
        <img src="/wattzicht-icon.svg" alt="" width="34" height="34" />
        <span class="nav__word">watt<span class="nav__word-sun">zicht</span></span>
      </RouterLink>

      <nav class="nav__links" :class="{ 'is-open': open }" aria-label="Hoofdmenu">
        <RouterLink v-for="l in links" :key="l.to" :to="l.to" class="nav__link">{{ l.label }}</RouterLink>
        <button v-if="auth.isLoggedIn" type="button" class="nav__link nav__uit" @click="uitloggen">Uitloggen</button>
        <RouterLink v-else to="/aanmelden" class="nav__link nav__link--cta">Aanmelden</RouterLink>
      </nav>

      <div class="nav__acties">
      <!-- Buiten het menu, zodat hij ook op een telefoon altijd in beeld staat. -->
      <RouterLink :to="auth.isLoggedIn ? auth.startpagina : '/inloggen'" class="nav__inlog">
        {{ !auth.isLoggedIn ? 'Inloggen' : auth.isAdmin ? 'Beheer' : auth.isInstaller ? 'Mijn klanten' : 'Mijn woning' }}
      </RouterLink>
      <button
        class="nav__thema"
        type="button"
        :title="thema === 'dark' ? 'Overschakelen naar licht' : 'Overschakelen naar donker'"
        :aria-pressed="thema === 'light'"
        @click="wisselThema()"
      >
        <span class="sr-only">{{ thema === 'dark' ? 'Licht thema aanzetten' : 'Donker thema aanzetten' }}</span>
        <i :class="thema === 'dark' ? 'pi pi-sun' : 'pi pi-moon'" aria-hidden="true"></i>
      </button>

      <button
        class="nav__toggle"
        type="button"
        :aria-expanded="open"
        aria-controls="menu"
        @click="open = !open"
      >
        <span class="sr-only">Menu</span>
        <i :class="open ? 'pi pi-times' : 'pi pi-bars'" aria-hidden="true"></i>
      </button>
      </div>
    </div>
  </header>
</template>

<style scoped>
/* De aanmeldknop is de enige actie in de balk, dus die mag eruit springen; de rest blijft tekst.
   Twee klassen in de selector, want .nav__link hieronder zet ook een kleur en staat later in het
   bestand. Met één klasse won die, en dan stond er grijsblauwe tekst op geel: 1,33:1, onleesbaar. */
.nav__link.nav__link--cta {
  background: var(--wz-cta-bg);
  color: var(--wz-cta-fg);
  border-radius: 999px;
  padding: 9px 16px;
  font-weight: 700;
  min-height: 44px;
  display: inline-flex;
  align-items: center;
}

.nav {
  position: sticky;
  top: 0;
  z-index: 50;
  background: color-mix(in srgb, var(--wz-bg) 86%, transparent);
  backdrop-filter: blur(12px);
  border-bottom: 1px solid var(--wz-line);
}
.nav__bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 24px;
  height: 64px;
}
.nav__brand {
  display: inline-flex;
  align-items: center;
  gap: 10px;
  text-decoration: none;
  color: var(--wz-heading);
}
.nav__brand img {
  border-radius: 9px;
}
.nav__word {
  font-family: var(--wz-font-display);
  font-size: 1.15rem;
  font-weight: 800;
  letter-spacing: -0.03em;
  color: var(--wz-text);
}
.nav__word-sun {
  /*
    Niet het accent zelf: #F5C518 op een witte balk haalt 1,7:1 en is dan onleesbaar. Dit is het
    accent twee stappen donkerder (dezelfde waarde als in het woordmerk-SVG). In dark mode staat de
    balk op navy en mag het accent zelf weer.
  */
  color: #a9850b;
}

@media (prefers-color-scheme: dark) {
  .nav__word-sun {
    color: var(--wz-accent-500);
  }
}
.nav__links {
  display: flex;
  align-items: center;
  gap: 4px;
  margin-left: auto;
}
.nav__link {
  padding: 8px 14px;
  border-radius: 999px;
  text-decoration: none;
  font-weight: 500;
  color: var(--wz-text-soft);
  transition: color 120ms ease, background-color 120ms ease;
}
.nav__link.nav__link--cta:hover {
  background: var(--wz-accent-600);
  color: var(--wz-text-on-accent);
}
.nav__link:hover,
.nav__link.router-link-active {
  color: var(--wz-text);
}
.nav__link.router-link-exact-active {
  background: var(--wz-surface-2);
}
/* Sta je al op /aanmelden, dan blijft de knop een knop. Zonder dit pakken de actieve-staten
   hierboven de kleuren over en krijg je lichte tekst op geel. */
.nav__link.nav__link--cta.router-link-active,
.nav__link.nav__link--cta.router-link-exact-active {
  background: var(--wz-cta-bg);
  color: var(--wz-cta-fg);
}
.nav__inlog {
  display: inline-flex;
  align-items: center;
  min-height: 44px;
  padding: 0 16px;
  border: 1.5px solid var(--wz-line-strong);
  border-radius: 999px;
  color: var(--wz-text);
  font-weight: 600;
  text-decoration: none;
  white-space: nowrap;
}
.nav__inlog:hover {
  border-color: var(--wz-accent-500);
}
.nav__inlog:focus-visible {
  outline: 2px solid var(--wz-accent-500);
  outline-offset: 2px;
}
.nav__uit {
  border: 0;
  background: none;
  font: inherit;
  font-weight: 500;
  text-align: left;
  cursor: pointer;
}
/* De twee ronde knoppen rechts horen bij elkaar; zonder dit zet space-between er 24px tussen. */
.nav__acties {
  display: flex;
  align-items: center;
  gap: 8px;
}

/* Zelfde maat als de menuknop, en op elk scherm zichtbaar: ook op de telefoon wil je kunnen
   wisselen zonder eerst het menu open te klappen. 42px haalt het minimum van 44 niet, dus het
   raakvlak wordt met padding opgerekt. */
.nav__thema {
  width: 42px;
  height: 42px;
  border-radius: 999px;
  border: 1.5px solid var(--wz-line-strong);
  background: transparent;
  color: var(--wz-text);
  cursor: pointer;
  display: inline-grid;
  place-items: center;
  flex: none;
}
.nav__thema:hover {
  border-color: var(--wz-accent-500);
  color: var(--wz-accent-500);
}
.nav__thema:focus-visible {
  outline: 2px solid var(--wz-accent-500);
  outline-offset: 2px;
}

.nav__toggle {
  display: none;
  width: 42px;
  height: 42px;
  border-radius: 999px;
  border: 1.5px solid var(--wz-line-strong);
  background: transparent;
  color: var(--wz-text);
  cursor: pointer;
}

@media (max-width: 820px) {
  .nav__toggle {
    display: inline-grid;
    place-items: center;
  }
  .nav__links {
    display: none;
    position: absolute;
    left: 0;
    right: 0;
    top: 64px;
    flex-direction: column;
    align-items: stretch;
    padding: 12px var(--wz-gutter) 20px;
    background: var(--wz-bg);
    border-bottom: 1px solid var(--wz-line);
  }
  .nav__links.is-open {
    display: flex;
  }
  .nav__link {
    padding: 14px;
    border-radius: var(--wz-radius-panel);
  }
}
@media (max-width: 400px) {
  .nav__bar {
    gap: 8px;
  }
  .nav__inlog {
    padding: 0 12px;
  }
  .nav__brand img {
    display: none;
  }
}
@media (max-width: 350px) {
  .nav__acties {
    gap: 4px;
  }
  .nav__inlog {
    padding: 0 10px;
    font-size: 0.92rem;
  }
}
</style>
