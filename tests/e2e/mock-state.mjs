// Stan mocka dla zalogowanych: sesje, profile, oferty i wynajmy, wszystko w pamięci.
// Reguły i komunikaty są przepisane z Brokera (ProfileService, QuoteService, RentalService)
// i z Car Rental API (OfferService, EmployeeRentalService, AttachmentValidator).
//
// Każde logowanie zakłada osobny "świat" (oferty, wynajmy, zegar), więc testy mogą iść równolegle.
// Klient i pracownik widzą te same wynajmy, gdy zalogują się z tym samym parametrem swiat.
import { randomUUID } from 'node:crypto'

const OUR = { provider: 'our', providerName: 'Car Rentals' }
const LECTURER = { provider: 'lecturer', providerName: 'Wypożyczalnia prowadzącego' }

// Te same auta co w seedzie Car Rental API (SeedData.cs)
const ourCars = [
  [1, 'Toyota', 'Corolla', 2022, 'Warszawa', 150, 30],
  [2, 'Toyota', 'Yaris', 2023, 'Warszawa', 120, 25],
  [3, 'Skoda', 'Octavia', 2021, 'Warszawa', 160, 30],
  [4, 'Volkswagen', 'Golf', 2022, 'Kraków', 155, 30],
  [5, 'Kia', 'Sportage', 2023, 'Kraków', 220, 40],
  [6, 'Hyundai', 'i30', 2020, 'Kraków', 130, 25],
  [7, 'Ford', 'Focus', 2021, 'Gdańsk', 140, 28],
  [8, 'Renault', 'Clio', 2022, 'Gdańsk', 115, 22],
  [9, 'BMW', 'Seria 3', 2023, 'Warszawa', 320, 60],
  [10, 'Audi', 'A4', 2022, 'Wrocław', 300, 55],
  [11, 'Toyota', 'RAV4', 2024, 'Wrocław', 260, 45],
  [12, 'Opel', 'Corsa', 2021, 'Poznań', 110, 20],
]

// Druga wypożyczalnia. Jej API nie podaje miasta ani osobnej ceny ubezpieczenia, tak jak API prowadzącego.
const lecturerCars = [
  ['v-101', 'Toyota', 'Corolla', 2021, null, 170, 0],
  ['v-102', 'Volkswagen', 'Golf', 2023, null, 165, 0],
]

const toCar = (provider) => ([id, make, model, year, location, dailyPrice, dailyInsurancePrice]) => ({
  ...provider,
  carId: String(id),
  make,
  model,
  year,
  location,
  available: true,
  imageUrl: null,
  imageCredit: null,
  dailyPrice,
  dailyInsurancePrice,
})

export const cars = [...ourCars.map(toCar(OUR)), ...lecturerCars.map(toCar(LECTURER))]

export const findCar = (provider, carId) => cars.find((c) => c.provider === provider && c.carId === String(carId))

export const same = (a, b) => a.trim().toLocaleLowerCase('pl') === b.trim().toLocaleLowerCase('pl')

// ---------- Konta, światy i sesje ----------

// Fikcyjne konta. Hasła nie ma, bo mock działa tylko na 127.0.0.1 i nie zna prawdziwych danych.
const accounts = {
  klient: { oid: 'mock-klient', firstName: 'Jan', lastName: 'Kowalski', email: 'jan.kowalski@example.com', roles: [] },
  pracownik: { oid: 'mock-pracownik', firstName: 'Anna', lastName: 'Nowak', email: 'anna.nowak@example.com', roles: ['Employee'] },
}

const PENDING_MS = 10_000
const OFFER_MS = 10 * 60_000
const MAX_FILE_BYTES = 10 * 1024 * 1024

const worlds = new Map()
const sessions = new Map()
// Oferty są wspólne, bo link do wyników działa bez logowania
const quotes = new Map()

const now = (world) => Date.now() + world.shiftMs
const iso = (ms) => new Date(ms).toISOString()

/** Data za N dni jako "YYYY-MM-DD". */
function day(world, offset) {
  return iso(now(world) + offset * 86_400_000).slice(0, 10)
}

const daysBetween = (start, end) => Math.round((Date.parse(end) - Date.parse(start)) / 86_400_000)

