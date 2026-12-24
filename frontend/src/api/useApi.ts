import { useCallback, useEffect, useState } from 'react'
import { ApiError, errorMessage, isAbortError } from './client'

type Fetcher<T> = (signal: AbortSignal) => Promise<T>

interface State<T> {
  source: Fetcher<T> | null
  nonce: number
  data: T | null
  error: string | null
  status: number | null
}

export interface ApiState<T> {
  data: T | null
  error: string | null
  /** Kod HTTP błędu (np. 401, 403), 0 = brak połączenia. */
  errorStatus: number | null
  loading: boolean
  reload: () => void
}

/**
 * Pobiera dane przy zmianie fetchera (fetcher musi być z useCallback).
 * null = nic nie pobieraj. Poprzednie żądanie jest przerywane przez AbortController.
 * initial: dane, które już mamy w pamięci. Pokazujemy je od razu, bez spinnera, aż przyjdzie odpowiedź.
 */
export function useApi<T>(fetcher: Fetcher<T> | null, initial?: () => T | undefined): ApiState<T> {
  const [nonce, setNonce] = useState(0)
  const [state, setState] = useState<State<T>>({ source: null, nonce: -1, data: null, error: null, status: null })

  useEffect(() => {
    if (!fetcher) return
    const controller = new AbortController()
    fetcher(controller.signal).then(
      (data) => {
        // Żądania z pamięci podręcznej nie da się przerwać, więc spóźnioną odpowiedź pomijamy tutaj
        if (!controller.signal.aborted) setState({ source: fetcher, nonce, data, error: null, status: null })
      },
      (err: unknown) => {
        if (controller.signal.aborted || isAbortError(err)) return
        const status = err instanceof ApiError ? err.status : null
        setState({ source: fetcher, nonce, data: null, error: errorMessage(err), status })
      },
    )
    return () => controller.abort()
  }, [fetcher, nonce])

  const reload = useCallback(() => setNonce((n) => n + 1), [])
  const settled = fetcher !== null && state.source === fetcher && state.nonce === nonce
  const early = fetcher !== null && !settled ? (initial?.() ?? null) : null

  return {
    data: settled ? state.data : early,
    error: settled ? state.error : null,
    errorStatus: settled ? state.status : null,
    loading: fetcher !== null && !settled && early === null,
    reload,
  }
}
