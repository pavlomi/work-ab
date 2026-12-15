# REZ-101: Tygodniowa liczba rezerwacji sal (wersja zweryfikowana z LSP)

Status: plan zweryfikowany z rzeczywistym kodem aplikacji i Docker LSP (`csharp-definition`). Nic nie zaimplementowano.
Źródła: `.plans/REZ-101.md`, `.plans/REZ-101-changes.md`, `tickets/REZ-101.md`, kod w `api/`. Poprzedni plik przeglądu nie był czytany.

## Wynik weryfikacji w skrócie

Plan jest w większości zgodny z kodem. Poprawki dotyczą trzech miejsc:

1. **`FinanceWeek.LocalDay` jest nieprzydatne do granic tygodnia.** Zamknięto otwarte pytanie z planu (szczegóły niżej). Do granic służy `FinanceWeek.Bounds`, którego plan nie wymieniał.
2. **Dane seed zanieczyszczają liczniki** w pobliżu domyślnej daty fabryki. Wybór daty zegara w testach ma znaczenie.
3. **Plan nie mówi, jak wstawić rezerwacje bezpośrednio do SQLite.** Baza w `ApiFactory` jest polem prywatnym, a `Db` jest singletonem, więc istnieje prosta droga.

## Co potwierdzono w kodzie

| Założenie planu | Wynik | Dowód |
|---|---|---|
| `GET /rooms` to `RoomsController.List`, zwraca `IEnumerable<Room>` | Potwierdzone | `Rooms/RoomsController.cs:14`; LSP: `Room` → `Rooms/RoomModels.cs:3` |
| `Room` używany tylko przez tę trasę | Potwierdzone | Poza `List` brak użyć typu `Room` w `api/src` i `api/tests`. Trasy admina używają `RoomRequest` i zwracają inne typy. Dodanie pola nie narusza innych tras. |
| Lista zawiera tylko aktywne sale | Potwierdzone | SQL ma `is_active=1`. Seed ma nieaktywną salę „Bzura” (id 6). |
| Filtr `equipment` bez rozróżniania wielkości liter | Potwierdzone | `StringComparer.OrdinalIgnoreCase` w `List`. Filtr działa w pamięci po zapytaniu SQL. |
| Filtr `officeId` | Potwierdzone | W SQL: `(@officeId IS NULL OR office_id=@officeId)` |
| Kontroler nie ma `TimeProvider` | Potwierdzone | Konstruktor to `RoomsController(Db db)`. `TimeProvider` jest zarejestrowany jako singleton (`Program.cs:10`), a testy go podmieniają. |
| Strefę biura trzeba dołączyć do projekcji `RoomRow` | Potwierdzone | `RoomRow` (`file sealed record`, LSP: `RoomsController.cs:78`) nie ma `time_zone`. Strefa jest w `offices.time_zone` (`Europe/Warsaw`, `Europe/Lisbon`). Zapytanie wymaga `JOIN offices`. |
| Rezerwacje poza 08:00-20:00 nie powstaną przez API | Potwierdzone | `BookingService.cs:41` odrzuca start przed `opens_at`. Granicę 06:00 da się przetestować tylko wstawieniem wiersza do SQLite. |
| `ApiFactory.Clock` i `Clock.AdjustTime` | Potwierdzone (LSP) | `Clock` to `FakeTimeProvider`. LSP wypisuje `AdjustTime(DateTimeOffset value)` wśród metod. Domyślny czas: `2026-12-01T09:00:00Z`. |
| `status` potwierdzonej i anulowanej rezerwacji | Potwierdzone | `BookingService` i `Availability` używają `'confirmed'`. Seed używa `'cancelled'`. |

## Zamknięte pytanie: `FinanceWeek` (LSP + sonda)

Biblioteka `api/lib/Rezerwo.Finance.Weeks.dll` nie ma źródeł. Sygnatury sprawdzono LSP (źródło zdekompilowane). Zachowanie sprawdzono sondą (mały projekt konsolowy poza repozytorium, referencja do DLL).

LSP: `FinanceWeek` ma trzy metody statyczne:

- `DateOnly LocalDay(DateTimeOffset instant, TimeZoneInfo zone)`
- `DateTimeOffset FollowingMidnightUtc(DateOnly day, TimeZoneInfo zone)`
- `Bounds(DateOnly date, TimeZoneInfo zone)`. LSP podał tylko nazwę. Sonda pokazała typ zwracany: `(DateTime, DateTime)`.

Zachowanie z sondy (Warszawa, grudzień 2026):