function createWorld({ empty = false, reject = false, lecturer = 'ok', emptyProfile = false } = {}) {
  const world = { shiftMs: 0, reject, lecturer, emptyProfile, profiles: new Map(), brokerRentals: [], companyRentals: [] }
  if (!empty) seed(world)
  return world
}

const anonymousWorld = createWorld({ empty: true })

export const isAccount = (name) => Object.hasOwn(accounts, name)

/** Zakłada sesję i zwraca jej numer do ciasteczka. */
export function logIn(accountName, { worldId, ...options } = {}) {
  const id = worldId || randomUUID()
  if (!worlds.has(id)) worlds.set(id, createWorld(options))
  const sessionId = randomUUID()
  sessions.set(sessionId, { account: accounts[accountName], world: worlds.get(id) })
  return sessionId
}

export const findSession = (sessionId) => sessions.get(sessionId) ?? null

export const logOut = (sessionId) => sessions.delete(sessionId)

/** Przesuwa zegar świata, żeby test nie czekał 10 minut na wygaśnięcie oferty. */
export function shiftClock(session, minutes) {
  session.world.shiftMs += minutes * 60_000
}

// ---------- Błędy ----------

export class MockError extends Error {
  constructor(status, title, errors) {
    super(title)
    this.status = status
    this.errors = errors
  }
}

const invalid = (field, message) => new MockError(400, 'One or more validation errors occurred.', { [field]: [message] })

// ---------- Profil ----------

function fullYears(from, to) {
  if (!from) return null
  if (to < from) return 0
  const years = Number(to.slice(0, 4)) - Number(from.slice(0, 4))
  return to.slice(5) < from.slice(5) ? years - 1 : years
}

function currentProfile({ account, world }) {
  if (!world.profiles.has(account.oid)) {
    const filled = !world.emptyProfile
    world.profiles.set(account.oid, {
      firstName: account.firstName,
      lastName: account.lastName,
      email: account.email,
      dateOfBirth: filled ? '1995-04-12' : null,
      licenseObtainedOn: filled ? '2014-06-01' : null,
      location: filled ? 'Warszawa' : null,
      updatedAt: iso(now(world)),
    })
  }
  return world.profiles.get(account.oid)
}

const PROFILE_FIELDS = ['firstName', 'lastName', 'email', 'dateOfBirth', 'licenseObtainedOn', 'location']

export function getProfile(session) {
  const { updatedAt, ...profile } = currentProfile(session)
  const today = day(session.world, 0)
  const missingFields = PROFILE_FIELDS.filter((field) => !profile[field])
  return {
    ...profile,
    age: fullYears(profile.dateOfBirth, today),
    licenseYears: fullYears(profile.licenseObtainedOn, today),
    isComplete: missingFields.length === 0,
    missingFields,
    updatedAt,
  }
}

export function updateProfile(session, body) {
  const today = day(session.world, 0)
  if (!body?.firstName) throw invalid('firstName', 'Podaj imię.')
  if (!body.lastName) throw invalid('lastName', 'Podaj nazwisko.')
  if (!isEmail(body.email)) throw invalid('email', 'Podaj poprawny email.')
  if (body.dateOfBirth > today) throw invalid('dateOfBirth', 'Data urodzenia nie może być w przyszłości.')
  if (body.dateOfBirth && fullYears(body.dateOfBirth, today) < 18)
    throw invalid('dateOfBirth', 'Kierowca musi mieć co najmniej 18 lat.')
  if (body.licenseObtainedOn > today)
    throw invalid('licenseObtainedOn', 'Data uzyskania prawa jazdy nie może być w przyszłości.')
  if (body.licenseObtainedOn && body.dateOfBirth && fullYears(body.dateOfBirth, body.licenseObtainedOn) < 16)
    throw invalid('licenseObtainedOn', 'Prawo jazdy można mieć najwcześniej od 16. urodzin.')

  const profile = currentProfile(session)
  for (const field of PROFILE_FIELDS) profile[field] = body[field]?.trim() || null
  profile.updatedAt = iso(now(session.world))
  return getProfile(session)
}

export function getMe(session) {
  if (!session)
    return { isAuthenticated: false, name: null, email: null, roles: [], isEmployee: false, profileComplete: false, authMode: 'Entra' }
  const { account, world } = session
  const profile = world.profiles.has(account.oid) || !world.emptyProfile ? getProfile(session) : null
  return {
    isAuthenticated: true,
    name: `${account.firstName} ${account.lastName}`,
    email: profile?.email ?? account.email,
    roles: account.roles,
    isEmployee: isEmployee(session),
    profileComplete: profile?.isComplete ?? false,
    authMode: 'Entra',
  }
}

