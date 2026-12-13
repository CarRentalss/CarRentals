// Udawany Broker do testów E2E w pipeline: serwuje zbudowany React (frontend/dist)
// i odpowiada na te endpointy /api/v1, których używa niezalogowany użytkownik.
// Kształt odpowiedzi jest taki sam jak w docs/broker-api-contract.md.
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { existsSync } from 'node:fs'
import { extname, join, normalize, resolve } from 'node:path'
import { randomUUID } from 'node:crypto'
import { fileURLToPath } from 'node:url'

const here = fileURLToPath(new URL('.', import.meta.url))
const dist = resolve(here, process.env.E2E_DIST ?? '../../frontend/dist')
const port = Number(process.env.E2E_PORT ?? 4173)

const PAGE_SIZE = 5
const PROVIDER = { provider: 'our', providerName: 'Car Rentals' }

// Te same auta co w seedzie Car Rental API (SeedData.cs)
const cars = [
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
].map(([id, make, model, year, location, dailyPrice, dailyInsurancePrice]) => ({
  ...PROVIDER,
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
}))

const publicCar = ({ dailyPrice: _price, dailyInsurancePrice: _insurance, ...car }) => car

const types = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.svg': 'image/svg+xml',
  '.json': 'application/json',
  '.woff2': 'font/woff2',
  '.woff': 'font/woff',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.ico': 'image/x-icon',
  '.txt': 'text/plain; charset=utf-8',
}

function json(res, status, body) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' })
  res.end(JSON.stringify(body))
}

function problem(res, status, title, errors) {
  json(res, status, { title, status, ...(errors ? { errors } : {}) })
}

async function readBody(req) {
  const chunks = []
  for await (const chunk of req) chunks.push(chunk)
  if (chunks.length === 0) return null
  try {
    return JSON.parse(Buffer.concat(chunks).toString('utf8'))
  } catch {
    return undefined
  }
}

function same(a, b) {
  return a.toLocaleLowerCase('pl') === b.toLocaleLowerCase('pl')
}

function listCars(url) {
  const make = url.searchParams.get('make')
  const model = url.searchParams.get('model')
  const year = url.searchParams.get('year')
  const page = Math.max(1, Number(url.searchParams.get('page') ?? 1))
  const pageSize = Math.min(50, Math.max(1, Number(url.searchParams.get('pageSize') ?? PAGE_SIZE)))

  const found = cars
    .filter((c) => !make || same(c.make, make))
    .filter((c) => !model || same(c.model, model))
    .filter((c) => !year || c.year === Number(year))
    .sort((a, b) => a.make.localeCompare(b.make, 'pl') || a.model.localeCompare(b.model, 'pl'))

  return {
    items: found.slice((page - 1) * pageSize, page * pageSize).map(publicCar),
    page,
    pageSize,
    totalCount: found.length,
    totalPages: Math.ceil(found.length / pageSize),
    skippedProviders: [],
  }
}

function listMakes() {
  const makes = new Map()
  for (const car of cars) {
    makes.set(car.make, [...(makes.get(car.make) ?? []), car.model])
  }
  return [...makes.entries()]
    .sort(([a], [b]) => a.localeCompare(b, 'pl'))
    .map(([make, models]) => ({ make, models: models.sort((a, b) => a.localeCompare(b, 'pl')) }))
}

function quote(body) {
  const errors = {}
  if (!body?.startDate) errors.startDate = ['Podaj datę rozpoczęcia.']
  if (!body?.endDate) errors.endDate = ['Podaj datę zakończenia.']
  if (body?.age == null) errors.age = ['Podaj wiek kierowcy.']
  if (body?.licenseYears == null) errors.licenseYears = ['Podaj staż prawa jazdy.']
  if (!body?.location) errors.location = ['Podaj miasto odbioru.']
  if (Object.keys(errors).length > 0) return { status: 400, errors }

  const car = cars.find((c) => c.provider === body.provider && c.carId === String(body.carId))
  if (!car) return { status: 404 }

  const days = Math.round((Date.parse(body.endDate) - Date.parse(body.startDate)) / 86_400_000)
  if (!(days >= 1)) return { status: 400, errors: { endDate: ['Data zakończenia musi być po dacie rozpoczęcia.'] } }

  // Auto wydajemy tylko w jego mieście, tak jak prawdziwe API
  if (!same(car.location, body.location)) return { status: 200, body: { offers: [], skippedProviders: [] } }

  const { dailyInsurancePrice } = car
  return {
    status: 200,
    body: {
      offers: [
        {
          quoteId: randomUUID(),
          ...PROVIDER,
          offerId: randomUUID(),
          carId: car.carId,
          carLabel: `${car.make} ${car.model} ${car.year}`,
          dailyPrice: car.dailyPrice,
          dailyInsurancePrice,
          totalPrice: days * (car.dailyPrice + dailyInsurancePrice),
          currency: 'PLN',
          startDate: body.startDate,
          endDate: body.endDate,
          days,
          expiresAt: new Date(Date.now() + 10 * 60_000).toISOString(),
        },
      ],
      skippedProviders: [],
    },
  }
}

