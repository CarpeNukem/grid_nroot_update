using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace GridNrootUpdate;

/// <summary>Someone the managers' deck has seen at the venue, guest or staff.</summary>
internal sealed class GuestRecord
{
    /// <summary>Name@World, compared without regard to case everywhere.</summary>
    public string Key { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string World { get; set; } = string.Empty;
    public string DataCenter { get; set; } = string.Empty;
    public long FirstSeenUnixMs { get; set; }
    public long LastSeenUnixMs { get; set; }
}

internal enum VisitState
{
    /// <summary>Over: the person left, or the night did.</summary>
    Closed,

    /// <summary>The person is here, or was within the last few minutes.</summary>
    Open,

    /// <summary>
    /// Closed because the manager left, not the person. If the manager comes
    /// back within the night and the person is still there, it opens again and
    /// the gap is part of the visit.
    /// </summary>
    Interrupted,

    /// <summary>
    /// Out of sight for too long to be counted as here, but not for long enough
    /// to be over: in the yard, perhaps. Back soon, the visit opens again and
    /// the time away is part of it.
    /// </summary>
    SteppedOut,
}

/// <summary>One stay at the venue, from first sight to last.</summary>
internal sealed class VisitRecord
{
    public long NightId { get; set; }
    public string GuestKey { get; set; } = string.Empty;
    public long ArrivedAtUnixMs { get; set; }

    /// <summary>When the person was last seen; while the visit is open, that is now.</summary>
    public long LeftAtUnixMs { get; set; }
    public bool IsStaff { get; set; }
    public VisitState State { get; set; }

    /// <summary>
    /// The part of the venue the person was last seen in, by the game's
    /// territory: the house and its yard are two, and nobody sees from one
    /// into the other. Zero when it is not known, and once the visit is closed.
    /// </summary>
    public uint Area { get; set; }

    [JsonIgnore]
    public long DurationMs => Math.Max(0, LeftAtUnixMs - ArrivedAtUnixMs);
}

/// <summary>
/// Ten minutes of the venue's traffic. Guests are weighed by time rather than
/// by sample, so a frame stall does not make one sample count for more.
/// </summary>
internal sealed class TrafficBucket
{
    public const long DurationMs = 10 * 60 * 1000;

    public long StartedAtUnixMs { get; set; }

    /// <summary>Guests present multiplied by the milliseconds they were present for.</summary>
    public long GuestMs { get; set; }
    public long ObservedMs { get; set; }
    public int PeakGuests { get; set; }

    [JsonIgnore]
    public double AverageGuests => ObservedMs <= 0 ? 0 : GuestMs / (double)ObservedMs;
}

/// <summary>
/// What is known of a night recorded before the guest log: counts, no names.
/// Those decks counted everyone in sight, the manager and the staff included.
/// </summary>
internal sealed class LegacyNightCounts
{
    public int UniquePeople { get; set; }
    public int Worlds { get; set; }
    public int DataCenters { get; set; }
}

/// <summary>One stretch of time at the venue, through relogs and errands.</summary>
internal sealed class NightRecord
{
    public long Id { get; set; }
    public long StartedAtUnixMs { get; set; }

    /// <summary>Null while the night is open.</summary>
    public long? EndedAtUnixMs { get; set; }
    public long LastSampleAtUnixMs { get; set; }
    public int PeakGuests { get; set; }
    public long? PeakAtUnixMs { get; set; }
    public long GuestMs { get; set; }
    public long ObservedMs { get; set; }
    public List<TrafficBucket> Buckets { get; set; } = [];

    /// <summary>Set on a night converted from the history kept before the guest log.</summary>
    public LegacyNightCounts? Legacy { get; set; }

    [JsonIgnore]
    public bool IsOpen => EndedAtUnixMs is null;

    /// <summary>When the night ended, or how far it has been recorded so far.</summary>
    [JsonIgnore]
    public long EndUnixMs => Math.Max(StartedAtUnixMs, EndedAtUnixMs ?? LastSampleAtUnixMs);

    [JsonIgnore]
    public double AverageGuests => ObservedMs <= 0 ? 0 : GuestMs / (double)ObservedMs;
}

/// <summary>The log as it lies in guest_log.json.</summary>
internal sealed class GuestLogFile
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public List<GuestRecord> Guests { get; set; } = [];
    public List<NightRecord> Nights { get; set; } = [];
    public List<VisitRecord> Visits { get; set; } = [];
}

/// <summary>How much of the log a trim takes, or would take.</summary>
internal readonly record struct GuestLogTrim(int Nights, int Visits, int Guests)
{
    public bool Any => Nights > 0 || Visits > 0 || Guests > 0;
}

