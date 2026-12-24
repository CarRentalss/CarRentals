// Udawany Broker do testów E2E w pipeline: serwuje zbudowany React (frontend/dist)
// i odpowiada na wszystkie endpointy /api/v1, których używa front, też po zalogowaniu.
// Kształt odpowiedzi jest taki sam jak w docs/broker-api-contract.md, a reguły są w mock-state.mjs.
//
// Prawdziwe logowanie idzie przez Entra ID, więc tutaj zastępuje je /__mock/login. Tego adresu nie ma w Brokerze.
import { createServer } from 'node:http'
import { readFile } from 'node:fs/promises'
import { existsSync } from 'node:fs'
import { extname, join, normalize, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import * as state from './mock-state.mjs'

const here = fileURLToPath(new URL('.', import.meta.url))
const dist = resolve(here, process.env.E2E_DIST ?? '../../frontend/dist')
const port = Number(process.env.E2E_PORT ?? 4173)

const PAGE_SIZE = 5
const SESSION_COOKIE = 'CarRentals.MockSession'

const { cars, same } = state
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
  res.writeHead(status, { 'Content-Type': 'application/problem+json', 'Cache-Control': 'no-store' })
  res.end(JSON.stringify({ title, status, ...(errors ? { errors } : {}) }))
}

function redirect(res, location, headers = {}) {
  res.writeHead(302, { Location: location, ...headers })
  res.end()
}

async function readBody(req) {
  const chunks = []
  for await (const chunk of req) chunks.push(chunk)
  return Buffer.concat(chunks)
}

async function readJson(req) {
  const body = await readBody(req)
  if (body.length === 0) return null
  try {
    return JSON.parse(body.toString('utf8'))
  } catch {
    throw new state.MockError(400, 'Niepoprawny JSON.')
  }
}

/** Pola formularza multipart. Nazwy małymi literami, bo ASP.NET Core też nie patrzy na ich wielkość. */
async function readForm(req) {
  const body = await readBody(req)
  const form = await new Response(body, { headers: { 'Content-Type': req.headers['content-type'] ?? '' } }).formData()
  return new Map([...form].map(([name, value]) => [name.toLowerCase(), value]))
}

function sessionId(req) {
  const cookies = (req.headers.cookie ?? '').split(';').map((c) => c.trim().split('='))
  return cookies.find(([name]) => name === SESSION_COOKIE)?.[1] ?? null
}

// Tak samo jak AuthSetup.SafeReturnUrl: wracamy tylko na adres w tej samej aplikacji
function safeReturnUrl(url) {
  return url && /^\/(?![/\\])/.test(url) && !/[\u0000-\u001f\u007f]/.test(url) ? url : '/'
}

const escapeHtml = (text) =>
  text.replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' })[c])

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
    .sort((a, b) => a.make.localeCompare(b.make, 'pl') || a.model.localeCompare(b.model, 'pl') || b.year - a.year)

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
    makes.set(car.make, (makes.get(car.make) ?? new Set()).add(car.model))
  }
  return [...makes.entries()]
    .sort(([a], [b]) => a.localeCompare(b, 'pl'))
    .map(([make, models]) => ({ make, models: [...models].sort((a, b) => a.localeCompare(b, 'pl')) }))
}

// ---------- Tylko w mocku ----------

/** Zaślepka zamiast strony logowania Microsoft. Prawdziwy Broker przekierowuje z tego adresu do Entra ID. */
function loginPage(res, url) {
  const link = (account) =>
    escapeHtml(`/__mock/login?${new URLSearchParams({ as: account, returnUrl: safeReturnUrl(url.searchParams.get('returnUrl')) })}`)
  res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' })
  res.end(`<!doctype html><html lang="pl"><meta charset="utf-8"><title>Logowanie (mock)</title><h1>Logowanie (mock)</h1>
<p><a href="${link('klient')}">Zaloguj jako klient</a></p>
<p><a href="${link('pracownik')}">Zaloguj jako pracownik</a></p></html>`)
}

/**
 * GET /__mock/login?as=klient|pracownik[&returnUrl=][&swiat=][&pusto=1][&profil=pusty][&wniosek=odrzuc][&prowadzacy=timeout|error]
 * GET /__mock/przesun-czas?minuty=11
 */
function mockOnly(req, res, url) {
  const query = url.searchParams
  if (url.pathname === '/__mock/login' && state.isAccount(query.get('as') ?? '')) {
    const id = state.logIn(query.get('as'), {
      worldId: query.get('swiat'),
      empty: query.get('pusto') === '1',
      emptyProfile: query.get('profil') === 'pusty',
      reject: query.get('wniosek') === 'odrzuc',
      lecturer: query.get('prowadzacy') ?? 'ok',
    })
    return redirect(res, safeReturnUrl(query.get('returnUrl')), {
      'Set-Cookie': `${SESSION_COOKIE}=${id}; Path=/; HttpOnly; SameSite=Lax`,
    })
  }

  const session = state.findSession(sessionId(req))
  if (url.pathname === '/__mock/przesun-czas' && session) {
    state.shiftClock(session, Number(query.get('minuty')))
    return json(res, 200, {})
  }
  return problem(res, 404, 'Nie ma takiego adresu w mocku.')
}

// ---------- API Brokera ----------

const guid = '([0-9a-f-]{36})'

