/**
 * Kleine fetch-wrapper voor de Wattzicht API.
 * Alle paden gaan via /api (dev: Vite-proxy, prod: nginx → api:8080).
 */

export type DeviceType = 'Inverter' | 'Battery' | 'Charger' | 'P1Meter'
export type DeviceBrand =
  | 'Growatt'
  | 'Sessy'
  | 'Solax'
  | 'SolarEdge'
  | 'Enphase'
  | 'Deye'
  | 'Alfen'
  | 'Zaptec'
  | 'Easee'
  | 'HomeWizard'
  | string

export type HouseholdStatus = 'online' | 'fault' | 'nodata'

export interface Installer {
  id: string
  name: string
  logoDataUrl?: string | null
  primaryColor?: string | null
  quoteUrl?: string | null
}

export interface LoginRequest {
  email: string
  password: string
}

export interface LoginResponse {
  token: string
  expiresAt?: string
  installer: Installer
  /** 'Resident' | 'Installer' | 'Admin'; bepaalt naar welk scherm we na het inloggen gaan. */
  role?: string
}

// ---- Beheer (Wattzicht zelf) ----
export interface AdminInstaller {
  id: string
  name: string
  slug: string
  households: number
  householdsWithAccess: number
  devices: number
  devicesWithProblem: number
  lastDataAt?: string | null
  monthlyRevenueEur: number
  createdAt: string
  activeHouseholds: number
  billableHouseholds: number
  householdsWithoutDevice: number
  newLast30Days: number
  approvedAt?: string | null
  contactPerson?: string | null
  city?: string | null
  phone?: string | null
  contactEmail?: string | null
  customerCount?: number | null
}

export interface AdminHousehold {
  id: string
  name: string
  city?: string | null
  installerId: string
  installerName: string
  devices: number
  devicesWithProblem: number
  openAlerts: number
  lastSeen?: string | null
  installerAccessGranted: boolean
  createdAt: string
}

export interface AdminBewoner {
  email: string
  rol: string
  emailBevestigd: boolean
  createdAt: string
}

export interface AdminApparaat {
  id: string
  type: string
  merk: string
  naam: string
  externalId?: string | null
  lastSeen?: string | null
  lastError?: string | null
  sturenToegestaan: boolean
}

export interface AdminMelding {
  type: string
  bericht: string
  apparaat: string
  since: string
}

export interface AdminHouseholdDetail {
  id: string
  name: string
  city?: string | null
  postalCode?: string | null
  taal: string
  createdAt: string
  installerAccessGranted: boolean
  installerId: string
  installerName: string
  installerEmail?: string | null
  installerPhone?: string | null
  plan?: string | null
  bewoners: AdminBewoner[]
  apparaten: AdminApparaat[]
  meldingen: AdminMelding[]
  lastSeen?: string | null
  metingenLaatste24Uur: number
}

export interface AdminBrand {
  brand: string
  devices: number
  withProblem: number
  households: number
  supported: boolean
}

export interface AdminLead {
  id: string
  name: string
  company: string
  email: string
  phone?: string | null
  customerCount?: number | null
  source?: string | null
  createdAt: string
  isCustomer: boolean
}

/**
 * De systeemstatus bovenaan het beheerpaneel.
 *
 * `geheel` is de slechtste rij, zodat het blok de juiste kleur heeft voordat je het openklapt.
 */
/** Eén opmerking zoals de beheerder hem ziet. */
export interface FeedbackRij {
  id: string
  soort: 'Beter' | 'Fout' | 'Idee' | 'Goed'
  tekst: string
  scherm: string | null
  appVersie: string | null
  platform: string | null
  taal: string
  status: 'Nieuw' | 'Opgepakt' | 'Gedaan' | 'NietGedaan'
  notitie: string | null
  email: string | null
  woning: string | null
  createdAt: string
  behandeldAt: string | null
  teruggekoppeldAt: string | null
}