/// <summary>
/// The managers' visitor log, in memory. Everything that reads or changes it
/// runs on the game's own thread; only the file writes happen elsewhere, from
/// a copy.
/// </summary>
internal sealed class GuestLog
{
    public const int DefaultRetentionDays = 90;
    public static readonly int[] RetentionChoices = [30, 90, 180];

    public Dictionary<string, GuestRecord> Guests { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<NightRecord> Nights { get; } = [];
    public List<VisitRecord> Visits { get; } = [];

    /// <summary>Goes up whenever anything in the log changes, for whoever caches what it says.</summary>
    public int Revision { get; private set; }

    public NightRecord? OpenNight => Nights.LastOrDefault(night => night.IsOpen);

    public void MarkChanged()
        => Revision++;

    public static int NormalizeRetention(int days)
        => RetentionChoices.Contains(days) ? days : DefaultRetentionDays;

    /// <summary>A night's id is the moment it started; moved on by a millisecond if that is taken.</summary>
    public NightRecord StartNight(long startedAtUnixMs)
    {
        var id = startedAtUnixMs;
        while (Nights.Any(night => night.Id == id))
            id++;

        var record = new NightRecord
        {
            Id = id,
            StartedAtUnixMs = startedAtUnixMs,
            LastSampleAtUnixMs = startedAtUnixMs,
        };
        Nights.Add(record);
        MarkChanged();
        return record;
    }

    /// <summary>
    /// Deletes nights that ended before the retention period, their visits, and
    /// everyone left with no visit at all. Someone who keeps coming keeps their
    /// first-seen date, so an old night never turns them back into a new guest.
    /// </summary>
    public GuestLogTrim Trim(DateTimeOffset now, int retentionDays)
    {
        var expired = ExpiredNights(now, retentionDays);
        var visits = Visits.RemoveAll(visit => expired.Contains(visit.NightId));
        var nights = Nights.RemoveAll(night => expired.Contains(night.Id));
        // A visit whose night is not in the log can never be shown, trimmed or exported.
        var kept = Nights.Select(night => night.Id).ToHashSet();
        visits += Visits.RemoveAll(visit => !kept.Contains(visit.NightId));
        var guests = RemoveGuestsWithoutVisits();
        var trim = new GuestLogTrim(nights, visits, guests);
        if (trim.Any)
            MarkChanged();
        return trim;
    }

    /// <summary>What <see cref="Trim"/> would delete, without deleting it.</summary>
    public GuestLogTrim PreviewTrim(DateTimeOffset now, int retentionDays)
    {
        var expired = ExpiredNights(now, retentionDays);
        var remaining = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visits = 0;
        foreach (var visit in Visits)
        {
            if (expired.Contains(visit.NightId))
                visits++;
            else
                remaining.Add(visit.GuestKey);
        }

        return new GuestLogTrim(expired.Count, visits, Guests.Keys.Count(key => !remaining.Contains(key)));
    }

    /// <summary>Deletes someone and every visit of theirs. Nights keep their counts, which name nobody.</summary>
    public bool Forget(string guestKey)
    {
        var known = Guests.Remove(guestKey);
        var visits = Visits.RemoveAll(visit => string.Equals(visit.GuestKey, guestKey, StringComparison.OrdinalIgnoreCase));
        if (!known && visits == 0)
            return false;

        MarkChanged();
        return true;
    }

    public void Clear()
    {
        Guests.Clear();
        Nights.Clear();
        Visits.Clear();
        MarkChanged();
    }

    /// <summary>Deletes one night and its visits, and anyone seen on no other night.</summary>
    public void RemoveNight(NightRecord night)
    {
        Nights.Remove(night);
        Visits.RemoveAll(visit => visit.NightId == night.Id);
        RemoveGuestsWithoutVisits();
        MarkChanged();
    }

    /// <summary>
    /// Takes in the anonymous history the deck kept in its config before the
    /// guest log, as nights with counts and no guests. A session already taken
    /// in is skipped, so a migration that was interrupted can be run again.
    /// </summary>
    public int Import(IEnumerable<NetworkSessionSummary?> history, NetworkSessionCheckpoint? interrupted)
    {
        var imported = 0;
        var known = Nights
            .Where(night => night.Legacy is not null)
            .Select(night => night.StartedAtUnixMs)
            .ToHashSet();
        foreach (var summary in history)
        {
            if (summary is null || summary.StartedAtUnixMs <= 0 || !known.Add(summary.StartedAtUnixMs))
                continue;

            AddLegacyNight(
                summary.StartedAtUnixMs,
                summary.EndedAtUnixMs,
                summary.PeakGuests,
                summary.UniqueGuests,
                summary.AverageGuests,
                summary.WorldsRepresented,
                summary.DataCentersRepresented,
                summary.OccupancyBuckets);
            imported++;
        }

        if (interrupted is { StartedAtUnixMs: > 0, LastSeenAtUnixMs: > 0 } && known.Add(interrupted.StartedAtUnixMs))
        {
            AddLegacyNight(
                interrupted.StartedAtUnixMs,
                interrupted.LastSeenAtUnixMs,
                interrupted.PeakGuests,
                interrupted.UniqueGuests,
                interrupted.OccupancySampleCount <= 0 ? 0 : interrupted.OccupancySampleTotal / (double)interrupted.OccupancySampleCount,
                interrupted.WorldsRepresented,
                interrupted.DataCentersRepresented,
                interrupted.OccupancyBuckets);
            imported++;
        }

        if (imported == 0)
            return 0;

        Nights.Sort((left, right) => left.StartedAtUnixMs.CompareTo(right.StartedAtUnixMs));
        MarkChanged();
        return imported;
    }

    public GuestLogFile ToFile()
        => new()
        {
            Guests = Guests.Values.Select(Copy).ToList(),
            Nights = Nights.Select(Copy).ToList(),
            Visits = Visits.Select(Copy).ToList(),
        };

    public static GuestLog FromFile(GuestLogFile file)
    {
        var log = new GuestLog();
        foreach (var guest in file.Guests ?? [])
        {
            if (guest is not null && !string.IsNullOrWhiteSpace(guest.Key))
                log.Guests[guest.Key] = guest;
        }

        foreach (var night in file.Nights ?? [])
        {
            if (night is null || night.StartedAtUnixMs <= 0 || log.Nights.Any(known => known.Id == night.Id))
                continue;

            night.Buckets = night.Buckets?.Where(bucket => bucket is not null).ToList() ?? [];
            log.Nights.Add(night);
        }

        log.Nights.Sort((left, right) => left.StartedAtUnixMs.CompareTo(right.StartedAtUnixMs));
        foreach (var visit in file.Visits ?? [])
        {
            if (visit is not null && log.Guests.ContainsKey(visit.GuestKey ?? string.Empty))
                log.Visits.Add(visit);
        }

        return log;
    }

    private HashSet<long> ExpiredNights(DateTimeOffset now, int retentionDays)
    {
        var cutoff = now.AddDays(-NormalizeRetention(retentionDays)).ToUnixTimeMilliseconds();
        // A night left open by a crash and never taken up again goes by its last sample.
        return Nights
            .Where(night => night.EndUnixMs < cutoff)
            .Select(night => night.Id)
            .ToHashSet();
    }

    private int RemoveGuestsWithoutVisits()
    {
        var visitors = Visits.Select(visit => visit.GuestKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var gone = Guests.Keys.Where(key => !visitors.Contains(key)).ToList();
        foreach (var key in gone)
            Guests.Remove(key);
        return gone.Count;
    }

    private void AddLegacyNight(
        long startedAt,
        long endedAt,
        int peak,
        int unique,
        double average,
        int worlds,
        int dataCenters,
        IEnumerable<NetworkOccupancyBucket?>? buckets)
    {
        var night = StartNight(startedAt);
        night.EndedAtUnixMs = Math.Max(startedAt, endedAt);
        night.LastSampleAtUnixMs = night.EndedAtUnixMs.Value;
        night.PeakGuests = peak;
        // Those sessions were sampled once a second, so a sample stands for a second.
        night.Buckets = (buckets ?? [])
            .Where(bucket => bucket is { SampleCount: > 0 })
            .Select(bucket => new TrafficBucket
            {
                StartedAtUnixMs = bucket!.StartedAtUnixMs,
                GuestMs = bucket.SampleTotal * 1000,
                ObservedMs = bucket.SampleCount * 1000L,
                PeakGuests = bucket.PeakGuests,
            })
            .ToList();
        night.ObservedMs = night.Buckets.Sum(bucket => bucket.ObservedMs);
        night.GuestMs = night.Buckets.Sum(bucket => bucket.GuestMs);
        if (night.ObservedMs <= 0)
        {
            // Sessions from before the traffic graph have an average and nothing to add it up from.
            night.ObservedMs = Math.Max(1000, night.EndedAtUnixMs.Value - startedAt);
            night.GuestMs = (long)Math.Round(average * night.ObservedMs);
        }

        night.Legacy = new LegacyNightCounts
        {
            UniquePeople = unique,
            Worlds = worlds,
            DataCenters = dataCenters,
        };
    }

    private static GuestRecord Copy(GuestRecord guest)
        => new()
        {
            Key = guest.Key,
            Name = guest.Name,
            World = guest.World,
            DataCenter = guest.DataCenter,
            FirstSeenUnixMs = guest.FirstSeenUnixMs,
            LastSeenUnixMs = guest.LastSeenUnixMs,
        };

    private static VisitRecord Copy(VisitRecord visit)
        => new()
        {
            NightId = visit.NightId,
            GuestKey = visit.GuestKey,
            ArrivedAtUnixMs = visit.ArrivedAtUnixMs,
            LeftAtUnixMs = visit.LeftAtUnixMs,
            IsStaff = visit.IsStaff,
            State = visit.State,
            Area = visit.Area,
        };

    private static NightRecord Copy(NightRecord night)
        => new()
        {
            Id = night.Id,
            StartedAtUnixMs = night.StartedAtUnixMs,
            EndedAtUnixMs = night.EndedAtUnixMs,
            LastSampleAtUnixMs = night.LastSampleAtUnixMs,
            PeakGuests = night.PeakGuests,
            PeakAtUnixMs = night.PeakAtUnixMs,
            GuestMs = night.GuestMs,
            ObservedMs = night.ObservedMs,
            Buckets = night.Buckets
                .Select(bucket => new TrafficBucket
                {
                    StartedAtUnixMs = bucket.StartedAtUnixMs,
                    GuestMs = bucket.GuestMs,
                    ObservedMs = bucket.ObservedMs,
                    PeakGuests = bucket.PeakGuests,
                })
                .ToList(),
            Legacy = night.Legacy is null
                ? null
                : new LegacyNightCounts
                {
                    UniquePeople = night.Legacy.UniquePeople,
                    Worlds = night.Legacy.Worlds,
                    DataCenters = night.Legacy.DataCenters,
                },
        };
}

/// <summary>
/// Reads and writes guest_log.json.
///
/// A write goes to a temporary file that then replaces the log, so a crash
/// leaves either the old log or the new one. Writes are queued from a copy and
/// made one after another on another thread, so a long log never holds up a
/// frame and an older copy never lands on top of a newer one.
/// </summary>
internal sealed class GuestLogStore
{
    public const string FileName = "guest_log.json";

    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(10);

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        // Names are kept readable: the default encoder escapes the apostrophe in "Rhas J'ae".
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string path;
    private readonly Action<Exception>? onError;
    private readonly object queueLock = new();
    private Task queue = Task.CompletedTask;
    private volatile bool lastSaveFailed;

    public GuestLogStore(string path, Action<Exception>? onError = null)
    {
        this.path = path;
        this.onError = onError;
    }

    public bool Exists => File.Exists(path);

    /// <summary>Whether the newest write did not reach the disk and should be made again.</summary>
    public bool LastSaveFailed => lastSaveFailed;

    /// <summary>
    /// Reads the log. A file that cannot be understood is moved aside, never
    /// overwritten. Throws when the file cannot be read or moved at all, or was
    /// written by a newer deck: recording over it would lose it.
    /// </summary>
    public GuestLog Load(out string? notice)
    {
        notice = null;
        Flush();
        if (!File.Exists(path))
            return new GuestLog();

        var bytes = File.ReadAllBytes(path);
        GuestLogFile? file;
        try
        {
            file = JsonSerializer.Deserialize<GuestLogFile>(bytes, JsonOptions);
            if (file is null)
                throw new JsonException("The guest log is empty.");
        }
        catch (JsonException exception)
        {
            var aside = $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            File.Move(path, aside, overwrite: false);
            onError?.Invoke(exception);
            notice = $"The guest log could not be read. It was kept as {Path.GetFileName(aside)} and a new one was started.";
            return new GuestLog();
        }

        if (file.Version > GuestLogFile.CurrentVersion)
            throw new InvalidDataException("The guest log was written by a newer Cyberdeck.");

        return GuestLog.FromFile(file);
    }

    /// <summary>Writes the log now, and throws if it cannot.</summary>
    public void Save(GuestLog log)
    {
        Flush();
        Write(log.ToFile());
        lastSaveFailed = false;
    }

    /// <summary>Writes a copy of the log on another thread, after any write already waiting.</summary>
    public void QueueSave(GuestLog log)
    {
        var copy = log.ToFile();
        lock (queueLock)
        {
            queue = queue.ContinueWith(
                _ =>
                {
                    try
                    {
                        Write(copy);
                        lastSaveFailed = false;
                    }
                    catch (Exception exception)
                    {
                        lastSaveFailed = true;
                        onError?.Invoke(exception);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    /// <summary>Waits for the writes already queued.</summary>
    public bool Flush()
    {
        Task pending;
        lock (queueLock)
            pending = queue;
        return pending.Wait(FlushTimeout);
    }

    private void Write(GuestLogFile file)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var temporaryPath = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, file, JsonOptions);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch
            {
                // Overwritten by the next write.
            }

            throw;
        }
    }
}