// [metoda, ścieżka, dostęp, obsługa]. Dostęp jak w kontrolerach: wszyscy, zalogowany, pracownik.
const routes = [
  ['GET', /^\/auth\/me$/, 'wszyscy', ({ res, session }) => json(res, 200, state.getMe(session))],
  ['GET', /^\/auth\/login$/, 'wszyscy', ({ res, url }) => loginPage(res, url)],
  [
    'POST',
    /^\/auth\/logout$/,
    'wszyscy',
    ({ req, res }) => {
      state.logOut(sessionId(req))
      res.writeHead(204, { 'Set-Cookie': `${SESSION_COOKIE}=; Path=/; Max-Age=0; HttpOnly; SameSite=Lax` })
      res.end()
    },
  ],

  ['GET', /^\/cars$/, 'wszyscy', ({ res, url }) => json(res, 200, listCars(url))],
  ['GET', /^\/cars\/makes$/, 'wszyscy', ({ res }) => json(res, 200, listMakes())],
  [
    'GET',
    /^\/cars\/([^/]+)\/([^/]+)$/,
    'wszyscy',
    ({ res, params: [provider, carId] }) => {
      const car = state.findCar(provider, carId)
      return car ? json(res, 200, publicCar(car)) : problem(res, 404, 'Nie znaleziono samochodu.')
    },
  ],

  ['POST', /^\/offers$/, 'wszyscy', async ({ req, res, session }) => json(res, 200, state.createQuote(session, await readJson(req)))],
  ['GET', /^\/offers\/saved$/, 'wszyscy', ({ res, url }) => json(res, 200, state.getSavedQuote(url.searchParams.get('ids')))],

  ['GET', /^\/profile$/, 'zalogowany', ({ res, session }) => json(res, 200, state.getProfile(session))],
  ['PUT', /^\/profile$/, 'zalogowany', async ({ req, res, session }) => json(res, 200, state.updateProfile(session, await readJson(req)))],

  ['GET', /^\/rentals$/, 'zalogowany', ({ res, session }) => json(res, 200, state.listRentals(session))],
  ['POST', /^\/rentals$/, 'zalogowany', async ({ req, res, session }) => json(res, 202, state.createRental(session, await readJson(req)))],
  ['GET', new RegExp(`^/rentals/${guid}$`), 'zalogowany', ({ res, session, params }) => json(res, 200, state.getRental(session, params[0]))],
  [
    'POST',
    new RegExp(`^/rentals/${guid}/return$`),
    'zalogowany',
    ({ res, session, params }) => json(res, 200, state.requestReturn(session, params[0])),
  ],

  [
    'GET',
    /^\/employee\/rentals$/,
    'pracownik',
    ({ res, session, url }) => json(res, 200, state.listEmployeeRentals(session, url.searchParams.get('status'))),
  ],
  [
    'GET',
    /^\/employee\/offers$/,
    'pracownik',
    ({ res, session, url }) => {
      const query = url.searchParams
      const [page, pageSize] = [Number(query.get('page') ?? 1), Number(query.get('pageSize') ?? 20)]
      return json(res, 200, state.listEmployeeOffers(session, { state: query.get('state'), page, pageSize }))
    },
  ],
  [
    'GET',
    new RegExp(`^/employee/rentals/${guid}$`),
    'pracownik',
    ({ res, session, params }) => json(res, 200, state.getEmployeeRental(session, params[0])),
  ],
  [
    'POST',
    new RegExp(`^/employee/rentals/${guid}/confirm-return$`),
    'pracownik',
    async ({ req, res, session, params }) => {
      const form = await readForm(req)
      const file = form.get('file')
      const upload = file instanceof File ? { name: file.name, data: Buffer.from(await file.arrayBuffer()) } : null
      return json(res, 200, state.confirmReturn(session, params[0], form.get('note'), upload))
    },
  ],
  [
    'GET',
    new RegExp(`^/employee/rentals/${guid}/attachment$`),
    'pracownik',
    ({ res, session, params }) => {
      const file = state.getAttachment(session, params[0])
      res.writeHead(200, {
        'Content-Type': file.contentType,
        'Content-Disposition': `attachment; filename*=UTF-8''${encodeURIComponent(file.fileName)}`,
      })
      res.end(file.data)
    },
  ],
]

async function api(req, res, url) {
  const path = url.pathname.replace(/^\/api\/v1/, '')
  const session = state.findSession(sessionId(req))

  for (const [method, pattern, access, handle] of routes) {
    const match = req.method === method ? pattern.exec(path) : null
    if (!match) continue

    // Kolejność jak w ASP.NET Core: najpierw autoryzacja, potem filtr X-CSRF.
    // Tytuły 401 i 403 są po angielsku, bo taką odpowiedź daje Brokerowi UseStatusCodePages.
    if (access !== 'wszyscy' && !session) return problem(res, 401, 'Unauthorized')
    if (access === 'pracownik' && !state.isEmployee(session)) return problem(res, 403, 'Forbidden')
    if (method !== 'GET' && req.headers['x-csrf'] !== '1') return problem(res, 400, 'Brak nagłówka X-CSRF: 1.')

    return handle({ req, res, url, session, params: match.slice(1).map(decodeURIComponent) })
  }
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
    if (url.pathname.startsWith('/__mock/')) return mockOnly(req, res, url)
    if (url.pathname.startsWith('/api/')) return await api(req, res, url)
    return await staticFile(res, url)
  } catch (error) {
    if (error instanceof state.MockError) return problem(res, error.status, error.message, error.errors)
    console.error(error)
    problem(res, 500, 'Błąd mocka.')
  }
}).listen(port, '127.0.0.1', () => console.log(`Mock Brokera: http://127.0.0.1:${port} (React z ${dist})`))
