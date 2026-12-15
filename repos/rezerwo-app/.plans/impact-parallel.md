# REZ-101: wspólna mapa wpływu (analiza równoległa)

Podstawa: `.plans/REZ-101-with-lsp.md`. Trzech podagentów (tylko odczyt), po jednym na projekt: `rezerwo-app`, `rezerwo-e2e`, `rezerwo-reports`. Poprzednia analiza (`REZ-101-impact.md`) nie była czytana.

Zmiana: `GET /rooms` zwraca nowe pole `weekly_booking_count` (int, ostatni parametr rekordu `Room`). Liczba rezerwacji `confirmed` sali w tygodniu finansowym jej biura (pon 06:00 lokalnie włącznie do następnego pon 06:00 wyłącznie, po `starts_at_utc`, granice z `FinanceWeek.Bounds`).

Oznaczenia: **[F]** fakt odczytany w kodzie przez podagenta, **[P]** przypuszczenie lub niezweryfikowane. Nikt nie uruchamiał testów ani buildów, więc "przejdzie / zepsuje się" wynika z czytania kodu. Reguła tygodnia i zachowanie `FinanceWeek.Bounds` pochodzą z planu, nie zostały ponownie sprawdzone.

## 1. Wnioski główne

1. **Zmiana jest addytywna i jej techniczny zasięg to praktycznie tylko `api/`.** Frontend odrzuca nieznane pole w `mapRoom`, reports nie czyta `/rooms`, e2e na danych przykładowych go nie widzi. [F]
2. **Jedyny istniejący test, który się wywali:** `rezerwo-e2e/tests/api-rooms.spec.ts:14-22` (dokładna lista 7 kluczy). Działa tylko gdy ustawiono `REZERWO_API_URL`. [F]
3. **Konflikt definicji tygodnia z `rezerwo-reports`:** raport liczy tydzień od pon 00:00, REZ-101 od pon 06:00. Ta sama metryka może dać różne liczby (rezerwacje w pon 00:00-05:59 lokalnie). Wymaga decyzji produktowej. [F]
4. **Luka w planie:** po dodaniu `JOIN offices` kolumny `id` i `name` w obecnym SQL staną się niejednoznaczne. Trzeba je zakwalifikować aliasem `r.`, także `office_id=@officeId`. Plan o tym nie wspomina. [F]
5. **Rozbieżność nazwy:** `rezerwo-reports/definicje.md:21-23` przypisuje tej metryce nazwę `bookings_in_week` w API i eksportach, a REZ-101 wprowadza `weekly_booking_count`. [F]

## 2. rezerwo-app

### Zależności
- Konsument trasy: `RoomsController.List` (`api/src/Rezerwo.Api/Rooms/RoomsController.cs:13-44`), konstruktor `RoomsController(Db db)` (:11). [F]
- `Room` (`Rooms/RoomModels.cs:3-11`) konstruowany tylko w `RoomsController.cs:35-43`. Brak innych konsumentów w `api/src`, `api/tests`, `api/tools`. [F]
- `TimeProvider` i `Db` to singletony (`Program.cs:10-11`), więc wstrzyknięcie nie wymaga zmian DI. [F]
- Precedens `JOIN offices` w tym samym pliku (`RoomsController.cs:51`, `Availability`) i w `BookingService.cs:17,108`. `using Rezerwo.Finance.Weeks;` już jest (:6). [F]
- JSON: nazwy pól wynikają z parametrów rekordu `Room`, bez DTO i bez własnej polityki nazewnictwa, więc nowe pole trafi do odpowiedzi automatycznie. [F]
- Frontend: jedyny konsument HTTP to `getRooms()` (`web/packages/api-client/src/index.ts:76`). `ApiRoom` (:48) i `Room` (:1) nie mają pola, `mapRoom` (:51-52) buduje obiekt jawnie, więc pole jest odrzucane. UI nie zmieni się. [F]
- Typ `Room` z api-client używają `BookingPage.tsx` (:4,38,39,62,66) i `AdminPage.tsx` (:4,14). [F]
- Zakres: ticket REZ-101 wyłącza z zakresu pokazywanie licznika w panelu office managera. [F]
- Brak OpenAPI/Swagger (wniosek z `Program.cs`, csproj nie czytany w całości). `README.md:109` (tabela endpointów) nie opisuje pól odpowiedzi. `context/foundation/*` nie opisuje pól `/rooms` ani reguły tygodnia. [F]