async function api(req, res, url) {
  const path = url.pathname
  const method = req.method ?? 'GET'

  if (method === 'GET' && path === '/api/v1/auth/me') {
    return json(res, 200, {
      isAuthenticated: false,
      name: null,
      email: null,
      roles: [],
      isEmployee: false,
      profileComplete: false,
      authMode: 'Entra',
    })
  }

  // Prawdziwy Broker przekierowuje tutaj do Microsoft. W mocku wystarczy strona, po której test pozna, że poszło logowanie.
  if (method === 'GET' && path === '/api/v1/auth/login') {
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
    return res.end('<!doctype html><html lang="pl"><title>Logowanie (mock)</title><h1>Logowanie (mock)</h1></html>')
  }

  if (method === 'GET' && path === '/api/v1/cars') return json(res, 200, listCars(url))
  if (method === 'GET' && path === '/api/v1/cars/makes') return json(res, 200, listMakes())

  const carMatch = path.match(/^\/api\/v1\/cars\/([^/]+)\/([^/]+)$/)
  if (method === 'GET' && carMatch) {
    const car = cars.find((c) => c.provider === decodeURIComponent(carMatch[1]) && c.carId === decodeURIComponent(carMatch[2]))
    return car ? json(res, 200, publicCar(car)) : problem(res, 404, 'Nie znaleziono auta.')
  }

  if (method === 'POST' && path === '/api/v1/offers') {
    if (req.headers['x-csrf'] !== '1') return problem(res, 400, 'Brak nagłówka X-CSRF: 1.')
    const result = quote(await readBody(req))
    if (result.status === 200) return json(res, 200, result.body)
    if (result.status === 404) return problem(res, 404, 'Nie znaleziono auta.')
    return problem(res, 400, 'Popraw dane w formularzu.', result.errors)
  }

  // Wszystko, co wymaga logowania
  if (/^\/api\/v1\/(rentals|profile|employee)(\/|$)/.test(path)) return problem(res, 401, 'Wymagane logowanie.')

  return problem(res, 404, 'Nie ma takiego endpointu.')
}

async function staticFile(res, url) {
  const relative = normalize(decodeURIComponent(url.pathname)).replace(/^([/\\]|\.\.[/\\])+/, '')
  let file = join(dist, relative)
  // Trasy Reacta (np. /cars/our/1) nie są plikami, więc dostają index.html
  if (!file.startsWith(dist) || !extname(file) || !existsSync(file)) file = join(dist, 'index.html')
  const content = await readFile(file)
  res.writeHead(200, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream' })
  res.end(content)
}

if (!existsSync(join(dist, 'index.html'))) {
  console.error(`Brak ${join(dist, 'index.html')}. Najpierw zbuduj front: cd frontend && npm ci && npm run build`)
  process.exit(1)
}

createServer(async (req, res) => {
  const url = new URL(req.url ?? '/', `http://${req.headers.host ?? 'localhost'}`)
  try {
    if (url.pathname === '/health') return json(res, 200, { status: 'Healthy', version: 'mock' })
    if (url.pathname.startsWith('/api/')) return await api(req, res, url)
    return await staticFile(res, url)
  } catch (error) {
    console.error(error)
    problem(res, 500, 'Błąd mocka.')
  }
}).listen(port, '127.0.0.1', () => console.log(`Mock Brokera: http://127.0.0.1:${port} (React z ${dist})`))
