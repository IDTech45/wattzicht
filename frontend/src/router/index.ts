import { createRouter, createWebHistory, type RouteRecordRaw } from 'vue-router'
import { useAuthStore } from '@/stores/auth'

const routes: RouteRecordRaw[] = [
  {
    path: '/',
    name: 'home',
    component: () => import('@/views/HomeView.vue'),
    meta: { title: 'Wattzicht – zie wat je bespaart' },
  },
  {
    path: '/installateurs',
    name: 'installers',
    component: () => import('@/views/InstallersView.vue'),
    meta: { title: 'Voor installateurs – Wattzicht' },
  },
  {
    path: '/app',
    name: 'app',
    component: () => import('@/views/AppDownloadView.vue'),
    meta: { title: 'Download de app – Wattzicht' },
  },
  {
    // Aanmelden voor beide doelgroepen: bewoners en installateurs.
    path: '/aanmelden',
    name: 'signup',
    component: () => import('@/views/SignupView.vue'),
    meta: { title: 'Aanmelden – Wattzicht' },
  },
  {
    // Koppelen vanaf de website. Voor wie liever geen app installeert: zonder deze pagina kan een
    // bewoner zijn apparaten niet koppelen. /oauth/enphase is het terugkeeradres van Enphase en komt
    // op dezelfde pagina uit, die de code dan inwisselt.
    path: '/koppelen',
    name: 'connect',
    component: () => import('@/views/ConnectView.vue'),
    meta: { title: 'Apparaten koppelen – Wattzicht', bewoner: true },
  },
  {
    path: '/oauth/enphase',
    name: 'connect-enphase',
    component: () => import('@/views/ConnectView.vue'),
    meta: { title: 'Enphase koppelen – Wattzicht' },
  },
  {
    path: '/privacy',
    name: 'privacy',
    component: () => import('@/views/PrivacyView.vue'),
    meta: { title: 'Privacy – Wattzicht' },
  },
  {
    // Een B.V. die een abonnement verkoopt hoort voorwaarden te hebben, en Google vraagt er bij de
    // handelaarsstatus om een link naar. Deze pagina bestond niet; /voorwaarden gaf de foutpagina.
    path: '/voorwaarden',
    name: 'voorwaarden',
    component: () => import('@/views/VoorwaardenView.vue'),
    meta: { title: 'Algemene voorwaarden – Wattzicht' },
  },
  {
    // Google eist een pagina die buiten de app bereikbaar is, voor wie de app al
    // verwijderd heeft en zijn gegevens toch kwijt wil.
    path: '/account-verwijderen',
    name: 'account-verwijderen',
    component: () => import('@/views/AccountVerwijderenView.vue'),
    meta: { title: 'Account verwijderen – Wattzicht' },
  },
  {
    // Wachtwoord vergeten. Twee losse schermen omdat het twee momenten zijn: eerst vraag je de
    // mail aan, daarna klik je uren later de link aan. Allebei zonder inloggen, want dat is nu
    // juist het probleem.
    path: '/wachtwoord-vergeten',
    name: 'wachtwoord-vergeten',
    component: () => import('@/views/WachtwoordVergetenView.vue'),
    meta: { title: 'Wachtwoord vergeten' },
  },
  {
    path: '/wachtwoord-herstellen',
    name: 'wachtwoord-herstellen',
    component: () => import('@/views/WachtwoordHerstellenView.vue'),
    meta: { title: 'Nieuw wachtwoord kiezen' },
  },
  {
    path: '/inloggen',
    name: 'inloggen',
    component: () => import('@/views/InloggenView.vue'),
    meta: { title: 'Inloggen – Wattzicht' },
  },
  {
    path: '/mijn',
    name: 'mijn',
    component: () => import('@/views/MijnWoningView.vue'),
    meta: { title: 'Mijn woning – Wattzicht', bewoner: true },
  },
  // Het oude inlogscherm van installateurs; staat nog in bladwijzers en mails.
  { path: '/portal/login', redirect: (to) => ({ name: 'inloggen', query: to.query }) },
  {
    path: '/portal',
    component: () => import('@/views/portal/PortalLayout.vue'),
    meta: { requiresAuth: true, layout: 'portal' },
    children: [
      {
        path: '',
        name: 'portal-home',
        component: () => import('@/views/portal/HouseholdsView.vue'),
        meta: { title: 'Klanten – Wattzicht portal' },
      },
      {
        path: 'households/:id',
        name: 'portal-household',
        component: () => import('@/views/portal/HouseholdDetailView.vue'),
        meta: { title: 'Klant – Wattzicht portal' },
      },
      {
        // Beheer van Wattzicht zelf. Hangt bewust onder /portal: het is hetzelfde ingelogde scherm,
        // alleen ziet de beheerder alle installateurs in plaats van alleen zijn eigen klanten.
        path: 'beheer',
        name: 'portal-admin',
        component: () => import('@/views/portal/AdminView.vue'),
        meta: { title: 'Beheer – Wattzicht', requiresAdmin: true },
      },
      {
        path: 'branding',
        name: 'portal-branding',
        component: () => import('@/views/portal/BrandingView.vue'),
        meta: { title: 'Jouw bedrijf – Wattzicht portal' },
      },
    ],
  },
  {
    path: '/:pathMatch(.*)*',
    name: 'not-found',
    component: () => import('@/views/NotFoundView.vue'),
    meta: { title: 'Pagina niet gevonden – Wattzicht' },
  },
]

const router = createRouter({
  history: createWebHistory(),
  routes,
  scrollBehavior(to, _from, saved) {
    if (saved) return saved
    if (to.hash) return { el: to.hash, top: 80, behavior: 'smooth' }
    return { top: 0 }
  },
})

router.beforeEach((to) => {
  const auth = useAuthStore()
  if ((to.meta.requiresAuth || to.meta.bewoner) && !auth.isLoggedIn) {
    return { name: 'inloggen', query: { redirect: to.fullPath } }
  }
  // Ieder op zijn eigen plek: het portal is voor installateurs en beheer, de woning voor de bewoner.
  const bewoner = !auth.isAdmin && !auth.isInstaller
  if ((to.meta.requiresAuth && bewoner) || (to.meta.bewoner && !bewoner)) {
    return auth.startpagina
  }
  // Een installateur hoort niet in het beheerscherm; daar staan de klanten van zijn concurrenten.
  if (to.meta.requiresAdmin && !auth.isAdmin) {
    return { name: 'portal-home' }
  }
  // En andersom: de installateurspagina's vragen /installer/... op, en dat weigert de server voor
  // een beheerder. Hij heeft immers geen eigen bedrijf. Belandde hij daar toch, dan kreeg hij een
  // kale "Forbidden" te zien in plaats van zijn eigen scherm.
  if (auth.isAdmin && (to.name === 'portal-home' || to.name === 'portal-branding')) {
    return { name: 'portal-admin' }
  }
  if (to.name === 'inloggen' && auth.isLoggedIn) {
    return auth.startpagina
  }
})

router.afterEach((to) => {
  const title = to.meta.title as string | undefined
  if (title) document.title = title
})

export default router
