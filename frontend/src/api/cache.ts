// Pamięć podręczna katalogu w przeglądarce. Tylko publiczne dane (auta i marki), nic z konta użytkownika.
// Świeży wpis zwracamy bez pytania serwera. Starszy pokazujemy od razu, a nowy dociąga się w tle.

const FRESH_MS = 60_000
const SHOW_MS = 10 * 60_000

interface Entry {
  value: unknown
  at: number
}

const entries = new Map<string, Entry>()
const inFlight = new Map<string, Promise<unknown>>()

/** Wartość z pamięci (do 10 minut) albo undefined. Nie wysyła żadnego żądania. */
export function peek<T>(key: string): T | undefined {
  const entry = entries.get(key)
  return entry && Date.now() - entry.at < SHOW_MS ? (entry.value as T) : undefined
}

/**
 * Bierze dane z pamięci, gdy mają mniej niż minutę, inaczej woła load. Dwa takie same żądania naraz łączy w jedno.
 * Błędów i odpowiedzi odrzuconych przez keep nie zapamiętuje.
 */
export function cached<T>(key: string, load: () => Promise<T>, keep: (value: T) => boolean = () => true): Promise<T> {
  const entry = entries.get(key)
  if (entry && Date.now() - entry.at < FRESH_MS) return Promise.resolve(entry.value as T)

  const running = inFlight.get(key)
  if (running) return running as Promise<T>

  const request = load()
    .then((value) => {
      if (inFlight.get(key) === request && keep(value)) entries.set(key, { value, at: Date.now() })
      return value
    })
    .finally(() => {
      if (inFlight.get(key) === request) inFlight.delete(key)
    })
  inFlight.set(key, request)
  return request
}

/** Wszystkie zapamiętane wartości, których klucz zaczyna się od prefix. */
export function peekAll<T>(prefix: string): T[] {
  return [...entries.keys()].filter((key) => key.startsWith(prefix)).flatMap((key) => peek<T>(key) ?? [])
}

/** Do testów: każdy test zaczyna z pustą pamięcią. */
export function clearCache() {
  entries.clear()
  inFlight.clear()
}
