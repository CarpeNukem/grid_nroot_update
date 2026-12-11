using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace GridNrootUpdate.Tests;

public class GuestLogStoreTests
{
    private const string Guest = "Aria Vale@Shiva";
    private const string Regular = "T'laan O'mir@Phoenix";

    [Fact]
    public void RoundTripKeepsEverything()
    {
        var venue = new Venue().Arrive(Guest, Regular, "Rhas J'ae@Raiden").Watch(25).Leave(Guest).Watch(10).Away(3);
        venue.Log.Import([LegacySummary(Venue.Opening.AddDays(-3))], null);

        var copy = TestFiles.RoundTrip(venue.Log);

        Assert.Equal(Json(venue.Log), Json(copy));
        Assert.Equal(VisitState.Interrupted, copy.Visits.Single(visit => visit.GuestKey == Regular).State);
        Assert.True(copy.Guests.ContainsKey("RHAS J'AE@RAIDEN"));
    }

    [Fact]
    public void NamesAreWrittenReadably()
    {
        using var files = new TestFiles();
        new GuestLogStore(files.LogPath).Save(new Venue().Arrive(Regular).Watch(1).Log);

        Assert.Contains(Regular, File.ReadAllText(files.LogPath));
        Assert.False(File.Exists(files.LogPath + ".tmp"));
    }

    [Fact]
    public void MissingFileIsAnEmptyLog()
    {
        using var files = new TestFiles();
        var log = new GuestLogStore(files.LogPath).Load(out var notice);

        Assert.Empty(log.Nights);
        Assert.Null(notice);
        Assert.False(File.Exists(files.LogPath));
    }

    [Theory]
    [InlineData("{\"version\":1,\"guests\":[")]
    [InlineData("")]
    [InlineData("null")]
    public void UnreadableFileIsKeptAside(string contents)
    {
        using var files = new TestFiles();
        File.WriteAllText(files.LogPath, contents);

        var store = new GuestLogStore(files.LogPath);
        var log = store.Load(out var notice);
        store.Save(log);

        Assert.NotNull(notice);
        var aside = Assert.Single(Directory.GetFiles(files.Folder, "*.unreadable-*"));
        Assert.Equal(contents, File.ReadAllText(aside));
        Assert.True(File.Exists(files.LogPath));
    }

    [Fact]
    public void ANewerDecksLogIsLeftAlone()
    {
        using var files = new TestFiles();
        File.WriteAllText(files.LogPath, "{\"version\":99}");

        Assert.Throws<InvalidDataException>(() => new GuestLogStore(files.LogPath).Load(out _));
        Assert.Equal("{\"version\":99}", File.ReadAllText(files.LogPath));
    }

    [Fact]
    public void QueuedSavesLandInOrder()
    {
        using var files = new TestFiles();
        var store = new GuestLogStore(files.LogPath);
        var venue = new Venue().Arrive(Guest);
        for (var save = 0; save < 20; save++)
        {
            venue.Watch(1);
            store.QueueSave(venue.Log);
        }

        Assert.True(store.Flush());
        Assert.False(store.LastSaveFailed);
        Assert.Equal(Json(venue.Log), Json(new GuestLogStore(files.LogPath).Load(out _)));
    }

