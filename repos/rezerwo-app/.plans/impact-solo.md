# REZ-101: analiza wpływu (jeden wątek, bez podagentów)

Podstawa: `.plans/REZ-101-with-lsp.md`. Sprawdzone z kodem w `rezerwo-app` (`api/`, `web/`), `rezerwo-e2e`, `rezerwo-reports`, z `tickets/REZ-100.md` i z workflow `.github/workflows/rooms-ci.yml` w katalogu głównym warsztatu. Nie uruchamiałem testów ani LSP. Nie korzystałem z OpenWiki, więc reguły tygodnia „finance-week” nie zweryfikowałem ponownie.

## TL;DR

1. **Plan jest sprzeczny z epikiem REZ-100 w trzech miejscach.** To trzeba rozstrzygnąć przed implementacją:
   - **Definicja tygodnia.** Plan liczy tydzień od pn. 06:00 (OpenWiki `finance-week`). Epik zapowiada zgodność licznika z raportem tygodniowym, a `rezerwo-reports/definicje.md` definiuje tydzień od pn. 00:00.
   - **Nazwa pola.** Plan używa `weekly_booking_count`. `definicje.md` wymaga, żeby API i eksporty nazywały to pole `bookings_in_week`.
   - **Dostęp.** Reguła 9 epiku mówi, że licznik widzi tylko office manager biura sali i administrator, „także przy odczycie przez API”. Plan (punkt 6) proponuje pokazywać licznik każdemu wywołującemu `GET /rooms`.
2. **Rooms CI nie sprawdzi tej zmiany.** Workflow uruchamia tylko `vitest` (web) i Playwright na danych przykładowych. Nie uruchamia `dotnet test` i nie ustawia `REZERWO_API_URL`, więc pomija `api-rooms.spec.ts`. Zielone CI nie potwierdzi ani testów API, ani kontraktu.
3. Przy obecnym kodzie zmiana nie wymaga zmian w `rezerwo-reports` ani we frontendzie. W `rezerwo-e2e` wymaga zmiany jednej listy kluczy, ale jej treść zależy od decyzji o dostępie (pkt 1).

## Mapa zależności

```
offices.time_zone ──┐
rooms ──────────────┼─> RoomsController.List ──> Room (RoomModels.cs) ──> GET /rooms (JSON)
bookings ───────────┘        │                                              │
                 TimeProvider (DI, Program.cs;                              ├─> web/packages/api-client (mapRoom, getRooms)
                 w testach FakeTimeProvider z ApiFactory)                   │      ├─> apps/booking  (pracownik)
                 FinanceWeek (lib/Rezerwo.Finance.Weeks.dll)                │      └─> apps/admin    (office manager)
                                                                            └─> rezerwo-e2e/tests/api-rooms.spec.ts (kontrakt kluczy)

bookings + rooms + offices (SQLite) ──> rezerwo-reports/raport_tygodniowy.py (bookings_in_week, tydzień pn. 00:00)
                                         definicje.md: „inne systemy… powinny dawać te same wyniki”
```

Inne definicje tygodnia w API, których REZ-101 nie zmienia:

| Miejsce | Tydzień | Uwagi |
|---|---|---|
| `Rooms/OccupancyWindow.cs` | pn. 00:00 lokalnie | Ma testy (`OccupancyWindowTests`). Zgodny z `definicje.md`. |
| `Billing/BookingExportKey.cs` | tydzień ISO | Klucz eksportu |
| `Maintenance/OccupancyCacheKey.cs` | 7-dniowe kubełki od 2025-01-06 (pn.) | Klucz cache. Licznika nie wolno cache'ować dłużej niż 1 min (wymaganie 4 epiku). Plan liczy na żywo, więc jest zgodny. |
| `FinanceWeek` (DLL) | pn. 06:00 lokalnie (wg planu) | Już używany w `Availability` (`LocalDay`, `FollowingMidnightUtc`) |

## rezerwo-app

### Miejsca wymagające zmian