- **`LocalDay` zwraca zwykły dzień kalendarzowy w strefie, bez uwzględnienia 06:00.** Wynik `2026-12-14T04:59Z` (05:59 lokalnie, poniedziałek) to poniedziałek 14.12. Wynik `2026-12-13T23:00Z` (00:00 lokalnie) to też poniedziałek 14.12. Nie zwraca początku tygodnia i nie jest UTC. **Nie używać go do wyznaczania tygodnia.**
- **`FollowingMidnightUtc`** zwraca północ lokalną następnego dnia w UTC. Dotyczy dnia, nie tygodnia. W `Availability` jest używane poprawnie do dnia i nie ma związku z REZ-101.
- **`Bounds(date, zone)`** zwraca tydzień zawierający `date`, jako **lokalny czas ścienny** (`DateTimeKind.Unspecified`): poniedziałek 06:00 włącznie do następnego poniedziałku 06:00 wyłącznie. Przykład: `Bounds(2026-12-16)` daje `2026-12-14 06:00` i `2026-12-21 06:00`. Zgadza się to z regułą z OpenWiki w planie.
  - Wynik **nie jest w UTC**. Trzeba go przeliczyć, np. `TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone)`.
  - Przeliczenie uwzględnia zmianę czasu. Warszawa, tydzień z 29.03.2026: koniec to `2026-03-30T04:00Z`, początek `2026-03-23T05:00Z`. Lizbona tego samego tygodnia: początek `06:00Z`, koniec `05:00Z`.
  - **`Bounds` sam nie obsługuje poniedziałku przed 06:00.** Dla dowolnej daty z poniedziałku 14.12 zwraca tydzień zaczynający się 14.12 06:00. O 05:59 lokalnie w poniedziałek chwila bieżąca należy jeszcze do poprzedniego tygodnia, więc wywołujący musi to uwzględnić.

**Wniosek do implementacji:** wyznacz dzień do `Bounds` z czasu lokalnego pomniejszonego o 6 godzin: `date = DateOnly.FromDateTime(localNow.AddHours(-6))`, gdzie `localNow = TimeZoneInfo.ConvertTime(now, zone).DateTime`. Wtedy poniedziałek 00:00-05:59 trafia na niedzielę, czyli do poprzedniego tygodnia. Alternatywą jest własne wyliczenie bez biblioteki. Zachowanie `Bounds` poza datami z sondy nie jest znane, więc testy mają pokryć tygodnie ze zmianą czasu.

Uwaga: nie testowano `Bounds` dla stref innych niż Warszawa i Lizbona.

## Pułapka: `OccupancyWindow.ForOffice` nie nadaje się

`Rooms/OccupancyWindow.cs` liczy tydzień od **poniedziałku 00:00** czasu lokalnego, nie 06:00. Poza własnym testem (`OccupancyWindowTests`) nie jest nigdzie użyty. Nie używać go do REZ-101 i nie zmieniać, bo nie jest w zakresie zadania i ma osobny test.

## Reguła tygodnia

Bez zmian względem planu, ze źródłem tylko z OpenWiki (`openwiki/week-policy.md`, sekcja `finance-week`, według `.plans/REZ-101.md`): poniedziałek 06:00 czasu lokalnego biura włącznie do następnego poniedziałku 06:00 wyłącznie. Liczone osobno dla każdego biura. Zliczaj rezerwacje o statusie `confirmed` po `starts_at_utc`. Rezerwacja rozpoczęta przed tygodniem, która na niego nachodzi, nie jest liczona. Tej reguły ponownie nie weryfikowano w OpenWiki w tej sesji.

## Kroki implementacji (poprawione)

1. Wstrzyknij `TimeProvider` do `RoomsController` (konstruktor główny: `RoomsController(Db db, TimeProvider time)`). Pobierz `time.GetUtcNow()` raz na żądanie.
2. Zmień zapytanie w `List` na `JOIN offices o ON o.id = r.office_id` i dodaj `o.time_zone` do `RoomRow`. Zachowaj `is_active=1` i parametr `officeId`.
3. Dla każdej strefy (są tylko dwie, więc wystarczy policzyć raz na unikalną strefę) wyznacz lokalną datę `DateOnly.FromDateTime(localNow.AddHours(-6))`, wywołaj `FinanceWeek.Bounds` i przelicz oba końce na UTC jak wyżej. Nie używaj `FinanceWeek.LocalDay`.
4. Policz rezerwacje: `SELECT room_id, COUNT(*) FROM bookings WHERE status='confirmed' AND starts_at_utc >= @start AND starts_at_utc < @end GROUP BY room_id` osobno dla każdego biura z jego granicami (lub równoważnie `WHERE` z `office_id`). Parametry przekaż jako `DateTime` w UTC, tak jak robi to `BookingService` (`r.startsAtUtc.UtcDateTime`), bo SQLite porównuje wartości tekstowe i trzeba zachować ten sam format zapisu. Pamiętaj, że seed zapisuje `DateTime` UTC przez ten sam mechanizm Dapper/SQLite.
5. Sale bez wyników dostają `0` (brak wiersza w wyniku grupowania oznacza zero).
6. Dodaj `int weekly_booking_count` jako ostatni parametr `Room` w `RoomModels.cs` i przekaż go w `new Room(...)` w `List`. `Room` jest używany tylko tam, więc to jedyne miejsce konstrukcji.

## Kryteria akceptacji i testy (poprawione)

