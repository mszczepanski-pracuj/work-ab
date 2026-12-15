# REZ-101: Tygodniowa liczba rezerwacji sal (plan zweryfikowany z kodem i LSP)

Status: szkic po weryfikacji. Źródło: `.plans/REZ-101.md` i `.plans/REZ-101-changes.md`, sprawdzone z kodem w `api/`, z serwerem C# (`csharp-definition` w kontenerze `dotnet`) i z krótkim programem testującym zachowanie `Rezerwo.Finance.Weeks.dll`.

Reguła tygodnia pochodzi z oryginalnego planu (OpenWiki, wiki `workshop`, `openwiki/week-policy.md`, sekcja `finance-week`). Nie weryfikowałem jej ponownie w OpenWiki.

## Weryfikacja symboli (LSP)

`FinanceWeek` nie ma źródeł w repozytorium. To typ z biblioteki binarnej `api/lib/Rezerwo.Finance.Weeks.dll`, do której odwołuje się `Rezerwo.Api.csproj` (`HintPath`). Sygnatury pochodzą ze zdekompilowanego dokumentu, który zwrócił serwer C#.

| Symbol | Wynik LSP | Zgodność z planem |
|---|---|---|
| `FinanceWeek.LocalDay` | `public static DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)` | Tak |
| `FinanceWeek.Bounds` | `public static (DateTime start, DateTime endExclusive) Bounds(DateOnly date, TimeZoneInfo zone)` | Tak |
| `FinanceWeek.FollowingMidnightUtc` | `public static DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)` | Nieużywana w REZ-101 (używa jej `Availability`) |
| `ApiFactory.Clock` | `public FakeTimeProvider Clock { get; }`, domyślnie `2026-12-01T09:00:00Z` | Tak |
| `FakeTimeProvider.AdjustTime` | `public void AdjustTime(DateTimeOffset value)` (pakiet `Microsoft.Extensions.TimeProvider.Testing` 9.10.0) | Tak. Przesunięcie wstecz wymaga `AdjustTime`, nie `SetUtcNow`. |

`FinanceWeek` ma tylko te trzy metody.

### Zachowanie sprawdzone uruchomieniem (poza repozytorium, w `/tmp` kontenera)

| `now` (UTC) | Strefa | `LocalDay` | `Bounds(LocalDay)` |
|---|---|---|---|
| 2026-11-25 12:00 | Warszawa / Lizbona | 2026-11-25 (śr.) | 2026-11-23 06:00 → 2026-11-30 06:00, `Kind=Unspecified` |
| 2026-11-30 04:00 | Warszawa / Lizbona | 2026-11-30 (pn.) | **2026-11-30 06:00 → 2026-12-07 06:00** |
| 2026-11-29 23:30 | Warszawa | 2026-11-30 (pn., już po północy lokalnie) | 2026-11-30 06:00 → … |
| 2026-11-29 23:30 | Lizbona | 2026-11-29 (nd.) | 2026-11-23 06:00 → 2026-11-30 06:00 |

Wnioski:

- `LocalDay` zwraca lokalną datę kalendarzową. Nie uwzględnia granicy 06:00.
- `Bounds(date)` zwraca poniedziałek 06:00 tygodnia kalendarzowego (pn.–nd.), do którego należy `date`. Granice są w lokalnym czasie zegarowym, z `DateTimeKind.Unspecified`. Nie są przeliczone na UTC.
- `Bounds` nie obsługuje poniedziałku przed 06:00. Krok „cofnij o 7 dni” z oryginalnego planu jest więc **konieczny**. Bez niego zegar `2026-11-30T04:00Z` wskazałby tydzień od 30.11.
- `Kind=Unspecified` pozwala bezpiecznie wywołać `TimeZoneInfo.ConvertTimeToUtc(value, zone)`. Dla `Kind=Utc` ta metoda rzuciłaby wyjątek.

## Poprawki względem oryginalnego planu

