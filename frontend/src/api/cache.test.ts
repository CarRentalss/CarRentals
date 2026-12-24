import { afterEach, describe, expect, it, vi } from 'vitest'
import { cached, peek } from './cache'

afterEach(() => vi.useRealTimers())

describe('cache', () => {
  it('łączy żądania w toku i nie pyta drugi raz przez minutę', async () => {
    const load = vi.fn(() => Promise.resolve('auta'))

    await Promise.all([cached('k', load), cached('k', load)])
    await cached('k', load)

    expect(load).toHaveBeenCalledTimes(1)
  })

  it('po minucie pokazuje stare dane i pobiera nowe', async () => {
    vi.useFakeTimers()
    await cached('k', () => Promise.resolve('stare'))
    vi.advanceTimersByTime(61_000)

    expect(peek('k')).toBe('stare')
    expect(await cached('k', () => Promise.resolve('nowe'))).toBe('nowe')

    vi.advanceTimersByTime(11 * 60_000)
    expect(peek('k')).toBeUndefined()
  })

  it('nie zapamiętuje błędów ani niepełnych odpowiedzi', async () => {
    await expect(cached('k', () => Promise.reject(new Error('503')))).rejects.toThrow('503')
    await cached('k', () => Promise.resolve([]), (list) => list.length > 0)

    expect(peek('k')).toBeUndefined()
    expect(await cached('k', () => Promise.resolve(['ok']))).toEqual(['ok'])
  })
})
