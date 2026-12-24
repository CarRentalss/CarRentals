import { useCallback, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { getMyRental, requestReturn } from '../../api/broker'
import { errorMessage } from '../../api/client'
import type { RentalResponse } from '../../api/types'
import { usePolledApi } from '../../api/usePolledApi'
import { ErrorMessage } from '../../components/ErrorMessage'
import { LoginAgain } from '../../components/LoginAgain'
import { Spinner } from '../../components/Spinner'
import { CUSTOMER_STATUS_LABELS, formatDate, formatMoney, returnMessage } from '../../format'
import { POLL_INTERVAL_MS, isPending } from './rentalPolling'

// Ekran po złożeniu wniosku. Wypożyczalnia potwierdza go w tle, więc póki jest Pending, pytamy co 3 s.
export function RentalStatusPage() {
  const { rentalId = '' } = useParams()
  const fetcher = useCallback((signal: AbortSignal) => getMyRental(rentalId, signal), [rentalId])
  const { data: rental, loading, error, errorStatus, reload, setData } = usePolledApi(fetcher, POLL_INTERVAL_MS, isPending)
  const [returning, setReturning] = useState(false)
  const [returnError, setReturnError] = useState<string | null>(null)
  const [message, setMessage] = useState<string | null>(null)

  async function onReturn(before: RentalResponse) {
    setReturning(true)
    setReturnError(null)
    try {
      const updated = await requestReturn(rentalId)
      setData(updated)
      setMessage(returnMessage(before, updated))
    } catch (err) {
      setReturnError(errorMessage(err))
    } finally {
      setReturning(false)
    }
  }

  return (
    <>
      <Link to="/rentals" className="back-link">
        Moje wypożyczenia
      </Link>
      <header className="page-head">
        <h1>Status wypożyczenia</h1>
      </header>
      {loading && <Spinner label="Wczytujemy wypożyczenie…" />}
      <ErrorMessage message={error} onRetry={errorStatus === 404 ? undefined : reload} />
      <LoginAgain status={errorStatus} />
      {rental && (
        <section className="panel narrow">
          <div className="status-head">
            <div>
              <h2>{rental.carLabel}</h2>
              <span className={`status status--large status--${rental.status}`}>
                {CUSTOMER_STATUS_LABELS[rental.status] ?? rental.status}
              </span>
            </div>
            <dl className="price-figure">
              <dt>Kwota</dt>
              <dd>{formatMoney(rental.totalPrice, rental.currency)}</dd>
            </dl>
          </div>
          <dl className="details">
            <dt>Wypożyczalnia</dt>
            <dd>{rental.providerName}</dd>
            <dt>Termin</dt>
            <dd>
              {formatDate(rental.startDate)} – {formatDate(rental.endDate)}
            </dd>
            <dt>Numer u wypożyczalni</dt>
            <dd className="mono">{rental.providerRentalId}</dd>
          </dl>
          {rental.status === 'Pending' && (
            <Spinner label="Wypożyczalnia sprawdza wniosek. Status odświeża się sam, czasem trwa to kilka minut…" />
          )}
          {rental.status === 'Confirmed' && (
            <div className="alert alert--success" role="status">
              Wypożyczalnia potwierdziła wynajem. Auto czeka na Ciebie w podanym terminie.
            </div>
          )}
          {rental.status === 'Rejected' && (
            <div className="alert alert--error">
              Wypożyczalnia odrzuciła wniosek.{rental.reason && <> Powód: {rental.reason}</>}
            </div>
          )}
          {message && (
            <div className="alert alert--success" role="status">
              {message}
            </div>
          )}
          <ErrorMessage message={returnError} />
          <div className="actions">
            {rental.canRequestReturn && (
              <button type="button" className="btn btn--primary" disabled={returning} onClick={() => void onReturn(rental)}>
                {returning ? 'Zgłaszamy…' : 'Zgłoś zwrot'}
              </button>
            )}
            <Link to="/rentals" className="btn btn--quiet">
              Przejdź do moich wypożyczeń
            </Link>
          </div>
        </section>
      )}
    </>
  )
}