Plik: `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`. Wzorzec: NUnit, `ApiFactory`, `client.DefaultRequestHeaders.Add("X-User-Id", ...)` jak w `HttpSmokeTests`, odpowiedź czytana jako `JsonElement[]` (bez nowego typu odpowiedzi).

- **Seed i zegar.** Seed odpala się przy starcie hosta (`Program.cs:32-34`, na czasie `Clock`, domyślnie `2026-12-01T09:00Z`). Tworzy rezerwacje historyczne z poprzedniego miesiąca (`2026-11`, dni 1-14, sale 1-4, plus cztery dla sali 6) i nadchodzące 2-6.12 (sale 1-5). Zatem **najpierw utwórz klienta (`CreateClient()`), potem ustaw `Clock.AdjustTime`** na datę tygodnia bez rezerwacji z seeda. Plan mówi „wcześniejsza niż domyślna”, co jest dobrym kierunkiem, ale doprecyzuj: tydzień z października 2026 (np. zmiana czasu 25.10) i z marca 2026 (zmiana czasu 29.03) jest wolny od danych seed. Zacząć od pustych liczników, a rezerwacje dodać samemu.
- **Wstawianie rezerwacji.** `Db` jest zarejestrowany jako singleton (`Program.cs:11`), a `Db.Open()` jest publiczne (LSP: `Infrastructure/Db.cs:55`). W teście: `app.Services.GetRequiredService<Db>().Open()` i `INSERT INTO bookings(...)` z kolumnami z `001_init.up.sql` (`room_id, organizer_id, cost_center_id, title, attendees_count, starts_at_utc, ends_at_utc, status, cost_minor, created_at_utc`, opcjonalnie `cancelled_at_utc`). Parametry jako `DateTime` UTC. `ApiFactory.database` jest prywatne, więc nie otwieraj pliku po ścieżce. Pamiętaj o użytkownikach z seeda (organizator 1, centrum kosztów 1) i salach: Warszawa 1-5 aktywne, Lizbona 7-9. Nie dodawaj nowej infrastruktury do `ApiFactory`.
- **Granice.** Dla Warszawy i Lizbony wstaw rezerwacje dokładnie na początku tygodnia (włączona) i dokładnie na końcu (wyłączona), z UTC wyliczonym z lokalnego 06:00 tego biura. W zimie Warszawa to 05:00Z, Lizbona 06:00Z, więc te same chwile UTC dadzą różne wyniki w obu biurach. To dobry test na osobne granice per biuro.
- **Zmiana czasu.** Dodaj przypadek tygodnia ze zmianą czasu (29.03.2026 lub 25.10.2026): granice liczone z lokalnego 06:00, nie z `+7 dni` w UTC.
- **Poniedziałek przed 06:00.** Ustaw zegar na poniedziałek lokalnie przed 06:00 i sprawdź, że obowiązuje poprzedni tydzień (to najważniejszy test na brak użycia `LocalDay`).
- **Pozostałe.** Rezerwacja anulowana nie jest liczona. Rezerwacja, która zaczęła się przed tygodniem i nachodzi na niego, nie jest liczona. Aktywna sala bez rezerwacji ma `0`. Nieaktywna sala (Bzura) nadal nie pojawia się na liście. Filtry `officeId` i `equipment` (np. `Tablica` vs `tablica`) działają razem z licznikiem. Sprawdź dokładne identyfikatory sal i ich liczniki, nie samą liczbę wierszy.
- **Zakres.** Tylko `GET /rooms` zwraca nowe pole. `Availability`, trasy administracyjne i `bookings` bez zmian.
- Przed przekazaniem: `./check.sh api`, jeśli SDK jest dostępne (`api/AGENTS.md`). Zmiana kontraktu zapytania ma test HTTP.

## Lista zmian w plikach

- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: `TimeProvider`, `JOIN offices`, `time_zone` w `RoomRow`, granice przez `FinanceWeek.Bounds`, zliczanie, mapowanie na `Room`. `using Rezerwo.Finance.Weeks;` już istnieje.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: `int weekly_booking_count` w `Room`.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowy plik, jak wyżej.
- Bez zmian: `OccupancyWindow.cs`, `AdminRoomsController.cs`, `Availability`, migracje (brak nowych kolumn i tabel), `ApiFactory.cs`.

## Czego nie zweryfikowano

- Pełnej treści `FinanceWeek` (brak źródeł, LSP podał tylko deklaracje). Zachowanie wynika z sondy dla dwóch stref i kilku dat.
- Reguły tygodnia w OpenWiki w tej sesji (przejęta z istniejącego planu).
- Uruchomienia testów i `./check.sh api` (nie było implementacji).
- Interfejsu `web` i `rezerwo-e2e`: zadanie obejmuje tylko API. Zgodnie z `AGENTS.md` projektu warto przy zmianie widocznej dla użytkownika sprawdzić `../rezerwo-e2e`, ale nowe pole w JSON jest dodatkowe.
