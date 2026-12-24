import { cached, peek, peekAll } from './cache'
import { api } from './client'
import type {
  CarDetails,
  CarListItem,
  CarSearchParams,
  CreateRentalRequest,
  EmployeeOfferListItem,
  EmployeeRentalDetails,
  EmployeeRentalListItem,
  MakeModels,
  MeResponse,
  OfferState,
  PagedResult,
  ProfileResponse,
  QuoteRequest,
  QuoteResult,
  RentalResponse,
  RentalStatus,
  RentalStatusChangedResponse,
  UpdateProfileRequest,
} from './types'

// Jedna funkcja na każdy endpoint Brokera (docs/broker-api-contract.md).

const BASE = '/api/v1'

function query(params: Record<string, string | number | undefined | null>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== '') search.set(key, String(value))
  }
  const text = search.toString()
  return text ? `?${text}` : ''
}

// Katalog (przez pamięć podręczną z cache.ts, funkcje peek* zwracają to, co już mamy, bez żądania)
const MAKES_URL = `${BASE}/cars/makes`
const carsUrl = (params: CarSearchParams) => `${BASE}/cars${query({ ...params })}`
const carUrl = (provider: string, carId: string) =>
  `${BASE}/cars/${encodeURIComponent(provider)}/${encodeURIComponent(carId)}`

export function getCars(params: CarSearchParams) {
  const url = carsUrl(params)
  // Listy bez którejś wypożyczalni nie pamiętamy, żeby następne wejście spróbowało jeszcze raz
  return cached(url, () => api.get<PagedResult<CarListItem>>(url), (page) => !page.skippedProviders?.length)
}

export function peekCars(params: CarSearchParams) {
  return peek<PagedResult<CarListItem>>(carsUrl(params))
}

export function getMakes() {
  return cached(MAKES_URL, () => api.get<MakeModels[]>(MAKES_URL), (makes) => makes.length > 0)
}

export function peekMakes() {
  return peek<MakeModels[]>(MAKES_URL)
}

export function getCar(provider: string, carId: string) {
  const url = carUrl(provider, carId)
  return cached(url, () => api.get<CarDetails>(url))
}

/** Szczegóły z pamięci, a jak ich nie ma, to te same pola z listy, z której ktoś kliknął auto. */
export function peekCar(provider: string, carId: string): CarDetails | undefined {
  return (
    peek<CarDetails>(carUrl(provider, carId)) ??
    peekAll<PagedResult<CarListItem>>(`${BASE}/cars?`)
      .flatMap((page) => page.items)
      .find((car) => car.provider === provider && car.carId === carId)
  )
}

/** Pobieranie na zapas. Błąd pomijamy, bo właściwe wejście i tak zapyta jeszcze raz. */
export function prefetch(load: () => Promise<unknown>) {
  load().catch(() => undefined)
}

// Wycena
export function createQuote(request: QuoteRequest, signal?: AbortSignal) {
  return api.post<QuoteResult>(`${BASE}/offers`, request, signal)
}

// Wyniki wyszukiwania z linku w mailu (ważne 10 minut, potem 410)
export function getSavedQuote(ids: string, signal?: AbortSignal) {
  return api.get<QuoteResult>(`${BASE}/offers/saved?ids=${encodeURIComponent(ids)}`, signal)
}

// Wynajem (Moje wypożyczenia)
export function createRental(request: CreateRentalRequest) {
  return api.post<RentalResponse>(`${BASE}/rentals`, request)
}

export function getMyRentals(signal?: AbortSignal) {
  return api.get<RentalResponse[]>(`${BASE}/rentals`, signal)
}

export function getMyRental(rentalId: string, signal?: AbortSignal) {
  return api.get<RentalResponse>(`${BASE}/rentals/${encodeURIComponent(rentalId)}`, signal)
}

export function requestReturn(rentalId: string) {
  return api.post<RentalResponse>(`${BASE}/rentals/${encodeURIComponent(rentalId)}/return`)
}

// Logowanie
export function getMe(signal?: AbortSignal) {
  return api.get<MeResponse>(`${BASE}/auth/me`, signal)
}

export function logout() {
  return api.post<void>(`${BASE}/auth/logout`)
}

/** Adres do nawigacji przeglądarki (nie fetch). */
export function loginUrl(returnUrl: string): string {
  return `${BASE}/auth/login${query({ returnUrl: safeReturnUrl(returnUrl) })}`
}

/** Tylko Development: logowanie bez hasła jako zwykły użytkownik albo pracownik. */
export function devLoginUrl(name: string, role: string | null, returnUrl: string): string {
  return `${BASE}/auth/dev-login${query({ name, role, returnUrl: safeReturnUrl(returnUrl) })}`
}

function safeReturnUrl(url: string): string {
  return url.startsWith('/') && !url.startsWith('//') ? url : '/'
}

// Profil
export function getProfile(signal?: AbortSignal) {
  return api.get<ProfileResponse>(`${BASE}/profile`, signal)
}

export function updateProfile(request: UpdateProfileRequest) {
  return api.put<ProfileResponse>(`${BASE}/profile`, request)
}

// Panel pracownika
export function getEmployeeRentals(status: RentalStatus | undefined, signal?: AbortSignal) {
  return api.get<EmployeeRentalListItem[]>(`${BASE}/employee/rentals${query({ status })}`, signal)
}

export function getEmployeeRental(rentalId: string, signal?: AbortSignal) {
  return api.get<EmployeeRentalDetails>(`${BASE}/employee/rentals/${encodeURIComponent(rentalId)}`, signal)
}

export function getEmployeeOffers(state: OfferState | undefined, page: number, signal?: AbortSignal) {
  return api.get<PagedResult<EmployeeOfferListItem>>(`${BASE}/employee/offers${query({ state, page })}`, signal)
}

export function confirmReturn(rentalId: string, note: string, file: File) {
  const form = new FormData()
  form.append('note', note)
  form.append('file', file)
  return api.post<RentalStatusChangedResponse>(
    `${BASE}/employee/rentals/${encodeURIComponent(rentalId)}/confirm-return`,
    form,
  )
}

/** Załącznik pobieramy zwykłym linkiem (GET, ciasteczko idzie samo). */
export function attachmentUrl(rentalId: string): string {
  return `${BASE}/employee/rentals/${encodeURIComponent(rentalId)}/attachment`
}
