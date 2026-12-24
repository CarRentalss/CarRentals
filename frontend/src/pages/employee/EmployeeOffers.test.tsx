import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { EmployeeOfferListItem, MeResponse, PagedResult } from '../../api/types'
import { yearsLabel } from '../../format'
import { jsonResponse, mockFetch, renderWithRouter } from '../../test/utils'
import { EmployeeOffersPage } from './EmployeeOffersPage'

const employeeMe: MeResponse = {
  isAuthenticated: true,
  name: 'anna.nowak',
  email: 'anna.nowak@dev.local',
  roles: ['Employee'],
  isEmployee: true,
  profileComplete: true,
  authMode: 'DevLogin',
}

const rentedOffer: EmployeeOfferListItem = {
  offerId: '0b9f9c1e-1111-4b8e-9b1a-1d2f3a4b5c6d',
  carId: 1,
  car: 'Toyota Corolla (2022)',
  brokerName: 'OurBroker',
  driverAge: 27,
  licenseYears: 3,
  location: 'Warszawa',
  startDate: '2027-01-10',
  endDate: '2027-01-13',
  dailyPrice: 180,
  dailyInsurancePrice: 35,
  totalPrice: 645,
  currency: 'PLN',
  createdAt: '2027-01-02T09:00:00Z',
  expiresAt: '2027-01-02T09:10:00Z',
  state: 'Rented',
  rentalId: '8f6c1c1e-4c43-4b8e-9b1a-1d2f3a4b5c6d',
}

function pageOf(items: EmployeeOfferListItem[], totalPages = 1): PagedResult<EmployeeOfferListItem> {
  return { items, page: 1, pageSize: 20, totalCount: items.length, totalPages, skippedProviders: [] }
}

describe('Zapytania i oferty w panelu pracownika', () => {
  it('pokazuje dane z zapytania, ofertę i link do wynajmu', async () => {
    mockFetch((url) => {
      if (url.pathname === '/api/v1/auth/me') return jsonResponse(employeeMe)
      if (url.pathname === '/api/v1/employee/offers') return jsonResponse(pageOf([rentedOffer]))
      return jsonResponse({ title: 'Nie ma' }, 404)
    })
    renderWithRouter(<EmployeeOffersPage />, { path: '/employee/offers', route: '/employee/offers' })

    expect(await screen.findByText('Toyota Corolla (2022)')).toBeInTheDocument()
    expect(screen.getByText('Kierowca 27 lat, prawo jazdy 3 lata')).toBeInTheDocument()
    expect(screen.getByText('Wynajęta')).toBeInTheDocument()
    expect(screen.getByText('10.01.2027 – 13.01.2027')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: 'Zobacz wynajem' })).toHaveAttribute(
      'href',
      `/employee/rentals/${rentedOffer.rentalId}`,
    )
  })

  it('filtr i zmiana strony idą do Brokera', async () => {
    const fetchMock = mockFetch((url) => {
      if (url.pathname === '/api/v1/auth/me') return jsonResponse(employeeMe)
      if (url.pathname === '/api/v1/employee/offers') return jsonResponse(pageOf([rentedOffer], 2))
      return jsonResponse({ title: 'Nie ma' }, 404)
    })
    renderWithRouter(<EmployeeOffersPage />, { path: '/employee/offers', route: '/employee/offers' })
    const called = (address: string) => fetchMock.mock.calls.some(([u]) => String(u) === address)

    await userEvent.click(await screen.findByRole('button', { name: 'Wynajęte' }))
    await waitFor(() => expect(called('/api/v1/employee/offers?state=Rented&page=1')).toBe(true))

    await userEvent.click(await screen.findByRole('button', { name: 'Następna' }))
    await waitFor(() => expect(called('/api/v1/employee/offers?state=Rented&page=2')).toBe(true))
  })

  it('odmienia lata', () => {
    expect([1, 2, 5, 12, 22, 25, 34].map(yearsLabel)).toEqual(['1 rok', '2 lata', '5 lat', '12 lat', '22 lata', '25 lat', '34 lata'])
  })
})
