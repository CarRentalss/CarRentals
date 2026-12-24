import { describe, expect, it } from 'vitest'
import { daysLabel, formatDate, formatExpiry, parseUtc } from './format'

describe('format', () => {
  it('formatuje datę bez godziny po polsku', () => {
    expect(formatDate('2026-11-20')).toBe('20.11.2026')
    expect(formatDate(null)).toBe('-')
  })

  it('traktuje znacznik czasu bez strefy jako UTC', () => {
    expect(parseUtc('2026-11-16T18:10:00').toISOString()).toBe('2026-11-16T18:10:00.000Z')
    expect(parseUtc('2026-11-16T18:10:00Z').toISOString()).toBe('2026-11-16T18:10:00.000Z')
    expect(parseUtc('2026-11-16T19:10:00+01:00').toISOString()).toBe('2026-11-16T18:10:00.000Z')
  })
})

describe('formatExpiry', () => {
  const now = new Date(2026, 11, 24, 13, 41)

  it('oferta na dziś ma samą godzinę', () => {
    expect(formatExpiry(new Date(2026, 11, 24, 13, 51).toISOString(), now)).toBe('13:51')
  })

  it('oferta ważna dłużej ma też datę', () => {
    expect(formatExpiry(new Date(2027, 0, 3, 13, 41).toISOString(), now)).toMatch(/3\.01\.2027.*13:41/)
  })
})

describe('daysLabel', () => {
  it('odmienia dzień', () => {
    expect(daysLabel(1)).toBe('1 dzień')
    expect(daysLabel(3)).toBe('3 dni')
  })
})
