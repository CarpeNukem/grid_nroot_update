using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace GridNrootUpdate;

/// <summary>
/// The managers' visitor log as the plugin runs it: decides whose deck this
/// is, feeds the tracker, and keeps guest_log.json.
///
/// Only a venue manager's character records. The log is read when one logs in
/// and put away when they log out, so a second game client on the same machine
/// never holds an old copy of it. On anybody else's deck no guest is ever
/// looked at; all that happens there is that old data is cleared.
/// </summary>
internal sealed class GuestLogService : IDisposable
{
    private static readonly TimeSpan CheckpointInterval = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan EventSaveInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LoadRetryInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SettledStatsAge = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long a deck keeps the old anonymous history when someone other than
    /// a manager is logged in. A manager may log in on an alt first, and
    /// clearing it there and then would lose what their own deck is about to
    /// convert. A guest's deck has nothing that adds to it any more.
    /// </summary>
    private static readonly TimeSpan OldHistoryGrace = TimeSpan.FromDays(7);

    private readonly PluginConfig config;
    private readonly string directory;
    private readonly Func<IEnumerable<string>> staffCharacterNames;
    private readonly GuestLogStore store;

    private AttendanceTracker? tracker;

    /// <summary>The tracker before a relog, for whoever was forgotten that night.</summary>
    private AttendanceTracker? previousTracker;
    private GuestStats? stats;
    private GuestStats? settledStats;
    private DateTimeOffset settledStatsAt;
    private DateTimeOffset nextLoadAt;
    private DateTimeOffset lastSaveAt;
    private int savedEvents;
    private int savedRevision;
    private long? lastNightId;
    private bool wasPresent;
    private bool tidied;

    public GuestLogService(PluginConfig config, string directory, Func<IEnumerable<string>> staffCharacterNames)
    {
        this.config = config;
        this.directory = directory;
        this.staffCharacterNames = staffCharacterNames;
        store = new GuestLogStore(
            Path.Combine(directory, GuestLogStore.FileName),
            exception => PluginService.Log.Warning(exception, "The guest log file could not be read or written."));
    }

    /// <summary>The tracker while a manager is logged in and the log is loaded; otherwise null.</summary>
    public AttendanceTracker? Tracker => tracker;

    /// <summary>Whether guests are being recorded at this moment.</summary>
    public bool IsRecording => tracker is { IsPresent: true };

    /// <summary>Something the manager should know about the log file, or null.</summary>
    public string? Problem { get; private set; }

    public bool SaveFailed => store.LastSaveFailed;

    /// <summary>The log in figures, worked out again when it has changed: once a second while recording.</summary>
    public GuestStats? Stats
    {
        get
        {
            if (tracker is null)
                return null;
            if (stats is null || stats.Revision != tracker.Log.Revision)
                stats = new GuestStats(tracker.Log, TimeZoneInfo.Local);
            return stats;
        }
    }

    /// <summary>
    /// The same up to ten seconds old, for what is worked out over every night
    /// kept: the history need not be added up again each second.
    /// </summary>
    public GuestStats? SettledStats
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            if (settledStats is not null && tracker is not null &&
                (settledStats.Revision == tracker.Log.Revision || now - settledStatsAt < SettledStatsAge))
                return settledStats;

