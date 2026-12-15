# REZ-101: Mapa wpływu zmiany początku tygodnia

Status: analiza tylko do odczytu, kod nie został zmieniony.

## Zakres i założenia wejściowe

- **Zmiana:** zgodnie z `.plans/REZ-101.md` tydzień biura ma zaczynać się w poniedziałek o 06:00 czasu lokalnego biura (początek włącznie, koniec wyłącznie) zamiast w poniedziałek o 00:00.
- **Źródło reguły:** plan podaje OpenWiki MCP (`openwiki/week-policy.md`, sekcja `finance-week`). Nie sprawdzałem tego źródła i nie czytałem lokalnych migawek wiki ani historii Git w tej sprawie, zgodnie z `AGENTS.md`. Regułę 06:00 traktuję jako daną z planu, nie jako zweryfikowaną przeze mnie.
- **Zakres planu:** tylko `GET /rooms` (`weekly_booking_count`). Pozostałe miejsca poniżej są poza zakresem REZ-101. Wskazuję je, bo liczą "tydzień" po swojemu.
- **Czego nie robiłem:** nie uruchamiałem testów ani aplikacji, nie otwierałem LSP, nie czytałem `*.db`, `.env`, `backup/`. Nie dekompilowałem `Rezerwo.Finance.Weeks.dll`.

Legenda: **[U]** ustalenie (potwierdzone w kodzie lub dokumentach, z odwołaniem), **[P]** przypuszczenie (wniosek lub coś niesprawdzonego).

---

## 1. rezerwo-app

