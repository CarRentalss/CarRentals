import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { App } from './App'
import { AuthProvider } from './auth/AuthContext'
// Font z paczki npm, serwowany z /assets (CSP: font-src 'self').
import '@fontsource-variable/public-sans/index.css'
import './index.css'

// Po wdrożeniu nowej wersji stara karta może szukać pliku, którego już nie ma. Wtedy raz odświeżamy stronę.
window.addEventListener('vite:preloadError', (event) => {
  const last = Number(sessionStorage.getItem('odswiezono') ?? 0)
  if (Date.now() - last < 60_000) return
  sessionStorage.setItem('odswiezono', String(Date.now()))
  event.preventDefault()
  window.location.reload()
})

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <BrowserRouter>
      <AuthProvider>
        <App />
      </AuthProvider>
    </BrowserRouter>
  </StrictMode>,
)
