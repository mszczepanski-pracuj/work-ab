# REZ-101: Mapa wpływu (analiza równoległa)

Podstawa analizy to `.plans/REZ-101-with-lsp.md`. Każdy projekt sprawdzał osobny podagent: `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports`. Podagenci tylko czytali kod: nie zmieniali plików, nie uruchamiali testów, LSP ani Dockera i nie czytali wcześniejszej analizy ani `backup/`. Główna sesja zebrała wyniki. Twierdzenia o CI i `check.sh` sprawdziła sama w `.github/workflows/rooms-ci.yml` i `check.sh`.

**Zmiana:** `GET /rooms` zwraca `weekly_booking_count`, czyli liczbę potwierdzonych rezerwacji w tygodniu finansowym biura. Tydzień trwa od poniedziałku 06:00 do następnego poniedziałku 06:00 czasu lokalnego i jest liczony osobno dla każdej strefy.

**U** oznacza ustalenie potwierdzone w kodzie. **P** oznacza przypuszczenie. Ścieżki są podane względem `repos/`.

---

## Najważniejsze wnioski

| # | Wniosek | Typ |
|---|---|---|
| 1 | Po zmianie przestanie przechodzić tylko jeden test: `rezerwo-e2e/tests/api-rooms.spec.ts`. Porównuje on dokładny zestaw kluczy. Uruchamia się jednak wyłącznie przy ustawionym `REZERWO_API_URL`. | U |
| 2 | **Rooms CI nie uruchamia testów .NET, `pytest` ani testu kontraktu API.** Uruchamia tylko `vitest` w `web` oraz Playwright na danych przykładowych (`rooms-ci.yml`, joby `unit` i `e2e`). Nowe `WeeklyRoomCountTests`, poprawka `api-rooms.spec.ts` i testy raportu nie zostaną więc sprawdzone w CI. Weryfikacja wymaga ręcznego `./check.sh api` i ręcznego testu e2e z `REZERWO_API_URL`. | U (sprawdzone w głównej sesji) |
| 3 | API i raport będą liczyć tydzień inaczej. `rezerwo-reports/definicje.md` definiuje go od poniedziałku 00:00, każe nazywać pole `bookings_in_week` i wymaga tych samych wyników w innych systemach. Plan przyjmuje 06:00 i nazwę `weekly_booking_count`. | U |
| 4 | Według złotej reguły 3 rezerwacje mogą zaczynać się tylko między 08:00 a 20:00. Dla danych z API liczby różnią się więc tylko w poniedziałek od 00:00 do 06:00 czasu biura. W tym oknie raport pokazuje już nowy tydzień, a API jeszcze poprzedni. | U |
| 5 | Plan jest w większości zgodny z kodem. Dane testowe i oczekiwane liczniki zostały przeliczone ręcznie i się zgadzają. Rozbieżności dotyczą szczegółów: listy kolumn `NOT NULL`, uzasadnienia prefiksów w SQL i zakresu `check.sh`. | U |

---

## 1. rezerwo-app

