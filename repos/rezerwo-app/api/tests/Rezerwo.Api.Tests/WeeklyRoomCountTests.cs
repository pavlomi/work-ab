using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Week containing the 2026-03-29 DST change (both Warsaw and Lisbon), clock set on Wednesday.
    // Warsaw: Mon 2026-03-23 06:00 CET = 05:00Z  ..  Mon 2026-03-30 06:00 CEST = 04:00Z
    // Lisbon: Mon 2026-03-23 06:00 WET = 06:00Z  ..  Mon 2026-03-30 06:00 WEST = 05:00Z
    private static readonly DateTimeOffset DstWeekNow = DateTimeOffset.Parse("2026-03-25T12:00:00Z");

    private sealed class Scenario : IDisposable
    {
        public ApiFactory App { get; } = new();
        public HttpClient Client { get; }

        public Scenario(DateTimeOffset now)
        {
            Client = App.CreateClient();
            Client.DefaultRequestHeaders.Add("X-User-Id", "1");
            // The host (and the seed) start on the first request; move the clock afterwards
            // and drop seeded bookings so that only the rows inserted by the test count.
            App.Clock.SetUtcNow(DateTimeOffset.Parse("2026-12-01T09:00:00Z"));
            using var c = App.Services.GetRequiredService<Db>().Open();
            c.Execute("DELETE FROM bookings");
            App.Clock.AdjustTime(now);
        }

        public void Book(int room, string startsUtc, string status = "confirmed")
        {
            var start = DateTime.SpecifyKind(DateTime.Parse(startsUtc).ToUniversalTime(), DateTimeKind.Utc);
            using var c = App.Services.GetRequiredService<Db>().Open();
            c.Execute(
                "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                    + "starts_at_utc,ends_at_utc,status,cost_minor,cancellation_fee_minor,"
                    + "created_at_utc,cancelled_at_utc) VALUES(@room,1,1,'t',1,@start,@end,@status,0,0,"
                    + "@created,NULL)",
                new
                {
                    room,
                    start,
                    end = start.AddHours(1),
                    status,
                    created = start.AddDays(-10),
                }
            );
        }

        public async Task<Dictionary<int, int>> Counts(string url = "/rooms")
        {
            var rooms = await Client.GetFromJsonAsync<JsonElement[]>(url);
            return rooms!.ToDictionary(
                r => r.GetProperty("id").GetInt32(),
                r => r.GetProperty("weekly_booking_count").GetInt32()
            );
        }

        public void Dispose()
        {
            Client.Dispose();
            App.Dispose();
        }
    }

    // Active rooms: Warsaw 1..5 (6 inactive), Lisbon 7..9.

    [Test]
    public async Task Warsaw_week_includes_start_boundary_and_excludes_end_boundary()
    {
        using var s = new Scenario(DstWeekNow);
        s.Book(1, "2026-03-23T04:59:59Z"); // before the start -> previous week
        s.Book(1, "2026-03-23T05:00:00Z"); // start, inclusive
        s.Book(1, "2026-03-30T03:59:59Z"); // last second of the week
        s.Book(1, "2026-03-30T04:00:00Z"); // end, exclusive (06:00 CEST)
        s.Book(2, "2026-03-26T09:00:00Z");

        var counts = await s.Counts("/rooms?officeId=1");

        Assert.That(counts, Is.EqualTo(new Dictionary<int, int> { [1] = 2, [2] = 1, [3] = 0, [4] = 0, [5] = 0 }));
    }

    [Test]
    public async Task Lisbon_week_has_its_own_boundaries()
    {
        using var s = new Scenario(DstWeekNow);
        s.Book(7, "2026-03-23T05:59:59Z");
        s.Book(7, "2026-03-23T06:00:00Z"); // start, inclusive
        s.Book(7, "2026-03-30T04:59:59Z");
        s.Book(7, "2026-03-30T05:00:00Z"); // end, exclusive (06:00 WEST)
        s.Book(8, "2026-03-23T05:00:00Z"); // Warsaw start, but still previous week in Lisbon

        var counts = await s.Counts("/rooms?officeId=2");

        Assert.That(counts, Is.EqualTo(new Dictionary<int, int> { [7] = 2, [8] = 0, [9] = 0 }));
    }

    [Test]
    public async Task Fixed_clock_gives_separate_week_boundaries_for_both_offices()
    {
        using var s = new Scenario(DstWeekNow);
        s.Book(1, "2026-03-30T04:00:00Z"); // next week in Warsaw
        s.Book(7, "2026-03-30T04:00:00Z"); // still current week in Lisbon (ends 05:00Z)

        var counts = await s.Counts();

        Assert.That(counts[1], Is.EqualTo(0));
        Assert.That(counts[7], Is.EqualTo(1));
    }

    [Test]
    public async Task Monday_before_six_local_still_belongs_to_the_previous_week()
    {
        // Mon 2026-03-30 04:30Z = 06:30 CEST in Warsaw (new week) but 05:30 WEST in Lisbon (old week).
        using var s = new Scenario(DateTimeOffset.Parse("2026-03-30T04:30:00Z"));
        s.Book(1, "2026-03-28T10:00:00Z"); // previous week in Warsaw
        s.Book(1, "2026-03-31T10:00:00Z"); // current week in Warsaw
        s.Book(7, "2026-03-28T10:00:00Z"); // current week in Lisbon (still)
        s.Book(7, "2026-03-31T10:00:00Z"); // next week in Lisbon

        var counts = await s.Counts();

        Assert.That(counts[1], Is.EqualTo(1));
        Assert.That(counts[7], Is.EqualTo(1));
    }

    [Test]
    public async Task Booking_that_started_before_the_week_is_not_counted()
    {
        using var s = new Scenario(DstWeekNow);
        s.Book(1, "2026-03-22T23:30:00Z"); // ends after week start, but starts before it

        var counts = await s.Counts("/rooms?officeId=1");

        Assert.That(counts[1], Is.EqualTo(0));
    }

    [Test]
    public async Task Cancelled_bookings_are_not_counted_and_empty_rooms_stay_with_zero()
    {
        using var s = new Scenario(DstWeekNow);
        s.Book(1, "2026-03-24T09:00:00Z");
        s.Book(1, "2026-03-24T11:00:00Z", "cancelled");
        s.Book(2, "2026-03-24T09:00:00Z", "cancelled");

        var counts = await s.Counts();

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 1, [2] = 0, [3] = 0, [4] = 0, [5] = 0, [7] = 0, [8] = 0, [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Winter_week_uses_standard_offsets()
    {
        // Wed 2026-12-02; Warsaw week starts Mon 2026-11-30 05:00Z, Lisbon 06:00Z.
        using var s = new Scenario(DateTimeOffset.Parse("2026-12-02T12:00:00Z"));
        s.Book(1, "2026-11-30T05:00:00Z");
        s.Book(1, "2026-12-07T04:59:59Z");
        s.Book(1, "2026-12-07T05:00:00Z");
        s.Book(7, "2026-11-30T05:59:59Z");
        s.Book(7, "2026-11-30T06:00:00Z");
        s.Book(7, "2026-12-07T06:00:00Z");

        var counts = await s.Counts();

        Assert.That(counts[1], Is.EqualTo(2));
        Assert.That(counts[7], Is.EqualTo(1));
    }

    [Test]
    public async Task Office_and_equipment_filters_still_work_case_insensitively()
    {
        using var s = new Scenario(DstWeekNow);
        s.Book(1, "2026-03-24T09:00:00Z");
        s.Book(2, "2026-03-24T09:00:00Z");
        s.Book(2, "2026-03-25T09:00:00Z");
        s.Book(7, "2026-03-24T09:00:00Z");

        Assert.That(
            await s.Counts("/rooms?officeId=2"),
            Is.EqualTo(new Dictionary<int, int> { [7] = 1, [8] = 0, [9] = 0 })
        );
        Assert.That(
            await s.Counts("/rooms?equipment=PROJEKTOR"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 1, [7] = 1 })
        );
        Assert.That(
            await s.Counts("/rooms?officeId=1&equipment=Wideokonferencja"),
            Is.EqualTo(new Dictionary<int, int> { [1] = 1, [2] = 2, [4] = 0 })
        );
    }

    [Test]
    public async Task Only_get_rooms_returns_the_new_field()
    {
        using var s = new Scenario(DstWeekNow);

        var availability = await s.Client.GetStringAsync("/rooms/1/availability?date=2026-03-24");
        var offices = await s.Client.GetStringAsync("/offices");
        var bookings = await s.Client.GetStringAsync("/bookings?mine=true");

        Assert.That(availability, Does.Not.Contain("weekly_booking_count"));
        Assert.That(offices, Does.Not.Contain("weekly_booking_count"));
        Assert.That(bookings, Does.Not.Contain("weekly_booking_count"));
        Assert.That(await s.Client.GetStringAsync("/rooms"), Does.Contain("weekly_booking_count"));
    }
}