export interface Systeemstatus {
  geheel: 'ok' | 'warn' | 'bad' | 'unknown'
  gecontroleerdUtc: string
  rijen: StatusRegel[]
}

export interface StatusRegel {
  sleutel: string
  label: string
  groep: string
  staat: 'ok' | 'warn' | 'bad' | 'unknown'
  detail: string
  laatsteUtc: string | null
  wat: string
}

export interface AdminOverview {
  installers: number
  households: number
  householdsWithAccess: number
  devices: number
  devicesWithProblem: number
  devicesSilent24h: number
  openAlerts: number
  pricePerHouseholdEur: number
  monthlyRevenueEur: number
  installers_: AdminInstaller[]
  freeHouseholdsPerInstaller: number
  activeHouseholds: number
  billableHouseholds: number
  householdsWithoutDevice: number
  householdsWithDataToday: number
  newLast7Days: number
  newLast30Days: number
  openLeads: number
  brands?: AdminBrand[] | null
  pendingInstallers: number
  accounts: number
  appInstalls: number
  appInstallsAndroid: number
  appInstallsIos: number
  planViaInstaller: number
  planMonthly: number
  planYearly: number
}

/** Een document waar het inlezen van een nota niets uit haalde. */
export interface AdminOnleesbaar {
  id: string
  fileName: string
  /** Leeg betekent: geen tekstlaag, dus een scan of een foto. */
  text: string
  createdAt: string
  expiresAt: string
}

export interface AdminAccessLogRow {
  at: string
  installerName: string
  householdName: string
  action: string
}

export interface DeviceSummary {
  id: string
  type: DeviceType
  brand: DeviceBrand
  name?: string
  externalId?: string
  isOnline?: boolean
  lastSeen?: string | null
  lastError?: string | null
}

export type PerformanceStatus = 'unknown' | 'ok' | 'low'
export type OpportunityKind = 'battery' | 'smartcharging' | 'inspection' | 'dynamiccontract' | 'laadcash'

export interface Opportunity {
  kind: OpportunityKind
  title: string
  detail: string
  yearValueEur: number | null
}

export interface Performance {
  status: PerformanceStatus
  percentOfExpected: number | null
  lostKwh7Days: number
  lostEur7Days: number
  message: string
}

export interface ActionResult {
  ok: boolean
  message: string
}

export interface HouseholdSummary {
  id: string
  customerName: string
  city?: string
  devices: DeviceSummary[]
  status: HouseholdStatus
  todayPvKwh: number
  lastSeen: string | null
  performance?: PerformanceStatus
  opportunities?: Opportunity[]
}

export interface LiveReading {
  timestamp: string
  pvPowerW: number
  loadPowerW: number
  gridPowerW: number // positief = afname, negatief = teruglevering
  batteryPowerW: number // positief = ontladen, negatief = laden
  batterySoc: number | null
  chargerPowerW: number
}

export type AlertType = 'NoData' | 'ZeroProduction' | 'Offline'

export interface Alert {
  id: string
  deviceId: string
  deviceName?: string
  type: AlertType
  since: string
  resolvedAt: string | null
}

export interface DailySummary {
  date: string
  pvKwh: number
  selfUseKwh: number
  exportKwh: number
  importKwh: number
  chargedKwh: number
  savedEur: number
}

export interface HouseholdDetail extends Omit<HouseholdSummary, 'performance'> {
  email?: string
  address?: string
  live: LiveReading | null
  alerts: Alert[]
  today?: DailySummary | null
  month?: DailySummary | null
  lastDays?: DailySummary[]
  performance?: Performance | null
}

export interface Branding {
  name: string
  logoDataUrl: string | null
  primaryColor: string
  quoteUrl: string
}

export interface LeadRequest {
  name: string
  company: string
  email: string
  phone: string
  customerCount: number | null
  source?: string
}

export class ApiError extends Error {
  status: number
  body: unknown
  constructor(status: number, message: string, body?: unknown) {
    super(message)
    this.status = status
    this.body = body
  }
}