### Zależności

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs:10-44` | `RoomsController.List` | Główne miejsce zmiany. Kontroler nie ma `[Authorize]`, a konstruktor przyjmuje tylko `Db`. Filtr `equipment` działa w pamięci. | U |
| `RoomsController.cs:46-75` | `Availability` | Już używa `FinanceWeek.LocalDay` i `FollowingMidnightUtc`, ale dla jednego dnia. Plan go nie zmienia. `using Rezerwo.Finance.Weeks` już jest w pliku. | U |
| `RoomsController.cs:78-86` | `RoomRow` (`file sealed record`) | Rekord pozycyjny mapowany przez Dappera. Trzeba dodać `time_zone`. | U |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `Room` | Jedyne użycie to `RoomsController.cs:35`. Nie ma innych odwołań w kodzie C# ani w testach. | U |
| `rezerwo-app/api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.LocalDay`, `Bounds`, `FollowingMidnightUtc` | W pliku są tylko nazwy tych metod. Sygnatury i `Kind=Unspecified` znamy wyłącznie z LSP i uruchomienia opisanego w planie. Repo ich nie potwierdza, bo nie ma źródeł. | P |
| `rezerwo-app/api/src/Rezerwo.Api/Program.cs:10,29-35` | `TimeProvider`, `SeedAsync` | `TimeProvider` jest zarejestrowany jako singleton. Seed uruchamia się raz, przy budowie hosta. | U |
| `rezerwo-app/api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:8-149` | `SeedAsync` | Przy domyślnym zegarze (2026-12-01T09:00Z) seed tworzy: rezerwacje historyczne z 1–14.11 (sale 1–4), Bzurę z 17–20.11 oraz nadchodzące rezerwacje z 2–6.12 (sale 1–5, start o 09, 11, 13 i 15 UTC). | U |
| `rezerwo-app/api/src/Rezerwo.Api/Infrastructure/Db.cs:55-65` | `Db.Open()`, `MigrateAsync` | Metoda `public` przyda się do wstawiania danych w testach. `PRAGMA foreign_keys=ON` jest ustawiane tylko w `MigrateAsync`. | U |
| `rezerwo-app/api/tests/Rezerwo.Api.Tests/ApiFactory.cs:11-28` | `ApiFactory.Clock` | Każda instancja ma osobny plik bazy. `FakeTimeProvider` jest podmieniany w DI. | U |
| `rezerwo-app/api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `OccupancyWindow.ForOffice` | Liczy tydzień od poniedziałku 00:00. Używa go tylko `OccupancyWindowTests`. Bez zmian. | U |
| `.../Billing/BookingExportKey.cs`, `.../Maintenance/OccupancyCacheKey.cs`, `.../Bookings/RecurrenceSlot.cs`, `.../Maintenance/AuditRetention.cs` | inne definicje okresu (ISO, epoka od poniedziałku, +7 dni, 4×7 dni) | Nie mają wywołań, to martwy kod. Zmiana ich nie dotyczy, ale mogą wprowadzać w błąd. | U |
| `rezerwo-app/api/src/Rezerwo.Api/Bookings/BookingService.cs:31-37` | kontrola `minimum_notice` | Sztywno używa strefy `Europe/Warsaw`. To istniejąca usterka. Dla REZ-101 nie ma znaczenia, bo dane testowe idą bezpośrednio do bazy. | U |
| `rezerwo-app/web/packages/api-client/src/index.ts:48-53` | `mapRoom` | Ignoruje nieznane pola. Frontend i jego testy (`index.test.ts`, `admin.test.tsx`) się nie zmieniają. | U |
| `rezerwo-app/web/apps/admin/components/occupancy-caption.ts` | `occupancyCaption` | Własny tydzień od poniedziałku do niedzieli. Nikt go nie importuje. | U |

### Miejsca wymagające zmian

| Plik | Zmiana | Typ |
|---|---|---|
| `RoomsController.cs:11` | Dodać `TimeProvider time` do konstruktora. Rejestracja w DI już jest. | U |
| `RoomsController.cs:20-24` | `JOIN offices o` i prefiksy kolumn. SQL z planu jest poprawny, ale jego uzasadnienie nie. Niejednoznaczne są `id` i `name`, a `office_id` nie, bo tabela `offices` nie ma takiej kolumny (`001_init.up.sql:1`). | U |
| `RoomsController.cs:78-86` | Dodać `string time_zone` na końcu `RoomRow`, w kolejności z `SELECT`. | U |
| nowe zapytanie `COUNT(*)` | Nadać aliasy kolumnom i jawnie zmapować wynik. SQLite zwraca `long`, a w `Db.cs` jest tylko handler `int`. | P |
| porównanie `starts_at_utc` (TEXT) | Przekazywać parametry `DateTime` UTC, nie literały ISO. Wszystkie zapisy w kodzie idą przez parametry, więc takie porównanie jest spójne (U). Format zapisu `Microsoft.Data.Sqlite` to prawdopodobnie `yyyy-MM-dd HH:mm:ss…`, ze spacją (P). | U / P |
| `RoomModels.cs:3-11` | Dodać `int weekly_booking_count` na końcu `Room`. | U |
| `api/tests/.../WeeklyRoomCountTests.cs` (nowy) | Kolejność: `CreateClient` → `DELETE FROM bookings` → wstawienie danych → `AdjustTime`. Przy `AdjustTime` przed startem hosta seed doda 4, 3, 3, 3 i 3 rezerwacje w salach 1–5. | U |
| wstawianie rezerwacji w teście | Kolumny `NOT NULL`: `room_id`, `organizer_id`, `cost_center_id`, `title`, `attendees_count`, `starts_at_utc`, `ends_at_utc`, `status`, `cost_minor`, `created_at_utc`. Plan wymienia tylko dwie z nich. | U |