### Miejsca wymagające zmian
| Plik | Zmiana | Źródło |
|---|---|---|
| `Rooms/RoomModels.cs:10` | `int weekly_booking_count` po `bool is_active` | plan |
| `Rooms/RoomsController.cs:11` | `RoomsController(Db db, TimeProvider time)` | plan |
| `Rooms/RoomsController.cs:20-24` | `JOIN offices o`, `o.time_zone`, **kwalifikacja kolumn aliasem `r.`** (w tym `office_id` w filtrze) | plan + luka |
| `Rooms/RoomsController.cs:78-86` | `time_zone` w `RoomRow` | plan |
| `Rooms/RoomsController.cs:35-43` | licznik w `new Room(...)` | plan |
| `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs` | nowy plik testów | plan |
| `README.md:109` | opcjonalnie opis pola | analiza |
| `web/packages/api-client/src/index.ts` (:1, :7-15, :48, :51-52, :92, :94) | **tylko jeśli** front ma przekazywać pole. Pole obowiązkowe wymusza zmiany w `sampleRooms` i `createRoom`, opcjonalne nie. Rekomendacja podagenta: zostawić bez zmian i odnotować w PR | analiza |

### Luki w testach
- `HttpSmokeTests.cs:16-21` sprawdza tylko `200 OK` dla `/rooms`, ale to on wykryje błąd SQL typu ambiguous column, bo seed startuje z hostem. [F]
- `HttpSmokeTests.cs:36-37` czyta `/rooms?officeId=2` przez `GetProperty`, więc nowe pole go nie zepsuje. [F]
- Żaden test nie sprawdza treści pól `Room`, liczby wierszy ani filtrów `equipment` i `officeId`. [F]
- Brak jakichkolwiek testów licznika: granice tygodnia, zmiana czasu, poniedziałek przed 06:00, anulowane, rezerwacja nachodząca, osobne biura. Plan je opisuje. [F]
- `OccupancyWindowTests` dotyczy `OccupancyWindow` (pon 00:00), wykluczonego z zakresu. [F]
- Web (vitest): `index.test.ts:10-24` (`toEqual` bez nowego pola) przejdzie, jeśli `mapRoom` się nie zmieni. Testy `booking.test.tsx` i `admin.test.tsx` działają na `sampleRooms`. [F]
- Obserwacja poza zakresem: `mapRoom` (`index.ts:52`) używa `officeNames[raw.officeId ?? 0]`, a test oczekuje `office: "Warszawa"` dla `office_id: 1`. Wygląda na niespójność, **nie uruchomiono testu**. Sprawdzić przed dotykaniem `mapRoom`. [P]
- Seed zanieczyszcza liczniki blisko domyślnej daty zegara (z planu, nie sprawdzano linia po linii). [P]
- Indeksy na `bookings` (`room_id`, `starts_at_utc`, `status`) nie były sprawdzane w migracjach. [P]

## 3. rezerwo-e2e

