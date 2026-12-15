# REZ-101: Mapa wpływu zmiany początku tygodnia

Analiza objęła wyłącznie kod i nie zmieniała go. Źródła to `.plans/REZ-101.md`, `.plans/REZ-101-changes.md` oraz pliki w `rezerwo-app`, `rezerwo-e2e` i `rezerwo-reports` (stan z gałęzi `rez-101-plan`). Nie uruchamiałem testów ani LSP.

**Zmiana według planu:** `GET /rooms` zwraca nowe pole `weekly_booking_count`. Tydzień to **tydzień finansowy**: od poniedziałku 06:00 do następnego poniedziałku 06:00 czasu lokalnego biura (OpenWiki, `openwiki/week-policy.md#finance-week`). Pozostałe definicje tygodnia w systemie zaczynają się w **poniedziałek o 00:00** albo stosują **tydzień ISO**.

Legenda:
- **U** oznacza ustalenie. Wynika wprost z kodu i można je sprawdzić we wskazanym wierszu.
- **P** oznacza przypuszczenie. Wymaga potwierdzenia przez uruchomienie, LSP lub decyzję właściciela.

---

## Podsumowanie: co się zepsuje lub zmieni

| # | Repo | Miejsce | Skutek | Typ |
|---|---|---|---|---|
| 1 | rezerwo-e2e | `tests/api-rooms.spec.ts` | Test kontraktu `GET /rooms` nie przejdzie, bo pojawi się dodatkowy klucz. | U |
| 2 | rezerwo-reports | `definicje.md`, `raport_tygodniowy.py` | API i raport będą podawać różne liczby w poniedziałki od 00:00 do 05:59 czasu lokalnego. Do tego pole ma inną nazwę niż w definicji. | U |
| 3 | rezerwo-app | `ApiFactory` + `SqliteExtensions.SeedAsync` | Liczniki w nowych testach zależą od danych startowych wygenerowanych względem zegara. | U |
| 4 | rezerwo-app | `FinanceWeek.Bounds` (DLL) | Nie wiadomo, czy metoda zwraca czas lokalny, czy UTC. Od tego zależy poprawność kroku 4 planu. | P |
| 5 | rezerwo-app | `OccupancyWindow` + `OccupancyWindowTests` | Plan ich nie zmienia, więc nic się nie dzieje. Ujednolicenie definicji tygodnia zepsułoby jednak ten test. | U / P |

---

## 1. rezerwo-app

### Bezpośrednio zmieniane (według planu)

| Plik | Symbol | Skutek zmiany | Typ |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11` | `RoomsController` (konstruktor) | Konstruktor dostanie `TimeProvider`. DI już go rejestruje (`Program.cs:10`), a testy go podmieniają (`ApiFactory.cs:26-27`). | U |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:14-44` | `List` | Dziś zapytanie czyta tylko `rooms` i nie zna strefy biura. Potrzebne jest złączenie z `offices.time_zone` oraz zliczenie `bookings` (`status='confirmed'`, `starts_at_utc`). Indeks `ix_bookings_room_time (room_id, starts_at_utc, ends_at_utc)` z `001_init.up.sql` pasuje do takiego zapytania. | U |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:78` | `RoomRow` (`file sealed record`) | Rekord trzeba rozszerzyć o strefę biura. Jest widoczny tylko w tym pliku, więc zmiana nie wychodzi poza kontroler. | U |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3` | `Room` | Rekord dostanie nowe pole. W kodzie C# używa go tylko `RoomsController.List`. `AdminRoomsController` i `Availability` z niego nie korzystają (wyszukiwanie `Room(`). | U |
| `api/lib/Rezerwo.Finance.Weeks.dll` | `FinanceWeek.LocalDay`, `FinanceWeek.Bounds` | Biblioteka zawiera symbole `Bounds`, `LocalDay`, `FollowingMidnightUtc`, `start` i `endExclusive`, co pokazują ciągi w pliku DLL. Plik się nie zmienia. `List` będzie drugim jego użytkownikiem, obok `Availability`. | U |

