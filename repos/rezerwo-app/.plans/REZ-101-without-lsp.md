# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z kodem, bez LSP)

Status: zweryfikowane z kodem aplikacji. Oryginał `.plans/REZ-101.md` bez zmian.

Metoda: czytanie kodu w `repos/rezerwo-app/api`, odczyt metadanych i uruchomienie `FinanceWeek` (`api/lib/Rezerwo.Finance.Weeks.dll`, brak źródeł) przez refleksję w skrypcie `dotnet fsi`, odczyt metadanych `FakeTimeProvider` z lokalnego cache NuGet. Nie użyto LSP (`csharp-definition`).
Nie uruchomiono testów .NET: `dotnet restore` nie powiódł się (brak dostępu do źródła NuGet), więc nic tu nie zostało zbudowane ani przetestowane.

## Zakres

- Zwracaj `weekly_booking_count` jako liczbę całkowitą dla każdej sali z `GET /rooms`.
- Dodaj pole do istniejącego typu `Room` (`Rooms/RoomModels.cs`). Sprawdzone: `Room` jest tworzony tylko w `RoomsController.List`; `AdminRoomsController` używa `RoomRequest`, więc odpowiedzi administracyjne się nie zmienią.
- Aktywne sale bez pasujących rezerwacji zostają na liście z zerem.
- Filtry `officeId` (liczba) i `equipment` (bez rozróżniania wielkości liter, już tak działa w kodzie) bez zmian.
- Poza zakresem: odpowiedź `availability`, inne trasy, UI, wykresy, eksporty. Frontend nie wymaga zmiany w tym zadaniu.

## Reguła tygodnia

Źródło: OpenWiki, wiki `workshop`, strona `openwiki/week-policy.md`, sekcja `finance-week`.

- Tydzień biura: poniedziałek 06:00 czasu lokalnego biura do następnego poniedziałku 06:00 (początek włącznie, koniec wyłącznie), osobno w strefie każdego biura (`Europe/Warsaw`, `Europe/Lisbon` w seedzie).
- Liczą się potwierdzone rezerwacje (`status='confirmed'`) według `starts_at_utc`.
- Poniedziałek przed 06:00 czasu lokalnego należy jeszcze do poprzedniego tygodnia.

## Weryfikacja kroków oryginalnego planu

| Krok oryginału | Werdykt | Dowód w kodzie |
|---|---|---|
| 1. `TimeProvider` | Poprawny | `Program.cs:10` rejestruje `TimeProvider` jako singleton; `BookingService` i inne serwisy już go wstrzykują. `ApiFactory` podmienia go na `FakeTimeProvider`. |
| 2. „`FinanceWeek.LocalDay(now, zone)` zwraca chwilę w UTC typu `DateTime`” | **Błędny** | Sygnatura: `DateOnly LocalDay(DateTimeOffset, TimeZoneInfo)`. Zwraca lokalną datę kalendarzową, nie chwilę UTC. |
| 2. „Od niej wyznacz początek i koniec tygodnia” | Niepełny | Biblioteka ma gotową metodę `(DateTime, DateTime) Bounds(DateOnly, TimeZoneInfo)`, której plan nie wymienia. Zwraca poniedziałek 06:00 i następny poniedziałek 06:00. |
| 3. „Użyj granic bez dodatkowego przeliczania strefy” | **Błędny** | `Bounds` zwraca `DateTime` o `Kind=Unspecified` z lokalnym czasem ściennym (dla Warszawy i Lizbony te same `06:00`). Trzeba je przeliczyć `TimeZoneInfo.ConvertTimeToUtc(x, zone)`. |
| 4. Liczenie po `starts_at_utc` | Poprawny, z zastrzeżeniem | Wszystkie zapisy (seed, `BookingService`) trafiają do SQLite jako `DateTime` UTC (`yyyy-MM-dd HH:mm:ss`), więc porównanie tekstowe z parametrami `DateTime` jest spójne. Nie wstawiaj w testach dat jako ręcznych napisów ISO z `T`/`Z`. |
| 5. Zero dla sal bez rezerwacji | Poprawny | Zapytanie o sale (aktywne, `is_active=1`) już je zwraca; licznik dopisz ze słownika z domyślnym zerem. |
| 6. Mapowanie na `Room` w `List` | Poprawny | `new Room(...)` jest tylko tam (`RoomsController.cs:35`). |
| Zmiany: „strefa przez projekcję `RoomRow`” | Poprawny, brakuje JOIN | `RoomRow` (`file sealed record`) nie ma strefy, a zapytanie nie łączy `offices`. Dodaj `JOIN offices` i `o.time_zone`. |