export const isEmployee = (session) => session.account.roles.includes('Employee')

const isEmail = (value) => /^[^\s@]+@[^\s@]+$/.test(value ?? '')

// ---------- Wycena ----------

export function createQuote(session, body) {
  const world = session?.world ?? anonymousWorld
  if (!body?.provider || !body.carId) throw invalid('carId', 'Podaj auto.')
  const { startDate, endDate } = body
  if (!startDate) throw invalid('startDate', 'Podaj datę rozpoczęcia.')
  if (!endDate) throw invalid('endDate', 'Podaj datę zakończenia.')
  if (startDate < day(world, 0)) throw invalid('startDate', 'Data rozpoczęcia nie może być w przeszłości.')
  if (endDate <= startDate) throw invalid('endDate', 'Data zakończenia musi być późniejsza niż data rozpoczęcia.')

  // Zalogowanemu brakujące dane Broker bierze z profilu
  const profile = session ? getProfile(session) : null
  const hint = profile ? ' albo uzupełnij profil' : ''
  const age = body.age ?? profile?.age
  const licenseYears = body.licenseYears ?? profile?.licenseYears
  const location = body.location?.trim() || profile?.location
  if (age == null) throw invalid('age', `Podaj wiek kierowcy${hint}.`)
  if (licenseYears == null) throw invalid('licenseYears', `Podaj, ile lat masz prawo jazdy${hint}.`)
  if (!location) throw invalid('location', `Podaj lokalizację odbioru${hint}.`)
  if (licenseYears > age - 18) throw invalid('licenseYears', 'Staż prawa jazdy nie może być dłuższy niż wiek minus 18 lat.')

  const selected = findCar(body.provider, body.carId)
  if (!selected) throw new MockError(404, 'Nie znaleziono wypożyczalni.')

  // U pozostałych wypożyczalni szukamy tej samej marki i modelu w tym mieście
  const others = cars.filter(
    (c) =>
      c.provider !== selected.provider &&
      same(c.make, selected.make) &&
      same(c.model, selected.model) &&
      (c.location === null || same(c.location, location)),
  )

  const offers = []
  const skippedProviders = []
  for (const car of [selected, ...others]) {
    const refusal = refuse(world, car, location, startDate, endDate)
    if (refusal) {
      skippedProviders.push({ provider: car.provider, providerName: car.providerName, ...refusal })
      continue
    }
    const offer = makeOffer(world, car, { age, licenseYears, startDate, endDate })
    quotes.set(offer.quoteId, {
      offer,
      world,
      owner: session?.account.oid ?? null,
      createdAt: now(world),
      used: false,
      inquiry: { brokerName: 'OurBroker', driverAge: age, licenseYears },
      companyRentalId: null,
    })
    offers.push(offer)
  }

  offers.sort((a, b) => a.totalPrice - b.totalPrice)
  return { offers, skippedProviders }
}

function refuse(world, car, location, startDate, endDate) {
  if (car.provider === LECTURER.provider) {
    if (world.lecturer === 'timeout') return { reason: 'Timeout', message: 'Brak odpowiedzi w ciągu 15 s.' }
    if (world.lecturer === 'error') return { reason: 'Error', message: 'Wypożyczalnia chwilowo nie działa.' }
    return null
  }
  if (daysBetween(startDate, endDate) > 30) return { reason: 'Rejected', message: 'Wynajem może trwać najwyżej 30 dni.' }
  if (!same(car.location, location))
    return { reason: 'Rejected', message: `Ten samochód można odebrać tylko w lokalizacji: ${car.location}.` }
  if (isTaken(world, car, startDate, endDate))
    return { reason: 'Rejected', message: 'Samochód jest zajęty w wybranym terminie.' }
  return null
}

const isTaken = (world, car, startDate, endDate) =>
  world.companyRentals.some(
    (r) =>
      String(r.carId) === car.carId &&
      ['Pending', 'Confirmed', 'ReturnRequested'].includes(r.status) &&
      r.startDate < endDate &&
      startDate < r.endDate,
  )