### Luki w testach

| Luka | Typ |
|---|---|
| `HttpSmokeTests` wykona nową ścieżkę kodu, ale sprawdza tylko status 200. Żaden istniejący test API nie sprawdza kształtu `Room`. | U |
| Zmiana czasu: plan przewiduje opcjonalnie tylko test jednostkowy dla marca w Warszawie. Brakuje tygodnia październikowego (169 h, 25.10.2026), Lizbony i testu HTTP. | U |
| Zegar dokładnie w poniedziałek o 06:00:00 (np. `2026-11-30T05:00:00Z` dla Warszawy). Warunek `< start` nie jest przetestowany na samej granicy. | U |
| Przejście przez lokalną północ (`2026-11-29T23:30Z`: w Warszawie już poniedziałek, ale nadal poprzedni tydzień). Przypadek jest w tabeli LSP, ale brakuje go w testach. | U |
| Biuro bez sal lub z samymi nieaktywnymi salami. Rezerwacje w nieaktywnej sali 6 w badanym tygodniu. | U |
| Autoryzacja: brak testu utrwalającego obecne zachowanie, czyli dostęp bez nagłówka i dla każdej roli. | U |
| Brak testu, który tworzy rezerwację przez `POST /bookings` i sprawdza licznik. Taki test potwierdziłby zgodność formatu zapisu z zapytaniem. | U (brak) / P (wartość) |
| Rezerwacja, która zaczyna się w tygodniu i kończy po nim, nie jest pokryta wprost. | U |
| Nieznana strefa w `offices.time_zone` daje 500, tak samo jak dziś w `Availability`. Wydajność nie jest mierzona. | P |

---

## 2. rezerwo-e2e

### Zależności

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts:13-23` | `Object.keys(room).sort()` + `toEqual` (7 kluczy) | Jedyny test zależny od kształtu `GET /rooms`. Po zmianie nie przejdzie dla żadnej sali. Sprawdza tylko nazwy kluczy. | U |
| `rezerwo-e2e/playwright.config.ts:23-25` | projekt `api` | Istnieje tylko przy ustawionym `REZERWO_API_URL`. Bez tej zmiennej jest pomijany bez komunikatu. | U |
| `.github/workflows/rooms-ci.yml` (job `e2e`) | `npm test` | CI nie uruchamia API ani nie ustawia `REZERWO_API_URL`. Test kontraktu nie biegnie w CI. | U |
| `playwright.config.ts:27-44` | `webServer` | Serwery Next.js startują także przy `--project api`, więc potrzebne są pakiety `web`. | U |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts` | projekty `booking`, `admin` | Działają na danych przykładowych (`apiMode` ma domyślnie wartość `mock`). Zmiana ich nie dotyczy. | U |
| `tests/fixtures/occupancy-response.ts` | `bookings_in_week`, granica pn. 00:00 | Nikt go nie importuje. Według reguły z planu wynik wynosiłby 2, a nie 1. | U |
| `tests/fixtures/admin-kpi.json`, `dashboard-calendar.ts`, `finance-csv.ts`, `recurring-booking.ts`, `tests/support/booking-summary.ts` (`ledgerBucket`) | tydzień ISO, pn. 00:00, `firstDayOfWeek: 1`, kubełki od poniedziałku | Nikt ich nie importuje. Nie wpływają na wyniki. | U |

### Miejsca wymagające zmian

| Plik | Zmiana | Typ |
|---|---|---|
| `rezerwo-e2e/tests/api-rooms.spec.ts:14-22` | Dopisać `"weekly_booking_count"` na końcu posortowanej listy. To świadoma zmiana kontraktu. Uzasadnienie trzeba opisać w PR. | U |
| ten sam spec | Musi trafić razem ze zmianą API. Przy niezgodnych wersjach API i testu przy ręcznym uruchomieniu test nie przejdzie. | U / P |
| fikstury | Nie zmieniać w REZ-101. Jeśli kiedyś posłużą do testu licznika, trzeba je przepisać na granicę 06:00. | U / P |

### Luki w testach

