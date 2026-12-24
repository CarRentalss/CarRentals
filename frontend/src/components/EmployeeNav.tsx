import { NavLink } from 'react-router-dom'

const linkClass = ({ isActive }: { isActive: boolean }) => (isActive ? 'btn btn--small btn--active' : 'btn btn--small')

/** Przełącznik widoków w panelu pracownika. */
export function EmployeeNav() {
  return (
    <nav className="panel-nav" aria-label="Widoki panelu pracownika">
      <NavLink to="/employee/rentals" className={linkClass}>
        Wypożyczenia
      </NavLink>
      <NavLink to="/employee/offers" className={linkClass}>
        Zapytania i oferty
      </NavLink>
    </nav>
  )
}