function makeOffer(world, car, { age, licenseYears, startDate, endDate }) {
  const days = daysBetween(startDate, endDate)
  // Dopłata za młodego kierowcę i krótki staż jest tylko u nas (PriceCalculator)
  const risk = car.provider === OUR.provider ? (age < 25 ? 1.25 : 1) * (licenseYears < 3 ? 1.2 : 1) : 1
  const money = (value) => Math.round(value * 100) / 100
  const dailyPrice = money(car.dailyPrice * risk)
  const dailyInsurancePrice = money(car.dailyInsurancePrice * risk)
  return {
    quoteId: randomUUID(),
    provider: car.provider,
    providerName: car.providerName,
    offerId: randomUUID(),
    carId: car.carId,
    carLabel: `${car.make} ${car.model} ${car.year}`,
    dailyPrice,
    dailyInsurancePrice,
    totalPrice: money(days * (dailyPrice + dailyInsurancePrice)),
    currency: 'PLN',
    startDate,
    endDate,
    days,
    expiresAt: iso(now(world) + OFFER_MS),
  }
}

const isExpired = (quote) => quote.createdAt + OFFER_MS <= now(quote.world)

const GUID = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i

export function getSavedQuote(ids) {
  const list = (ids ?? '').split(',').map((id) => id.trim()).filter(Boolean)
  if (list.length === 0 || list.length > 10 || !list.every((id) => GUID.test(id)))
    throw invalid('ids', 'Nieprawidłowy link do wyników.')
  const found = list.map((id) => quotes.get(id)).filter(Boolean)
  if (found.length === 0) throw new MockError(404, 'Nie znaleziono wyników wyszukiwania.')
  const valid = found.filter((q) => !isExpired(q)).map((q) => q.offer)
  if (valid.length === 0) throw new MockError(410, 'Link do wyników wygasł. Sprawdź cenę jeszcze raz.')
  return { offers: valid.sort((a, b) => a.totalPrice - b.totalPrice), skippedProviders: [] }
}

// ---------- Wynajmy klienta (Broker) ----------

export function createRental(session, body) {
  const { world, account } = session
  if (!body?.firstName) throw invalid('firstName', 'Podaj imię.')
  if (!body.lastName) throw invalid('lastName', 'Podaj nazwisko.')
  if (!isEmail(body.email)) throw invalid('email', 'Podaj poprawny email.')

  // Wycena anonimowa nie ma właściciela, więc trzeba ją powtórzyć po zalogowaniu
  const quote = quotes.get(body.quoteId)
  if (!quote || quote.world !== world || quote.owner !== account.oid)
    throw new MockError(404, 'Nie znaleziono oferty. Sprawdź cenę jeszcze raz po zalogowaniu.')
  if (isExpired(quote)) throw new MockError(410, 'Oferta wygasła. Sprawdź cenę jeszcze raz.')
  if (quote.used) throw new MockError(409, 'Ta oferta została już wykorzystana.')

  const { offer } = quote
  const car = findCar(offer.provider, offer.carId)
  if (offer.provider === OUR.provider && isTaken(world, car, offer.startDate, offer.endDate))
    throw new MockError(409, 'Samochód został już wynajęty w tym terminie.')

  quote.used = true
  const customer = { firstName: body.firstName, lastName: body.lastName, email: body.email }
  const rental = addRental(world, { car, customer, status: 'Pending', owner: account.oid, ...offer })
  quote.companyRentalId = rental.providerRentalId
  return toRentalResponse(rental)
}

/**
 * Wcześniejszy zwrot: płatne są faktyczne dni, co najmniej jeden i nie więcej niż w umowie.
 * Tak samo liczy Rental.SettlePrice w Car Rental API.
 */
function settledPrice(world, { startDate, endDate, totalPrice }) {
  const planned = daysBetween(startDate, endDate)
  const used = Math.min(Math.max(daysBetween(startDate, day(world, 0)), 1), planned)
  return Math.round((totalPrice / planned) * used * 100) / 100
}