Test e2e po zmianie sprawdzi tylko obecność klucza. Nie sprawdzi:
- typu i wartości pola;
- zera dla pustej sali ani braku nieaktywnej sali;
- granicy 06:00 i poniedziałku przed 06:00;
- osobnych granic dla Warszawy i Lizbony ani zmiany czasu;
- pomijania anulowanych rezerwacji;
- działania filtrów;
- braku pola w innych trasach (**U**).

E2E nie steruje zegarem API, więc wartości są tam niedeterministyczne. Wartości i granice mogą sprawdzić tylko testy .NET z `ApiFactory.Clock` (**P**).

---

## 3. rezerwo-reports

### Zależności

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `rezerwo-reports/raport_tygodniowy.py:20-25` | `_week_bounds` | Tydzień od pn. 00:00 do pn. 00:00 czasu lokalnego. Każda granica jest osobno przeliczana na UTC, więc zmiana czasu jest obsłużona poprawnie. Definicja inna niż w API. | U |
| `raport_tygodniowy.py:59-64` | `rows_for_report` | Bieżący tydzień wynika z samej lokalnej daty, bez godziny. W poniedziałek od 00:00 do 06:00 raport pokazuje nowy tydzień, a API stary. | U |
| `raport_tygodniowy.py:52-57,65` | filtr `confirmed`, `starts_at_utc` | Raport liczy tak samo jak API. Tabele istnieją w `001_init.up.sql`. To jedyny plik w repo, który czyta prawdziwą bazę. | U |
| `raport_tygodniowy.py:12-17` | `_utc` | Akceptuje format z `T`/`Z` i ze spacją. Raport jest odporny na format zapisu, a API porównuje tekst. | U / P |
| `rezerwo-reports/definicje.md:3,7,11,23` | definicja metryki | Tydzień od pn. 00:00, pole `bookings_in_week`, wymóg tych samych wyników w innych systemach. Plan jest z tym sprzeczny. `rezerwo-app/tickets/REZ-100.md:34` odkłada zgodność z raportem na później. | U |
| `rezerwo-reports/exports/finance_partition.py:4-9` | `partition_key`, epoka 2025-01-06 | Partycje 7-dniowe liczone z daty, więc granicy 06:00 nie da się w tym wyrazić. Używa go tylko test. Nazwa „finance” może mylić z tygodniem finansowym. | U / P |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | okna kroczące 7 dni | To nie tydzień kalendarzowy. Pliki nieużywane. Zmiana ich nie dotyczy. | U |
| `sql/manager_digest.sql`, `sql/room_history.sql`, `sql/office_utilization.sql` | `%w`, `%W`, `date_trunc('week')` | Wszystkie liczą od pn. 00:00. Odpytują tabele, których nie ma w schemacie aplikacji (`room_occupancy_day`, `booking_fact`). `office_utilization` ma składnię PostgreSQL. Pliki nieużywane. | U |

### Gdzie wyniki raportu i API się rozjadą

| Okno | Skutek | Typ |
|---|---|---|
| Pn. 00:00–06:00 czasu biura. Zimą: Warszawa 29.11 23:00Z – 30.11 05:00Z, Lizbona 30.11 00:00Z – 06:00Z. Latem o godzinę wcześniej. | Raport bez `--tydzien` i API liczą zupełnie różne tygodnie. Przy jednym zegarze rozjazd może dotyczyć tylko jednego z biur. | U |
| Ten sam tydzień (raport z `--tydzien` porównany z API) | Dla danych zgodnych z regułą 3 (`BookingService.cs:41-42,119-120`) liczby są równe. | U |
| Dane wstawione z pominięciem API albo biuro z `opens_at` przed 06:00 | Liczby mogą się różnić. | P |
| Tydzień zmiany czasu | Zmiana czasu następuje około 02:00–03:00, z dala od granic tygodnia, więc zbiór zliczanych rezerwacji się nie zmienia. | U (bez uruchomienia) |

### Miejsca wymagające zmian (gdyby raport miał być zgodny z API; REZ-101 prawdopodobnie tego nie obejmuje)

| Plik | Zmiana | Typ |
|---|---|---|
| `raport_tygodniowy.py:22,24` | `time.min` zamienić na `time(6)`. | U |
| `raport_tygodniowy.py:63` | Wybierać tydzień według chwili, nie daty: cofnąć o 7 dni, gdy jest poniedziałek przed 06:00. | U |
| `raport_tygodniowy.py:88-92`, `README.md` | Ustalić, co oznacza data podana w `--tydzien`. | P |
| `raport_tygodniowy.py:72`, `README.md:14`, `definicje.md:23` albo plan | Ujednolicić nazwę pola. | U |
| `definicje.md:7,11` | Zmienić definicję tygodnia albo zapisać, że API świadomie używa innej. | U |
| `sql/*.sql`, `exports/*.py` | Martwe definicje: usunąć, oznaczyć jako nieaktualne albo przepisać. | U |