| Plik | Symbol | Stan dziś | Skutek zmiany |
|---|---|---|---|
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:11-44` | `RoomsController.List` | **[U]** Brak logiki tygodnia, brak `TimeProvider` w konstruktorze (`RoomsController(Db db)`). Zapytanie nie pobiera strefy biura. Filtr `equipment` działa w pamięci, `StringComparer.OrdinalIgnoreCase`. | **[U]** Główne miejsce zmiany (plan). Potrzebne: `TimeProvider`, strefa biura, granice tygodnia 06:00, zliczanie `starts_at_utc`. **[P]** Zmiana konstruktora jest bezpieczna dla DI, bo `TimeProvider` jest zarejestrowany w `Program.cs:10`, a testy podmieniają go na `FakeTimeProvider`. |
| `api/src/Rezerwo.Api/Rooms/RoomModels.cs:3-11` | `record Room` | **[U]** Pozycyjny rekord bez pola licznika. **[U]** Jedyne wywołanie `new Room(...)` jest w `RoomsController.List:35`. | **[U]** Dodanie `weekly_booking_count` zmienia sygnaturę konstruktora, ale nie ma innych wywołań, które by się zepsuły. Pole dojdzie do JSON-a `GET /rooms` (nazwy właściwości są snake_case, jak w pozostałych polach). |
| `api/src/Rezerwo.Api/Rooms/RoomsController.cs:46-75` | `Availability`, `FinanceWeek.LocalDay`, `FinanceWeek.FollowingMidnightUtc` | **[U]** Jedyne dzisiejsze użycie biblioteki `Rezerwo.Finance.Weeks` (`LocalDay(localStart, zone)` → wynik trafia do `FollowingMidnightUtc(day, zone)`). Wyznacza koniec **doby**, nie tygodnia. | **[U]** Zmiana początku tygodnia nie dotyka tej trasy. **[P]** Skoro wynik `LocalDay` jest przekazywany do `FollowingMidnightUtc`, to nazwa sugeruje dzień lokalny o północy, a nie granicę 06:00. Plan sam to zaznacza jako otwarte. Nie weryfikowałem tego (to wymaga LSP lub dekompilacji). |
| `api/src/Rezerwo.Api/Rooms/OccupancyWindow.cs:5-12` | `OccupancyWindow.ForOffice` | **[U]** Tydzień od poniedziałku **00:00** lokalnie (`today.AddDays(-offset)`, data bez godziny). **[U]** Brak wywołań w `src/`; jedyny konsument to test. | **[U]** Nie zmieni się sam z siebie (plan go nie obejmuje). **[P]** Jeśli ktoś użyje go w REZ-101 zamiast nowej logiki, dostanie granicę 00:00, nie 06:00. To druga, niezgodna implementacja "tygodnia" w tym samym module. |
| `api/tests/Rezerwo.Api.Tests/OccupancyWindowTests.cs:10-17` | `Office_local_midnight_rotates_the_bucket` | **[U]** Zakłada granicę o północy w Warszawie (`2026-12-13T23:00:00Z`). | **[U]** Test zacznie przeczyć regule 06:00, jeśli `OccupancyWindow` zostanie dostosowany do niej. Bez zmiany `OccupancyWindow` pozostaje zielony. Zgodnie z `AGENTS.md` nie wolno zmieniać testów tylko po to, by ukryć regresję. |
| `api/src/Rezerwo.Api/Maintenance/OccupancyCacheKey.cs:5-12` | `OccupancyCacheKey.ForOffice` | **[U]** Klucz tygodnia liczony z samej daty (`DateOnly`), epoka `2025-01-06` (poniedziałek). **[U]** Brak wywołań w repo. | **[P]** Granica 06:00 nie wyraża się datą, więc przy tej regule klucz dla poniedziałku 00:00-06:00 wskazywałby nowy tydzień, a liczniki starego. Dziś martwy kod, więc bez skutku w czasie działania. |
| `api/src/Rezerwo.Api/Billing/BookingExportKey.cs:7-11` | `BookingExportKey.Build` | **[U]** Klucz `{office}/{ISO rok}/P{ISO tydzień}` z lokalnej daty startu (tydzień ISO, poniedziałek 00:00). **[U]** Brak wywołań w repo. Moduł `Billing`. | **[P]** Nie zmieni się. Przy przejściu na 06:00 rezerwacje z poniedziałku przed 06:00 byłyby w innym tygodniu niż w eksporcie. `AGENTS.md` (api): nie zmieniać `Billing` bez testów opisujących obecne zachowanie. |
| `api/src/Rezerwo.Api/Bookings/RecurrenceSlot.cs:5` | `NextWeeklyOccurrence` | **[U]** `AddDays(7)`, bez pojęcia początku tygodnia. | **[U]** Niezależne od zmiany. |
| `api/src/Rezerwo.Api/Program.cs:10` | rejestracja `TimeProvider.System` | **[U]** Singleton. | **[U]** Bez zmian. |
| `api/tests/Rezerwo.Api.Tests/ApiFactory.cs:15-17` | `ApiFactory.Clock` | **[U]** Domyślnie `2026-12-01T09:00:00Z` (wtorek). | **[U]** Plan każe ustawiać zegar wcześniej niż ta data przez `Clock.AdjustTime`. **[P]** Seed korzysta z `TimeProvider` (`Program.cs:34`); nie czytałem treści `SeedAsync`, więc nie wiem, czy daty seedu zależą od zegara. |
| `api/tests/Rezerwo.Api.Tests/HttpSmokeTests.cs:16-22` | `Seeded_http_endpoints_do_not_return_server_errors` | **[U]** Sprawdza tylko kod 200 dla `/rooms`. | **[U]** Nie zepsuje się przez nowe pole. Awarię wywołałby tylko wyjątek w nowym kodzie (np. zła strefa). |
| `api/tests/Rezerwo.Api.Tests/` (nowy `WeeklyRoomCountTests.cs`) | — | **[U]** Plan go dodaje. Reguły (`zlote-reguly.md` pkt 3) dopuszczają rezerwacje tylko 08:00-20:00. | **[U]** Granicy 06:00 nie da się wytworzyć przez API rezerwacji, więc testy granic wymagają wstawienia wierszy wprost do SQLite (plan to zapisuje). |
| `web/packages/api-client/src/index.ts:48-53,76` | `ApiRoom`, `mapRoom`, `getRooms` | **[U]** Mapowanie jest jawne, pole po polu. Nieznane pola z API są ignorowane. Typ `Room` nie ma licznika. | **[U]** Nowe pole `weekly_booking_count` nie dotrze do UI i nie zepsuje mapowania. |
| `web/packages/api-client/src/index.test.ts:10-23` | test mapowania sal | **[U]** `toEqual` na wyniku `mapRoom`, wejście bez nowego pola. | **[U]** Pozostaje zielony. |
| `web/apps/admin/components/occupancy-caption.ts:7-13` | `occupancyCaption` | **[U]** Podpis zakresu tygodnia poniedziałek-niedziela po samej dacie. **[U]** Brak wywołań w repo. | **[P]** UI jest poza zakresem REZ-101. Gdyby tego podpisu użyto z licznikiem, pokazywałby zakres 00:00-24:00, a nie 06:00. Dziś bez skutku. |
| `web/packages/date-utils/src/index.ts:12-14` | `toOfficeDate` | **[U]** Data kalendarzowa biura, bez pojęcia tygodnia. | **[U]** Niezależne. |
| `web/apps/booking/components/BookingPage.tsx:58-60` | `startOfToday` | **[U]** Początek dnia w strefie przeglądarki. | **[U]** Niezależne od tygodnia. |

## 2. rezerwo-e2e

| Plik | Symbol | Stan dziś | Skutek zmiany |
|---|---|---|---|
| `tests/api-rooms.spec.ts:1-27` | test "GET /rooms zwraca uzgodniony zestaw pól sali" | **[U]** Asercja `toEqual` na **dokładnym** posortowanym zestawie 7 kluczy (`capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`). | **[U]** Dodanie `weekly_booking_count` złamie ten test, jeśli zostanie uruchomiony. Kontrakt trzeba świadomie zaktualizować razem ze zmianą API. |
| `playwright.config.ts:24-26` | projekt `api` | **[U]** Projekt `api` jest dodawany tylko gdy ustawione jest `REZERWO_API_URL`. | **[U]** Bez tej zmiennej test powyżej jest pomijany. |
| `.github/workflows/rooms-ci.yml` (korzeń warsztatu) | job E2E | **[U]** CI uruchamia `npm test` w `rezerwo-e2e` bez `REZERWO_API_URL`; Unit to `vitest run` w `rezerwo-app/web`. CI nie uruchamia `dotnet test` ani `pytest`. | **[U]** Skutek: regresja kontraktu `GET /rooms` nie wyjdzie w Rooms CI, a testy C# i raportów nie są w nim sprawdzane. **[P]** Kontrakt pól zostanie więc zweryfikowany tylko lokalnie (`REZERWO_API_URL=... npm test -- --project api`). |
| `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts` | specyfikacje UI na danych przykładowych | **[U]** Nie dotykają czasu ani tygodnia, działają na `sampleRooms`. | **[U]** Niezależne od zmiany. |
| `tests/fixtures/occupancy-response.ts` | `occupancyAt`, `occupancyResponse` | **[U]** Zawiera `bookings_in_week` oraz rezerwacje na granicy północy w Warszawie (`22:59:59Z` i `23:00:00Z`). **[U]** Żaden plik `*.spec.ts` ich nie importuje. | **[P]** Przy regule 06:00 granica `23:00Z` przestaje być granicą tygodnia (nowa wypada w poniedziałek `05:00Z` zimą). Fixture jest nieużywany, więc nie wpływa na wyniki, ale jest nieaktualnym wzorcem. Nazwa pola `bookings_in_week` różni się od `weekly_booking_count` z planu (patrz niżej). |
| `tests/fixtures/admin-kpi.json`, `finance-csv.ts`, `dashboard-calendar.ts`, `recurring-booking.ts`, `support/booking-summary.ts` (`ledgerBucket`) | grupy `P52/P53`, CSV z datą poniedziałku, `firstDayOfWeek: 1`, seria tygodniowa, kubełek poniedziałku po samej dacie | **[U]** Wszystkie zakładają tydzień po datach (poniedziałek 00:00). **[U]** Nie są importowane przez żaden spec. | **[P]** Dziś bez skutku. Staną się niezgodne z regułą 06:00, gdyby ktoś je podpiął. |

## 3. rezerwo-reports

| Plik | Symbol | Stan dziś | Skutek zmiany |
|---|---|---|---|
| `definicje.md:5-11` | definicja "Week" i "Bookings in a week" | **[U]** Tydzień: poniedziałek **00:00** do końca niedzieli, strefa biura. Dokument mówi, że inne systemy pokazujące te liczby mają dawać te same wyniki. | **[U]** Bezpośrednia sprzeczność z regułą 06:00 z planu. Po wdrożeniu API licznik z `GET /rooms` i raport tygodniowy dałyby różne wartości dla rezerwacji z poniedziałku między 00:00 a 06:00 (a także w niedzielę wieczorem względem granic). **[P]** Trzeba rozstrzygnąć, która definicja jest wiążąca, zanim zmieni się cokolwiek (poza zakresem REZ-101). |
| `definicje.md:23`, `raport_tygodniowy.py:72` | nazwa pola `bookings_in_week` | **[U]** Dokument każe, by systemy wystawiające metrykę używały nazwy `bookings_in_week`. Plan REZ-101 używa `weekly_booking_count`. | **[U]** Niespójność nazwy. **[P]** Wymaga decyzji, czy plan ma zostać przy `weekly_booking_count`. |
| `raport_tygodniowy.py:20-25` | `_week_bounds` | **[U]** Granice: poniedziałek `time.min` (00:00) lokalnie do następnego poniedziałku 00:00, potem UTC. Początek włącznie, koniec wyłącznie. | **[U]** Jedyne miejsce liczenia tygodnia w raporcie. Zmiana `time.min` na 06:00 zmieniłaby wyniki raportu. W REZ-101 nie jest przewidziana. |
| `raport_tygodniowy.py:37-67` | `rows_for_report` | **[U]** Wybiera `local_day = requested_day or now.astimezone(zone).date()` i dopiero z daty liczy tydzień. | **[U]** Przy regule 06:00 sama data nie wystarczy. W poniedziałek przed 06:00 "bieżący" tydzień byłby jeszcze poprzednim, a kod wybrałby nowy. Przy `--tydzien` (data) nie ma godziny, więc trzeba by przyjąć konwencję. |
| `tests/test_raport.py:43-54` | `test_report_shows_new_week_at_0030_on_monday_office_time` | **[U]** Zakłada, że w poniedziałek o 00:30 czasu biura jest już nowy tydzień. | **[U]** Wprost przeczy regule 06:00 (chwila przed 06:00 należy do poprzedniego tygodnia), więc przy migracji raportu test musiałby zostać świadomie przepisany. |
| `tests/test_raport.py:65-75` | `test_boundary_and_dst_week_end_are_local_boundaries` | **[U]** Granice `22:59:59Z`/`23:00:00Z` (zima) i `21:59:59Z`/`22:00:00Z` (zmiana czasu 29.03.2026). | **[U]** Granice przesuną się o 6 godzin przy migracji raportu. Przypadek zmiany czasu pozostaje istotny (plan wymienia Warszawę i Lizbonę). |
| `tests/test_raport.py:36-62,78-98` | pozostałe testy | **[U]** Anulowane, `starts_at_utc` zamiast `created_at`, puste sale, JSON. | **[U]** Reguły zliczania zgodne z planem. Zmienia się tylko godzina granicy. |
| `exports/finance_partition.py:7-9` | `partition_key` (+ `tests/test_export_contract.py`) | **[U]** Okres = `(day - 2025-01-06).days // 7`, po samej dacie. | **[P]** Kubełek po dacie; reguła 06:00 nie jest w nim wyrażalna. Dziś niezależny, bez skutku, dopóki ktoś nie połączy go z definicją tygodnia. |
| `exports/rolling_activity.py:4-5` | `last_week_activity` | **[U]** Okno kroczące 7 dni od `now`. | **[U]** Niezależne od początku tygodnia. |
| `sql/office_utilization.sql`, `sql/manager_digest.sql`, `sql/room_history.sql`, `sql/data_freshness.sql` | `date_trunc('week', …)`, `strftime('%w')`, `strftime('%Y-P%W')`, okno `-7 days` | **[U]** Trzy pierwsze liczą tydzień po dacie (poniedziałek 00:00); czwarty to okno kroczące. **[U]** Odwołują się do tabel/widoków `booking_fact`, `room_occupancy_day`, `room_source`, których nie ma w migracjach aplikacji (`001_init.up.sql`, `002_billing.up.sql`), i nie są wywoływane z kodu Pythona ani z testów. | **[P]** Nie potrafię ustalić, kto je uruchamia, więc skutek jest nieznany. Zakładam, że to osobne pipeline'y analityczne. `date_trunc('week', …)` to składnia PostgreSQL (SQLite jej nie ma), co potwierdza, że działają poza lokalną bazą. |