    [Fact]
    public void AFailedWriteLeavesTheOldLogAndSaysSo()
    {
        using var files = new TestFiles();
        var errors = new List<Exception>();
        var store = new GuestLogStore(files.LogPath, errors.Add);
        store.Save(new Venue().Arrive(Guest).Watch(1).Log);
        var before = File.ReadAllText(files.LogPath);

        using (File.Open(files.LogPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.QueueSave(new GuestLog());
            store.Flush();
        }

        Assert.True(store.LastSaveFailed);
        Assert.Single(errors);
        Assert.Equal(before, File.ReadAllText(files.LogPath));
        Assert.False(File.Exists(files.LogPath + ".tmp"));
    }

    [Fact]
    public void TrimDropsNightsPastNinetyDaysAndGuestsWithNothingLeft()
    {
        var venue = new Venue().Arrive(Guest, Regular).Watch(30).Away(31);
        var ended = DateTimeOffset.FromUnixTimeMilliseconds(venue.Log.Nights[0].EndedAtUnixMs!.Value);
        venue.Gap(60 * 24 * 60).Leave(Guest).Watch(30).Away(31);

        Assert.False(venue.Log.Trim(ended.AddDays(90), 90).Any);

        var later = ended.AddDays(90).AddSeconds(1);
        var preview = venue.Log.PreviewTrim(later, 90);
        var trim = venue.Log.Trim(later, 90);

        Assert.Equal(new GuestLogTrim(1, 2, 1), trim);
        Assert.Equal(trim, preview);
        Assert.Single(venue.Log.Nights);
        Assert.Equal(Regular, Assert.Single(venue.Log.Guests.Values).Key);
        // A regular is not new again because their first night was trimmed.
        Assert.Equal(0, venue.Stats.Summarize(venue.Log.Nights[0]).New);
        Assert.Equal(1.0, venue.Stats.Trend(true)[0].ReturnRate);
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(90, 0)]
    [InlineData(180, 0)]
    [InlineData(7, 0)]
    public void RetentionIsThirtyNinetyOrOneEighty(int days, int trimmed)
    {
        var venue = new Venue().Arrive(Guest).Watch(30).Away(31);

        Assert.Equal(trimmed, venue.Log.Trim(venue.Now.AddDays(31), days).Nights);
    }

    [Fact]
    public void AnOpenNightIsTrimmedOnlyOnceItsLastSampleIsTooOld()
    {
        var venue = new Venue().Arrive(Guest).Watch(30);

        Assert.False(venue.Log.Trim(venue.Now.AddDays(30), 30).Any);
        // Left open by a crash, on a deck no manager has used since.
        Assert.Equal(new GuestLogTrim(1, 1, 1), venue.Log.Trim(venue.Now.AddDays(31), 30));
    }

    [Fact]
    public void ForgetRemovesTheGuestEverywhere()
    {
        var venue = new Venue().Arrive(Guest, Regular).Watch(30).Away(31).Watch(30).Away(31);
        Assert.Equal(2, venue.VisitsOf(Guest).Count);

        Assert.True(venue.Log.Forget(Guest.ToLowerInvariant()));

        var json = Json(venue.Log);
        Assert.DoesNotContain("Aria", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("T'laan", json);
        var stats = venue.Stats;
        Assert.Empty(stats.Search("aria"));
        Assert.Null(stats.Profile(Guest));
        Assert.All(stats.Nights(), night => Assert.Equal(1, night.Unique));
        Assert.DoesNotContain("Aria", stats.VisitsCsv());
        Assert.False(venue.Log.Forget(Guest));
    }

    [Fact]
    public void OldConfigHistoryBecomesNightsWithCountsOnly()
    {
        var started = Venue.Opening.AddDays(-10);
        var checkpoint = new NetworkSessionCheckpoint
        {
            StartedAtUnixMs = Venue.Opening.AddDays(-1).ToUnixTimeMilliseconds(),
            LastSeenAtUnixMs = Venue.Opening.AddDays(-1).AddHours(2).ToUnixTimeMilliseconds(),
            PeakGuests = 6,
            UniqueGuests = 8,
            OccupancySampleTotal = 30,
            OccupancySampleCount = 10,
        };
        var log = new GuestLog();

        Assert.Equal(2, log.Import([LegacySummary(started), null, new NetworkSessionSummary()], checkpoint));

        Assert.Empty(log.Guests);
        Assert.Empty(log.Visits);
        var nights = new GuestStats(log, TimeZoneInfo.Utc).Nights();
        Assert.Equal([8, 21], nights.Select(night => night.Unique));
        Assert.All(nights, night => Assert.True(night.IsLegacy));
        Assert.All(nights, night => Assert.False(night.IsOpen));
        Assert.All(nights, night => Assert.Null(night.New));
        Assert.All(nights, night => Assert.Null(night.MedianStay));
        Assert.Equal(3.0, nights[0].Average, 3);
        var session = nights[1];
        Assert.Equal(14, session.Peak);
        Assert.Equal(started, session.Opened);
        Assert.Equal(started.AddHours(3), session.Closed);
        Assert.Equal(7.5, session.Average, 3);
        Assert.Equal((4, 2), (session.Worlds, session.DataCenters));
        Assert.Equal([5.0, 10.0], session.Night.Buckets.Select(bucket => bucket.AverageGuests));

        // Interrupted between the file and the config, it is run again and adds nothing.
        Assert.Equal(0, log.Import([LegacySummary(started)], checkpoint));
        Assert.Equal(2, log.Nights.Count);
    }

    [Fact]
    public void TrackerCarriesOnBesideOldNights()
    {
        var log = new GuestLog();
        log.Import([LegacySummary(Venue.Opening.AddHours(-3).AddMinutes(-5))], null);
        var venue = new Venue(log).Arrive(Guest).Watch(5);

        Assert.Equal(2, venue.Log.Nights.Count);
        Assert.Single(venue.Log.Nights, night => night.IsOpen);
        Assert.Equal(1, venue.Stats.Summarize(venue.Log.Nights[1]).New);
    }

    private static NetworkSessionSummary LegacySummary(DateTimeOffset started)
        => new()
        {
            StartedAtUnixMs = started.ToUnixTimeMilliseconds(),
            EndedAtUnixMs = started.AddHours(3).ToUnixTimeMilliseconds(),
            PeakGuests = 14,
            UniqueGuests = 21,
            AverageGuests = 7.5,
            WorldsRepresented = 4,
            DataCentersRepresented = 2,
            OccupancyBuckets =
            [
                new NetworkOccupancyBucket { StartedAtUnixMs = started.ToUnixTimeMilliseconds(), SampleTotal = 3000, SampleCount = 600, PeakGuests = 8 },
                new NetworkOccupancyBucket { StartedAtUnixMs = started.AddMinutes(10).ToUnixTimeMilliseconds(), SampleTotal = 6000, SampleCount = 600, PeakGuests = 14 },
            ],
        };

    private static string Json(GuestLog log)
        => JsonSerializer.Serialize(log.ToFile(), GuestLogStore.JsonOptions);
}