const BASE = '/api'

let tokenProvider: () => string | null = () => null
let onUnauthorized: () => void = () => {}

/** De auth-store registreert hier hoe de client aan het token komt. */
export function configureClient(opts: {
  getToken: () => string | null
  onUnauthorized?: () => void
}) {
  tokenProvider = opts.getToken
  if (opts.onUnauthorized) onUnauthorized = opts.onUnauthorized
}

async function request<T>(
  path: string,
  init: RequestInit & { auth?: boolean; timeoutMs?: number } = {},
): Promise<T> {
  const { auth = true, timeoutMs = 15000, headers, ...rest } = init
  const h = new Headers(headers)
  if (!h.has('Accept')) h.set('Accept', 'application/json')
  if (rest.body && typeof rest.body === 'string' && !h.has('Content-Type')) {
    h.set('Content-Type', 'application/json')
  }
  if (auth) {
    const token = tokenProvider()
    if (token) h.set('Authorization', `Bearer ${token}`)
  }

  const controller = new AbortController()
  const timer = setTimeout(() => controller.abort(), timeoutMs)

  let res: Response
  try {
    res = await fetch(`${BASE}${path}`, { ...rest, headers: h, signal: controller.signal })
  } catch (e) {
    clearTimeout(timer)
    throw new ApiError(0, 'Geen verbinding met de server.', e)
  }
  clearTimeout(timer)

  if (res.status === 401 && auth) {
    onUnauthorized()
  }

  const text = await res.text()
  const data = text ? safeJson(text) : null

  if (!res.ok) {
    throw new ApiError(res.status, errorMessage(data, res.status), data)
  }
  return data as T
}

function errorMessage(data: unknown, status: number): string {
  if (data && typeof data === 'object') {
    const d = data as Record<string, unknown>
    if (typeof d.message === 'string' && d.message) return d.message
    // "Forbidden" en "Unauthorized" zijn de kale titels die ASP.NET meestuurt. Die zeggen een
    // gebruiker niets; de zin hieronder wel.
    if (typeof d.title === 'string' && d.title && !KALE_TITELS.has(d.title)) return d.title
  }
  if (status === 403) return 'Dit scherm hoort niet bij jouw account.'
  if (status === 401) return 'Je bent niet (meer) ingelogd.'
  return `Fout ${status}`
}

/** Titels uit ASP.NET die we vervangen door een zin die uitlegt wat er aan de hand is. */
const KALE_TITELS = new Set(['Forbidden', 'Unauthorized'])

function safeJson(text: string): unknown {
  try {
    return JSON.parse(text)
  } catch {
    return text
  }
}

// ---- Typed endpoints -------------------------------------------------------

export function login(body: LoginRequest): Promise<LoginResponse> {
  return request<LoginResponse>('/auth/login', {
    method: 'POST',
    body: JSON.stringify(body),
    auth: false,
  })
}

// ---- Wachtwoord vergeten ----

/**
 * Vraagt een herstelmail aan.
 *
 * Geeft altijd zonder fout terug, ook als het adres niet bestaat. Dat is met opzet: een scherm dat
 * verklapt wie er klant is, is een manier om onze klantenlijst uit te lezen.
 */
export function wachtwoordVergeten(email: string): Promise<void> {
  return request<void>('/auth/password/forgot', {
    method: 'POST',
    body: JSON.stringify({ email }),
    auth: false,
  })
}

/** Zet een nieuw wachtwoord met de sleutel uit de mail; het antwoord logt meteen in. */
export function wachtwoordHerstellen(token: string, nieuwWachtwoord: string): Promise<LoginResponse> {
  return request<LoginResponse>('/auth/password/reset', {
    method: 'POST',
    body: JSON.stringify({ token, nieuwWachtwoord }),
    auth: false,
  })
}

// ---- Koppelen (bewoner) ----