### Zależności
- Projekty `booking` (3000) i `admin` (3001) startują tylko frontend Next.js (`playwright.config.ts:27-44`). API ani .NET nie są uruchamiane. `getRooms()` zwraca `sampleRooms` poza trybem `api` (`index.ts:76`), więc pole do tych testów nie dociera. [F]
- Projekt `api` jest dodawany warunkowo (`playwright.config.ts:23-25`), tylko przy `REZERWO_API_URL`. Uderza w dowolnie uruchomione API (`X-User-Id: 1`) z jego seedem i zegarem. E2E nie kontroluje zegara ani seeda. [F]
- `tests/api-rooms.spec.ts:13-23`: `expect(Object.keys(room).sort()).toEqual([...])` z 7 polami. **Zepsuje się po dodaniu pola.** [F]
- `tests/admin-rooms.spec.ts` (nagłówki `["Sala","Pojemność","Stawka","Wyposażenie"]` :11-16, indeks `nth(2)` :23) i `booking.spec.ts`: bez wpływu, dopóki web nie doda kolumny. Brak snapshotów i schematów JSON. [F]
- Martwy kod: `tests/fixtures/*` i `tests/support/booking-summary.ts` nie są importowane przez żaden spec. `occupancy-response.ts` (`bookings_in_week`, granica `2026-12-13T23:00:00Z`) i `booking-summary.ts` (`ledgerBucket`) używają tygodnia bez reguły 06:00. Nie używać jako wzorca. [F]

### Miejsca wymagające zmian
1. `tests/api-rooms.spec.ts:14-22`: dopisać `"weekly_booking_count"` na końcu posortowanej listy (po `"office_id"`). Warto dodać asercję typu: liczba całkowita `>= 0`. [F]
2. `README.md`, sekcja "API contract": zaktualizować opis "exact field set" (dokumentacja w tym repo po angielsku wg `AGENTS.md:3`). [F]
3. Pozostałe specy bez zmian, o ile web nie pokaże licznika.

### Luki
- Brak testu wartości licznika w e2e. Przy braku kontroli zegara i seeda bezpieczne są tylko asercje typu. Dokładne wartości zostają w testach .NET (`AGENTS.md` e2e: nie implementować zmian domenowych w tym repo). [F]
- Brak testu `?officeId=` i filtra `equipment`, brak asercji, że nieaktywna sala nie występuje na liście. [F]
- Żaden test nie sprawdza wyświetlania licznika w UI. Jeśli web go pokaże, trzeba dodać licznik do `sampleRooms`, inaczej e2e na danych przykładowych go nie pokryje. [P]
- Nie wiadomo, czy CI ustawia `REZERWO_API_URL` (w repo brak konfiguracji CI). Nie wiadomo, czy martwe fixtury mają przyszłe zastosowanie. [P]

## 4. rezerwo-reports

### Zależności
- Brak zależności technicznej: raport czyta SQLite bezpośrednio (`raport_tygodniowy.py:43-54`), `grep` po `/rooms` i `weekly_booking` nic nie zwraca. `AGENTS.md:3-5` zabrania zależności od aplikacji. Zmiana nie ruszy schematu, więc raport się nie zepsuje. [F]
- **Definicja tygodnia: pon 00:00 do końca niedzieli, czas lokalny biura** (`definicje.md:5-7`, `_week_bounds` w `raport_tygodniowy.py:20-25`, `time.min`). REZ-101 używa pon 06:00. [F]
- Zgodne z REZ-101: `confirmed` (`raport_tygodniowy.py:53`), liczenie po starcie rezerwacji (`:65`), anulowane pominięte (`definicje.md:9-15`). [F]
- Przykład rozjazdu: start `2026-12-14T04:00Z` (05:00 w Warszawie) to w raporcie tydzień 14-20.12, w API tydzień 7-13.12. Także "dziś" w pon 00:00-05:59 daje inny bieżący tydzień (`rows_for_report`, `:63`). [F]
- Inne definicje tygodnia w repo, żadna to nie 06:00: `sql/office_utilization.sql:3-8` (`date_trunc('week', ...)`, składnia Postgresa), `sql/manager_digest.sql:1-8` (dzień kalendarzowy), `sql/room_history.sql:4` (`strftime('%Y-P%W')`), `exports/finance_partition.py:4-9` (7-dniowe partycje od epoki 2025-01-06, po samej dacie), `exports/rolling_activity.py:4-5` (okno kroczące 7 dni). `sql/data_freshness.sql:3` dotyczy świeżości danych, nie rezerwacji. [F]
- Nie ustalono, które z tych plików są faktycznie uruchamiane ani jakie definicje "tygodnia finansowego" obowiązują poza repo. [P]