1. **Brak w planie: test E2E zablokuje zmianę.** `../rezerwo-e2e/tests/api-rooms.spec.ts` porównuje dokładny zestaw kluczy sali z `GET /rooms` (`toEqual([...])`). Nowe pole spowoduje błąd tego testu. Trzeba dopisać `"weekly_booking_count"` do listy oczekiwanych kluczy, w kolejności alfabetycznej, po `"name"` i `"office_id"`. To świadoma zmiana kontraktu, a nie ukrywanie regresji. Uzasadnienie trzeba zapisać w PR.
2. **Brak w planie: seed zależy od zegara z chwili startu hosta.** `SqliteExtensions.SeedAsync` jest wywoływane przy budowie aplikacji, czyli przy pierwszym `CreateClient()` lub `Services`. Używa wtedy `TimeProvider`. Generuje 20 nadchodzących potwierdzonych rezerwacji w salach 1–5 (`now.Date + 1..5 dni`, 09:00–15:00 UTC) oraz rezerwacje historyczne z poprzedniego miesiąca.
   - Jeśli `AdjustTime(2026-11-25T12:00Z)` zostanie wywołane **przed** startem hosta, seed doda w tygodniu 23–30.11 kolejno 4, 3, 3, 3 i 3 rezerwacje w salach 1–5. Liczniki w teście będą wtedy błędne.
   - Wymaganie: najpierw `CreateClient()` (seed z domyślnym `2026-12-01T09:00Z`), potem `Clock.AdjustTime(...)`. Dodatkowo przed wstawieniem danych testu wykonaj `DELETE FROM bookings`. Seed z 1.12 trafia w tydzień 30.11–07.12 Warszawy, więc bez czyszczenia zepsułby scenariusz z poniedziałkiem po 06:00.
3. **Doprecyzowanie: projekcja `RoomRow` wymaga JOIN.** `RoomRow` to `file sealed record` z konstruktorem pozycyjnym, mapowany przez Dapper. Dodanie `time_zone` wymaga `JOIN offices o ON o.id=r.office_id`, nowego parametru w rekordzie w kolejności kolumn i prefiksów `r.` w `WHERE`. Bez prefiksu `office_id` i `id` będą niejednoznaczne.
4. **Doprecyzowanie: wstawianie rezerwacji w teście.** Użyj `app.Services.GetRequiredService<Db>().Open()` (`Db` jest `public`) i parametrów Dappera typu `DateTime` z `DateTimeKind.Utc`, tak jak `SqliteExtensions.InsertBooking`. Nie wpisuj literałów ISO w SQL. `starts_at_utc` jest kolumną `TEXT` porównywaną jako tekst, a `T`/`Z` w literale i format zapisu parametru mogą się różnić. *Do sprawdzenia podczas implementacji:* dokładny format, w jakim `Microsoft.Data.Sqlite` zapisuje `DateTime`. Najbezpieczniej zapisywać i porównywać wartości tym samym mechanizmem.
5. **Doprecyzowanie: wyjątek ze złotej reguły 3.** Rezerwacje o 06:00 czasu lokalnego wstawia się bezpośrednio do bazy, bo `POST` je odrzuci. Kolumny `organizer_id` i `cost_center_id` są `NOT NULL` z kluczami obcymi. Użyj seedowanych `users.id=1` i `cost_centers.id=1`.
6. **Do decyzji (poza planem): autoryzacja.** `RoomsController` nie ma `[Authorize]`, więc licznik zobaczy każdy wywołujący `GET /rooms`, nie tylko office manager. Ticket tego nie zmienia, a plan zakazuje zmian innych tras. Proponuję zostawić obecne zachowanie i zapisać to w `## Assumptions` pliku clarifications. Liczba rezerwacji nie zawiera danych osobowych.
7. **Bez zmian:** frontend (`web/packages/api-client/src/index.ts`, `mapRoom`) ignoruje nieznane pola. Nowe pole go nie zepsuje, a wyświetlanie jest poza zakresem.

## Zakres

