import { useState } from 'react'

interface CarImageProps {
  src?: string | null
  alt: string
  width: number
  height: number
  className?: string
  /** Zdjęcie widoczne od razu po wejściu: bez lazy loading i z wyższym priorytetem. */
  priority?: boolean
}

/**
 * Zdjęcie auta z Azure Blob Storage. Stałe wymiary (bez skakania układu) i lazy loading.
 * Gdy wypożyczalnia nie podaje zdjęcia albo plik się nie wczyta, pokazujemy zaślepkę.
 */
export function CarImage({ src, alt, width, height, className, priority = false }: CarImageProps) {
  const [failed, setFailed] = useState(false)
  const classes = ['car-image', className].filter(Boolean).join(' ')

  if (!src || failed) {
    return (
      <div className={`${classes} car-image--empty`} style={{ aspectRatio: `${width} / ${height}` }} role="img" aria-label={`${alt} (brak zdjęcia)`}>
        <svg className="car-image__icon" viewBox="0 0 96 40" aria-hidden="true" focusable="false">
          <path d="M7 30h-2a3 3 0 0 1-3-3v-5a5 5 0 0 1 4-4.9l15-3 13.5-8.7A12 12 0 0 1 41 3.5h16a14 14 0 0 1 9 3.3l9.5 8 12 2.6A8 8 0 0 1 94 25v2a3 3 0 0 1-3 3h-3" />
          <path d="M32 30h31M29 14l8.5-5.8A6 6 0 0 1 41 7h6v8H29ZM52 7h5a10 10 0 0 1 6.5 2.4L70 15H52Z" />
          <circle cx="19.5" cy="30" r="7" />
          <circle cx="75.5" cy="30" r="7" />
        </svg>
        <span aria-hidden="true">Brak zdjęcia</span>
      </div>
    )
  }

  return (
    <img
      className={classes}
      src={src}
      alt={alt}
      width={width}
      height={height}
      loading={priority ? 'eager' : 'lazy'}
      fetchPriority={priority ? 'high' : 'auto'}
      decoding="async"
      onError={() => setFailed(true)}
    />
  )
}
