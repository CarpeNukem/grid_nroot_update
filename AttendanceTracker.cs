using System;
using System.Collections.Generic;
using System.Linq;

namespace GridNrootUpdate;

internal enum VenuePresence
{
    Unknown,
    Confirmed,
    Elsewhere,
}

/// <summary>Someone in sight at the venue, as the scanner hands them over each second.</summary>
internal sealed record AttendancePerson(string Key, string Name, string World, string DataCenter, bool IsStaff);

/// <summary>
/// Whether the player is at the venue, for the parts of the deck every guest
/// uses: staff requests and tarot requests.
///
/// It outlasts a loading screen or address data that is briefly unavailable,
/// and ends at once when the address says somewhere else. Nothing is recorded
/// by it.
/// </summary>
internal sealed class VenuePresenceLatch
{
    public static readonly TimeSpan GracePeriod = TimeSpan.FromMinutes(2);

    private DateTimeOffset? lastConfirmedAt;

    public bool IsAtVenue { get; private set; }

    public void Update(VenuePresence presence, DateTimeOffset now)
    {
        switch (presence)
        {
            case VenuePresence.Confirmed:
                lastConfirmedAt = now;
                IsAtVenue = true;
                break;
            case VenuePresence.Elsewhere:
                Reset();
                break;
            default:
                if (lastConfirmedAt is null || now - lastConfirmedAt >= GracePeriod)
                    Reset();
                break;
        }
    }

    public void Reset()
    {
        lastConfirmedAt = null;
        IsAtVenue = false;
    }
}