- `GET /rooms` zwraca dla każdej aktywnej sali `weekly_booking_count` (liczba całkowita).
- Pole trafia do istniejącego rekordu `Room`, używanego wyłącznie przez `RoomsController.List`. LSP i wyszukiwanie nie wykazały innych użyć.
- Bez zmian: `Availability`, `AdminRoomsController` (zwraca `{ id }`), `OccupancyWindow` (pn. 00:00), `BookingExportKey` (tydzień ISO).
- Filtry `officeId` i `equipment` (`StringComparer.OrdinalIgnoreCase`) działają jak dotychczas.
- Poza zakresem: UI, wykresy, eksport, inne tygodnie.

## Reguła tygodnia

Tydzień finansowy biura trwa od poniedziałku 06:00 czasu lokalnego włącznie do następnego poniedziałku 06:00 wyłącznie. Strefa czasowa pochodzi z `offices.time_zone` (seed: `Europe/Warsaw`, `Europe/Lisbon`). Liczą się rezerwacje `status='confirmed'` z `start <= starts_at_utc < endExclusive`. Rezerwacje `cancelled` i te, które zaczęły się przed tygodniem, nie są liczone. Granice oblicza się w czasie lokalnym i każdą przelicza osobno na UTC. W tygodniu zmiany czasu trwa on w UTC 167 lub 169 godzin.

## Kroki implementacji

1. `RoomsController`: dodaj `TimeProvider` do konstruktora podstawowego (`RoomsController(Db db, TimeProvider time)`). Usługa jest zarejestrowana w `Program.cs` jako singleton, a w testach podmieniana przez `ApiFactory`.
2. W `List` rozszerz zapytanie: `SELECT r.id, r.office_id, r.name, r.capacity, r.hourly_rate_minor, r.equipment, r.is_active, o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1`. Dodaj `string time_zone` do `RoomRow`.
3. Dla każdej unikalnej strefy (lub biura):
   ```csharp
   var now = time.GetUtcNow();
   var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
   var day = FinanceWeek.LocalDay(now, zone);
   var (start, end) = FinanceWeek.Bounds(day, zone);
   if (TimeZoneInfo.ConvertTime(now, zone).DateTime < start)
       (start, end) = FinanceWeek.Bounds(day.AddDays(-7), zone);
   var startUtc = TimeZoneInfo.ConvertTimeToUtc(start, zone);
   var endUtc = TimeZoneInfo.ConvertTimeToUtc(end, zone);
   ```
   Warto wydzielić to do małej metody statycznej, np. `Rooms/FinanceWeekWindow.cs`, którą można przetestować jednostkowo. W REZ-101 nie zmieniaj `OccupancyWindow`.
4. Policz rezerwacje jednym zapytaniem na biuro albo jednym zapytaniem z parametrami dla każdego biura: `SELECT b.room_id, COUNT(*) FROM bookings b JOIN rooms r ON r.id=b.room_id WHERE r.office_id=@office AND b.status='confirmed' AND b.starts_at_utc >= @start AND b.starts_at_utc < @end GROUP BY b.room_id`. Parametry `start` i `end` przekaż jako `DateTime` UTC, tak jak w `Availability` (`localStart.UtcDateTime`).
5. Zmapuj wynik na `Room(..., weekly_booking_count: counts.GetValueOrDefault(id))`. Sala bez rezerwacji dostaje 0.
6. `RoomModels.cs`: dodaj `int weekly_booking_count` na końcu rekordu `Room`.
7. `../rezerwo-e2e/tests/api-rooms.spec.ts`: dopisz `"weekly_booking_count"` do oczekiwanej listy kluczy.

## Testy: `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`

Przygotowanie każdego testu:

1. `using var app = new ApiFactory(); using var client = app.CreateClient();` ustawia nagłówek `X-User-Id: 1`, tak jak w `HttpSmokeTests`. Seed działa z zegarem 2026-12-01T09:00Z.
2. `DELETE FROM bookings` i wstawienie danych przez `Db` z `app.Services`.
3. `app.Clock.AdjustTime(...)`.
4. `GET /rooms` → `JsonElement[]`. Sprawdź dokładne pary `id → weekly_booking_count`. Bez nowego typu C#.

