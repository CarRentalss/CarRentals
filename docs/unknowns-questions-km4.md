# Unknowns & questions (KM4, 17.12.2026)

## Czego jeszcze nie wiemy

- Adres, klucz i Swagger API prowadzącego oraz z którą grupą się integrujemy. To jedyna rzecz, która blokuje nam dwie pozycje z arkusza.
- Czy testy E2E bez logowania (wyszukiwanie, wycena, dostęp) wystarczą na punkt "3 funkcje", czy trzeba też przejścia z logowaniem.
- Czy uproszczona faktura (jedna pozycja za wynajem, jedna za ubezpieczenie, VAT 23% liczony z kwoty brutto) wystarczy, czy trzeba danych firmy i numeracji ciągłej.
- Czy licencja na Test Plans w ADO jest dostępna, czy przypadki testowe w repo wystarczą.

## Pytania do prowadzącego

1. Czy możemy dostać adres, klucz i Swagger Pana API oraz kontakt do grupy, z którą mamy się połączyć? Po naszej stronie to jedno polecenie konfiguracji, a drugiej grupie damy osobny klucz x-api-key.
2. Czy testy E2E w Playwright dla trzech funkcji bez logowania są wystarczające? Wynajem, zwrot i panel pracownika mamy pokryte testami integracyjnymi na SQL Server.
3. Czy cztery maile (potwierdzenie z linkiem, odrzucenie, przyjęcie zgłoszenia zwrotu, potwierdzenie zwrotu z fakturą PDF) spełniają punkt o mailach? Nie robimy tylko maila z linkiem do wyników wyszukiwania.

Zapas, jak będzie czas: jakie obciążenie trzeba pokazać na koniec i czy wystarczy pomiar z Application Insights.
