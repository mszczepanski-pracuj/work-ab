# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: szkic zweryfikowany z kodem aplikacji. Oryginał: `.plans/REZ-101.md`.

Weryfikacja polegała na czytaniu kodu (`Read`, `grep`) i metadanych `lib/Rezerwo.Finance.Weeks.dll` (sygnatury i IL odczytane przez `System.Reflection.Metadata`, bez ładowania biblioteki). LSP nie był używany. Kodu nie budowano ani nie uruchamiano: `global.json` wymaga SDK 10.0.100, a na maszynie jest tylko SDK 11.

## Zakres

Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
Rozszerz istniejący typ `Room` dla tej trasy.
Zachowaj aktywne sale bez pasujących rezerwacji. Zwracaj dla nich zero.
Zachowaj filtr biura i filtr wyposażenia bez rozróżniania wielkości liter.
Nie zmieniaj odpowiedzi administracyjnych, odpowiedzi o dostępności ani innych tras.
Interfejs użytkownika, wykresy i eksporty są poza zakresem.

## Reguła tygodnia

Tydzień finansowy biura zaczyna się w poniedziałek o 06:00 czasu lokalnego biura i kończy przed 06:00 czasu lokalnego w następny poniedziałek.
Każde biuro używa własnej strefy czasowej (`offices.time_zone`: `Europe/Warsaw`, `Europe/Lisbon`).
Potwierdzone rezerwacje (`status='confirmed'`) liczy się według czasu rozpoczęcia: `start <= starts_at_utc < endExclusive`.

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week` („Finance week”).

- Poniedziałek od 00:00 do 05:59 czasu lokalnego należy jeszcze do poprzedniego tygodnia.
- Granice wyznacza się w czasie lokalnym i każdą osobno przelicza na UTC. Tydzień ze zmianą czasu trwa w UTC 167 albo 169 godzin. Godzina 06:00 nigdy nie wypada w luce zmiany czasu (Warszawa 02:00–03:00, Lizbona 01:00–02:00).
- `OccupancyWindow` (poniedziałek 00:00) i `BookingExportKey` (tydzień ISO) mają inną definicję tygodnia. Nie używaj ich i nie zmieniaj ich w REZ-101.

## Wyniki weryfikacji kroków oryginalnego planu

| Krok w `.plans/REZ-101.md` | Wynik | Dowód w kodzie |
|---|---|---|
| 1. `TimeProvider` | Poprawny | `Program.cs` rejestruje `TimeProvider` jako singleton, `ApiFactory` podmienia go na `FakeTimeProvider`. `RoomsController` ma dziś tylko `Db` w konstruktorze, więc trzeba dodać parametr. |
| 2. `LocalDay` zwraca `DateOnly` | Poprawny | Sygnatura: `DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`; IL: `ConvertTime(instant, zone).DateTime` → `DateOnly.FromDateTime`. |
| 3. `Bounds` zwraca lokalny czas zegarowy | Poprawny | Sygnatura: `(DateTime start, DateTime endExclusive) Bounds(DateOnly date, TimeZoneInfo zone)`. IL: `zone` służy tylko do `ArgumentNullException.ThrowIfNull`. `start = date.AddDays(-((int)date.DayOfWeek + 6) % 7).ToDateTime(new TimeOnly(6, 0))`, `endExclusive = start.AddDays(7)`. Wynik ma `DateTimeKind.Unspecified`. |
| 3. Poniedziałek przed 06:00 | Poprawny, ale wymaga doprecyzowania | Porównanie `now` ze `start` musi odbywać się w tym samym układzie: oba lokalnie albo oba w UTC. Zob. krok 4 poniżej. |
| 4. Przeliczenie na UTC | Poprawny | `TimeZoneInfo.ConvertTimeToUtc(dt, zone)` przyjmuje `DateTime` z `Kind=Unspecified`. Tak samo działa `FinanceWeek.FollowingMidnightUtc`. |
| 5. Zliczanie po `starts_at_utc` | Poprawny, brakowało szczegółów | `bookings.starts_at_utc` to `TEXT`. Cały kod zapisuje i porównuje czasy przez parametry `DateTime` (`SqliteExtensions.InsertBooking`, `BookingService.Create`, `RoomsController.Availability`), więc porównanie tekstowe jest spójne tylko wtedy, gdy granice też są przekazywane jako `DateTime`. |
| 6. Sale z zerem | Poprawny | Wymaga `LEFT JOIN` albo słownika z wartością domyślną 0. Zob. krok 6 poniżej. |
| 7. Mapowanie na `Room` | Poprawny | `Room` tworzy tylko `RoomsController.List` (`grep` po `new Room(`). `AdminRoomsController` zwraca `{ id }` albo `NoContent`, a `OfficesController` zwraca `Office`. Dodanie pola nie zmienia innych tras. |
| Lista zmian: strefa przez projekcję `RoomRow` | Poprawny, brakowało szczegółów | Dzisiejsze zapytanie w `List` nie łączy tabeli `offices`. `RoomRow` to rekord pozycyjny, a Dapper dopasowuje konstruktor do kolumn `SELECT`, więc nowa kolumna musi pojawić się w obu miejscach w tej samej kolejności. |

## Kroki implementacji (poprawione)

1. W `RoomsController` dodaj `TimeProvider time` do konstruktora podstawowego: `RoomsController(Db db, TimeProvider time)`.
2. W `List` rozszerz zapytanie o strefę biura: `SELECT r.id, r.office_id, ..., r.is_active, o.time_zone FROM rooms r JOIN offices o ON o.id = r.office_id WHERE ...`. Dodaj `string time_zone` na końcu rekordu `RoomRow`, w tej samej kolejności co w `SELECT`. Zachowaj warunki `(@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1`.
3. Pobierz `now = time.GetUtcNow()` raz na żądanie.
4. Dla każdej różnej strefy wśród zwróconych sal wyznacz granice tygodnia:
   - `zone = TimeZoneInfo.FindSystemTimeZoneById(time_zone)`;
   - `day = FinanceWeek.LocalDay(now, zone)`;
   - `(start, end) = FinanceWeek.Bounds(day, zone)`;
   - jeśli `TimeZoneInfo.ConvertTime(now, zone).DateTime < start`, użyj `FinanceWeek.Bounds(day.AddDays(-7), zone)`;
   - `startUtc = TimeZoneInfo.ConvertTimeToUtc(start, zone)`, `endUtc = TimeZoneInfo.ConvertTimeToUtc(end, zone)`.

   Biura są dwa, więc wystarczy wyznaczyć granice raz na strefę.
5. Dla każdego biura zlicz rezerwacje jednym zapytaniem, bez zapytania na każdą salę:
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND room_id IN @roomIds AND starts_at_utc >= @start AND starts_at_utc < @end GROUP BY room_id`.
   Przekaż `@start` i `@end` jako `DateTime` z `Kind=Utc`, tak jak w `Availability` i `BookingService`. Nie przekazuj ich jako tekstu ISO 8601 z `T` i `Z`.
6. Zbierz wyniki do słownika `room_id → count`. Dla sal bez wpisu użyj 0.
7. Dodaj `int weekly_booking_count` na końcu rekordu `Room` w `RoomModels.cs` i ustaw je w `List`. Filtr `equipment` (`StringComparer.OrdinalIgnoreCase`) zostaje bez zmian.

## Kryteria akceptacji (poprawione)

- Testy HTTP w nowej klasie `WeeklyRoomCountTests` używają `ApiFactory`. Każda fabryka ma osobny plik SQLite w katalogu tymczasowym.
- **Kolejność w teście:** najpierw `app.CreateClient()`, potem `app.Clock.AdjustTime(...)`. `Program.cs` uruchamia `SeedAsync` przy starcie z bieżącym zegarem. Domyślny zegar (`2026-12-01T09:00:00Z`) seeduje rezerwacje na 1–14 listopada, salę nieaktywną 6 na 17–20 listopada i nadchodzące rezerwacje na 2–6 grudnia. Wszystkie są poza tygodniem 23–30 listopada. Gdyby zegar przestawić przed startem, seed utworzyłby rezerwacje 26–30 listopada w badanym tygodniu, a liczniki zależałyby od seeda.
- Dane testowe dodawaj bezpośrednio do bazy przez `app.Services.GetRequiredService<Db>().Open()`, z parametrami `DateTime` (`Kind=Utc`), na wzór `SqliteExtensions.InsertBooking`. Uzupełnij wymagane kolumny `bookings`: `organizer_id`, `cost_center_id`, `title`, `attendees_count`, `status`, `cost_minor`, `created_at_utc`. Rezerwacje o 06:00 czasu lokalnego naruszają złotą regułę 3, więc nie da się ich dodać przez `POST /bookings`.
- Zegar: `2026-11-25T12:00:00Z` (środa), wcześniejszy niż domyślna data w fabryce. Granice w UTC:
  - Warszawa (CET, UTC+1): od `2026-11-23T05:00:00Z` włącznie do `2026-11-30T05:00:00Z` wyłącznie.
  - Lizbona (WET, UTC+0): od `2026-11-23T06:00:00Z` włącznie do `2026-11-30T06:00:00Z` wyłącznie.
- Rezerwacja potwierdzona dokładnie na początku tygodnia jest uwzględniona, a dokładnie na końcu nie (dla obu biur).
- Rezerwacja, która zaczyna się przed początkiem tygodnia i na niego nachodzi (np. Warszawa `04:00Z`–`06:00Z` 23 listopada), nie jest uwzględniona.
- Rezerwacja anulowana w tygodniu nie jest uwzględniona.
- Ta sama chwila `2026-11-23T05:30:00Z` jest w tygodniu Warszawy (06:30 lokalnie), ale nie w tygodniu Lizbony (05:30 lokalnie).
- Zegar `2026-11-30T04:00:00Z` (poniedziałek, 05:00 w Warszawie) wskazuje jeszcze tydzień od 23 listopada.
- Sprawdź dokładne identyfikatory i liczniki z odpowiedzi JSON (`JsonElement`, bez nowego typu C#):
  - `GET /rooms`: sale 1–5 i 7–9, bez nieaktywnej sali 6;
  - `GET /rooms?officeId=2`: sale 7, 8, 9;
  - `GET /rooms?equipment=TABLICA`: sale 1, 2, 3, 8.
- Sale bez pasujących rezerwacji mają `weekly_booking_count` równe 0.
- `GET /offices` i `GET /rooms/{id}/availability` nie zawierają pola `weekly_booking_count`.
- Nagłówek `X-User-Id` w testach ustawiaj tak jak w `HttpSmokeTests`.

## Czego nie udało się zweryfikować w kodzie

- **`FakeTimeProvider.AdjustTime` w pakiecie `Microsoft.Extensions.TimeProvider.Testing` 9.10.0.** Pakiety nie są przywrócone, a SDK 10 nie jest zainstalowane, więc nie sprawdziłem, czy metoda istnieje i czy pozwala cofnąć zegar. Żaden obecny test jej nie używa. Sprawdź przy pierwszej kompilacji testu.
- **Dokładny format tekstowy, w którym `Microsoft.Data.Sqlite` zapisuje `DateTime`.** Kod zawsze zapisuje i porównuje czasy przez `DateTime`, więc plan wymaga tego samego w teście i w zapytaniu. Dzięki temu poprawność nie zależy od formatu.
- **Wynik `./check.sh api`.** Uruchom go, gdy SDK 10 będzie dostępne.

## Zmiany w plikach

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: wstrzyknięcie `TimeProvider`, `JOIN offices`, `time_zone` w `RoomRow`, wyznaczanie granic tygodnia dla każdej strefy, zliczanie z `GROUP BY room_id`, `weekly_booking_count` w `Room`.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: `int weekly_booking_count` na końcu `Room`. `Office` i `RoomRequest` bez zmian.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowe testy HTTP opisane w kryteriach akceptacji.