| Plik | Zmiana | Uwagi z analizy |
|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs` | Wstrzyknąć `TimeProvider`, dodać `JOIN offices`, policzyć rezerwacje w oknie tygodnia | `using Rezerwo.Finance.Weeks;` już jest. Kolumny `id`/`office_id` są w obu tabelach, więc prefiksy `r.` są obowiązkowe. Liczyć przed filtrem `equipment` albo dla wszystkich biur z wyniku, bo filtr działa w pamięci po zapytaniu. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs` | Nowe pole `int` na końcu `Room` | `Room` używa tylko `RoomsController.List`; potwierdziłem grepem. Nazwa pola zależy od decyzji z TL;DR. |
| `RoomRow` (`file sealed record` w tym samym pliku) | `string time_zone` | Dapper mapuje konstruktor pozycyjny, więc kolejność kolumn w `SELECT` musi się zgadzać. |
| opcjonalnie `api/src/Rezerwo.Api/Rooms/FinanceWeekWindow.cs` | Metoda statyczna: okno tygodnia → `(startUtc, endUtc)` | Umożliwia test jednostkowy (DST, pn. przed 06:00) bez hosta. |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | Nowe testy HTTP | Patrz „Luki w testach”. |
| `Program.cs` | Bez zmian | `TimeProvider` jest już singletonem w DI. |
| `web/packages/api-client/src/index.ts` | Bez zmian | `ApiRoom`/`mapRoom` pomija nieznane pola. Wyświetlanie jest poza zakresem i przed W5 nie zmieniam frontendu. |

### Ryzyka w kodzie

- **Nowy powód błędu 500 dla całego `GET /rooms`.** Dziś lista sal nie zależy od `offices.time_zone`. Po zmianie nieprawidłowa strefa w jednym biurze (`FindSystemTimeZoneById` rzuca wyjątek) zepsuje listę dla wszystkich. Seed ma tylko poprawne strefy IANA, a `Availability` ma to samo ryzyko. Wystarczy to odnotować i nie poszerzać zakresu.
- **Format `starts_at_utc` (TEXT).** Seed (`InsertBooking`) i `BookingService` zapisują `DateTime`/`DateTimeOffset.UtcDateTime` przez `Microsoft.Data.Sqlite`. Zapytanie musi przekazywać granice tym samym mechanizmem (parametr `DateTime` UTC), a nie literał z `T`/`Z`. `raport_tygodniowy._utc` akceptuje format z `T` i ze spacją, co sugeruje, że w bazie występuje format ze spacją. Nie sprawdzałem tego uruchomieniem. Pierwszy test graniczny to rozstrzygnie.
- **Wydajność.** Indeks `ix_bookings_room_time(room_id, starts_at_utc, ends_at_utc)` obsługuje zapytanie `room_id` + zakres `starts_at_utc`. Przy 2 biurach koszt jest pomijalny.
- **Rezerwacje wieloprzedziałowe.** Licznik bierze pod uwagę tylko początek rezerwacji. Rezerwacja trwająca przez granicę tygodnia jest liczona w tygodniu, w którym się zaczęła. To zgodne z planem i z `definicje.md`.

## rezerwo-e2e

| Plik | Wpływ |
|---|---|
| `tests/api-rooms.spec.ts` | `toEqual` na posortowanej liście kluczy. Nowe pole łamie test. Trzeba dopisać klucz w kolejności alfabetycznej: `weekly_booking_count` trafia na koniec, `bookings_in_week` na początek. **Uwaga:** test woła API jako `X-User-Id: 1` (Anna, `employee`). Jeśli zostanie wdrożona reguła 9 epiku, pracownik **nie powinien** dostać pola. Wtedy oczekiwana lista dla użytkownika 1 się nie zmienia i potrzebny jest drugi przypadek dla managera (`X-User-Id: 7`, WAW) lub admina (`9`). |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | Bez wpływu. Działają na danych przykładowych (`apiMode=mock`), a kolumny tabeli się nie zmieniają. |
| `tests/fixtures/occupancy-response.ts` | Nieużywany w testach (żaden spec go nie importuje). Zawiera jednak `bookings_in_week` i granicę tygodnia pn. 00:00 (`2026-12-13T22:59:59Z` / `23:00:00Z`). Pokazuje oczekiwanie zgodne z `definicje.md`, a nie z planem. |
| `tests/fixtures/admin-kpi.json`, `finance-csv.ts`, `dashboard-calendar.ts` | Nieużywane, dotyczą innych funkcji (tydzień ISO, CSV). Bez wpływu. |
| `playwright.config.ts` | Projekt `api` istnieje tylko przy ustawionym `REZERWO_API_URL`. |

