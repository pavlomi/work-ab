using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Finance.Weeks;

namespace Rezerwo.Api.Rooms;

[ApiController, Route("rooms")]
public class RoomsController(Db db, TimeProvider time) : ControllerBase
{
    [HttpGet]
    public async Task<IEnumerable<Room>> List(
        [FromQuery] int? officeId,
        [FromQuery] string? equipment
    )
    {
        await using var c = db.Open();
        var rows = await c.QueryAsync<RoomRow>(
            "SELECT r.id,r.office_id,r.name,r.capacity,r.hourly_rate_minor,r.equipment,r.is_active,"
                + "o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id "
                + "WHERE (@officeId IS NULL OR r.office_id=@officeId) AND r.is_active=1",
            new { officeId }
        );
        var rooms = rows.Select(r => new
            {
                r,
                Equipment = JsonSerializer.Deserialize<string[]>(r.equipment ?? "[]")
                    ?? Array.Empty<string>(),
            })
            .Where(r =>
                equipment is null
                || r.Equipment.Contains(equipment, StringComparer.OrdinalIgnoreCase)
            )
            .ToList();

        // Each office has its own week: Monday 06:00 local time (inclusive) up to the next
        // Monday 06:00 (exclusive), converted to UTC only after it is computed locally.
        var now = time.GetUtcNow();
        var counts = new Dictionary<int, int>();
        foreach (var office in rooms.GroupBy(r => r.r.time_zone))
        {
            var (start, end) = WeekBounds(now, TimeZoneInfo.FindSystemTimeZoneById(office.Key));
            var ids = office.Select(r => r.r.id).ToArray();
            var grouped = await c.QueryAsync<(int room_id, int count)>(
                "SELECT room_id,COUNT(*) FROM bookings WHERE status='confirmed' "
                    + "AND room_id IN @ids AND starts_at_utc >= @start AND starts_at_utc < @end "
                    + "GROUP BY room_id",
                new
                {
                    ids,
                    start = start.UtcDateTime,
                    end = end.UtcDateTime,
                }
            );
            foreach (var (roomId, count) in grouped)
                counts[roomId] = count;
        }

        return rooms.Select(r => new Room(
            r.r.id,
            r.r.office_id,
            r.r.name,
            r.r.capacity,
            r.r.hourly_rate_minor,
            r.Equipment.Length > 0 ? r.Equipment : null,
            r.r.is_active != 0,
            counts.GetValueOrDefault(r.r.id)
        ));
    }

    private static (DateTimeOffset Start, DateTimeOffset End) WeekBounds(
        DateTimeOffset now,
        TimeZoneInfo zone
    )
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var daysSinceMonday = ((int)local.DayOfWeek + 6) % 7;
        var start = local.Date.AddDays(-daysSinceMonday).AddHours(6);
        if (local < start)
            start = start.AddDays(-7);
        var end = start.AddDays(7);
        return (
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(start, zone), TimeSpan.Zero),
            new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(end, zone), TimeSpan.Zero)
        );
    }

    [HttpGet("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, [FromQuery] DateOnly date)
    {
        await using var c = db.Open();
        var zoneId = await c.ExecuteScalarAsync<string>(
            "SELECT o.time_zone FROM rooms r JOIN offices o ON o.id=r.office_id WHERE r.id=@id",
            new { id }
        );
        if (zoneId is null)
            return new NotFoundResult();
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var localStart = new DateTimeOffset(
            date.ToDateTime(TimeOnly.MinValue),
            zone.GetUtcOffset(date.ToDateTime(TimeOnly.MinValue))
        ).ToUniversalTime();
        var day = FinanceWeek.LocalDay(localStart, zone);
        var localEnd = FinanceWeek.FollowingMidnightUtc(day, zone);
        var rows = await c.QueryAsync<object>(
            "SELECT starts_at_utc startsAtUtc,ends_at_utc endsAtUtc FROM bookings "
                + "WHERE room_id=@id AND status='confirmed' AND starts_at_utc < @end "
                + "AND ends_at_utc > @start ORDER BY starts_at_utc",
            new
            {
                id,
                start = localStart.UtcDateTime,
                end = localEnd.UtcDateTime,
            }
        );
        return Ok(rows);
    }
}

file sealed record RoomRow(
    int id,
    int office_id,
    string name,
    int capacity,
    int hourly_rate_minor,
    string? equipment,
    int is_active,
    string time_zone
);