### Luki w testach

| Test / luka | Skutek | Typ |
|---|---|---|
| `tests/test_raport.py:43-54` (`..._0030_on_monday_...`) | Utrwala nowy tydzień o 00:30 w poniedziałek. | U |
| `tests/test_raport.py:65-75` (`..._boundary_and_dst_...`) | Utrwala granicę o północy. Dane łamią regułę 3. | U |
| `tests/test_raport.py:91-98` | Utrwala nazwę `bookings_in_week`. | U |
| `tests/test_export_contract.py:6-8` | Utrwala okres zmieniający się w poniedziałek według daty. | U |
| Testowa baza ma tylko Warszawę | Brak Lizbony i brak scenariusza dwóch biur. | U |
| Brak jesiennej zmiany czasu, okna pn. 00:00–06:00 i granicy o 06:00 | — | U |
| Brak testu porównującego raport z API | CI nie uruchamia `pytest`. | U |
| Brak danych testowych ze znacznikiem czasu ze spacją | — | U / P |
| Brak testów `rolling_activity.py`, plików SQL i CLI (`main`, `--json`, `--tydzien`) | — | U |

---

## Rozbieżności między planem a kodem

1. **Prefiksy w SQL** (poprawka 3 planu): `office_id` nie byłoby niejednoznaczne, bo niejednoznaczne są `id` i `name`. SQL w planie jest mimo to poprawny.
2. **Kolumny `NOT NULL`** (poprawka 5): oprócz `organizer_id` i `cost_center_id` wymagane są `title`, `attendees_count`, `ends_at_utc`, `status`, `cost_minor` i `created_at_utc`.
3. **Godziny seedu:** plan podaje „09:00–15:00 UTC”. To godziny startu, a rezerwacje kończą się do 16:00. Bez wpływu na wnioski.
4. **Weryfikacja:** `./check.sh api` uruchamia tylko `dotnet build` i `dotnet test`, bez e2e. Rooms CI nie uruchamia nawet testów .NET. Kryterium „Test E2E uwzględnia nowe pole” trzeba potwierdzić ręcznie, uruchamiając e2e z `REZERWO_API_URL`.
5. **Kontrakt z `rezerwo-reports`:** plan nie wspomina o sprzeczności z `definicje.md` ani o fiksturze e2e z polem `bookings_in_week`. Dotyczy to nazwy pola, granicy tygodnia i wymogu tych samych wyników.
6. **`FinanceWeek`:** sygnatury i zachowanie znamy wyłącznie z LSP i uruchomienia poza repo. W repo są tylko nazwy metod.
7. Plan nie wymienia nieużywanych definicji tygodnia, które mogą wprowadzać w błąd: `OccupancyCacheKey`, `RecurrenceSlot`, `occupancy-caption.ts` i fikstur e2e.

## Decyzje do podjęcia

1. Jak nazwać pole: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, eksport raportu, fikstura e2e)? Decyzja jest potrzebna przed scaleniem, bo późniejsza zmiana złamie kontrakt.
2. Czy `definicje.md` i raport przechodzą na tydzień finansowy w REZ-101, czy w osobnym zadaniu (REZ-100:34)? Jeśli w osobnym, rozbieżność trzeba zapisać w `## Assumptions` pliku clarifications i w PR.
3. Czy rozjazd raportu i API w poniedziałek od 00:00 do 06:00 jest akceptowalny jako przejściowy?
4. Jak potwierdzić testy, których CI nie uruchamia (`dotnet test`, e2e z API, `pytest`): ręcznie w PR czy przez osobne zadanie rozszerzające CI?
5. Czy utrwalić obecny brak autoryzacji na `GET /rooms` testem?
6. Co zrobić z martwymi definicjami okresów w `rezerwo-app` (`OccupancyCacheKey`, `BookingExportKey`, `RecurrenceSlot`), w `rezerwo-reports` (`sql/*.sql`, `exports/*`) i w fiksturach e2e?
