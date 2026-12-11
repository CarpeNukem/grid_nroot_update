using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GridNrootUpdate.Tests;

/// <summary>A venue on a clock of its own: who is in sight, sampled once a second as the deck does.</summary>
internal sealed class Venue
{
    /// <summary>A Saturday evening.</summary>
    public static readonly DateTimeOffset Opening = new(2026, 11, 28, 20, 0, 0, TimeSpan.Zero);

    public const uint House = 284;
    public const uint Yard = 339;

    private readonly Dictionary<uint, List<AttendancePerson>> inSight = new() { [House] = [], [Yard] = [] };
    private uint area = House;

    public Venue(GuestLog? log = null)
    {
        Log = log ?? new GuestLog();
        Now = Opening;
        Tracker = new AttendanceTracker(Log, Now);
    }

    public DateTimeOffset Now { get; private set; }

    public GuestLog Log { get; private set; }

    public AttendanceTracker Tracker { get; private set; }

    public GuestStats Stats => new(Log, TimeZoneInfo.Utc);

    public static VenueRoster Roster { get; } = new(["Damona Dawnfeather@Raiden", " Vidir Sovbheire @ Raiden ", null, ""]);

    public static AttendancePerson Person(string key, string dataCenter = "Light")
    {
        var parts = key.Split('@');
        return new AttendancePerson(key, parts[0], parts[1], dataCenter, Roster.IsStaff(key));
    }

    /// <summary>Guests come into the house.</summary>
    public Venue Arrive(params string[] keys)
        => Put(House, keys);

    /// <summary>Guests are somewhere else in the venue than they were, or somewhere at last.</summary>
    public Venue Put(uint place, params string[] keys)
    {
        Leave(keys);
        inSight[place].AddRange(keys.Select(key => Person(key)));
        return this;
    }

    public Venue Leave(params string[] keys)
    {
        foreach (var people in inSight.Values)
            people.RemoveAll(person => keys.Contains(person.Key));
        return this;
    }

    /// <summary>The manager walks to another part of the venue.</summary>
    public Venue Go(uint place)
    {
        area = place;
        return this;
    }

    /// <summary>The manager at the venue, a sample a second, the first one after a second.</summary>
    public Venue Watch(double minutes)
        => Sample(VenuePresence.Confirmed, minutes);

    public Venue Loading(double minutes)
        => Sample(VenuePresence.Unknown, minutes);

    public Venue Away(double minutes)
        => Sample(VenuePresence.Elsewhere, minutes);

    /// <summary>Time nobody sampled: the game closed, or crashed.</summary>
    public Venue Gap(double minutes)
    {
        Now += TimeSpan.FromMinutes(minutes);
        return this;
    }

    /// <summary>Logs out, and back in after a while, through the file as the deck does it.</summary>
    public Venue Relog(double minutes)
    {
        Tracker.Leave();
        return Crash(minutes);
    }

    /// <summary>The same without a word of goodbye.</summary>
    public Venue Crash(double minutes)
    {
        Gap(minutes);
        Log = TestFiles.RoundTrip(Log);
        Tracker = new AttendanceTracker(Log, Now, Tracker);
        return this;
    }

    public List<VisitRecord> VisitsOf(string key)
        => Log.Visits.Where(visit => string.Equals(visit.GuestKey, key, StringComparison.OrdinalIgnoreCase)).ToList();

    private Venue Sample(VenuePresence presence, double minutes)
    {
        for (var second = 0; second < (int)Math.Round(minutes * 60); second++)
        {
            Now += TimeSpan.FromSeconds(1);
            Tracker.Update(presence, presence == VenuePresence.Confirmed ? inSight[area] : [], Now, area);
        }

        return this;
    }
}

/// <summary>A folder of its own for each test that writes files.</summary>
internal sealed class TestFiles : IDisposable
{
    public TestFiles()
    {
        Folder = Path.Combine(Path.GetTempPath(), "grid-guest-log-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
    }

    public string Folder { get; }

    public string LogPath => Path.Combine(Folder, GuestLogStore.FileName);

    public static GuestLog RoundTrip(GuestLog log)
    {
        using var files = new TestFiles();
        new GuestLogStore(files.LogPath).Save(log);
        return new GuestLogStore(files.LogPath).Load(out _);
    }

    public void Dispose()
        => Directory.Delete(Folder, recursive: true);
}
