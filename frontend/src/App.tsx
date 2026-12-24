import { lazy, Suspense } from 'react'
import { Link, Outlet, Route, Routes } from 'react-router-dom'
import { useAuth } from './auth/useAuth'
import { CookieBanner } from './components/CookieBanner'
import { Navbar } from './components/Navbar'
import { RequireAuth } from './components/RequireAuth'
import { Spinner } from './components/Spinner'
import { CarDetailsPage } from './pages/CarDetailsPage'
import { LandingPage } from './pages/LandingPage'
import { NotFound } from './pages/NotFound'
import { SearchPage } from './pages/SearchPage'

// Strony po zalogowaniu i politykę prywatności wczytujemy dopiero, gdy ktoś na nie wejdzie
const EmployeeRentalDetailsPage = lazy(() => import('./pages/employee/EmployeeRentalDetailsPage').then((m) => ({ default: m.EmployeeRentalDetailsPage })))
const EmployeeRentalsPage = lazy(() => import('./pages/employee/EmployeeRentalsPage').then((m) => ({ default: m.EmployeeRentalsPage })))
const EmployeeOffersPage = lazy(() => import('./pages/employee/EmployeeOffersPage').then((m) => ({ default: m.EmployeeOffersPage })))
const PrivacyPage = lazy(() => import('./pages/PrivacyPage').then((m) => ({ default: m.PrivacyPage })))
const ProfilePage = lazy(() => import('./pages/ProfilePage').then((m) => ({ default: m.ProfilePage })))
const MyRentalsPage = lazy(() => import('./pages/rentals/MyRentalsPage').then((m) => ({ default: m.MyRentalsPage })))
const RentalStatusPage = lazy(() => import('./pages/rentals/RentalStatusPage').then((m) => ({ default: m.RentalStatusPage })))

function Layout() {
  const { error } = useAuth()
  return (
    <div className="layout">
      <a className="skip-link" href="#tresc">
        Przejdź do treści
      </a>
      <Navbar />
      <main className="container" id="tresc" tabIndex={-1}>
        {error && <div className="alert alert--warn">Nie udało się sprawdzić logowania: {error}</div>}
        <Suspense fallback={<Spinner label="Wczytujemy stronę…" />}>
          <Outlet />
        </Suspense>
      </main>
      <footer className="footer">
        <div className="container">
          <span>
            <span className="footer__brand">Car Rentals</span>
            Porównanie ofert wynajmu aut, projekt zespołowy 2026
            {import.meta.env.VITE_APP_VERSION && <>, wersja {import.meta.env.VITE_APP_VERSION}</>}
          </span>
          <Link to="/privacy">Polityka prywatności i ciasteczka</Link>
        </div>
      </footer>
      <CookieBanner />
    </div>
  )
}

export function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<LandingPage />} />
        <Route path="cars" element={<SearchPage />} />
        <Route path="cars/:provider/:carId" element={<CarDetailsPage />} />
        <Route
          path="profile"
          element={
            <RequireAuth>
              <ProfilePage />
            </RequireAuth>
          }
        />
        <Route
          path="rentals"
          element={
            <RequireAuth>
              <MyRentalsPage />
            </RequireAuth>
          }
        />
        <Route
          path="rentals/:rentalId"
          element={
            <RequireAuth>
              <RentalStatusPage />
            </RequireAuth>
          }
        />
        <Route path="privacy" element={<PrivacyPage />} />
        <Route
          path="employee/rentals"
          element={
            <RequireAuth employee>
              <EmployeeRentalsPage />
            </RequireAuth>
          }
        />
        <Route
          path="employee/rentals/:rentalId"
          element={
            <RequireAuth employee>
              <EmployeeRentalDetailsPage />
            </RequireAuth>
          }
        />
        <Route
          path="employee/offers"
          element={
            <RequireAuth employee>
              <EmployeeOffersPage />
            </RequireAuth>
          }
        />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  )
}
