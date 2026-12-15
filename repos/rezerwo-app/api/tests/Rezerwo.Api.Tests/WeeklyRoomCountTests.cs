using System.Net;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;
using Rezerwo.Api.Infrastructure;

namespace Rezerwo.Api.Tests;

// REZ-101: finance week = Monday 06:00 office-local time up to the next Monday 06:00.
// For a clock inside the week of 2026-11-23 the UTC bounds are:
//   Warsaw (CET, UTC+1): [2026-11-23T05:00:00Z, 2026-11-30T05:00:00Z)
//   Lisbon (WET, UTC+0): [2026-11-23T06:00:00Z, 2026-11-30T06:00:00Z)
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Seeded rooms: Warsaw 1 Wisła, 2 Odra, 3 Warta, 4 Narew, 5 Pilica (6 Bzura inactive);
    // Lisbon 7 Tejo, 8 Douro, 9 Sado.
    private static readonly Dictionary<int, int> WeekOf23November = new()
    {
        [1] = 2,
        [2] = 0,
        [3] = 1,
        [4] = 0,
        [5] = 0,
        [7] = 2,
        [8] = 0,
        [9] = 0,
    };

    [TestCase("2026-11-25T12:00:00Z", TestName = "Wednesday_counts_bookings_inside_each_office_week")]
    [TestCase("2026-11-30T04:00:00Z", TestName = "Monday_before_0600_local_still_counts_previous_week")]
    public async Task Rooms_return_weekly_booking_count_per_office_week(string clock)
    {
        using var app = await CreateAppAsync(clock);
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms");

        Assert.That(counts, Is.EqualTo(WeekOf23November));
    }

    [Test]
    public async Task Warsaw_week_bounds_are_exact_in_utc()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms?officeId=1");

        // Wisła: start bound 05:00Z included; Odra: end bound 05:00Z excluded,
        // booking overlapping the start bound excluded, cancelled excluded;
        // Warta: 05:30Z included in Warsaw.
        Assert.That(counts[1], Is.EqualTo(2));
        Assert.That(counts[2], Is.EqualTo(0));
        Assert.That(counts[3], Is.EqualTo(1));
    }

    [Test]
    public async Task Lisbon_week_bounds_are_exact_in_utc()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms?officeId=2");

        // Tejo: 05:30Z on 23 Nov excluded (before Lisbon 06:00), 06:00Z included,
        // 30 Nov 05:30Z included, 30 Nov 06:00Z excluded.
        Assert.That(counts[7], Is.EqualTo(2));
    }

    [Test]
    public async Task Fixed_clock_gives_separate_week_bounds_for_Warsaw_and_Lisbon()
    {
        // 2026-11-30T05:00:00Z is Monday 06:00 in Warsaw (new week) but 05:00 in Lisbon
        // (still the week of 23 November).
        using var app = await CreateAppAsync("2026-11-30T05:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(
                new Dictionary<int, int>
                {
                    [1] = 0,
                    [2] = 1,
                    [3] = 0,
                    [4] = 0,
                    [5] = 0,
                    [7] = 2,
                    [8] = 0,
                    [9] = 0,
                }
            )
        );
    }

    [Test]
    public async Task Rooms_without_counted_bookings_stay_listed_with_zero()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, "/rooms");

        // Odra and Douro only have cancelled/out-of-week bookings, Narew, Pilica, Sado none.
        Assert.That(counts.Keys, Is.EquivalentTo(new[] { 1, 2, 3, 4, 5, 7, 8, 9 }));
        foreach (var id in new[] { 2, 4, 5, 8, 9 })
            Assert.That(counts[id], Is.EqualTo(0), $"room {id}");
    }

    [TestCase("/rooms?officeId=2", new[] { 7, 8, 9 }, new[] { 2, 0, 0 })]
    [TestCase("/rooms?equipment=TABLICA", new[] { 1, 2, 3, 8 }, new[] { 2, 0, 1, 0 })]
    [TestCase(
        "/rooms?officeId=1&equipment=WideoKonferencja",
        new[] { 1, 2, 4 },
        new[] { 2, 0, 0 }
    )]
    public async Task Office_and_case_insensitive_equipment_filters_still_apply(
        string path,
        int[] expectedIds,
        int[] expectedCounts
    )
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        var counts = await GetCountsAsync(client, path);

        Assert.That(counts.Keys, Is.EquivalentTo(expectedIds));
        Assert.That(expectedIds.Select(id => counts[id]), Is.EqualTo(expectedCounts));
    }

    [Test]
    public async Task Only_rooms_list_returns_weekly_booking_count()
    {
        using var app = await CreateAppAsync("2026-11-25T12:00:00Z");
        using var client = CreateClient(app);

        foreach (
            var path in new[]
            {
                "/offices",
                "/bookings?mine=true",
                "/rooms/1/availability?date=2026-11-25",
                "/rooms/7/availability?date=2026-11-25",
            }
        )
        {
            using var response = await client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
            var body = await response.Content.ReadAsStringAsync();
            Assert.That(body, Does.Not.Contain("weekly_booking_count"), path);
        }

        using var rooms = JsonDocument.Parse(await client.GetStringAsync("/rooms"));
        foreach (var room in rooms.RootElement.EnumerateArray())
            Assert.That(
                room.GetProperty("weekly_booking_count").ValueKind,
                Is.EqualTo(JsonValueKind.Number)
            );
    }

    private static async Task<ApiFactory> CreateAppAsync(string clock)
    {
        var app = new ApiFactory();
        app.Clock.AdjustTime(DateTimeOffset.Parse(clock));
        var db = app.Services.GetRequiredService<Db>();
        await using var c = db.Open();
        await c.ExecuteAsync("DELETE FROM bookings");

        // Warsaw
        await Insert(c, 1, "2026-11-23T05:00:00Z", "2026-11-23T06:00:00Z", "confirmed"); // start bound
        await Insert(c, 1, "2026-11-25T10:00:00Z", "2026-11-25T11:00:00Z", "confirmed");
        await Insert(c, 2, "2026-11-30T05:00:00Z", "2026-11-30T06:00:00Z", "confirmed"); // end bound
        await Insert(c, 2, "2026-11-23T04:00:00Z", "2026-11-23T08:00:00Z", "confirmed"); // overlaps only
        await Insert(c, 2, "2026-11-24T10:00:00Z", "2026-11-24T11:00:00Z", "cancelled");
        await Insert(c, 3, "2026-11-23T05:30:00Z", "2026-11-23T06:30:00Z", "confirmed");
        await Insert(c, 6, "2026-11-25T10:00:00Z", "2026-11-25T11:00:00Z", "confirmed"); // inactive room

        // Lisbon
        await Insert(c, 7, "2026-11-23T05:30:00Z", "2026-11-23T06:30:00Z", "confirmed"); // before start
        await Insert(c, 7, "2026-11-23T06:00:00Z", "2026-11-23T07:00:00Z", "confirmed"); // start bound
        await Insert(c, 7, "2026-11-30T05:30:00Z", "2026-11-30T05:45:00Z", "confirmed");
        await Insert(c, 7, "2026-11-30T06:00:00Z", "2026-11-30T07:00:00Z", "confirmed"); // end bound
        await Insert(c, 8, "2026-11-25T10:00:00Z", "2026-11-25T11:00:00Z", "cancelled");
        return app;
    }

    private static Task Insert(
        Microsoft.Data.Sqlite.SqliteConnection c,
        int room,
        string start,
        string end,
        string status
    ) =>
        c.ExecuteAsync(
            "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc,cancelled_at_utc) "
                + "VALUES(@room,1,1,'REZ-101',1,@start,@end,@status,0,@created,@cancelled)",
            new
            {
                room,
                start = DateTimeOffset.Parse(start).UtcDateTime,
                end = DateTimeOffset.Parse(end).UtcDateTime,
                status,
                created = DateTimeOffset.Parse("2026-11-01T00:00:00Z").UtcDateTime,
                cancelled = status == "cancelled"
                    ? DateTimeOffset.Parse("2026-11-20T00:00:00Z").UtcDateTime
                    : (DateTime?)null,
            }
        );

    private static HttpClient CreateClient(ApiFactory app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "1");
        return client;
    }

    private static async Task<Dictionary<int, int>> GetCountsAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.EnumerateArray()
            .ToDictionary(
                room => room.GetProperty("id").GetInt32(),
                room => room.GetProperty("weekly_booking_count").GetInt32()
            );
    }
}