Zgodnie z `rezerwo-e2e/AGENTS.md` nie wprowadzamy tu zmian domenowych. Zmiana listy kluczy jest aktualizacją kontraktu i wymaga uzasadnienia w PR.

## rezerwo-reports

- **Brak zależności kodu.** Raport czyta schemat SQLite i nie woła API. REZ-101 nie zmienia schematu (bez migracji), więc `raport_tygodniowy.py`, `sql/*.sql`, `exports/*.py` i testy pytest działają bez zmian.
- **Zależność semantyczna, czyli główne ryzyko.** `definicje.md`:
  - tydzień: pn. 00:00 – koniec niedzieli w strefie biura,
  - „Other systems that show these same figures should give the same results”,
  - pole w API ma się nazywać `bookings_in_week`.

  Epik REZ-100 zapowiada w tym samym story osobne zadanie „zgodność z raportem tygodniowym”.
- **Jak duża jest rozbieżność 00:00 vs 06:00 w praktyce.** `BookingService` (wiersze 41–42 i 119–120) wymusza godziny pracy biura 08:00–20:00 czasu lokalnego. Rezerwacje utworzone przez API nie mogą więc zaczynać się między pn. 00:00 a 06:00. **Liczba rezerwacji dla danego tygodnia jest taka sama w obu definicjach.** Różnica dotyczy tylko tego, **który tydzień jest bieżący** w pn. 00:00–06:00 czasu lokalnego. Wtedy API (06:00) pokazuje poprzedni tydzień, a raport bez `--tydzien` już nowy. Różnice w samych liczbach mogą dać tylko dane wstawione z pominięciem API, np. w testach REZ-101 rezerwacje na 06:00 lokalnie.
- **Uwaga do implementacji:** testy graniczne planu (rezerwacje o 05:00–06:00 lokalnie) dowodzą zachowania, którego produkcyjne dane nie mogą wywołać. Wartość testu leży w granicy „bieżącego tygodnia” (zegar pn. 04:00Z / 05:30Z), a nie w samych rezerwacjach o 06:00.

## Luki w testach

### W planie (`WeeklyRoomCountTests`)

1. **Brak testu dostępu (reguła 9 epiku).** Jeśli pole ma być widoczne tylko dla managera biura i admina, potrzebne są przypadki: pracownik (`1`) bez pola lub bez wartości, manager WAW (`7`) z licznikami tylko dla sal WAW, admin (`9`) ze wszystkimi licznikami. Plan tego nie przewiduje.
2. **Brak testu DST na poziomie HTTP.** W planie jest tylko opcjonalny test jednostkowy. Plan zapisuje regułę o tygodniu 167/169 h, ale jej nie testuje. Warto dodać obowiązkowy test jednostkowy okna (Warszawa, tydzień 23.03.2026 i 26.10.2026) albo jeden przypadek HTTP.
3. **Brak testu „live” w sensie wymagania 4 epiku.** Licznik ma odzwierciedlać stan nie starszy niż minuta. Wystarczy test: `GET /rooms` → wstaw rezerwację → `GET /rooms` daje +1. Zabezpieczy to przed przyszłym cache'em (`OccupancyCacheKey`).
4. **Brak testu nowej rezerwacji przez `POST /bookings`.** Wszystkie dane testowe są wstawiane SQL-em. Jeden przypadek ścieżki produkcyjnej (POST → licznik +1; anulowanie → licznik −1) sprawdzi zgodność formatu `starts_at_utc` zapisanego przez `BookingService` z porównaniem tekstowym w zapytaniu. To ryzyko z punktu 4 planu.
5. **Kolejność seed → `DELETE` → insert → `AdjustTime`.** Plan ją opisuje, ale testy łatwo zepsuć. Warto mieć wspólną metodę pomocniczą w klasie testów, a nie kopiować kroki.
6. **Sala nieaktywna z rezerwacjami.** Seed ma rezerwacje w sali 6 (Bzura, nieaktywna) z poprzedniego miesiąca. Warto wstawić jedną w bieżącym tygodniu i sprawdzić, że sala 6 nie występuje w wyniku i nie psuje liczników.
7. **`HttpSmokeTests`** sprawdza tylko kod 200 dla `/rooms`. Nie wymaga zmian, ale też nie wykryje błędnych liczników.

