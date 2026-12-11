using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace GridNrootUpdate;

/// <summary>A night in figures. What a night from before the guest log cannot say is null.</summary>
internal sealed record NightSummary(
    NightRecord Night,
    DateTimeOffset Opened,
    DateTimeOffset Closed,
    int Unique,
    int? New,
    int Peak,
    DateTimeOffset? PeakAt,
    double Average,
    TimeSpan? MedianStay,
    int? Stayed30,
    int? Stayed60,
    IReadOnlyList<string> Staff,
    int Worlds,
    int DataCenters)
{
    public bool IsLegacy => Night.Legacy is not null;

    public bool IsOpen => Night.IsOpen;

    public TimeSpan Length => Closed - Opened;
}

/// <summary>One guest's part of one night; several visits are one line.</summary>
internal sealed record NightGuest(
    string Key,
    string Name,
    string World,
    string DataCenter,
    DateTimeOffset Arrived,
    DateTimeOffset Left,
    TimeSpan Stay,
    int Visits,
    bool IsNew,
    bool IsHere);

/// <summary>Someone at the venue now.</summary>
internal sealed record LiveGuest(
    string Key,
    string Name,
    string World,
    DateTimeOffset Arrived,
    TimeSpan Here,
    bool IsStaff,
    bool IsNew,
    int NightNumber);

/// <summary>Someone across every night kept.</summary>
internal sealed record GuestTotals(
    string Key,
    string Name,
    string World,
    string DataCenter,
    int Nights,
    TimeSpan Total,
    TimeSpan AverageStay,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen,
    bool IsStaff);

internal sealed record GuestVisit(DateTimeOffset Arrived, DateTimeOffset Left, TimeSpan Stay, bool IsStaff, bool IsHere);

internal sealed record GuestProfile(
    GuestTotals Totals,
    TimeSpan UsualArrival,
    DayOfWeek UsualDay,
    int UsualDayNights,
    IReadOnlyList<GuestVisit> Visits);

/// <summary>One hour of one weekday, over every night kept.</summary>
internal readonly record struct HeatCell(long GuestMs, long ObservedMs, int Peak)
{
    public bool IsObserved => ObservedMs > 0;

    public double Average => ObservedMs <= 0 ? 0 : GuestMs / (double)ObservedMs;
}

internal sealed record BusyTime(DayOfWeek Day, int Hour, double Average, int Peak);

internal sealed record NightTrend(NightSummary Summary, double? ReturnRate);

/// <summary>
/// One bar of a night's graphs: its traffic and its arrivals. A window in which
/// no manager was there to see is not observed, which is not the same as empty.
/// </summary>
internal sealed record NightWindow(DateTimeOffset Started, TimeSpan Length, bool IsObserved, double Average, int Peak, int Arrivals);

internal readonly record struct NamedCount(string Name, int Count);

/// <summary>
/// Everything the deck shows about the guest log, worked out from one state of
/// it. Guests only, unless it says staff. Build a new one when
/// <see cref="GuestLog.Revision"/> has moved on.
/// </summary>
internal sealed class GuestStats
{
    private const string UnknownWorld = "Unknown World";
    private const string UnknownDataCenter = "Unknown DC";
    private const int MinutesPerDay = 24 * 60;

    /// <summary>A minute's glimpse of an hour says nothing about how busy it is.</summary>
    private const long ShortestBusyObservationMs = 10 * 60 * 1000;

    private readonly GuestLog log;
    private readonly TimeZoneInfo zone;
    private readonly Dictionary<long, NightRecord> nights;
    private readonly ILookup<long, VisitRecord> visitsByNight;
    private readonly ILookup<string, VisitRecord> visitsByGuest;
    private readonly Dictionary<long, NightSummary> summaries = [];
    private IReadOnlyList<GuestTotals>? everyone;

    public GuestStats(GuestLog log, TimeZoneInfo zone)
    {
        this.log = log;
        this.zone = zone;
        Revision = log.Revision;
        nights = log.Nights.ToDictionary(night => night.Id);
        visitsByNight = log.Visits.ToLookup(visit => visit.NightId);
        visitsByGuest = log.Visits.ToLookup(visit => visit.GuestKey, StringComparer.OrdinalIgnoreCase);
    }

    public int Revision { get; }

    public bool HasLegacyNights => log.Nights.Any(night => night.Legacy is not null);

    /// <summary>Monday first.</summary>
    public static int DayIndex(DayOfWeek day)
        => ((int)day + 6) % 7;

    public static DayOfWeek DayAt(int index)
        => (DayOfWeek)((index + 1) % 7);