### Miejsca wymagające zmian (zależnie od decyzji, nie są wymagane przez API)
- Jeśli raporty też mają używać tygodnia finansowego (pon 06:00): `definicje.md:5-7,11`, `raport_tygodniowy.py:20-25` (`_week_bounds`) i `:63` (cofnięcie dnia przed 06:00 w poniedziałek), `tests/test_raport.py:43-54` i `:65-75` (granice o 6 h).
- Jeśli raport zostaje przy pon 00:00: opisać w `definicje.md:21-23` i w opisie REZ-101, że `weekly_booking_count` to inna metryka niż `bookings_in_week`, oraz uzgodnić nazwę pola.
- `sql/*.sql` i `exports/finance_partition.py`: tylko jeśli ustalono, że mają odzwierciedlać tydzień finansowy. [P]

### Luki w testach
- Brak testu spójności `weekly_booking_count` vs `bookings_in_week` i brak kontraktu między repozytoriami. [F]
- `definicje.md` nie jest nigdzie weryfikowane z kodem. [F]
- Brak testów dla `sql/*.sql` (schematy `booking_fact`, `room_occupancy_day`, `room_source` nie istnieją w repo) i dla `rolling_activity.py`. [F]
- Brak testu poniedziałku 00:00-05:59 lokalnie i porównania stref Warszawa vs Lizbona. Test DST obejmuje tylko wiosnę 2026 w Warszawie. Testy utrwalają granicę pon 00:00 (`test_raport.py:52-53, 68-69`). [F]

## 5. Zależności między projektami

```
rezerwo-app  api  GET /rooms (+ weekly_booking_count)
   |-- web/api-client  (mapRoom odrzuca pole; UI poza zakresem REZ-101)
   |-- rezerwo-e2e     api-rooms.spec.ts: exact keys -> WYMAGA zmiany (tylko z REZERWO_API_URL)
   `-- rezerwo-reports brak zależności technicznej; KONFLIKT DEFINICJI tygodnia (00:00 vs 06:00) i nazwy (bookings_in_week)
```

## 6. Otwarte decyzje i ryzyka

1. **Tydzień w reports:** zmienić na pon 06:00, czy uznać `weekly_booking_count` za osobną metrykę (i nazwać ją tak w `definicje.md`)? Właściciel: definicji raportów / produkt.
2. **Nazwa pola:** `weekly_booking_count` (plan) vs `bookings_in_week` (`definicje.md:23`).
3. **Zakres web:** zostawić `mapRoom` bez zmian (rekomendacja podagenta, zgodnie z ticketem) czy dodać typ opcjonalny.
4. **Pozostałe rozbieżności definicji tygodnia** w reports (`sql/`, `exports/`): poza zakresem REZ-101, do świadomej decyzji.
5. Do sprawdzenia podczas implementacji: kwalifikacja kolumn w SQL (pkt 1.4), podejrzana niespójność `mapRoom`/test `index.test.ts`, indeksy na `bookings`.

## 7. Czego nie zweryfikowano

- Nie uruchamiano `./check.sh`, testów .NET, vitest, Playwright ani Pythona.
- Treści `FinanceWeek` (DLL bez źródeł) i reguły tygodnia w OpenWiki: przejęte z planu.
- CI: czy `REZERWO_API_URL` jest ustawiane. Używanie plików `sql/` i `exports/` w produkcji.
- `api/db/migrations/001_init.up.sql`, pełny csproj i `appsettings.json` nie były analizowane przez podagenta `rezerwo-app`.