export interface RegisterRequest {
  email: string
  password: string
  householdName: string
  installerSlug?: string
  allowInstallerAccess?: boolean
  /** 'installer' | 'monthly' | 'yearly' */
  plan?: string
}

export interface RegisterInstallerRequest {
  company: string
  contactPerson: string
  email: string
  password: string
  phone?: string
  city?: string
  customerCount?: number
}

/** Meldt een installateur aan; zijn code werkt pas na goedkeuring door Wattzicht. */
export function registerInstaller(body: RegisterInstallerRequest): Promise<LoginResponse> {
  return request<LoginResponse>('/auth/register-installer', {
    method: 'POST',
    body: JSON.stringify(body),
    auth: false,
  })
}

/** Maakt een huishouden met de eerste gebruiker aan en logt direct in. */
export function register(body: RegisterRequest): Promise<LoginResponse> {
  return request<LoginResponse>('/auth/register', {
    method: 'POST',
    body: JSON.stringify(body),
    auth: false,
  })
}

export interface EnphaseAuthorizeUrl {
  url: string
  redirectUri: string
}

/** De toestemmingspagina van Enphase. De client-id blijft op de server. */
export function getEnphaseAuthorizeUrl(redirectUri: string, clientId?: string): Promise<EnphaseAuthorizeUrl> {
  const eigen = clientId ? `&clientId=${encodeURIComponent(clientId)}` : ''
  return request<EnphaseAuthorizeUrl>(
    `/connectors/enphase/authorize-url?redirectUri=${encodeURIComponent(redirectUri)}${eigen}`,
  )
}

/** Koppelt een apparaat met de gegevens die het merk nodig heeft. */
export function connectDevice(body: {
  brand: DeviceBrand
  type: DeviceType
  credentials: Record<string, string>
}): Promise<DeviceSummary[]> {
  return request<DeviceSummary[]>('/devices/connect', {
    method: 'POST',
    body: JSON.stringify(body),
  })
}

/**
 * De Enphase-koppeling afmaken met het kaartje uit de app.
 *
 * Zonder inlog, want wie vanuit de app begint heeft hier geen sessie. Het kaartje zegt bij welke
 * woning deze toestemming hoort, is tien minuten geldig en vervalt zodra het gebruikt is.
 */
export function enphaseCallback(code: string, state: string): Promise<void> {
  return request<void>('/connectors/enphase/callback', {
    method: 'POST',
    body: JSON.stringify({ code, state }),
  })
}

/** De apparaten van het eigen huishouden. */
export interface Me {
  userId: string
  email: string
  emailVerified: boolean
  household: { id: string; name: string } | null
}

/** Het beginscherm van een bewoner, zoals de app het ook krijgt. */
export interface Dashboard {
  live: Omit<LiveReading, 'timestamp'> & {
    updatedAt: string | null
    hasBattery: boolean
    hasCharger: boolean
    /** false = het verbruik of het net wordt niet gemeten; dan is de 0 geen meting. */
    hasLoadData: boolean
    hasGridData: boolean
  }
  today: DailySummary
  thisMonth: DailySummary
  thisYear: DailySummary
  alerts: (Alert & { message: string })[]
}

export function getMe(): Promise<Me> {
  return request<Me>('/me')
}

export function getDashboard(): Promise<Dashboard> {
  return request<Dashboard>('/dashboard')
}

export async function bevestigingOpnieuw(): Promise<void> {
  await request<null>('/auth/verify/resend', { method: 'POST' })
}

export function getMyDevices(): Promise<DeviceSummary[]> {
  return request<DeviceSummary[]>('/devices')
}

export function getAdminOverview(): Promise<AdminOverview> {
  return request<AdminOverview>('/admin/overview')
}

export function getAdminFeedback(): Promise<FeedbackRij[]> {
  return request<FeedbackRij[]>('/admin/feedback')
}

/**
 * Zet de status en de notitie. `koppelTerug` mailt de afzender wat er met zijn punt gebeurd is;
 * dat is wat mensen een tweede keer laat schrijven, dus het hoort bij deze handeling en niet bij
 * een losse knop.
 */