            settledStats = Stats;
            settledStatsAt = now;
            return settledStats;
        }
    }

    /// <summary>Called once a second on the game's thread, wherever the player is.</summary>
    public void Sample(VenuePresence presence, DateTimeOffset now)
    {
        // The character can outlast the logout by a frame.
        var local = PluginService.ClientState.IsLoggedIn ? NetworkGuestScanner.LocalIdentity() : null;
        if (local is not null && !VenueRoster.IsManager(local))
        {
            Unload();
            TidyOtherDeck(now);
            return;
        }

        // Before the character has loaded nothing says whose deck this is.
        if (local is not null && tracker is null && now >= nextLoadAt)
            Load(now);
        if (tracker is null)
            return;

        IReadOnlyList<AttendancePerson> people = [];
        if (!config.GuestLogEnabled)
            presence = VenuePresence.Elsewhere;
        else if (local is null)
            presence = presence == VenuePresence.Elsewhere ? presence : VenuePresence.Unknown;
        else if (presence == VenuePresence.Confirmed)
            people = NetworkGuestScanner.CaptureAttendance(local, new VenueRoster(staffCharacterNames()));

        tracker.Update(presence, people, now, PluginService.ClientState.TerritoryType);
        if (tracker.Night?.Id != lastNightId)
        {
            lastNightId = tracker.Night?.Id;
            tracker.Log.Trim(now, config.GuestLogRetentionDays);
        }

        var justLeft = wasPresent && !tracker.IsPresent;
        wasPresent = tracker.IsPresent;
        var sinceSave = now - lastSaveAt;
        if (justLeft ||
            (tracker.Events != savedEvents && sinceSave >= EventSaveInterval) ||
            (tracker.Log.Revision != savedRevision && sinceSave >= CheckpointInterval) ||
            (store.LastSaveFailed && sinceSave >= EventSaveInterval))
            Save(now);
    }

    /// <summary>Logged out: the visits close where they stand, and the night waits for the manager to come back.</summary>
    public void OnLogout()
    {
        Unload();
        tidied = false;
    }

    public bool Forget(string key)
    {
        if (tracker is null || !tracker.Forget(key))
            return false;

        settledStats = null;
        Save(DateTimeOffset.UtcNow);
        return true;
    }

    public void ClearAll()
    {
        if (tracker is null)
            return;

        tracker.Clear();
        lastNightId = null;
        settledStats = null;
        Save(DateTimeOffset.UtcNow);
    }

    /// <summary>What keeping the log for this many days would delete now.</summary>
    public GuestLogTrim PreviewRetention(int days)
        => tracker?.Log.PreviewTrim(DateTimeOffset.UtcNow, days) ?? default;

    public void SetRetention(int days)
    {
        config.GuestLogRetentionDays = GuestLog.NormalizeRetention(days);
        config.Save();
        if (tracker is null)
            return;

        var now = DateTimeOffset.UtcNow;
        if (!tracker.Log.Trim(now, config.GuestLogRetentionDays).Any)
            return;

        settledStats = null;
        Save(now);
    }

    /// <summary>Writes nights.csv and visits.csv beside the log and returns their folder. Throws when a file cannot be written.</summary>
    public string Export()
    {
        if (Stats is not { } current)
            throw new InvalidOperationException("The guest log is not loaded.");

        Directory.CreateDirectory(directory);
        // With a byte order mark, so spreadsheets read accented names as UTF-8.
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        File.WriteAllText(Path.Combine(directory, "nights.csv"), current.NightsCsv(), encoding);
        File.WriteAllText(Path.Combine(directory, "visits.csv"), current.VisitsCsv(), encoding);
        return directory;
    }

    public IEnumerable<string> Describe()
    {
        yield return $"local {NetworkGuestScanner.LocalIdentity() ?? "(loading)"}, keep guest log {(config.GuestLogEnabled ? "on" : "off")}, {config.GuestLogRetentionDays} days, file {(store.Exists ? "exists" : "missing")}{(store.LastSaveFailed ? ", LAST SAVE FAILED" : string.Empty)}";
        if (tracker is null)
        {
            yield return "not loaded: no manager is logged in, or the log could not be read";
            yield break;
        }

        var log = tracker.Log;
        yield return $"{log.Nights.Count} nights ({log.Nights.Count(night => night.Legacy is not null)} from before the log), {log.Guests.Count} people, {log.Visits.Count} visits";
        if (tracker.Night is not { } night)
        {
            yield return "no open night";
            yield break;
        }

        yield return $"night {DateTimeOffset.FromUnixTimeMilliseconds(night.StartedAtUnixMs).ToLocalTime():MMM dd HH:mm}, {(tracker.IsPresent ? "present" : "away")}, last sample {DateTimeOffset.FromUnixTimeMilliseconds(night.LastSampleAtUnixMs).ToLocalTime():HH:mm:ss}, {tracker.GuestsNow} guests, {tracker.StaffNow} staff, {tracker.UnwatchedGuests} guests in another part of the venue, {tracker.InterruptedVisits} interrupted, {tracker.GuestsSteppedOut} guests stepped out, peak {night.PeakGuests}, average {night.AverageGuests:0.00}";
        foreach (var visit in tracker.OpenVisits.OrderBy(visit => visit.ArrivedAtUnixMs))
        {
            var unseen = tracker.OutOfSightFor(visit.GuestKey);
            yield return $"{(visit.IsStaff ? "staff" : "guest")} {visit.GuestKey}, territory {visit.Area}, since {DateTimeOffset.FromUnixTimeMilliseconds(visit.ArrivedAtUnixMs).ToLocalTime():HH:mm:ss}{(unseen > TimeSpan.Zero ? $", out of sight {unseen.TotalSeconds:0}s" : string.Empty)}";
        }

        foreach (var visit in tracker.SteppedOutVisits.OrderBy(visit => visit.LeftAtUnixMs))
            yield return $"{(visit.IsStaff ? "staff" : "guest")} {visit.GuestKey}, stepped out, last seen {DateTimeOffset.FromUnixTimeMilliseconds(visit.LeftAtUnixMs).ToLocalTime():HH:mm:ss}";
    }

    public void Dispose()
    {
        Unload();
        if (!store.Flush())
            PluginService.Log.Warning("The guest log was still being written when the plugin closed.");
    }

    private void Load(DateTimeOffset now)
    {
        GuestLog log;
        try
        {
            log = store.Load(out var notice);
            Problem = notice;
            TakeInOldHistory(log, now);
        }
        catch (Exception exception)
        {
            // Recording without the file would overwrite it at the first save.
            nextLoadAt = now + LoadRetryInterval;
            Problem = $"The guest log could not be opened, so nothing is being recorded: {exception.Message}";
            PluginService.Log.Warning(exception, "The guest log could not be opened.");
            return;
        }

        tracker = new AttendanceTracker(log, now, previousTracker);
        previousTracker = null;
        stats = null;
        settledStats = null;
        wasPresent = false;
        lastNightId = tracker.Night?.Id;
        var trimmed = log.Trim(now, config.GuestLogRetentionDays);
        Save(now);
        PluginService.Log.Information(
            "Guest log loaded: {Nights} nights, {Guests} people, {Trimmed} nights past their time deleted.",
            log.Nights.Count,
            log.Guests.Count,
            trimmed.Nights);
    }

    /// <summary>Moves the anonymous history from the config into the log. The file is written before the config is cleared.</summary>
    private void TakeInOldHistory(GuestLog log, DateTimeOffset now)
    {
        if (!HasOldHistory)
            return;

        var imported = log.Import(config.NetworkSessionHistory, config.ActiveNetworkSession);
        log.Trim(now, config.GuestLogRetentionDays);
        store.Save(log);
        ClearOldHistory();
        PluginService.Log.Information("{Count} earlier venue sessions were taken into the guest log.", imported);
    }

    private void TidyOtherDeck(DateTimeOffset now)
    {
        if (tidied)
            return;

        tidied = true;
        if (HasOldHistory)
        {
            var nowMs = now.ToUnixTimeMilliseconds();
            if (config.OldHistoryKeptUntilUnixMs <= 0)
            {
                config.OldHistoryKeptUntilUnixMs = nowMs + (long)OldHistoryGrace.TotalMilliseconds;
                config.Save();
            }

            // Where there is a guest log a manager's login has already taken the history in.
            if (store.Exists || nowMs >= config.OldHistoryKeptUntilUnixMs)
                ClearOldHistory();
        }

        if (!store.Exists)
            return;

        // A manager's alt, or someone who is a manager no longer: names still go when their time is up.
        try
        {
            var log = store.Load(out _);
            if (log.Trim(now, config.GuestLogRetentionDays).Any)
                store.Save(log);
        }
        catch (Exception exception)
        {
            PluginService.Log.Warning(exception, "The guest log could not be trimmed.");
        }
    }

    private bool HasOldHistory
        => config.NetworkSessionHistory is { Count: > 0 } || config.ActiveNetworkSession is not null;

    private void ClearOldHistory()
    {
        config.NetworkSessionHistory = [];
        config.ActiveNetworkSession = null;
        config.OldHistoryKeptUntilUnixMs = 0;
        config.Save();
    }

    private void Unload()
    {
        if (tracker is null)
            return;

        tracker.Leave();
        Save(DateTimeOffset.UtcNow);
        previousTracker = tracker;
        tracker = null;
        stats = null;
        settledStats = null;
        nextLoadAt = default;
        Problem = null;
    }

    private void Save(DateTimeOffset now)
    {
        if (tracker is null)
            return;

        lastSaveAt = now;
        savedEvents = tracker.Events;
        savedRevision = tracker.Log.Revision;
        store.QueueSave(tracker.Log);
    }
}