    public DateTimeOffset Local(long unixMs)
        => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(unixMs), zone);

    // ---- nights ----------------------------------------------------------

    /// <summary>Newest first.</summary>
    public IReadOnlyList<NightSummary> Nights()
        => log.Nights
            .OrderByDescending(night => night.StartedAtUnixMs)
            .Select(Summarize)
            .ToList();

    public NightRecord? Night(long id)
        => nights.GetValueOrDefault(id);

    public NightSummary Summarize(NightRecord night)
    {
        if (summaries.TryGetValue(night.Id, out var known))
            return known;

        var summary = night.Legacy is { } legacy
            ? new NightSummary(
                night,
                Local(night.StartedAtUnixMs),
                Local(night.EndUnixMs),
                legacy.UniquePeople,
                null,
                night.PeakGuests,
                null,
                night.AverageGuests,
                null,
                null,
                null,
                [],
                legacy.Worlds,
                legacy.DataCenters)
            : SummarizeNamed(night);
        summaries[night.Id] = summary;
        return summary;
    }

    /// <summary>The night's guests in order of arrival.</summary>
    public IReadOnlyList<NightGuest> NightGuests(NightRecord night)
        => visitsByNight[night.Id]
            .Where(visit => !visit.IsStaff && log.Guests.ContainsKey(visit.GuestKey))
            .GroupBy(visit => visit.GuestKey, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var guest = log.Guests[group.Key];
                return new NightGuest(
                    guest.Key,
                    guest.Name,
                    guest.World,
                    guest.DataCenter,
                    Local(group.Min(visit => visit.ArrivedAtUnixMs)),
                    Local(group.Max(visit => visit.LeftAtUnixMs)),
                    TimeSpan.FromMilliseconds(group.Sum(visit => visit.DurationMs)),
                    group.Count(),
                    IsNewOn(guest, night),
                    group.Any(visit => visit.State == VisitState.Open));
            })
            .OrderBy(guest => guest.Arrived)
            .ThenBy(guest => guest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// The whole night in equal windows: ten minutes each, or longer when it
    /// would otherwise take more than <paramref name="maximum"/> of them.
    /// </summary>
    public IReadOnlyList<NightWindow> Windows(NightRecord night, int maximum)
    {
        var arrivals = visitsByNight[night.Id]
            .Where(visit => !visit.IsStaff)
            .Select(visit => visit.ArrivedAtUnixMs)
            .ToList();
        var moments = night.Buckets.Select(bucket => bucket.StartedAtUnixMs).Concat(arrivals).ToList();
        if (moments.Count == 0)
            return [];

        var first = moments.Min();
        var last = moments.Max();
        var length = TrafficBucket.DurationMs;
        foreach (var factor in new[] { 1, 2, 3, 6, 12, 24, 48, 144 })
        {
            length = TrafficBucket.DurationMs * factor;
            if ((last / length) - (first / length) < maximum)
                break;
        }

        var traffic = night.Buckets.ToLookup(bucket => bucket.StartedAtUnixMs / length);
        var arrived = arrivals.CountBy(moment => moment / length).ToDictionary();
        var windows = new List<NightWindow>();
        for (var slot = first / length; slot <= last / length; slot++)
        {
            var observedMs = traffic[slot].Sum(bucket => bucket.ObservedMs);
            windows.Add(new NightWindow(
                Local(slot * length),
                TimeSpan.FromMilliseconds(length),
                observedMs > 0,
                observedMs <= 0 ? 0 : traffic[slot].Sum(bucket => bucket.GuestMs) / (double)observedMs,
                traffic[slot].Select(bucket => bucket.PeakGuests).DefaultIfEmpty().Max(),
                arrived.GetValueOrDefault(slot)));
        }

        return windows;
    }

    public IReadOnlyList<NamedCount> NightWorlds(NightRecord night)
        => CountBy(NightGuests(night).Select(guest => guest.World), UnknownWorld);

    public IReadOnlyList<NamedCount> NightDataCenters(NightRecord night)
        => CountBy(NightGuests(night).Select(guest => guest.DataCenter), UnknownDataCenter);

    // ---- live ------------------------------------------------------------

    /// <summary>Everyone with an open visit, guests before staff, longest here first.</summary>
    public IReadOnlyList<LiveGuest> Live(AttendanceTracker tracker)
    {
        if (tracker.Night is not { } night)
            return [];

        return tracker.OpenVisits
            .Where(visit => log.Guests.ContainsKey(visit.GuestKey))
            .Select(visit =>
            {
                var guest = log.Guests[visit.GuestKey];
                return new LiveGuest(
                    guest.Key,
                    guest.Name,
                    guest.World,
                    Local(visit.ArrivedAtUnixMs),
                    // Someone in another part of the venue is here too, though last seen a while ago.
                    TimeSpan.FromMilliseconds(Math.Max(visit.DurationMs, night.LastSampleAtUnixMs - visit.ArrivedAtUnixMs)),
                    visit.IsStaff,
                    IsNewOn(guest, night),
                    visitsByGuest[guest.Key].Where(entry => !entry.IsStaff).Select(entry => entry.NightId).Distinct().Count());
            })
            .OrderBy(guest => guest.IsStaff)
            .ThenBy(guest => guest.Arrived)
            .ThenBy(guest => guest.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---- guests ----------------------------------------------------------

    /// <summary>Every guest, by name.</summary>
    public IReadOnlyList<GuestTotals> Guests()
        => Everyone().Where(guest => !guest.IsStaff).ToList();

    /// <summary>
    /// Guests whose name or world contains the text. Someone searched for by
    /// name is found even if they are staff, and marked as such; without a
    /// search only guests are listed.
    /// </summary>
    public IReadOnlyList<GuestTotals> Search(string? query)
    {
        var text = Plain(query);
        return text.Length == 0
            ? Guests()
            : Everyone()
                .Where(guest => Plain(guest.Name).Contains(text, StringComparison.OrdinalIgnoreCase) ||
                                Plain(guest.World).Contains(text, StringComparison.OrdinalIgnoreCase) ||
                                Plain(guest.Key).Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToList();
    }

    public GuestProfile? Profile(string key)
    {
        var totals = Everyone().FirstOrDefault(guest => string.Equals(guest.Key, key, StringComparison.OrdinalIgnoreCase));
        if (totals is null)
            return null;

        var visits = visitsByGuest[key].Where(visit => nights.ContainsKey(visit.NightId)).ToList();
        var attended = visits
            .Where(visit => visit.IsStaff == totals.IsStaff)
            .GroupBy(visit => visit.NightId)
            .ToList();
        var arrivals = attended
            .Select(group => Local(group.Min(visit => visit.ArrivedAtUnixMs)).TimeOfDay)
            .ToList();
        // A night that runs past midnight still belongs to the day it began.
        var usualDay = attended
            .Select(group => nights[group.Key])
            .GroupBy(night => Local(night.StartedAtUnixMs).DayOfWeek)
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => group.Max(night => night.StartedAtUnixMs))
            .First();

        return new GuestProfile(
            totals,
            UsualTimeOfDay(arrivals),
            usualDay.Key,
            usualDay.Count(),
            visits
                .OrderByDescending(visit => visit.ArrivedAtUnixMs)
                .Select(visit => new GuestVisit(
                    Local(visit.ArrivedAtUnixMs),
                    Local(visit.LeftAtUnixMs),
                    TimeSpan.FromMilliseconds(visit.DurationMs),
                    visit.IsStaff,
                    visit.State == VisitState.Open))
                .ToList());
    }

    // ---- trends ----------------------------------------------------------

    /// <summary>Average guests by weekday (Monday first) and hour, on the venue clock of this machine.</summary>
    public HeatCell[,] Heatmap(bool includeLegacy)
    {
        var cells = new HeatCell[7, 24];
        foreach (var bucket in log.Nights
                     .Where(night => includeLegacy || night.Legacy is null)
                     .SelectMany(night => night.Buckets))
        {
            var started = Local(bucket.StartedAtUnixMs);
            ref var cell = ref cells[DayIndex(started.DayOfWeek), started.Hour];
            cell = new HeatCell(
                cell.GuestMs + bucket.GuestMs,
                cell.ObservedMs + bucket.ObservedMs,
                Math.Max(cell.Peak, bucket.PeakGuests));
        }

        return cells;
    }

    public IReadOnlyList<BusyTime> BusiestTimes(bool includeLegacy, int count)
    {
        var cells = Heatmap(includeLegacy);
        var busy = new List<BusyTime>();
        for (var day = 0; day < 7; day++)
        {
            for (var hour = 0; hour < 24; hour++)
            {
                var cell = cells[day, hour];
                if (cell.ObservedMs >= ShortestBusyObservationMs && cell.GuestMs > 0)
                    busy.Add(new BusyTime(DayAt(day), hour, cell.Average, cell.Peak));
            }
        }

        return busy
            .OrderByDescending(time => time.Average)
            .ThenByDescending(time => time.Peak)
            .Take(count)
            .ToList();
    }

    /// <summary>Night by night, oldest first. Nights from before the guest log have only their unique count.</summary>
    public IReadOnlyList<NightTrend> Trend(bool includeLegacy)
    {
        var points = new List<NightTrend>();
        var anyEarlierGuests = false;
        foreach (var night in log.Nights
                     .Where(night => includeLegacy || night.Legacy is null)
                     .OrderBy(night => night.StartedAtUnixMs))
        {
            var summary = Summarize(night);
            double? returnRate = null;
            if (summary.New is { } newGuests && summary.Unique > 0)
            {
                var returning = summary.Unique - newGuests;
                // On the first night of the log everyone is new, which says nothing about returning.
                if (anyEarlierGuests || returning > 0)
                    returnRate = returning / (double)summary.Unique;
                anyEarlierGuests = true;
            }

            points.Add(new NightTrend(summary, returnRate));
        }

        return points;
    }

    public IReadOnlyList<NamedCount> TopWorlds(int count)
        => CountBy(Guests().Select(guest => guest.World), UnknownWorld).Take(count).ToList();

    public IReadOnlyList<NamedCount> TopDataCenters(int count)
        => CountBy(Guests().Select(guest => guest.DataCenter), UnknownDataCenter).Take(count).ToList();

    public IReadOnlyList<GuestTotals> RegularsByNights(int count)
        => Guests()
            .Where(guest => guest.Nights > 1)
            .OrderByDescending(guest => guest.Nights)
            .ThenByDescending(guest => guest.Total)
            .Take(count)
            .ToList();

    public IReadOnlyList<GuestTotals> RegularsByTime(int count)
        => Guests()
            .Where(guest => guest.Total > TimeSpan.Zero)
            .OrderByDescending(guest => guest.Total)
            .ThenByDescending(guest => guest.Nights)
            .Take(count)
            .ToList();

    // ---- export ----------------------------------------------------------

    public string NightsCsv()
    {
        var csv = new StringBuilder();
        csv.AppendLine("date,opened,closed,minutes,unique_guests,new_guests,peak_guests,peak_at,average_guests,median_stay_minutes,stayed_30_minutes,stayed_60_minutes,staff,staff_names,worlds,data_centers,source");
        foreach (var summary in Nights().Reverse())
        {
            AppendRow(
                csv,
                Date(summary.Opened),
                Moment(summary.Opened),
                summary.IsOpen ? string.Empty : Moment(summary.Closed),
                Minutes(summary.Length),
                summary.Unique.ToString(CultureInfo.InvariantCulture),
                Optional(summary.New),
                summary.Peak.ToString(CultureInfo.InvariantCulture),
                summary.PeakAt is { } peakAt ? Moment(peakAt) : string.Empty,
                summary.Average.ToString("0.00", CultureInfo.InvariantCulture),
                summary.MedianStay is { } median ? Minutes(median) : string.Empty,
                Optional(summary.Stayed30),
                Optional(summary.Stayed60),
                summary.IsLegacy ? string.Empty : summary.Staff.Count.ToString(CultureInfo.InvariantCulture),
                string.Join("; ", summary.Staff),
                summary.Worlds.ToString(CultureInfo.InvariantCulture),
                summary.DataCenters.ToString(CultureInfo.InvariantCulture),
                summary.IsLegacy ? "before guest log (counts include staff and the manager)" : "guest log");
        }

        return csv.ToString();
    }

    public string VisitsCsv()
    {
        var csv = new StringBuilder();
        csv.AppendLine("night,name,world,data_center,arrived,left,minutes,role,here_now");
        foreach (var visit in log.Visits.OrderBy(visit => visit.ArrivedAtUnixMs))
        {
            if (!nights.TryGetValue(visit.NightId, out var night) || !log.Guests.TryGetValue(visit.GuestKey, out var guest))
                continue;

            AppendRow(
                csv,
                Date(Local(night.StartedAtUnixMs)),
                guest.Name,
                guest.World,
                guest.DataCenter,
                Moment(Local(visit.ArrivedAtUnixMs)),
                Moment(Local(visit.LeftAtUnixMs)),
                Minutes(TimeSpan.FromMilliseconds(visit.DurationMs)),
                visit.IsStaff ? "staff" : "guest",
                visit.State == VisitState.Open ? "yes" : "no");
        }

        return csv.ToString();
    }

    // ---- shared ----------------------------------------------------------

    /// <summary>The middle value; of an even number, halfway between the two in the middle.</summary>
    public static TimeSpan? Median(IEnumerable<TimeSpan> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
            return null;

        var middle = sorted.Count / 2;
        return sorted.Count % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>
    /// The median time of day, on a clock: half past eleven and half past
    /// midnight are around midnight, not around noon. The day is cut open at
    /// its longest empty stretch, where nothing can straddle the cut.
    /// </summary>
    public static TimeSpan UsualTimeOfDay(IEnumerable<TimeSpan> times)
    {
        var minutes = times.Select(time => time.TotalMinutes).Order().ToList();
        if (minutes.Count == 0)
            return TimeSpan.Zero;

        var start = 0;
        var widest = minutes[0] + MinutesPerDay - minutes[^1];
        for (var index = 1; index < minutes.Count; index++)
        {
            var gap = minutes[index] - minutes[index - 1];
            if (gap <= widest)
                continue;

            widest = gap;
            start = index;
        }

        var unrolled = minutes
            .Skip(start)
            .Concat(minutes.Take(start).Select(minute => minute + MinutesPerDay))
            .Select(TimeSpan.FromMinutes);
        return TimeSpan.FromMinutes(Median(unrolled)!.Value.TotalMinutes % MinutesPerDay);
    }

    private NightSummary SummarizeNamed(NightRecord night)
    {
        var guests = NightGuests(night);
        var stays = guests.Select(guest => guest.Stay).ToList();
        var staff = visitsByNight[night.Id]
            .Where(visit => visit.IsStaff && log.Guests.ContainsKey(visit.GuestKey))
            .Select(visit => log.Guests[visit.GuestKey].Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return new NightSummary(
            night,
            Local(night.StartedAtUnixMs),
            Local(night.EndUnixMs),
            guests.Count,
            guests.Count(guest => guest.IsNew),
            night.PeakGuests,
            night.PeakAtUnixMs is { } peakAt ? Local(peakAt) : null,
            night.AverageGuests,
            Median(stays),
            stays.Count(stay => stay >= TimeSpan.FromMinutes(30)),
            stays.Count(stay => stay >= TimeSpan.FromMinutes(60)),
            staff,
            CountBy(guests.Select(guest => guest.World), UnknownWorld).Count,
            CountBy(guests.Select(guest => guest.DataCenter), UnknownDataCenter).Count);
    }

    /// <summary>
    /// Everyone in the log by name. Someone with guest visits is counted by
    /// those alone, whatever else they were; someone with staff visits only is staff.
    /// </summary>
    private IReadOnlyList<GuestTotals> Everyone()
        => everyone ??= log.Guests.Values
            .Select(guest =>
            {
                var visits = visitsByGuest[guest.Key].ToList();
                if (visits.Count == 0)
                    return null;

                var isStaff = visits.All(visit => visit.IsStaff);
                var counted = visits.Where(visit => visit.IsStaff == isStaff).ToList();
                var attended = counted.Select(visit => visit.NightId).Distinct().Count();
                var total = TimeSpan.FromMilliseconds(counted.Sum(visit => visit.DurationMs));
                return new GuestTotals(
                    guest.Key,
                    guest.Name,
                    guest.World,
                    guest.DataCenter,
                    attended,
                    total,
                    total / attended,
                    Local(guest.FirstSeenUnixMs),
                    Local(guest.LastSeenUnixMs),
                    isStaff);
            })
            .OfType<GuestTotals>()
            .OrderBy(guest => guest.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(guest => guest.World, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>First seen, ever, on this night. The date outlives trimmed visits, so a regular never turns new again.</summary>
    private static bool IsNewOn(GuestRecord guest, NightRecord night)
        => guest.FirstSeenUnixMs >= night.StartedAtUnixMs;

    private static IReadOnlyList<NamedCount> CountBy(IEnumerable<string> names, string unknown)
        => names
            .Where(name => !string.IsNullOrWhiteSpace(name) && !string.Equals(name, unknown, StringComparison.Ordinal))
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Select(group => new NamedCount(group.Key, group.Count()))
            .OrderByDescending(entry => entry.Count)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Text as it is searched: no spaces around it, and the typographic apostrophe the same as the plain one.</summary>
    private static string Plain(string? text)
        => (text ?? string.Empty).Trim().Replace('’', '\'').Replace('‘', '\'');

    private static void AppendRow(StringBuilder csv, params string[] fields)
        => csv.AppendLine(string.Join(',', fields.Select(Escape)));

    private static string Escape(string field)
        => field.AsSpan().IndexOfAny("\",\r\n") < 0
            ? field
            : $"\"{field.Replace("\"", "\"\"")}\"";

    private static string Date(DateTimeOffset moment)
        => moment.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Moment(DateTimeOffset moment)
        => moment.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Minutes(TimeSpan span)
        => span.TotalMinutes.ToString("0.0", CultureInfo.InvariantCulture);

    private static string Optional(int? value)
        => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
}