/** Dopisuje wynajem u Brokera, a gdy auto jest nasze, to też w naszej wypożyczalni. */
function addRental(world, { car, customer, status, owner, reason = null, startDate, endDate, totalPrice, createdAt = now(world), brokerName = 'OurBroker', ...rest }) {
  const providerRentalId = randomUUID()
  if (car.provider === OUR.provider) {
    world.companyRentals.push({
      rentalId: providerRentalId,
      carId: Number(car.carId),
      car: `${car.make} ${car.model} (${car.year})`,
      location: car.location,
      ...customer,
      startDate,
      endDate,
      status,
      reason,
      totalPrice,
      offerPrice: rest.offerPrice ?? totalPrice,
      brokerName,
      createdAt: iso(createdAt),
      returnRequestedAt: rest.returnRequestedAt ?? null,
      completedAt: rest.completedAt ?? null,
      completedBy: rest.completedBy ?? null,
      returnNote: rest.returnNote ?? null,
      attachment: rest.attachment ?? null,
    })
  }
  if (!owner) return null

  const rental = {
    owner,
    rentalId: randomUUID(),
    provider: car.provider,
    providerName: car.providerName,
    providerRentalId,
    carId: car.carId,
    carLabel: `${car.make} ${car.model} ${car.year}`,
    startDate,
    endDate,
    totalPrice,
    currency: 'PLN',
    status,
    reason,
    createdAt: iso(createdAt),
    updatedAt: iso(createdAt),
  }
  world.brokerRentals.push(rental)
  return rental
}

const toRentalResponse = ({ owner: _owner, ...rental }) => ({ ...rental, canRequestReturn: rental.status === 'Confirmed' })

/** Proces w tle: po 10 sekundach wypożyczalnia potwierdza albo odrzuca wniosek. */
function processPending(world) {
  const decide = (rental) => {
    if (rental.status !== 'Pending' || rental.stuck || Date.parse(rental.createdAt) + PENDING_MS > now(world)) return
    rental.status = world.reject ? 'Rejected' : 'Confirmed'
    rental.reason = world.reject ? 'Samochód jest już wynajęty w tym terminie.' : null
  }
  world.companyRentals.forEach(decide)
  // Wynajmy u innych firm nie mają wpisu w naszej wypożyczalni, więc status zmieniamy od razu u Brokera
  world.brokerRentals.filter((r) => r.provider !== OUR.provider).forEach(decide)
}

/** Broker pyta wypożyczalnię tylko o wynajmy, których status może się jeszcze zmienić. */
function refresh(world, rental) {
  processPending(world)
  if (!['Pending', 'ReturnRequested'].includes(rental.status)) return
  const source = world.companyRentals.find((r) => r.rentalId === rental.providerRentalId)
  if (!source || source.status === rental.status) return
  rental.status = source.status
  rental.reason = source.reason
  rental.totalPrice = source.totalPrice
  rental.updatedAt = iso(now(world))
}

export function listRentals({ world, account }) {
  const own = world.brokerRentals.filter((r) => r.owner === account.oid)
  own.forEach((r) => refresh(world, r))
  return own.sort((a, b) => b.createdAt.localeCompare(a.createdAt)).map(toRentalResponse)
}

function findOwnRental({ world, account }, rentalId) {
  const rental = world.brokerRentals.find((r) => r.rentalId === rentalId && r.owner === account.oid)
  if (!rental) throw new MockError(404, 'Nie znaleziono wypożyczenia.')
  refresh(world, rental)
  return rental
}

export const getRental = (session, rentalId) => toRentalResponse(findOwnRental(session, rentalId))

export function requestReturn(session, rentalId) {
  const { world } = session
  const rental = findOwnRental(session, rentalId)
  if (rental.status === 'ReturnRequested') throw new MockError(409, 'Zwrot został już zgłoszony.')
  if (rental.status !== 'Confirmed') throw new MockError(409, 'Zwrot można zgłosić tylko dla aktywnego wypożyczenia.')

  const source = world.companyRentals.find((r) => r.rentalId === rental.providerRentalId)
  if (source) {
    source.status = 'ReturnRequested'
    source.returnRequestedAt = iso(now(world))
    source.totalPrice = settledPrice(world, source)
    rental.totalPrice = source.totalPrice
  }
  // U prowadzącego zwrot kończy wynajem od razu, bez odbioru przez pracownika
  rental.status = source ? 'ReturnRequested' : 'Completed'
  rental.updatedAt = iso(now(world))
  return toRentalResponse(rental)
}

// ---------- Panel pracownika (nasza wypożyczalnia) ----------