## Zasada dla poniedziałku przed 06:00

Zweryfikowano uruchomieniem: dla Warszawy `now=2026-12-07T04:30Z` (05:30 lokalnie) `LocalDay` zwraca 7 grudnia, a `Bounds` zaczyna tydzień 7 grudnia o 06:00. To już nowy tydzień, więc względem reguły z wiki wynik jest błędny. `LocalDay` ignoruje godzinę 06:00.
Poprawka: wyznacz `Bounds(day)`, przelicz początek na UTC i jeśli `nowUtc < startUtc`, użyj `Bounds(day.AddDays(-1))`. Nie wpisuj stałej `06:00` w kontrolerze; godzina pochodzi z biblioteki.

Nie używaj `OccupancyWindow.ForOffice` (`Rooms/OccupancyWindow.cs`): liczy tydzień od poniedziałku 00:00 lokalnie, czyli inną regułą niż wiki. Zostaw ją bez zmian.

## Poprawione kroki implementacji

1. W `RoomsController` wstrzyknij `TimeProvider` (`RoomsController(Db db, TimeProvider time)`). `now = time.GetUtcNow()`.
2. Rozszerz zapytanie o sale: `JOIN offices o ON o.id=r.office_id`, dodaj `o.time_zone` do `RoomRow`. Zachowaj `is_active=1` i filtr `officeId`.
3. Dla każdej unikalnej strefy:
   - `zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone)`,
   - `day = FinanceWeek.LocalDay(now, zone)`,
   - `(s, e) = FinanceWeek.Bounds(day, zone)`; `startUtc = ConvertTimeToUtc(s, zone)`,
   - jeśli `now < startUtc`: `(s, e) = Bounds(day.AddDays(-1), zone)`, przelicz ponownie,
   - `startUtc`, `endUtc` = `ConvertTimeToUtc` obu granic, jako `DateTime` UTC.
4. Dla sal danego biura policz jednym zapytaniem:
   `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end AND room_id IN @ids GROUP BY room_id` (Dapper rozwija `IN @ids`). Brak wiersza oznacza 0.
5. Zastosuj filtr `equipment` jak dotąd (`StringComparer.OrdinalIgnoreCase`), zmapuj na `Room` z `weekly_booking_count`.
6. `Rooms/RoomModels.cs`: dodaj `int weekly_booking_count` jako ostatni parametr `Room`. Nazwa w JSON pozostaje w snake_case jak pozostałe pola (`office_id`, `is_active`).
7. Nie zmieniaj `Availability`, `AdminRoomsController` ani `OccupancyWindow`.

## Testy: stan faktyczny

- `ApiFactory.Clock` to `FakeTimeProvider` ustawiony na `2026-12-01T09:00:00Z` (wtorek).
- Seed działa przy starcie hosta (`Program.cs`), z czasem z tego zegara. Zegar przestawiaj dopiero po utworzeniu klienta (`CreateClient()`), inaczej zmienią się daty danych seed.
- `FakeTimeProvider.AdjustTime(DateTimeOffset)` istnieje w pakiecie 9.10.0 (sygnatura sprawdzona). Że pozwala cofnąć czas, potwierdzi dopiero uruchomienie testu; w repozytorium nikt go jeszcze nie używa.
- Dane seed: sale 1-5 Warszawa aktywne, 6 Warszawa nieaktywna (Bzura), 7-9 Lizbona. Zawierają potwierdzone rezerwacje z listopada (1-14 listopada, sale 1-4, część `cancelled`) oraz 20 nadchodzących na 2-6 grudnia (sale 1-5, po 4 na salę, godziny 09/11/13/15 UTC). Stan domyślny dla tygodnia z 1 grudnia: sale 1-5 po 4, reszta 0.
- Rezerwacji na granicy 06:00 nie da się utworzyć przez API (`outside_office_hours` poza 08:00-20:00, start co najmniej 30 minut po utworzeniu). Wstawiaj je bezpośrednio przez `app.Services.GetRequiredService<Db>().Open()` (`Db` jest singletonem, `Open()` publiczne), z parametrami `DateTime` UTC. `ApiFactory.database` jest prywatne, nie zmieniaj go.