### Poza `rezerwo-app`

8. **CI:** `rooms-ci.yml` nie uruchamia `dotnet test` ani projektu Playwright `api`. Testy REZ-101 i aktualizacja `api-rooms.spec.ts` będą sprawdzone tylko lokalnie (`./check.sh api` i `REZERWO_API_URL=... npm test -- --project api`). Trzeba to zapisać w PR. Zmiana workflow jest poza zakresem („zmieniaj wyłącznie kod aplikacji”).
9. **Brak testu zgodności API ↔ raport.** Żaden test nie porównuje wyniku `GET /rooms` z `raport_tygodniowy.rows_for_report` dla tych samych danych. Epik zapowiada to jako osobne zadanie. Warto to odnotować w PR jako znany dług.
10. **`web/packages/api-client/src/index.test.ts`** nie sprawdza, że `mapRoom` ignoruje dodatkowe pola. Dziś to działa, bo mapowanie wybiera pola jawnie. Test byłby tani, ale przed W5 nie zmieniamy frontendu.

## Decyzje do podjęcia przed implementacją

| # | Pytanie | Opcje | Rekomendacja |
|---|---|---|---|
| D1 | Który tydzień? | a) `finance-week` pn. 06:00 (plan, OpenWiki); b) pn. 00:00 (`definicje.md`, `OccupancyWindow`) | Potwierdzić w OpenWiki, czy `finance-week` dotyczy liczników sal, czy tylko finansów. Jeśli zostaje a), zapisać w clarifications, że API i raport różnią się w pn. 00:00–06:00, i założyć zadanie zgodności. |
| D2 | Nazwa pola | `weekly_booking_count` (plan) / `bookings_in_week` (`definicje.md`) | `bookings_in_week`. `definicje.md` wprost to wymaga, a późniejsza zmiana nazwy łamie kontrakt drugi raz. |
| D3 | Dostęp do licznika | a) wszyscy (plan); b) manager biura i admin (reguła 9 epiku) | b) albo świadome odstępstwo zapisane w `## Assumptions`. Uwaga: b) zmienia też oczekiwania w `api-rooms.spec.ts` i wymaga testów ról. |

## Lista kontrolna wpływu

- [ ] `rezerwo-app/api`: `RoomsController`, `RoomModels` (`Room`, `RoomRow`), opcjonalnie `FinanceWeekWindow`, nowe testy.
- [ ] `rezerwo-app/web`: bez zmian (pole ignorowane).
- [ ] `rezerwo-e2e/tests/api-rooms.spec.ts`: aktualizacja listy kluczy, zależna od D2 i D3.
- [ ] `rezerwo-reports`: bez zmian w kodzie. Rozbieżność definicji opisana w PR i clarifications (D1).
- [ ] PR: informacja, że Rooms CI nie obejmuje testów API ani kontraktu `api`, oraz wyniki lokalne `./check.sh api` i projektu Playwright `api`.