const STATUSES = ['Pending', 'Confirmed', 'Rejected', 'ReturnRequested', 'Completed']

export function listEmployeeRentals({ world }, status) {
  if (status && !STATUSES.includes(status)) throw invalid('status', `The value '${status}' is not valid.`)
  processPending(world)
  return world.companyRentals
    .filter((r) => !status || r.status === status)
    .sort((a, b) => a.startDate.localeCompare(b.startDate) || a.createdAt.localeCompare(b.createdAt))
    .map((r) => ({
      rentalId: r.rentalId,
      carId: r.carId,
      car: r.car,
      customerName: `${r.firstName} ${r.lastName}`,
      email: r.email,
      startDate: r.startDate,
      endDate: r.endDate,
      status: r.status,
      totalPrice: r.totalPrice,
    }))
}

const OFFER_STATES = ['Active', 'Expired', 'Rented']

/** Zapytania i oferty naszej wypożyczalni, od najnowszej (EmployeeOfferService). */
export function listEmployeeOffers({ world }, { state, page = 1, pageSize = 20 }) {
  if (state && !OFFER_STATES.includes(state)) throw invalid('state', `The value '${state}' is not valid.`)
  const stateOf = (quote) => (quote.used ? 'Rented' : isExpired(quote) ? 'Expired' : 'Active')
  const found = [...quotes.values()]
    .filter((q) => q.world === world && q.offer.provider === OUR.provider)
    .filter((q) => !state || stateOf(q) === state)
    .sort((a, b) => b.createdAt - a.createdAt)
  const items = found.slice((page - 1) * pageSize, page * pageSize).map((q) => {
    const car = findCar(OUR.provider, q.offer.carId)
    return {
      offerId: q.offer.offerId,
      carId: Number(car.carId),
      car: `${car.make} ${car.model} (${car.year})`,
      ...q.inquiry,
      location: car.location,
      startDate: q.offer.startDate,
      endDate: q.offer.endDate,
      dailyPrice: q.offer.dailyPrice,
      dailyInsurancePrice: q.offer.dailyInsurancePrice,
      totalPrice: q.offer.totalPrice,
      currency: q.offer.currency,
      createdAt: iso(q.createdAt),
      expiresAt: q.offer.expiresAt,
      state: stateOf(q),
      rentalId: q.companyRentalId,
    }
  })
  return { items, page, pageSize, totalCount: found.length, totalPages: Math.ceil(found.length / pageSize), skippedProviders: [] }
}

function findCompanyRental({ world }, rentalId) {
  processPending(world)
  const rental = world.companyRentals.find((r) => r.rentalId === rentalId)
  if (!rental) throw new MockError(404, 'Nie znaleziono wynajmu.')
  return rental
}

export function getEmployeeRental(session, rentalId) {
  const { attachment, stuck: _stuck, ...details } = findCompanyRental(session, rentalId)
  return { ...details, hasAttachment: attachment !== null }
}

const SIGNATURES = {
  '.jpg': { contentType: 'image/jpeg', bytes: [0xff, 0xd8, 0xff] },
  '.jpeg': { contentType: 'image/jpeg', bytes: [0xff, 0xd8, 0xff] },
  '.png': { contentType: 'image/png', bytes: [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a] },
  '.pdf': { contentType: 'application/pdf', bytes: [0x25, 0x50, 0x44, 0x46] },
}

/** note: tekst, file: { name, data } z formularza multipart. */
export function confirmReturn(session, rentalId, note, file) {
  if (!note || note.length < 3 || note.length > 1000) throw invalid('note', 'Notatka musi mieć od 3 do 1000 znaków.')
  if (!file) throw invalid('file', 'Dodaj plik.')
  const rental = findCompanyRental(session, rentalId)
  if (rental.status !== 'ReturnRequested')
    throw new MockError(
      409,
      rental.status === 'Completed'
        ? 'Ten zwrot jest już potwierdzony. Odśwież stronę, żeby zobaczyć szczegóły.'
        : 'Zwrot można potwierdzić dopiero po tym, jak klient go zgłosi.',
    )

  if (file.data.length === 0) throw invalid('file', 'Plik jest pusty.')
  if (file.data.length > MAX_FILE_BYTES) throw invalid('file', 'Plik może mieć najwyżej 10 MB.')
  const type = SIGNATURES[/\.[^.]+$/.exec(file.name.toLowerCase())?.[0] ?? '']
  if (!type) throw invalid('file', 'Dozwolone są tylko pliki jpg, png i pdf.')
  if (!type.bytes.every((byte, i) => file.data[i] === byte))
    throw invalid('file', 'Zawartość pliku nie zgadza się z jego rozszerzeniem.')

  const { account, world } = session
  Object.assign(rental, {
    status: 'Completed',
    completedAt: iso(now(world)),
    completedBy: `${account.firstName} ${account.lastName}`,
    returnNote: note.trim(),
    attachment: { contentType: type.contentType, fileName: file.name, data: file.data },
  })
  return { rentalId, status: rental.status }
}