export function behandelFeedback(
  id: string,
  body: { status: string; notitie: string | null; koppelTerug: boolean },
): Promise<FeedbackRij> {
  return request<FeedbackRij>(`/admin/feedback/${id}`, { method: 'POST', body: JSON.stringify(body) })
}

export function getAdminStatus(): Promise<Systeemstatus> {
  return request<Systeemstatus>('/admin/status')
}

export function getAdminHouseholds(params: { installerId?: string; search?: string } = {}): Promise<AdminHousehold[]> {
  const q = new URLSearchParams()
  if (params.installerId) q.set('installerId', params.installerId)
  if (params.search) q.set('search', params.search)
  const suffix = q.toString() ? `?${q}` : ''
  return request<AdminHousehold[]>(`/admin/households${suffix}`)
}

/** Eén klant in het beheerscherm: contact, apparaten en wat er misgaat. */
export function getAdminHousehold(id: string): Promise<AdminHouseholdDetail> {
  return request<AdminHouseholdDetail>(`/admin/households/${encodeURIComponent(id)}`)
}

/** Alle apparaten van deze klant nu opnieuw uitlezen. */
export function refreshAdminHousehold(id: string): Promise<ActionResult> {
  return request<ActionResult>(`/admin/households/${encodeURIComponent(id)}/refresh`, {
    method: 'POST',
  })
}

export function setInstallerApproval(id: string, approved: boolean): Promise<AdminInstaller> {
  return request<AdminInstaller>(`/admin/installers/${id}/approval`, {
    method: 'POST',
    body: JSON.stringify({ approved }),
  })
}

export function getAdminLeads(): Promise<AdminLead[]> {
  return request<AdminLead[]>('/admin/leads')
}

export function getAdminOnleesbaar(): Promise<AdminOnleesbaar[]> {
  return request<AdminOnleesbaar[]>('/admin/failed-imports')
}

export function getAdminAccessLog(): Promise<AdminAccessLogRow[]> {
  return request<AdminAccessLogRow[]>('/admin/access-log')
}

export function getInstallerHouseholds(): Promise<HouseholdSummary[]> {
  return request<HouseholdSummary[]>('/installer/households')
}

/** Eén installatie die aandacht nodig heeft: stil, of levert minder dan het weer toeliet. */
export interface AandachtRij {
  householdId: string
  naam: string
  plaats: string | null
  soort: 'stil' | 'leverT'
  laatstGezien: string | null
  percentVanVerwacht: number | null
  toelichting: string | null
}

export function getAandacht(): Promise<AandachtRij[]> {
  return request<AandachtRij[]>('/installer/attention')
}

export function getHousehold(id: string): Promise<HouseholdDetail> {
  return request<HouseholdDetail>(`/installer/households/${encodeURIComponent(id)}`)
}

/** Actie op afstand: alle apparaten van deze klant nu opnieuw uitlezen. */
export function refreshHousehold(id: string): Promise<ActionResult> {
  return request<ActionResult>(`/installer/households/${encodeURIComponent(id)}/refresh`, { method: 'POST' })
}

/** Actie op afstand: bericht aan de klant (pushmelding in Wattzicht). */
export function messageHousehold(id: string, text: string): Promise<ActionResult> {
  return request<ActionResult>(`/installer/households/${encodeURIComponent(id)}/message`, {
    method: 'POST',
    body: JSON.stringify({ text }),
  })
}

export function getBranding(): Promise<Branding> {
  return request<Branding>('/installer/branding')
}

export function putBranding(body: Branding): Promise<Branding> {
  return request<Branding>('/installer/branding', {
    method: 'PUT',
    body: JSON.stringify(body),
  })
}

export function postLead(body: LeadRequest): Promise<{ id?: string } | null> {
  return request<{ id?: string } | null>('/leads', {
    method: 'POST',
    body: JSON.stringify(body),
    auth: false,
  })
}
