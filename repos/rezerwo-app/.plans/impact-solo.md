# REZ-101: analiza wpływu na rezerwo-app, rezerwo-e2e i rezerwo-reports (wersja solo)

Podstawa: `.plans/REZ-101-with-lsp.md`, `tickets/REZ-101.md`, kod w trzech projektach. Praca w jednym wątku, bez podagentów. Nic nie zaimplementowano ani nie uruchomiono (żadnych testów, żadnego `check.sh`). Pliki `REZ-101-impact.md` i `impact-parallel.md` celowo nie były czytane.

## Wnioski najważniejsze

1. **Sprzeczność reguły tygodnia.** Plan (źródło: OpenWiki, wg `.plans/REZ-101.md`) mówi: poniedziałek **06:00** lokalnie do następnego poniedziałku 06:00. `rezerwo-reports/definicje.md` oraz `raport_tygodniowy.py` liczą od poniedziałku **00:00** (`_week_bounds`: `time.min`). Gdyby API wdrożyło regułę 06:00, ten sam wskaźnik dawałby różne wyniki w API i w raporcie, a `definicje.md` wprost wymaga zgodności ("Other systems that show these same figures should give the same results"). Nie rozstrzygam, która reguła jest wiążąca: według `AGENTS.md` źródłem jest wyłącznie OpenWiki po podłączeniu MCP przez uczestnika, a w tej sesji go nie sprawdzałem. **Przed implementacją trzeba to potwierdzić** i zaktualizować ten projekt, który jest nieaktualny.
2. **Kontrakt e2e się wywróci.** `rezerwo-e2e/tests/api-rooms.spec.ts` sprawdza dokładny zestaw pól `GET /rooms` (`capacity, equipment, hourly_rate_minor, id, is_active, name, office_id`). Dodanie pola do `Room` złamie ten test (uruchamiany tylko przy ustawionym `REZERWO_API_URL`, więc nie wyjdzie w domyślnym `npm test`). Plan twierdzi, że "nowe pole w JSON jest dodatkowe", co jest prawdą dla klienta web, ale nieprawdą dla tego testu.
3. **Nazwa pola.** Plan: `weekly_booking_count`. `definicje.md`: systemy wystawiające metodę jako pole nazywają ją `bookings_in_week` (jak eksport JSON raportu), a fixture e2e `occupancy-response.ts` też używa `bookings_in_week`. Rozbieżność do rozstrzygnięcia przed kodem. Zgodnie z definicją wypada `bookings_in_week` (C#: `int BookingsInWeek`, o ile serializacja jest snake_case; mapowanie nazw nie było przeze mnie sprawdzone w `Program.cs`).

## rezerwo-app

### Zależności
- `GET /rooms` → `RoomsController.List` → `Room` (`Rooms/RoomModels.cs`), `RoomRow`, `FinanceWeek` z `api/lib/Rezerwo.Finance.Weeks.dll`, `TimeProvider` (singleton), `Db` (singleton).
- Konsument HTTP: `web/packages/api-client/src/index.ts` (`getRooms`, typ `ApiRoom`, `mapRoom`). `mapRoom` wybiera pola jawnie, więc dodatkowe pole JSON jest ignorowane. Typ `Room` w kliencie nie zawiera licznika, a pokazywanie go w panelu jest poza zakresem (ticket).
- Konsumenci UI: `BookingPage.tsx`, `AdminPage.tsx` (przez `getRooms`). Bez zmian.

### Miejsca wymagające zmian (zgodnie z planem, z uzupełnieniami)
- `api/src/Rezerwo.Api/Rooms/RoomsController.cs`: `TimeProvider`, `JOIN offices`, `time_zone` w `RoomRow`, granice przez `FinanceWeek.Bounds` z przesunięciem o 6 h (jeśli reguła 06:00 się utrzyma; przy regule 00:00 `Bounds` nie pasuje i trzeba liczyć własnymi granicami), zliczanie.
- `api/src/Rezerwo.Api/Rooms/RoomModels.cs`: nowe pole `int` jako ostatni parametr rekordu.
- `api/tests/Rezerwo.Api.Tests/WeeklyRoomCountTests.cs`: nowy plik.
- Nie ruszać: `OccupancyWindow.cs` (liczy od 00:00, osobny test `OccupancyWindowTests`), admin, `Availability`, migracje, `ApiFactory`.

### Luki w planie, zauważone przy czytaniu
- Plan wylicza ostrożnie `Bounds` na sondzie tylko dla Warszawy i Lizbony, co wystarcza dla seeda (dwa biura), ale zachowanie biblioteki bez źródeł pozostaje wnioskiem z sondy, nie z kodu.
- `HttpSmokeTests` już odpytują `/rooms` i `/rooms?officeId=2` (wyszukują salę po nazwie), więc nie powinny się złamać, ale warto je uruchomić po zmianie.
- `origin` czasu: seed na `Clock` o domyślnej dacie `2026-12-01T09:00Z` zanieczyszcza liczniki. Plan to omawia (klient przed `AdjustTime`, tydzień bez danych seed).

## rezerwo-e2e

- `tests/api-rooms.spec.ts`: **wymaga aktualizacji** listy pól. To zmiana w testach (zgodna z kontraktem, nie ukrywa regresji), ale `rezerwo-e2e/AGENTS.md` zabrania implementowania zmian domenowych w tym repozytorium. Aktualizacja listy pól jest zmianą testu kontraktu, nie domeny; mimo to zakres PR (jeden PR do `work-ab`) i zasada "zmieniaj wyłącznie kod aplikacji" z głównego `AGENTS.md` (dotyczy W5) wymagają decyzji uczestnika, czy ją w ogóle robić. Do rozstrzygnięcia.
- `tests/booking.spec.ts`, `tests/admin-rooms.spec.ts`: działają na danych przykładowych (mock), bez API. Nie powinny być dotknięte. Admin sprawdza nagłówki tabeli sal i liczbę wierszy (6 i 4); dopóki UI nie pokazuje licznika (poza zakresem), nic się nie zmieni.
- Fixture `fixtures/occupancy-response.ts` (`bookings_in_week`, granica `2026-12-13T23:00:00Z` = poniedziałek 00:00 w Warszawie) zakłada regułę 00:00. Nie jest widoczne, by był używany przez spec (grep po `occupancy-response` nie wskazał użyć poza samym plikiem). Przy regule 06:00 byłby niespójny z API.
- Luka: brak testu e2e sprawdzającego wartość licznika (tylko zestaw pól).

## rezerwo-reports

- `definicje.md` i `raport_tygodniowy.py` implementują tydzień **Pn 00:00 – Nd 23:59:59** lokalnie. Testy w `tests/test_raport.py` (`test_report_shows_new_week_at_0030_on_monday_office_time`, `test_boundary_and_dst_week_end_are_local_boundaries`) utrwalają tę regułę. Jeśli obowiązuje 06:00, raport i jego definicje są do zmiany w **osobnym zadaniu** (poza REZ-101); w REZ-101 co najwyżej odnotować rozbieżność. Raport nie zależy od kodu aplikacji, tylko od schematu SQLite (`reports/AGENTS.md`), więc zmiana API sama go nie zepsuje.
- Raport i API pokażą różne liczby w poniedziałki 00:00–05:59 oraz dla rezerwacji między 00:00 a 06:00 (rezerwacje API powstają tylko w 08:00–20:00, więc w danych z API granica 06:00 zmienia wynik tylko przy chwili bieżącej "teraz" w tym oknie, a nie przy samych rezerwacjach; rezerwacje wstawione wprost do bazy mogą się różnić).
- Zgodność nazwy pola: raport używa `bookings_in_week` (patrz wniosek 3).
- Pliki `sql/*.sql` i `exports/*.py` liczą "tydzień" jeszcze inaczej (`office_utilization.sql`: dzień lokalny od poniedziałku; `room_history.sql`: `%W`; `rolling_activity`/`data_freshness`: okno 7 dni; `manager_digest.sql`: `date_trunc('week')`). Nie czytałem ich w całości ani nie sprawdzałem, czy dotyczą tego samego wskaźnika. Hipoteza: to inne wskaźniki i nie są w zakresie.

## Potencjalne luki w testach (podsumowanie)

| Obszar | Luka |
|---|---|
| API | Brak testów licznika (nowy plik z planu). Ryzyka: poniedziałek przed 06:00 (lub 00:00 wg reguły), granice per biuro, zmiana czasu, anulowane, rezerwacja zaczęta przed tygodniem, sala bez rezerwacji, nieaktywna sala, filtry `officeId`/`equipment`. |
| API | Granica poza oknem 08:00–20:00 testowalna tylko wstawieniem wiersza do SQLite (opisane w planie). |
| e2e | Test kontraktu `GET /rooms` wymaga aktualizacji; nie sprawdza wartości; uruchamia się tylko z `REZERWO_API_URL`. |
| web | `index.test.ts` mapuje pola jawnie; nie ma testu, że nowe pole nie psuje mapowania (niskie ryzyko). |
| reports | Testy utrwalają regułę 00:00; brak testu zgodności definicji z API między repozytoriami. |
| Między projektami | Nie ma żadnego testu spójności liczby w API i w raporcie na tych samych danych. |

## Rekomendowana kolejność

1. Potwierdzić regułę tygodnia (00:00 vs 06:00) w OpenWiki po podłączeniu MCP przez uczestnika i ustalić nazwę pola.
2. Dopiero potem implementacja w `RoomsController` i `RoomModels`, testy w `WeeklyRoomCountTests.cs`.
3. Zaktualizować listę pól w `api-rooms.spec.ts` (po decyzji uczestnika) i uruchomić ją z działającym API.
4. Rozbieżność w `rezerwo-reports` zgłosić jako osobne zadanie, jeśli obowiązuje 06:00.

## Czego nie zweryfikowano

- Reguły tygodnia w OpenWiki (nie podłączono MCP w tej sesji).
- Serializacji nazw pól (snake_case) w `Program.cs`, wniosek z `api-rooms.spec.ts`.
- Uruchomienia jakichkolwiek testów (.NET, Playwright, pytest).
- Pełnej zawartości `AdminPage.tsx`, `BookingPage.tsx` i `sql/`, `exports/` w reports.
- Użycia `occupancy-response.ts` poza grepem po nazwie pliku w `rezerwo-e2e/tests`.