export function getAttachment(session, rentalId) {
  const { attachment } = findCompanyRental(session, rentalId)
  if (!attachment) throw new MockError(404, 'Brak załącznika dla tego wynajmu.')
  return attachment
}

// ---------- Wynajmy na start ----------

function seed(world) {
  const customer = ({ firstName, lastName, email }) => ({ firstName, lastName, email })
  const jan = { customer: customer(accounts.klient), owner: accounts.klient.oid }
  const ewa = { customer: { firstName: 'Ewa', lastName: 'Zielińska', email: 'ewa.zielinska@example.com' } }
  const at = (days) => now(world) + days * 86_400_000
  const term = (start, end) => ({ startDate: day(world, start), endDate: day(world, end), createdAt: at(start - 2) })

  addRental(world, { ...jan, car: findCar('our', 1), ...term(-1, 3), status: 'Confirmed', totalPrice: 720 })
  addRental(world, { ...jan, car: findCar('our', 3), ...term(-6, -1), status: 'ReturnRequested', totalPrice: 950, returnRequestedAt: iso(at(-1)) })
  addRental(world, { ...jan, car: findCar('lecturer', 'v-102'), ...term(-30, -27), status: 'Completed', totalPrice: 495 })
  addRental(world, {
    ...jan,
    car: findCar('our', 8),
    ...term(-50, -48),
    status: 'Rejected',
    reason: 'Samochód jest już wynajęty w tym terminie.',
    totalPrice: 274,
  })
  addRental(world, {
    ...jan,
    car: findCar('our', 5),
    ...term(-70, -65),
    status: 'Completed',
    totalPrice: 1300,
    returnRequestedAt: iso(at(-65)),
    completedAt: iso(at(-64)),
    completedBy: 'Anna Nowak',
    returnNote: 'Auto czyste, bez nowych rys.',
    attachment: { contentType: 'application/pdf', fileName: 'protokol.pdf', data: Buffer.from('%PDF-1.4\n%%EOF\n') },
  })

  // Klientka brokera innej grupy oddaje BMW dzień wcześniej, więc płaci za 4 dni z 5. Pracownik widzi ją w panelu, a Jan w swoich wypożyczeniach nie
  addRental(world, { ...ewa, car: findCar('our', 9), ...term(-4, 1), status: 'ReturnRequested', totalPrice: 1520, offerPrice: 1900, returnRequestedAt: iso(at(0)), brokerName: 'OtherGroupBroker' })
  addRental(world, { ...ewa, car: findCar('our', 12), ...term(5, 7), status: 'Pending', totalPrice: 260, brokerName: 'OtherGroupBroker' })
  // Ten wniosek czeka do końca testu, żeby w panelu zawsze był ktoś ze statusem Pending
  world.companyRentals.at(-1).stuck = true

  // Zapytania brokera innej grupy sprzed godziny i starsze, więc oferty już wygasły
  for (let i = 0; i < 21; i++) {
    const car = findCar('our', (i % 12) + 1)
    const createdAt = now(world) - (60 + i * 30) * 60_000
    const offer = makeOffer(world, car, { age: 24 + i, licenseYears: 4, startDate: day(world, 10 + i), endDate: day(world, 12 + i) })
    offer.expiresAt = iso(createdAt + OFFER_MS)
    quotes.set(offer.quoteId, {
      offer,
      world,
      owner: null,
      createdAt,
      used: false,
      inquiry: { brokerName: 'OtherGroupBroker', driverAge: 24 + i, licenseYears: 4 },
      companyRentalId: null,
    })
  }
}
