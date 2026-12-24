import { renderHook, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from './client'
import { usePolledApi } from './usePolledApi'

const pending = (data: string) => data === 'Pending'

describe('usePolledApi', () => {
  it('po błędzie sieci pyta dalej i pokazuje końcowy status', async () => {
    const fetcher = vi
      .fn()
      .mockResolvedValueOnce('Pending')
      .mockRejectedValueOnce(new ApiError(0, 'Brak połączenia z serwerem.'))
      .mockRejectedValueOnce(new ApiError(503, 'Usługa chwilowo niedostępna.'))
      .mockResolvedValue('Confirmed')

    const { result } = renderHook(() => usePolledApi<string>(fetcher, 5, pending))

    await waitFor(() => expect(result.current.data).toBe('Confirmed'))
    expect(result.current.error).toBeNull()
    expect(fetcher).toHaveBeenCalledTimes(4)
  })

  it('po wygaśnięciu sesji przestaje pytać', async () => {
    const fetcher = vi.fn().mockResolvedValueOnce('Pending').mockRejectedValue(new ApiError(401, 'Musisz się zalogować.'))

    const { result } = renderHook(() => usePolledApi<string>(fetcher, 5, pending))

    await waitFor(() => expect(result.current.errorStatus).toBe(401))
    await new Promise((resolve) => setTimeout(resolve, 40))
    expect(fetcher).toHaveBeenCalledTimes(2)
    expect(result.current.data).toBe('Pending')
  })
})