Proponowane dane (UTC, listopad 2026: Warszawa CET +1, Lizbona WET +0):

| Sala | Rezerwacja | Status | Wynik przy `now=2026-11-25T12:00Z` |
|---|---|---|---|
| 1 Wisła (WAW) | 23.11 05:00–05:30 (początek tygodnia WAW) | confirmed | liczona |
| 1 Wisła (WAW) | 23.11 05:30–06:30 | confirmed | liczona |
| 1 Wisła (WAW) | 30.11 05:00–06:00 (koniec tygodnia WAW) | confirmed | nie |
| 1 Wisła (WAW) | 25.11 10:00–11:00 | cancelled | nie |
| 2 Odra (WAW) | 23.11 04:30–05:30 (zaczyna się przed tygodniem) | confirmed | nie |
| 7 Tejo (LIS) | 23.11 05:30–06:00 (ta sama chwila co w WAW, ale przed tygodniem LIS) | confirmed | nie |
| 7 Tejo (LIS) | 23.11 06:00–07:00 (początek tygodnia LIS) | confirmed | liczona |
| 7 Tejo (LIS) | 30.11 06:00–07:00 (koniec tygodnia LIS) | confirmed | nie |

Rezerwacje w tej samej sali nie nachodzą na siebie (złota reguła 1).

Oczekiwane wyniki:

- `now=2026-11-25T12:00Z`: `{1:2, 2:0, 3:0, 4:0, 5:0, 7:1, 8:0, 9:0}`. Sala 6 (Bzura, nieaktywna) nie występuje.
- `now=2026-11-30T04:00Z` (pn. przed 06:00 w obu biurach): te same wyniki, bo nadal trwa tydzień od 23.11.
- `now=2026-11-30T05:30Z` (WAW 06:30, czyli nowy tydzień; LIS 05:30, czyli stary tydzień): sala 1 → 1 (rezerwacja z 30.11 05:00), sala 7 → 1. Ten przypadek pokazuje osobne granice dla dwóch biur przy tym samym zegarze.
- `/rooms?officeId=2` → tylko sale 7, 8, 9 z wynikami `1, 0, 0`.
- `/rooms?equipment=TABLICA` → sale 1, 2, 3, 8 z wynikami `2, 0, 0, 0`.
- `GET /rooms/1/availability?date=2026-11-25` i odpowiedzi admina nie zawierają `weekly_booking_count`.

Opcjonalnie dodaj test jednostkowy metody z kroku 3 dla tygodnia zmiany czasu (Warszawa, 23.03.2026: `05:00Z → 04:00Z`, 167 h).

## Kryteria akceptacji

- [ ] `GET /rooms` zwraca `weekly_booking_count` dla każdej aktywnej sali. Sala bez pasujących rezerwacji ma 0.
- [ ] Liczone są tylko rezerwacje `confirmed`, których `starts_at_utc` mieści się w `[pn. 06:00, następny pn. 06:00)` czasu lokalnego biura.
- [ ] Poniedziałek przed 06:00 należy do poprzedniego tygodnia.
- [ ] Warszawa i Lizbona mają osobne granice tygodnia przy tym samym zegarze.
- [ ] Filtry `officeId` i `equipment` (bez rozróżniania wielkości liter) działają bez zmian.
- [ ] Inne trasy i typy, `OccupancyWindow` oraz `BookingExportKey` pozostają bez zmian.
- [ ] Test E2E `api-rooms.spec.ts` uwzględnia nowe pole.
- [ ] `./check.sh api` przechodzi.

## Kolejność i ryzyka

- Kolejność w teście: start hosta → `DELETE FROM bookings` → wstawienie danych → `AdjustTime`. Inna kolejność daje błędne liczniki przez seed.
- Format znacznika czasu w `TEXT` (punkt 4 poprawek): sprawdzić podczas implementacji, np. pierwszym testem granicznym.
- Wydajność: dwa biura i kilka sal, czyli zapytanie na biuro jest pomijalne. Przy większej liczbie biur grupuj według strefy.