### Zależne, bez zmian w kodzie

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:46-75` | `Availability` | Korzysta już z `FinanceWeek.LocalDay` i `FinanceWeek.FollowingMidnightUtc`. Plan nie zmienia tej trasy ani biblioteki, więc zachowanie zostaje takie samo. | U |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-13` | `OccupancyWindow.ForOffice` | Tydzień zaczyna się tu w poniedziałek o 00:00 czasu lokalnego. Plan wprost zabrania jego używania i zmieniania. Jeśli zostanie nietknięty, nic się nie zmieni. | U |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10-16` | `Office_local_midnight_rotates_the_bucket` | Test sprawdza granicę `2026-12-13T23:00:00Z` (poniedziałek 00:00 w Warszawie). Gdyby ktoś podpiął `OccupancyWindow` pod regułę finansową, test przestałby przechodzić. | U (warunkowo) |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `BookingExportKey.Build` | Używa tygodnia ISO. Poza definicją nie ma w kodzie żadnych odwołań, więc REZ-101 go nie dotyczy. Klucze eksportu i licznik w API mogą przypisać ten sam poniedziałek przed 06:00 do różnych tygodni. | U (brak użyć) / P (niespójność) |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-12` | `OccupancyCacheKey.ForOffice` | Kubełek tygodniowy liczy od epoki `2025-01-06` (poniedziałek) i operuje na `DateOnly`, bez godziny. Poza definicją nie ma odwołań. Gdyby kiedyś buforował licznik z REZ-101, jego granice rozminęłyby się z regułą 06:00. | U (brak użyć) / P |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `NextWeeklyOccurrence` | Dodaje 7 dni i nie zależy od początku tygodnia. Nic się nie zmienia. | U |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:12-23, 27-43` | `Seeded_http_endpoints_do_not_return_server_errors`, `Lisbon_room_availability_...` | Oba testy wywołują `GET /rooms` i sprawdzają tylko status 200. Nowe pole ich nie zepsuje. Wykryją natomiast błąd 500 z nowej logiki, np. nieznaną strefę albo błąd SQL. | U |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:16-18` | `ApiFactory.Clock` | Domyślny zegar to `2026-12-01T09:00:00Z` (wtorek). Dane startowe tworzą się przy budowie hosta (`Program.cs:30-35`), czyli przy pierwszym `CreateClient`, z bieżącym czasem zegara. | U |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:122-148` | `SeedAsync` (nadchodzące rezerwacje) | Tworzy 20 potwierdzonych rezerwacji w salach 1–5 (Warszawa) na dni od `now+1` do `now+5`, o 09, 11, 13 i 15 UTC. Przy zegarze domyślnym wszystkie trafiają w bieżący tydzień finansowy Warszawy, więc sale 1–5 mają niezerowe liczniki, a sale lizbońskie 0. Jeśli test przestawi zegar (`AdjustTime` na `2026-11-25T12:00Z`) przed pierwszym `CreateClient`, rezerwacje startowe wypadną na 26–30 listopada. Te z 30 listopada (poniedziałek, 09:00Z) są już po granicy `2026-11-30T05:00Z`. Oczekiwane liczniki w nowych testach muszą to uwzględniać albo test musi izolować dane. | U |
| `api/src/Rezerwo.Api/Infrastructure/SqliteExtensions.cs:68-121` | `SeedAsync` (historia) | Rezerwacje historyczne przypadają na poprzedni miesiąc, od 1. do 14. dnia. Rezerwacje Bzury (sala nieaktywna) są w dniach 17–20 poprzedniego miesiąca. Przy zegarze domyślnym i przy `2026-11-25` nie trafiają w bieżący tydzień. | U |
| `context/foundation/zlote-reguly.md` (reguła 3) | godziny pracy 08:00–20:00 | Rezerwacja utworzona przez API nie może zacząć się w poniedziałek między 00:00 a 06:00. Dla poprawnych danych granica 06:00 nie zmienia więc samej przynależności rezerwacji do tygodnia. Zmienia za to wybór tygodnia bieżącego, gdy `now` przypada w poniedziałek przed 06:00. | U |
| `web/packages/api-client/src/index.ts:48-53` | `ApiRoom`, `mapRoom` | Mapowanie bierze tylko wybrane pola, więc nowe pole jest pomijane. Frontend działa bez zmian, a pokazywanie licznika jest poza zakresem. | U |
| `web/apps/admin/components/occupancy-caption.ts:7-13` | `occupancyCaption` | Podpis zakresu tygodnia od poniedziałku do niedzieli. W `web/` nie ma jego wywołań. REZ-101 go nie dotyczy (nie diagnozuję frontendu przed W5). | U |

### Przypuszczenia (rezerwo-app)

- **P1. Wynik `FinanceWeek.Bounds`.** Plan twierdzi, że metoda zwraca lokalny czas zegarowy bez przeliczenia na UTC. DLL odwołuje się jednak do `ConvertTimeToUtc`, a nie wiadomo, czy w `Bounds` czy w `FollowingMidnightUtc`. Jeśli `Bounds` już zwraca UTC, krok 4 planu przeliczy granice dwukrotnie: o 1–2 h w Warszawie i o 0–1 h w Lizbonie. Trzeba to potwierdzić przez LSP (`csharp-definition`) albo testem granicznym z planu.
- **P2. Godzina 06:00 w `Bounds`.** Z ciągów w DLL nie da się odczytać, czy `Bounds` sama ustawia 06:00, czy zwraca północ. Plan zakłada 06:00. Test granic `05:00Z` i `05:30Z` w Warszawie to rozstrzygnie.
- **P3. Strefy IANA na Windows.** `TimeZoneInfo.FindSystemTimeZoneById("Europe/Warsaw")` działa dziś w `Availability` i w `OccupancyWindowTests`. Zakładam, że w `List` będzie działać tak samo, także w CI.

---

## 2. rezerwo-e2e

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `tests/api-rooms.spec.ts:13-23` | test „GET /rooms zwraca uzgodniony zestaw pól sali” | Test porównuje `Object.keys(room).sort()` z dokładną listą siedmiu pól. Po dodaniu `weekly_booking_count` **nie przejdzie**. Uruchamia się tylko przy ustawionym `REZERWO_API_URL` (`playwright.config.ts:23-25`). Bez tej zmiennej projekt `api` jest pomijany, więc domyślne `npm test` nie pokaże błędu. | U |
| `tests/admin-rooms.spec.ts`, `tests/booking.spec.ts` | testy UI | Działają na danych przykładowych z `api-client` (`sampleRooms`), bez API (README). Zmiana ich nie dotyczy. | U |
| `tests/fixtures/occupancy-response.ts:1-10` | `occupancyAt`, `occupancyResponse` | Fikstura z nazwą pola `bookings_in_week` i granicą o północy (`2026-12-13T23:00:00Z` = poniedziałek 00:00 w Warszawie). Żaden spec jej nie importuje. Nie wpływa na wyniki, ale dokumentuje inną nazwę pola i inny początek tygodnia niż plan. | U |
| `tests/fixtures/admin-kpi.json` | `summaryGroups`, `nextGroupAt` | Grupy `2026-P53` i `2027-P01` od `2027-01-04T00:00+01:00` odpowiadają tygodniom ISO od północy. Fikstura nie jest używana. | U |
| `tests/fixtures/dashboard-calendar.ts` | `firstDayOfWeek: 1` | Kalendarz zaczyna tydzień w poniedziałek, bez godziny. Fikstura nie jest używana. | U |
| `tests/fixtures/finance-csv.ts` | `financeCsv` | Wiersze z poniedziałkowymi datami (`2026-12-07`, `2026-12-14`) jako kluczami tygodnia. Fikstura nie jest używana. | U |
| `tests/fixtures/recurring-booking.ts` | `weeklySeries` | Wystąpienia co 7 dni, niezależne od początku tygodnia. Fikstura nie jest używana. | U |
| `tests/support/booking-summary.ts:1-6` | `ledgerBucket` | Wylicza poniedziałek tygodnia według daty, bez godziny. Nie jest importowana. | U |

### Przypuszczenia (rezerwo-e2e)

- **P4.** Nieużywane fikstury mogą posłużyć za wzorzec przyszłego testu e2e licznika (np. panelu office managera z REZ-100). Wtedy przyniosą definicję od północy i nazwę `bookings_in_week` niezgodne z REZ-101.
- **P5.** Aktualizacja listy pól w `api-rooms.spec.ts` to decyzja o kontrakcie. Według `AGENTS.md` repo e2e nie wprowadza zmian domenowych, a według `rezerwo-app/AGENTS.md` nie wolno zmieniać testów tylko po to, żeby ukryć regresję. Trzeba ją świadomie uzgodnić.

---

## 3. rezerwo-reports

| Plik | Symbol | Skutek | Typ |
|---|---|---|---|
| `definicje.md` („Week”, „Bookings in a week”, „Field name in other systems”) | definicja metryki | Według definicji tydzień zaczyna się w poniedziałek o 00:00, a „inne systemy, które pokazują te same liczby, powinny dawać te same wyniki” i nazywać pole `bookings_in_week`. Plan REZ-101 przyjmuje start o 06:00 i pole `weekly_booking_count`. Definicja i plan są sprzeczne co do granicy i co do nazwy. | U |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | Granice tygodnia ustawia na poniedziałek 00:00 czasu lokalnego, z poprawnym przeliczeniem DST. Kodu nikt nie zmienia, więc raport liczy dalej po staremu. | U |
| `raport_tygodniowy.py:59-64` | `rows_for_report` (domyślne `now`) | W poniedziałek od 00:00 do 05:59 czasu lokalnego raport pokazuje już nowy tydzień, a API jeszcze poprzedni. W tym oknie liczby się rozjadą. Poza nim, przy rezerwacjach w godzinach 08:00–20:00, wyniki będą takie same. | U |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | Test potwierdza, że w poniedziałek o 00:30 raport pokazuje nowy tydzień, czyli zachowanie przeciwne do reguły finansowej. Dziś przechodzi i dalej będzie przechodzić. Gdyby raport dostosować do REZ-101, test trzeba będzie zmienić. | U |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | Granica tygodnia o północy (`22:59:59Z` / `23:00:00Z`) i tydzień ze zmianą czasu w marcu. Bez zmian dziś. Przy dostosowaniu do 06:00 test straci ważność. | U |
| `tests/test_raport.py:91-98` | `test_json_export_uses_bookings_in_week` | Utrwala nazwę `bookings_in_week`. To inna nazwa niż w API. | U |
| `exports/finance_partition.py:4-9` | `partition_key`, `_EPOCH = 2025-01-06` | Partycja „finansowa” co 7 dni od poniedziałku. Przyjmuje datę (`date`) bez godziny, więc nie odróżni poniedziałku przed 06:00 od późniejszych godzin. Test `test_export_contract.py:6-8` utrwala zmianę partycji o północy z niedzieli na poniedziałek. REZ-101 tego kodu nie zmienia. | U |
| `sql/manager_digest.sql:1-8` | CTE `cutoff` | Tydzień od poniedziałku według `booking_day_local` (dzień, bez godziny). Odpytuje tabelę `room_occupancy_day`, której nie ma w schemacie aplikacji (`001_init.up.sql`). Plik nie jest nigdzie wywoływany. | U |
| `sql/room_history.sql:3` | `strftime('%Y-P%W', ...)` | Numer tygodnia SQLite `%W` (poniedziałek od północy, inny niż ISO). Tabela `room_occupancy_day` też nie istnieje w schemacie aplikacji. Plik nie jest wywoływany. | U |
| `sql/office_utilization.sql:3` | `date_trunc('week', ...)` | Składnia PostgreSQL, tydzień od poniedziałku 00:00. Tabeli `booking_fact` nie ma w schemacie aplikacji. Plik nie jest wywoływany. | U |
| `exports/rolling_activity.py`, `sql/data_freshness.sql` | `last_week_activity`, `seen_last_week` | Ostatnie 7 dni liczone wstecz od chwili, nie tydzień kalendarzowy. Zmiana ich nie dotyczy. | U |

### Przypuszczenia (rezerwo-reports)

- **P6.** Office manager porówna liczbę z API (później z panelu, REZ-100) z raportem tygodniowym. Różnica w poniedziałek rano będzie wyglądać na błąd. Potrzebna jest decyzja: albo `definicje.md` i raport przejdą na tydzień finansowy, albo API dostanie inną nazwę lub opis metryki. Nie rozstrzygam tego tutaj. Źródłem reguły jest OpenWiki.
- **P7.** Pliki SQL z nieistniejącymi tabelami (`room_occupancy_day`, `booking_fact`) wyglądają na definicje dla zewnętrznej hurtowni. Jeśli są gdzieś uruchamiane poza tym repo, wszystkie liczą tydzień od północy i będą niespójne z API.

---

## Otwarte decyzje

1. Jak nazwać pole: `weekly_booking_count` (plan) czy `bookings_in_week` (`definicje.md`, fikstura e2e, eksport JSON raportu)?
2. Czy `definicje.md` i `raport_tygodniowy.py` mają przejść na tydzień finansowy (poniedziałek 06:00)? Ticket REZ-101 tego nie obejmuje.
3. Kto i w jakim PR-ze aktualizuje kontrakt w `rezerwo-e2e/tests/api-rooms.spec.ts`?
4. Czy `FinanceWeek.Bounds` zwraca czas lokalny bez 06:00, czas lokalny z 06:00, czy UTC? (P1, P2)
