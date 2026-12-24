import { useCallback } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { getEmployeeOffers } from '../../api/broker'
import type { OfferState } from '../../api/types'
import { useApi } from '../../api/useApi'
import { EmployeeNav } from '../../components/EmployeeNav'
import { ErrorMessage } from '../../components/ErrorMessage'
import { LoginAgain } from '../../components/LoginAgain'
import { Pagination } from '../../components/Pagination'
import { Spinner } from '../../components/Spinner'
import { OFFER_STATE_LABELS, formatDate, formatDateTime, formatMoney, formatTime, yearsLabel } from '../../format'

const FILTERS: { label: string; state: OfferState | undefined }[] = [
  { label: 'Wszystkie', state: undefined },
  { label: 'Ważne', state: 'Active' },
  { label: 'Wynajęte', state: 'Rented' },
  { label: 'Wygasłe', state: 'Expired' },
]

// Kolory statusu takie same jak przy wynajmach: zielony, granatowy i szary
const STATE_CLASS: Record<OfferState, string> = {
  Active: 'status status--Confirmed',
  Rented: 'status',
  Expired: 'status status--Completed',
}

function parsePage(value: string | null): number {
  const page = Number.parseInt(value ?? '', 10)
  return Number.isFinite(page) && page > 0 ? page : 1
}

export function EmployeeOffersPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const state = FILTERS.find((f) => f.state === searchParams.get('state'))?.state
  const page = parsePage(searchParams.get('page'))

  const fetcher = useCallback((signal: AbortSignal) => getEmployeeOffers(state, page, signal), [state, page])
  const { data, loading, error, errorStatus, reload } = useApi(fetcher)

  const show = (nextState: OfferState | undefined, nextPage: number) => {
    const params: Record<string, string> = {}
    if (nextState) params.state = nextState
    if (nextPage > 1) params.page = String(nextPage)
    setSearchParams(params)
  }

  return (
    <>
      <header className="page-head">
        <h1>Panel pracownika</h1>
        <p>
          Zapytania o cenę, które przyszły do naszej wypożyczalni, i oferty, które na nie wystawiliśmy. Oferta jest ważna
          10 minut.
        </p>
        <EmployeeNav />
      </header>

      <div className="tabs" role="group" aria-label="Filtr stanu oferty">
        {FILTERS.map((f) => (
          <button key={f.label} type="button" className="tab" aria-pressed={f.state === state} onClick={() => show(f.state, 1)}>
            {f.label}
          </button>
        ))}
      </div>

      {loading && <Spinner label="Wczytujemy oferty…" />}
      <ErrorMessage message={error} onRetry={reload} />
      <LoginAgain status={errorStatus} />

      {data &&
        (data.items.length === 0 ? (
          <div className="empty">
            <h2>Brak ofert</h2>
            <p>Brak ofert dla wybranego filtru. Wybierz inną zakładkę.</p>
          </div>
        ) : (
          <>
            <div className="table-wrap">
              <table className="table">
                <thead>
                  <tr>
                    <th>Auto</th>
                    <th>Zapytanie</th>
                    <th>Termin</th>
                    <th>Wystawiona</th>
                    <th>Stan</th>
                    <th className="num">Cena</th>
                  </tr>
                </thead>
                <tbody>
                  {data.items.map((o) => (
                    <tr key={o.offerId}>
                      <td data-label="Auto">
                        <span className="table__primary">{o.car}</span>
                        <br />
                        <span className="muted small">{o.location}</span>
                      </td>
                      <td data-label="Zapytanie">
                        {o.brokerName}
                        <br />
                        <span className="muted small">
                          Kierowca {yearsLabel(o.driverAge)}, prawo jazdy {yearsLabel(o.licenseYears)}
                        </span>
                      </td>
                      <td data-label="Termin">
                        <span className="num">
                          {formatDate(o.startDate)} – {formatDate(o.endDate)}
                        </span>
                      </td>
                      <td data-label="Wystawiona">
                        {formatDateTime(o.createdAt)}
                        <br />
                        <span className="muted small">ważna do {formatTime(o.expiresAt)}</span>
                      </td>
                      <td data-label="Stan">
                        <span className={STATE_CLASS[o.state]}>{OFFER_STATE_LABELS[o.state] ?? o.state}</span>
                        {o.rentalId && (
                          <>
                            <br />
                            <Link to={`/employee/rentals/${encodeURIComponent(o.rentalId)}`}>Zobacz wynajem</Link>
                          </>
                        )}
                      </td>
                      <td data-label="Cena" className="num">
                        {formatMoney(o.totalPrice, o.currency)}
                        <br />
                        <span className="muted small">
                          {formatMoney(o.dailyPrice + o.dailyInsurancePrice, o.currency)} za dzień
                        </span>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <Pagination page={data.page} totalPages={data.totalPages} onPageChange={(next) => show(state, next)} />
          </>
        ))}
    </>
  )
}
