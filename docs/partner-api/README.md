# Nasze Car Rental API dla innej grupy

Wasz broker może szukać naszych aut, brać oferty, wynajmować i zgłaszać zwrot. Panel pracownika jest tylko nasz.

| Co | Gdzie |
|---|---|
| Adres API | https://app-carrentals-api.azurewebsites.net |
| Swagger w przeglądarce | https://app-carrentals-api.azurewebsites.net/swagger (na liście u góry wybierz "Dla brokerów innych grup") |
| Opis do generatora kodu | https://app-carrentals-api.azurewebsites.net/swagger/partner/swagger.json, kopia w `openapi.json` obok tego pliku |
| Logowanie | nagłówek `x-api-key` z kluczem, który dostajecie od nas prywatnie |

## Szybki start

1. Bierzecie od nas klucz.
2. Otwieracie Swagger, klikacie Authorize i wklejacie klucz.
3. `GET /api/v1/cars`, potem Execute. Ma być 200 i lista aut.

## Generowanie klienta

C# (NSwag, w katalogu waszego projektu):

```bash
dotnet tool install --global NSwag.ConsoleCore
nswag openapi2csclient \
  /input:https://app-carrentals-api.azurewebsites.net/swagger/partner/swagger.json \
  /output:CarRentalClient.cs /classname:CarRentalClient /namespace:CarRentals.Client \
  /JsonLibrary:SystemTextJson /OperationGenerationMode:SingleClientFromOperationId \
  /GenerateClientInterfaces:true /InjectHttpClient:true /DisposeHttpClient:false \
  /GenerateNullableReferenceTypes:true /GenerateOptionalParameters:true \
  /DateType:System.DateOnly /DateTimeType:System.DateTimeOffset
```

Metody nazywają się `GetCarsAsync`, `GetCarAsync`, `CreateOfferAsync`, `CreateRentalAsync`, `GetRentalAsync` i `RequestReturnAsync`.

TypeScript:

```bash
npx openapi-typescript https://app-carrentals-api.azurewebsites.net/swagger/partner/swagger.json -o car-rental-api.d.ts
```

Inne języki (Java, Python, Go): ten sam adres wklejacie do OpenAPI Generatora.

## Przebieg wynajmu

1. `GET /api/v1/cars`: katalog. Możecie go trzymać w pamięci do 30 minut.
2. `POST /api/v1/offers`: cena dla auta, kierowcy i terminu. Oferta jest ważna 10 minut (`expiresAt`, UTC).
3. `POST /api/v1/rentals`: wniosek. Odpowiedź 202 i status `Pending`.
4. `GET /api/v1/rentals/{rentalId}`: pytacie co kilka sekund. Zwykle po około 10 s jest `Confirmed` albo `Rejected` z powodem w `reason`.
5. `POST /api/v1/rentals/{rentalId}/return`: zgłoszenie zwrotu z emailem klienta. Status `ReturnRequested`, a po odbiorze auta przez naszego pracownika `Completed`. Gdy auto wraca przed końcem terminu, liczymy faktyczne dni (co najmniej 1), więc `totalPrice` w odpowiedzi jest niższe niż w ofercie. Weźcie cenę stąd, bo taka jest na fakturze.

Maile do klienta (potwierdzenie, zwrot, faktura PDF) wysyłamy my, na adres z wniosku.

## Zasady

- `location` w ofercie to miasto, w którym stoi auto. Inne miasto daje 400.
- Wynajem trwa od 1 do 30 dni. Kierowca ma co najmniej 18 lat.
- Daty jako `2027-01-15`, kwoty w PLN.
- Widzicie tylko oferty i wynajmy ze swojego klucza. Cudzy wynajem zwraca 404.
- Klucz trzymajcie po stronie serwera, nie w przeglądarce i nie w repo.

| Kod | Kiedy |
|---|---|
| 400 | złe dane, szczegóły w `errors` |
| 401 | brak klucza albo zły klucz |
| 403 | zwrot z innym emailem niż we wniosku |
| 404 | nie ma takiego auta, oferty albo wynajmu |
| 409 | auto zajęte w tym terminie albo zły status |
| 410 | oferta wygasła, trzeba wziąć nową |

Komunikat dla użytkownika jest w polu `title`.

## Dla nas: jak wydać klucz

W Azure Cloud Shell:

```bash
bash scripts/azure/issue-partner-key.sh OtherGroupBroker            # nowy klucz albo wymiana
bash scripts/azure/issue-partner-key.sh OtherGroupBroker --revoke   # unieważnienie
bash scripts/azure/issue-partner-key.sh --list                      # kto ma klucz
```

Każda grupa ma swoją nazwę i swój klucz, więc wyłączenie jednej nie rusza drugiej.