/// <summary>
/// Who counts as staff: the venue's managers and everyone whose character is
/// on the staff roster. Everybody else is a guest.
/// </summary>
internal sealed class VenueRoster
{
    public static readonly IReadOnlyCollection<string> ManagerIdentities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Carpe Nukem@Raiden",
        "Rhas J'ae@Raiden",
        "Sketch Nine@Raiden",
    };

    private readonly HashSet<string> staff;

    public VenueRoster(IEnumerable<string?> staffCharacterNames)
    {
        staff = staffCharacterNames
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => Normalize(name!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsManager(string? key)
        => key is not null && ManagerIdentities.Contains(Normalize(key), StringComparer.OrdinalIgnoreCase);

    public bool IsStaff(string key)
        => IsManager(key) || staff.Contains(Normalize(key));

    /// <summary>The roster is typed by hand: spaces around the name, the @ or the world, and a typographic apostrophe, are not a different person.</summary>
    private static string Normalize(string name)
        => string.Join('@', name.Replace('’', '\'').Split('@', StringSplitOptions.TrimEntries));
}

/// <summary>
/// Turns what the scanner sees each second into nights and visits.
///
/// Someone out of sight for three minutes no longer counts as here. Only time
/// the manager was there to see counts as out of sight: a loading screen stops
/// the clock, and when the manager leaves, every visit is interrupted rather
/// than over, and carries on if the manager comes back within the night and the
/// person is still there.
///
/// Whoever is missed like that may only have stepped out, so their visit waits:
/// back within fifteen minutes of being last seen, it is the same visit, and
/// otherwise it ended when they were last seen. Those fifteen minutes run by
/// the clock, whatever the manager does meanwhile, so a longer absence is never
/// taken for part of a stay.
///
/// The venue is more than one place: from the yard nobody inside can be seen,
/// and the other way round. While the manager is in one part, whoever was last
/// seen in another stays, uninterrupted for half an hour; whether they left is
/// decided by looking there again.
///
/// A night carries on if the manager is back within thirty minutes, and
/// otherwise ends at its last sample. The open night is part of the log, so a
/// relog, a crash or a plugin reload is no different from stepping out.
/// </summary>
internal sealed class AttendanceTracker
{
    public static readonly TimeSpan OutOfSightLimit = TimeSpan.FromMinutes(3);

    /// <summary>How long after being last seen someone no longer counted as here can be back on the same visit.</summary>
    public static readonly TimeSpan StepOutLimit = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan NightGap = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan MaximumSampleWeight = TimeSpan.FromSeconds(5);

    /// <summary>How long someone in a part of the venue the manager is not in is still taken to be there.</summary>
    public static readonly TimeSpan UnwatchedLimit = TimeSpan.FromMinutes(30);

    /// <summary>What everyone gets, at the least, to come into sight when the manager walks in.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(30);

    /// <summary>A look round the empty house is not a night.</summary>
    public static readonly TimeSpan ShortestEmptyNight = TimeSpan.FromMinutes(10);

    private readonly Dictionary<string, OpenVisit> open = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, InterruptedVisit> interrupted = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, VisitRecord> steppedOut = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> forgottenTonight = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null right after a return or a loading screen: the time before it was not observed.</summary>
    private long? previousSampleAt;

    /// <summary>The part of the venue the manager is in; zero when not known.</summary>
    private uint currentArea;
    private NightRecord? night;

    /// <param name="previous">The tracker this one takes over from after a relog, so whoever was forgotten tonight stays forgotten.</param>
    public AttendanceTracker(GuestLog log, DateTimeOffset now, AttendanceTracker? previous = null)
    {
        Log = log;
        ResumeOpenNight(now.ToUnixTimeMilliseconds());
        if (night is not null && previous?.night?.Id == night.Id)
            forgottenTonight.UnionWith(previous.forgottenTonight);
    }

    public GuestLog Log { get; }

    /// <summary>The night still open, whether or not the manager is at the venue this moment.</summary>
    public NightRecord? Night => night;

    /// <summary>Whether the manager is at the venue and being sampled, loading screens included.</summary>
    public bool IsPresent { get; private set; }

    public int GuestsNow => open.Values.Count(entry => !entry.Visit.IsStaff);

    public int StaffNow => open.Values.Count(entry => entry.Visit.IsStaff);

    public int InterruptedVisits => interrupted.Count;

    /// <summary>Guests not counted as here who would still be on the same visit if they came back now.</summary>
    public int GuestsSteppedOut => steppedOut.Values.Count(visit => !visit.IsStaff);

    /// <summary>The visits behind <see cref="GuestsSteppedOut"/>, and the staff's.</summary>
    public IEnumerable<VisitRecord> SteppedOutVisits => steppedOut.Values;

    /// <summary>Guests counted as here who were last seen in a part of the venue the manager is not in.</summary>
    public int UnwatchedGuests => open.Values.Count(entry => !entry.Visit.IsStaff && !IsWatched(entry.Visit));

    /// <summary>Whether someone here was last seen in a part of the venue the manager is not in.</summary>
    public bool IsUnwatched(string key)
        => open.TryGetValue(key, out var entry) && !IsWatched(entry.Visit);

    public IEnumerable<VisitRecord> OpenVisits => open.Values.Select(entry => entry.Visit);

    /// <summary>How long someone present has been out of sight, zero while in sight.</summary>
    public TimeSpan OutOfSightFor(string key)
        => open.TryGetValue(key, out var entry) ? TimeSpan.FromMilliseconds(entry.UnseenMs) : TimeSpan.Zero;

    /// <summary>What changed beyond the passing of time: an arrival, a departure, a night. Worth saving soon.</summary>
    public int Events { get; private set; }

    /// <param name="area">The part of the venue the manager is in, by territory; zero when not known.</param>
    public void Update(VenuePresence presence, IReadOnlyList<AttendancePerson> people, DateTimeOffset now, uint area = 0)
    {
        var nowMs = now.ToUnixTimeMilliseconds();
        if (night is not null && IsPastNightGap(night, nowMs))
            CloseNight();

        if (presence == VenuePresence.Confirmed)
        {
            Observe(people, nowMs, area);
            return;
        }

        previousSampleAt = null;
        if (IsPresent &&
            (presence == VenuePresence.Elsewhere ||
             night is null ||
             nowMs - night.LastSampleAtUnixMs >= VenuePresenceLatch.GracePeriod.TotalMilliseconds))
            Leave();
    }

    /// <summary>The manager left, logged out or stopped recording. The night waits for them; the visits close at the last sight of each guest.</summary>
    public void Leave()
    {
        previousSampleAt = null;
        if (!IsPresent)
            return;

        IsPresent = false;
        foreach (var (key, entry) in open)
            Interrupt(key, entry.Visit);
        open.Clear();
        Changed();
    }

    /// <summary>
    /// Deletes someone from the log. If they are at the venue now they are not
    /// put straight back: nothing more of theirs is recorded tonight.
    /// </summary>
    public bool Forget(string key)
    {
        open.Remove(key);
        interrupted.Remove(key);
        steppedOut.Remove(key);
        if (night is not null)
            forgottenTonight.Add(key);
        var forgotten = Log.Forget(key);
        Events++;
        return forgotten;
    }

    /// <summary>Empties the log, the open night included; if the manager is at the venue a new night starts with the next sample.</summary>
    public void Clear()
    {
        open.Clear();
        interrupted.Clear();
        steppedOut.Clear();
        forgottenTonight.Clear();
        previousSampleAt = null;
        night = null;
        IsPresent = false;
        Log.Clear();
        Events++;
    }

    private void Observe(IReadOnlyList<AttendancePerson> people, long nowMs, uint area)
    {
        if (night is null)
        {
            night = Log.StartNight(nowMs);
            Events++;
        }

        if (!IsPresent)
        {
            IsPresent = true;
            previousSampleAt = null;
            currentArea = area;
            foreach (var entry in interrupted.Values)
                entry.ObservedMs = 0;
            Events++;
        }
        else if (area != currentArea)
        {
            Enter(area);
        }

        var weight = previousSampleAt is { } previous
            ? Math.Clamp(nowMs - previous, 0, (long)MaximumSampleWeight.TotalMilliseconds)
            : 0;
        previousSampleAt = nowMs;

        // Before anyone is seen: back too late is a visit of its own.
        foreach (var (key, visit) in steppedOut.ToArray())
        {
            if (!IsPastStepOut(visit, nowMs))
                continue;

            Close(visit);
            steppedOut.Remove(key);
            Events++;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var person in people)
        {
            if (string.IsNullOrWhiteSpace(person.Key) ||
                forgottenTonight.Contains(person.Key) ||
                !seen.Add(person.Key))
                continue;

            See(person, night, nowMs);
        }

        foreach (var (key, entry) in open.ToArray())
        {
            if (seen.Contains(key))
                continue;

            if (!IsWatched(entry.Visit))
            {
                entry.UnwatchedMs += weight;
                if (entry.UnwatchedMs <= UnwatchedLimit.TotalMilliseconds)
                    continue;

                // Too long to go on counting them, but they may still be there.
                Interrupt(key, entry.Visit);
                open.Remove(key);
                Events++;
                continue;
            }

            entry.UnwatchedMs = 0;
            entry.UnseenMs += weight;
            if (entry.UnseenMs <= OutOfSightLimit.TotalMilliseconds)
                continue;

            StepOut(key, entry.Visit, nowMs);
            open.Remove(key);
            Events++;
        }

        foreach (var (key, entry) in interrupted.ToArray())
        {
            if (!IsWatched(entry.Visit))
                continue;

            // Whoever is still here has had time to come into sight since the
            // manager got back; the rest went out while nobody was watching.
            entry.ObservedMs += weight;
            if (entry.ObservedMs <= OutOfSightLimit.TotalMilliseconds)
                continue;

            StepOut(key, entry.Visit, nowMs);
            interrupted.Remove(key);
            Events++;
        }

        CountSample(night, GuestsNow, weight, nowMs);
        Log.MarkChanged();
    }

    /// <summary>
    /// The manager walked from one part of the venue into another. The time in
    /// between was not observed, and nobody is out of sight for longer than
    /// leaves them a moment to appear.
    /// </summary>
    private void Enter(uint area)
    {
        currentArea = area;
        previousSampleAt = null;
        var longest = (long)(OutOfSightLimit - SettleTime).TotalMilliseconds;
        foreach (var entry in open.Values.Where(entry => IsWatched(entry.Visit)))
            entry.UnseenMs = Math.Min(entry.UnseenMs, longest);
        foreach (var entry in interrupted.Values.Where(entry => IsWatched(entry.Visit)))
            entry.ObservedMs = Math.Min(entry.ObservedMs, longest);
    }

    private bool IsWatched(VisitRecord visit)
        => visit.Area == 0 || currentArea == 0 || visit.Area == currentArea;

    private void Interrupt(string key, VisitRecord visit)
    {
        visit.State = VisitState.Interrupted;
        interrupted[key] = new InterruptedVisit(visit);
    }

    /// <summary>Missed: not counted from here on, and over unless they are back soon.</summary>
    private void StepOut(string key, VisitRecord visit, long nowMs)
    {
        if (IsPastStepOut(visit, nowMs))
        {
            Close(visit);
            return;
        }

        visit.State = VisitState.SteppedOut;
        steppedOut[key] = visit;
    }

    private static bool IsPastStepOut(VisitRecord visit, long nowMs)
        => nowMs - visit.LeftAtUnixMs > StepOutLimit.TotalMilliseconds;

    private static void Close(VisitRecord visit)
    {
        visit.State = VisitState.Closed;
        visit.Area = 0;
    }

    private void See(AttendancePerson person, NightRecord current, long nowMs)
    {
        if (!Log.Guests.TryGetValue(person.Key, out var guest))
        {
            guest = new GuestRecord { Key = person.Key, FirstSeenUnixMs = nowMs };
            Log.Guests[person.Key] = guest;
        }

        guest.Name = person.Name;
        guest.World = person.World;
        guest.DataCenter = person.DataCenter;
        guest.LastSeenUnixMs = Math.Max(guest.LastSeenUnixMs, nowMs);

        if (open.TryGetValue(person.Key, out var entry))
        {
            entry.UnseenMs = 0;
            entry.UnwatchedMs = 0;
        }
        else
        {
            VisitRecord? visit;
            if (interrupted.Remove(person.Key, out var waiting))
            {
                visit = waiting.Visit;
                visit.State = VisitState.Open;
            }
            else if (steppedOut.Remove(person.Key, out visit))
            {
                visit.State = VisitState.Open;
            }
            else
            {
                visit = new VisitRecord
                {
                    NightId = current.Id,
                    GuestKey = person.Key,
                    ArrivedAtUnixMs = nowMs,
                    State = VisitState.Open,
                };
                Log.Visits.Add(visit);
            }

            entry = new OpenVisit(visit);
            open[person.Key] = entry;
            Events++;
        }

        entry.Visit.LeftAtUnixMs = Math.Max(entry.Visit.ArrivedAtUnixMs, nowMs);
        entry.Visit.Area = currentArea;
        // The relay's roster can arrive after the first sample.
        entry.Visit.IsStaff = person.IsStaff;
    }

    private static void CountSample(NightRecord current, int guests, long weight, long nowMs)
    {
        current.LastSampleAtUnixMs = nowMs;
        current.GuestMs += guests * weight;
        current.ObservedMs += weight;
        if (guests > current.PeakGuests)
        {
            current.PeakGuests = guests;
            current.PeakAtUnixMs = nowMs;
        }

        var bucketStart = nowMs / TrafficBucket.DurationMs * TrafficBucket.DurationMs;
        var bucket = current.Buckets.LastOrDefault();
        if (bucket is null || bucket.StartedAtUnixMs != bucketStart)
        {
            bucket = new TrafficBucket { StartedAtUnixMs = bucketStart };
            current.Buckets.Add(bucket);
        }

        bucket.GuestMs += guests * weight;
        bucket.ObservedMs += weight;
        bucket.PeakGuests = Math.Max(bucket.PeakGuests, guests);
    }

    private void ResumeOpenNight(long nowMs)
    {
        var openNights = Log.Nights.Where(record => record.IsOpen).ToList();
        foreach (var record in openNights)
        {
            // Only the newest can still be going, and only if it was sampled recently.
            if (record == openNights[^1] && !IsPastNightGap(record, nowMs))
                night = record;
            else
                EndNight(record);
        }

        foreach (var visit in Log.Visits.Where(visit => visit.State != VisitState.Closed))
        {
            if (night is null || visit.NightId != night.Id)
                Close(visit);
            else if (visit.State == VisitState.SteppedOut)
                steppedOut[visit.GuestKey] = visit;
            else
                // A crash leaves visits open; what comes after it is a return like any other.
                Interrupt(visit.GuestKey, visit);
        }

        Log.MarkChanged();
    }

    private void CloseNight()
    {
        if (night is null)
            return;

        foreach (var entry in open.Values)
            Close(entry.Visit);
        foreach (var entry in interrupted.Values)
            Close(entry.Visit);
        foreach (var visit in steppedOut.Values)
            Close(visit);
        open.Clear();
        interrupted.Clear();
        steppedOut.Clear();
        EndNight(night);
        night = null;
        IsPresent = false;
        previousSampleAt = null;
        forgottenTonight.Clear();
        Changed();
    }

    private void EndNight(NightRecord record)
    {
        record.EndedAtUnixMs = record.EndUnixMs;
        var length = record.EndedAtUnixMs.Value - record.StartedAtUnixMs;
        if (record.PeakGuests == 0 &&
            length < ShortestEmptyNight.TotalMilliseconds &&
            Log.Visits.All(visit => visit.NightId != record.Id))
            Log.RemoveNight(record);
    }

    private void Changed()
    {
        Events++;
        Log.MarkChanged();
    }

    private static bool IsPastNightGap(NightRecord record, long nowMs)
        => Math.Abs(nowMs - record.LastSampleAtUnixMs) > NightGap.TotalMilliseconds;

    private sealed class OpenVisit(VisitRecord visit)
    {
        public VisitRecord Visit { get; } = visit;
        public long UnseenMs { get; set; }

        /// <summary>How long the manager has been in another part of the venue than this person.</summary>
        public long UnwatchedMs { get; set; }
    }

    private sealed class InterruptedVisit(VisitRecord visit)
    {
        public VisitRecord Visit { get; } = visit;

        /// <summary>How long the manager has been back where this person was, without seeing them.</summary>
        public long ObservedMs { get; set; }
    }
}