## Kryteria akceptacji i propozycja danych testowych

Zegar ustaw na środę **2026-10-14T10:00:00Z** (wcześniej niż domyślna data, w październiku seed nie ma rezerwacji). Tydzień bez zmiany czasu:

| Biuro | Początek (UTC) | Koniec (UTC) |
|---|---|---|
| Warszawa (CEST, +2) | 2026-10-12T04:00:00Z | 2026-10-19T04:00:00Z |
| Lizbona (WEST, +1) | 2026-10-12T05:00:00Z | 2026-10-19T05:00:00Z |

Propozycja rezerwacji (potwierdzone, o ile nie napisano inaczej), pokazująca różne granice biur:

- Sala 1 (Wisła, WAW): `10-12T04:00Z` liczona; `10-12T03:59Z` nieliczona (przed tygodniem); `10-14T09:00Z` liczona; `10-19T03:59Z` liczona; `10-19T04:00Z` nieliczona (koniec wyłącznie); `10-15T09:00Z` anulowana, nieliczona. Oczekiwany licznik: **3**.
- Sala 7 (Tejo, LIS): `10-12T05:00Z` liczona; `10-12T04:59Z` nieliczona; `10-19T04:59Z` liczona; `10-19T05:00Z` nieliczona. Oczekiwany licznik: **2**.
- Rezerwacja `10-12T04:30Z` w sali 2 (WAW) jest liczona, a taka sama w sali 8 (LIS) nie (przed 05:00Z). Liczniki: sala 2 = **1**, sala 8 = **0**.
- Sala 5 (Pilica) i sala 9 (Sado): **0** (zostają na liście).
- Sala 6 (nieaktywna) nie występuje w odpowiedzi.
- Dodatkowy przypadek poniedziałku przed 06:00: zegar `2026-10-19T03:30Z` (Warszawa 05:30 lokalnie, Lizbona 04:30) nadal liczy tydzień z 12 października; dla `2026-10-19T04:30Z` Warszawa przechodzi na nowy tydzień, Lizbona jeszcze nie.
- Opcjonalnie tydzień ze zmianą czasu (25 października): zegar `2026-10-21T10:00Z`, Warszawa od `10-19T04:00Z` do `10-26T05:00Z`.
- Filtry: `?officeId=2` zwraca sale 7, 8, 9; `?equipment=TABLICA` zwraca sale 1, 2, 3, 8 (nieaktywna 6 pominięta) z tymi samymi licznikami co bez filtra.
- Tylko `GET /rooms` zwraca `weekly_booking_count`: sprawdź JSON jako `JsonElement`, bez nowego typu odpowiedzi C#. Test na `GET /rooms/{id}/availability` pokazuje brak nowego pola.
- Sprawdź dokładne `id` sal i ich liczniki, nie tylko sumę.

Dokładne chwile i identyfikatory z tabeli to propozycja; zweryfikuj je po uruchomieniu testów.

## Pliki do zmiany

- `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomsController.cs`: `TimeProvider`, JOIN z `offices`, wyznaczanie granic przez `FinanceWeek.Bounds`, zliczanie, mapowanie na `Room`.
- `repos/rezerwo-app/api/src/Rezerwo.Api/Rooms/RoomModels.cs`: pole `weekly_booking_count` w `Room`.
- `repos/rezerwo-app/api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` (nowy): testy jak wyżej.

## Niepewności do rozstrzygnięcia przy implementacji

- Zachowanie `Bounds` sprawdzono dla kilku dat (grudzień, lipiec, marzec) w obu strefach; biblioteka nie ma źródeł ani dokumentacji, więc zmiana czasu 25 października i 29 marca wymaga testu.
- `AdjustTime` przy cofaniu czasu: do potwierdzenia testem.
- Nie uruchomiono `./check.sh api`; przed przekazaniem uruchom go, gdy SDK i pakiety są dostępne.
- Plan poprawiony w gałęzi `rez-101` (PR #33) zakłada `LocalDay` jako klocek do granic; ten plik go zastępuje faktem, że `LocalDay` zwraca `DateOnly`, a granice daje `Bounds`.
