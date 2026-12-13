# Test obciążeniowy (KM4)

Opis projektu mówi o 50 użytkownikach naraz. Sprawdziliśmy to skryptem `scripts/load-test.ps1`. Skrypt używa `curl.exe` z Windows i trzyma 50 równoległych połączeń, więc nic nie trzeba instalować. Testujemy tylko publiczne endpointy do czytania, bo nie chcemy zakładać setek testowych wynajmów w bazie dev.

Uruchomienie:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\load-test.ps1
powershell -ExecutionPolicy Bypass -File scripts\load-test.ps1 -BaseUrl http://localhost:5100 -Requests 300
```

## Wynik z 11.12.2026

Środowisko: dev na Azure (App Service, wersja 1.3.8), 500 zapytań na endpoint, 50 połączeń naraz, z domowego łącza.

| Endpoint | Zapytań | Błędy | Średnio | p95 | Max | Zapytań/s |
|---|---|---|---|---|---|---|
| `GET /api/v1/cars?pageSize=50` | 500 | 0 | 147 ms | 430 ms | 1289 ms | 323,6 |
| `GET /api/v1/cars/our/1` | 500 | 0 | 873 ms | 2836 ms | 4216 ms | 56,1 |
| `GET /api/v1/cars/makes` | 500 | 0 | 251 ms | 544 ms | 843 ms | 188,1 |
| `GET /health` | 500 | 0 | 106 ms | 243 ms | 1187 ms | 389,3 |

## Wnioski

- Przy 50 połączeniach naraz nie było ani jednego błędu na 2000 zapytań.
- Najwolniejsze są szczegóły auta, bo Broker pyta o nie Car Rental API przy każdym zapytaniu. Lista aut i marki są szybsze, bo Broker trzyma katalog w pamięci podręcznej.
- Wszystko mieści się daleko poniżej limitu 15 sekund na pokazanie ofert.
- Jak szczegóły auta zaczną być za wolne, pierwszym krokiem jest krótka pamięć podręczna po stronie Brokera, tak jak dla listy.

Czego ten test nie sprawdza: wynajmu i wyceny pod obciążeniem (zapis do bazy) i ruchu z wielu adresów naraz.