---

## Podsumowanie

### Co wpłynie na działanie lub wyniki testów przy zakresie REZ-101 **[U]**

1. `RoomsController.List` i `Room` (zmiana planowana, nowy `TimeProvider`).
2. `rezerwo-e2e/tests/api-rooms.spec.ts` dostanie nowy klucz w odpowiedzi i przestanie przechodzić. Test ten jest wyłączony w Rooms CI (brak `REZERWO_API_URL`).
3. Nowy `WeeklyRoomCountTests.cs`: rezerwacje na granicach 06:00 trzeba wstawiać do SQLite wprost.

### Niespójności między repozytoriami, które pojawią się po wdrożeniu **[U]**

- `definicje.md` (00:00) vs plan (06:00): dwie różne definicje tygodnia dla tej samej metryki, mimo wymogu spójności wyników.
- Nazwa pola: `bookings_in_week` (reports, fixture e2e) vs `weekly_booking_count` (plan).

### Niezmienione, ale warto o nich wiedzieć

- **[U]** `OccupancyWindow`, `OccupancyCacheKey`, `BookingExportKey`, `occupancyCaption` i fixtury e2e liczą tydzień po dacie (00:00) i nie mają wywołań w kodzie produkcyjnym ani w specyfikacjach, więc nie zmienią wyników.
- **[P]** Ryzyko pomyłki: `OccupancyWindow.ForOffice` wygląda na gotowy kandydat do ponownego użycia, ale daje granicę 00:00, nie 06:00.

### Do rozstrzygnięcia przed implementacją (nie do zgadywania)

1. Czy 06:00 ma obowiązywać tylko w `GET /rooms`, czy też w raporcie tygodniowym i `definicje.md`.
2. Nazwa pola: `weekly_booking_count` czy `bookings_in_week`.
3. Działanie `FinanceWeek.LocalDay` (nie sprawdzone; plan wymaga weryfikacji sygnatury przez LSP, gdy uczestnik o nie poprosi).
4. Treść `SeedAsync` (czy zależy od zegara), nieczytana.
