using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate;

/// <summary>
/// The managers' part of the Network screen: who is here, the nights, the
/// guests and the patterns in them, from <see cref="GuestLogService"/>.
/// </summary>
internal sealed partial class CyberdeckWindow
{
    private const string ForgetGuestPopup = "FORGET GUEST";
    private const string ClearGuestLogPopup = "CLEAR GUEST LOG";
    private const string ShortenRetentionPopup = "KEEP GUEST LOG FOR LESS TIME";
    private const int GuestTableMaximumRows = 12;

    /// <summary>What the guest log's sections last worked out, by section, so it is not worked out every frame.</summary>
    private readonly Dictionary<string, (object Key, object Value)> guestLogCache = new();
    private long? selectedNightId;
    private string? selectedGuestKey;
    private bool showSelectedGuest;
    private string guestSearch = string.Empty;
    private bool trendsIncludeOldNights = true;
    private bool forgetGuestPending;
    private string? forgetGuestKey;
    private bool clearGuestLogPending;
    private int? retentionPending;
    private bool retentionPopupPending;

    /// <param name="visible">Everyone in sight, by identity, for targeting.</param>
    private void DrawGuestLog(IReadOnlyDictionary<string, NetworkGuestObservation> visible)
    {
        var tracker = guestLog.Tracker;
        var (label, color) = GetGuestLogStatus(tracker);
        ImGui.PushStyleColor(ImGuiCol.Text, color);
        var open = ImGui.CollapsingHeader($"{label}###network_venue_session");
        ImGui.PopStyleColor();
        if (!open)
            return;

        DrawMutedWrapped(
            $"Guests at The Grid, without you and the staff. Their names and times are kept for {config.GuestLogRetentionDays} days "
            + "in a file on this machine, and are not sent anywhere. Change this under Guest log in Settings.");
        if (guestLog.Problem is { } problem)
            DrawGuestLogWarning(problem);
        if (guestLog.SaveFailed)
            DrawGuestLogWarning("The guest log could not be saved. The deck will try again; what is shown here is still complete.");
        if (tracker is null || guestLog.Stats is not { } stats || guestLog.SettledStats is not { } settled)
        {
            ImGui.Spacing();
            return;
        }

        ImGui.Spacing();
        if (ImGui.CollapsingHeader("LIVE###guest_log_live", ImGuiTreeNodeFlags.DefaultOpen))
            DrawGuestLogLive(tracker, stats, visible);
        if (ImGui.CollapsingHeader("NIGHTS###guest_log_nights"))
            DrawGuestLogNights(settled);

        if (showSelectedGuest)
            ImGui.SetNextItemOpen(true);
        var guestsOpen = ImGui.CollapsingHeader("GUESTS###guest_log_guests");
        if (showSelectedGuest)
        {
            showSelectedGuest = false;
            ImGui.SetScrollHereY(0);
        }
        if (guestsOpen)
            DrawGuestLogGuests(settled, visible);

        if (ImGui.CollapsingHeader("TRENDS###guest_log_trends"))
            DrawGuestLogTrends(settled);
        if (ImGui.CollapsingHeader("EXPORT // CLEAR###guest_log_data"))
            DrawGuestLogData();

        DrawForgetGuestPopup(settled);
        DrawClearGuestLogPopup();
        ImGui.Spacing();
    }

    private (string Label, Vector4 Color) GetGuestLogStatus(AttendanceTracker? tracker)
    {
        if (tracker is null)
            return ("VENUE NIGHT // LOG NOT OPEN", guestLog.Problem is null ? CyberdeckTheme.Palette.TextMuted : CyberdeckTheme.Palette.Error);
        if (!config.GuestLogEnabled)
            return ("VENUE NIGHT // GUEST LOG OFF", CyberdeckTheme.Palette.TextMuted);
        if (tracker.Night is not { } night)
            return ("VENUE NIGHT // NONE OPEN", CyberdeckTheme.Palette.TextMuted);
        return tracker.IsPresent
            ? ($"VENUE NIGHT // RECORDING // {FormatNetworkDuration(DateTimeOffset.FromUnixTimeMilliseconds(night.StartedAtUnixMs))}", CyberdeckTheme.Palette.Success)
            : ("VENUE NIGHT // YOU ARE AWAY", CyberdeckTheme.Palette.Amber);
    }

    private static void DrawGuestLogWarning(string text)
    {
        ImGui.PushStyleColor(ImGuiCol.Text, CyberdeckTheme.Palette.Error);
        ImGui.TextWrapped(text);
        ImGui.PopStyleColor();
    }

    // ---- live ------------------------------------------------------------

    private void DrawGuestLogLive(
        AttendanceTracker tracker,
        GuestStats stats,
        IReadOnlyDictionary<string, NetworkGuestObservation> visible)
    {
        if (tracker.Night is not { } night)
        {
            DrawMutedWrapped(config.GuestLogEnabled
                ? "No night is open. One starts when you are at The Grid, and ends once you have been gone for 30 minutes."
                : "The guest log is off in Settings, so nothing is being recorded.");
            ImGui.Spacing();
            return;
        }

        if (!config.GuestLogEnabled)
            DrawMutedWrapped("The guest log is off in Settings, so nothing is being recorded.");
        else if (!tracker.IsPresent)
            DrawMutedWrapped("You are not at the venue. Back within 30 minutes, the night carries on.");

        var summary = stats.Summarize(night);
        var present = tracker.IsPresent;
        DrawNetworkMetrics(
            "guest_log_live_metrics",
            [
                ("GUESTS NOW", present ? tracker.GuestsNow.ToString("00") : "--"),
                ("STAFF NOW", present ? tracker.StaffNow.ToString("00") : "--"),
                (summary.PeakAt is { } peakAt ? $"PEAK // {Clock(peakAt)}" : "PEAK TONIGHT", summary.Peak.ToString("00")),
                ("UNIQUE TONIGHT", summary.Unique.ToString("00")),
                ("NEW TONIGHT", Count(summary.New)),
                ("MEDIAN STAY", Stay(summary.MedianStay)),
            ]);
        ImGui.Spacing();

        if (tracker.UnwatchedGuests is var unwatched and > 0)
            DrawMutedWrapped($"{unwatched} of them {(unwatched == 1 ? "was" : "were")} last seen in another part of the venue. Anyone there stays counted for {AttendanceTracker.UnwatchedLimit.TotalMinutes:0} minutes, or until you look again.");
        if (present && tracker.GuestsSteppedOut is var steppedOut and > 0)
            DrawMutedWrapped($"{steppedOut} more {(steppedOut == 1 ? "has" : "have")} been out of sight for over {AttendanceTracker.OutOfSightLimit.TotalMinutes:0} minutes. Back within {AttendanceTracker.StepOutLimit.TotalMinutes:0} minutes of being last seen, it is the same visit.");

        var live = Cached("live", stats, () => stats.Live(tracker));
        if (live.Count == 0)
            ImGui.TextDisabled(present ? "No guests or staff in the house." : "Nobody is being recorded while you are away.");
        else
            DrawGuestLogLiveTable(live, tracker, visible);

        DrawNightTraffic(stats, night, "live");
        ImGui.Spacing();
    }

    private void DrawGuestLogLiveTable(
        IReadOnlyList<LiveGuest> live,
        AttendanceTracker tracker,
        IReadOnlyDictionary<string, NetworkGuestObservation> visible)
    {
        var uiScale = GetUiScale();
        // Closer columns than the deck's other tables, so a name fits beside them at the deck's usual width.
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(3, 6) * uiScale);
        if (!ImGui.BeginTable("guest_log_live_table", 4, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.PopStyleVar();
            return;
        }

        ImGui.TableSetupColumn("Guest", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Since", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("00:00").X);
        ImGui.TableSetupColumn("Here", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("0h 00m").X);
        ImGui.TableSetupColumn("", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("00th night").X);
        ImGui.TableHeadersRow();
        foreach (var guest in live)
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            var inSight = visible.TryGetValue(guest.Key, out var observation);
            if (!inSight)
                ImGui.PushStyleColor(ImGuiCol.Text, CyberdeckTheme.Palette.TextMuted);
            var clicked = ImGui.Selectable($"{guest.Name}##live_{guest.Key}");
            if (!inSight)
                ImGui.PopStyleColor();
            if (ImGui.IsItemHovered())
            {
                var unseen = tracker.OutOfSightFor(guest.Key);
                ImGui.SetTooltip(inSight
                    ? $"{guest.Name}\n{guest.World}\nClick to target"
                    : tracker.IsUnwatched(guest.Key)
                        ? $"{guest.Name}\n{guest.World}\nLast seen in another part of the venue"
                        : $"{guest.Name}\n{guest.World}\nOut of sight for {(int)unseen.TotalMinutes}:{unseen.Seconds:00}");
            }
            if (clicked && observation is not null)
                PluginService.Targets.Target = observation.Player;

            ImGui.TableSetColumnIndex(1);
            ImGui.TextUnformatted(Clock(guest.Arrived));
            ImGui.TableSetColumnIndex(2);
            ImGui.TextUnformatted(Stay(guest.Here));
            ImGui.TableSetColumnIndex(3);
            if (guest.IsStaff)
                ImGui.TextDisabled("STAFF");
            else if (guest.IsNew)
                ImGui.TextColored(CyberdeckTheme.Palette.Magenta, "NEW");
            else
                ImGui.TextColored(CyberdeckTheme.Palette.Cyan, guest.NightNumber > 1 ? $"{Ordinal(guest.NightNumber)} night" : "returning");
        }

        ImGui.EndTable();
        ImGui.PopStyleVar();
        ImGui.Spacing();
    }

    // ---- nights ----------------------------------------------------------

    private void DrawGuestLogNights(GuestStats stats)
    {
        if (selectedNightId is { } id)
        {
            if (stats.Night(id) is { } night)
            {
                DrawGuestLogNight(stats, night);
                return;
            }

            selectedNightId = null;
        }

        var nights = Cached("nights", stats, stats.Nights);
        if (nights.Count == 0)
        {
            ImGui.TextDisabled("No nights recorded yet.");
            ImGui.Spacing();
            return;
        }

        DrawMutedWrapped("Select a night for its traffic, arrivals and guests.");
        if (BeginGuestTable("guest_log_nights_table", 12, nights.Count, sortable: false))
        {
            var uiScale = GetUiScale();
            ImGui.TableSetupColumn("Night", ImGuiTableColumnFlags.WidthFixed, 78 * uiScale);
            foreach (var title in new[] { "Opened", "Closed", "Length", "Unique", "New", "Peak", "Average", "Median", "30+ min", "60+ min", "Staff" })
                ImGui.TableSetupColumn(title, ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableHeadersRow();
            ForEachVisibleRow(nights, summary =>
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                if (summary.IsLegacy)
                    ImGui.PushStyleColor(ImGuiCol.Text, CyberdeckTheme.Palette.TextMuted);
                if (ImGui.Selectable($"{Date(summary.Opened)}##night_{summary.Night.Id}", false, ImGuiSelectableFlags.SpanAllColumns))
                    selectedNightId = summary.Night.Id;
                DrawCell(1, Clock(summary.Opened));
                DrawCell(2, summary.IsOpen ? "open" : Clock(summary.Closed));
                DrawCell(3, Stay(summary.Length));
                DrawCell(4, summary.Unique.ToString());
                DrawCell(5, summary.New?.ToString() ?? "--");
                DrawCell(6, summary.Peak.ToString());
                DrawCell(7, summary.Average.ToString("0.0", CultureInfo.InvariantCulture));
                DrawCell(8, Stay(summary.MedianStay));
                DrawCell(9, summary.Stayed30?.ToString() ?? "--");
                DrawCell(10, summary.Stayed60?.ToString() ?? "--");
                DrawCell(11, summary.IsLegacy ? "--" : summary.Staff.Count.ToString());
                if (summary.IsLegacy)
                    ImGui.PopStyleColor();
            });
            ImGui.EndTable();
        }

        if (stats.HasLegacyNights)
            DrawMutedWrapped("Dimmed nights are from before the guest log. They have counts only, and those include you and the staff.");
        ImGui.Spacing();
    }

    private void DrawGuestLogNight(GuestStats stats, NightRecord night)
    {
        var summary = stats.Summarize(night);
        if (ImGui.SmallButton("< NIGHTS"))
            selectedNightId = null;
        ImGui.TextColored(
            CyberdeckTheme.Palette.Cyan,
            $"{summary.Opened.ToString("ddd MMM dd", CultureInfo.InvariantCulture).ToUpperInvariant()} // {Clock(summary.Opened)}-{(summary.IsOpen ? "OPEN" : Clock(summary.Closed))} // {Stay(summary.Length)}");
        if (summary.IsLegacy)
            DrawMutedWrapped("From before the guest log: counts only, and they include you and the staff.");

        List<(string Label, string Value)> metrics =
        [
            (summary.IsLegacy ? "UNIQUE PEOPLE" : "UNIQUE GUESTS", summary.Unique.ToString("00")),
            (summary.PeakAt is { } peakAt ? $"PEAK // {Clock(peakAt)}" : "PEAK", summary.Peak.ToString("00")),
            ("AVERAGE", summary.Average.ToString("0.0", CultureInfo.InvariantCulture)),
        ];
        if (summary.IsLegacy)
        {
            metrics.Add(("HOME WORLDS", summary.Worlds.ToString("00")));
            metrics.Add(("DATA CENTERS", summary.DataCenters.ToString("00")));
        }
        else
        {
            metrics.Add(("NEW GUESTS", Count(summary.New)));
            metrics.Add(("MEDIAN STAY", Stay(summary.MedianStay)));
            metrics.Add(("STAYED 30+ MIN", Count(summary.Stayed30)));
            metrics.Add(("STAYED 60+ MIN", Count(summary.Stayed60)));
            metrics.Add(("STAFF ON SHIFT", summary.Staff.Count.ToString("00")));
        }

        DrawNetworkMetrics("guest_log_night_metrics", metrics);
        if (summary.Staff.Count > 0)
            DrawMutedWrapped($"Staff: {string.Join(", ", summary.Staff)}");
        ImGui.Spacing();

        DrawNightTraffic(stats, night, "night");
        if (summary.IsLegacy)
        {
            ImGui.Spacing();
            return;
        }

        DrawNightArrivals(stats, night);
        DrawNightGuests(stats, night);
        DrawNamedCounts("HOME WORLDS", Cached("night_worlds", (stats, night.Id), () => stats.NightWorlds(night)));
        DrawNamedCounts("DATA CENTERS", Cached("night_dcs", (stats, night.Id), () => stats.NightDataCenters(night)));
        ImGui.Spacing();
    }

    private void DrawNightGuests(GuestStats stats, NightRecord night)
    {
        var guests = Cached("night_guests", (stats, night.Id), () => stats.NightGuests(night));
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"GUESTS // {guests.Count}");
        if (guests.Count == 0)
        {
            ImGui.TextDisabled("No guests that night.");
            return;
        }

        if (!BeginGuestTable("guest_log_night_table", 7, guests.Count, sortable: true))
            return;

        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthFixed, 150 * GetUiScale());
        ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Arrived", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort);
        ImGui.TableSetupColumn("Left", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Minutes", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
        ImGui.TableSetupColumn("Visits", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
        ImGui.TableSetupColumn("Guest", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableHeadersRow();
        var sort = ReadTableSort(2);
        var rows = Cached("night_rows", (stats, night.Id, sort), () => sort.Column switch
        {
            0 => Sorted(guests, guest => guest.Name, sort.Descending, StringComparer.OrdinalIgnoreCase),
            1 => Sorted(guests, guest => guest.World, sort.Descending, StringComparer.OrdinalIgnoreCase),
            3 => Sorted(guests, guest => guest.Left, sort.Descending),
            4 => Sorted(guests, guest => guest.Stay, sort.Descending),
            5 => Sorted(guests, guest => guest.Visits, sort.Descending),
            6 => Sorted(guests, guest => guest.IsNew ? 0 : 1, sort.Descending),
            _ => Sorted(guests, guest => guest.Arrived, sort.Descending),
        });
        ForEachVisibleRow(rows, guest =>
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            if (ImGui.Selectable($"{guest.Name}##night_guest_{guest.Key}", false, ImGuiSelectableFlags.SpanAllColumns))
                ShowGuest(guest.Key);
            DrawCell(1, guest.World);
            DrawCell(2, Clock(guest.Arrived));
            DrawCell(3, guest.IsHere ? "here" : Clock(guest.Left));
            DrawCell(4, Minutes(guest.Stay));
            DrawCell(5, guest.Visits.ToString());
            ImGui.TableSetColumnIndex(6);
            if (guest.IsNew)
                ImGui.TextColored(CyberdeckTheme.Palette.Magenta, "NEW");
            else
                ImGui.TextDisabled("returning");
        });
        ImGui.EndTable();
        ImGui.Spacing();
    }

    // ---- guests ----------------------------------------------------------

    private void DrawGuestLogGuests(GuestStats stats, IReadOnlyDictionary<string, NetworkGuestObservation> visible)
    {
        if (selectedGuestKey is { } key)
        {
            var profile = Cached("profile", (stats, key), () => new GuestProfileLookup(stats.Profile(key))).Profile;
            if (profile is not null)
            {
                DrawGuestProfile(profile, visible);
                return;
            }

            selectedGuestKey = null;
        }

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X);
        ImGui.InputTextWithHint("##guest_log_search", "Search name or world", ref guestSearch, 64);
        var found = Cached("search", (stats, guestSearch), () => stats.Search(guestSearch));
        var staff = found.Count(guest => guest.IsStaff);
        ImGui.TextDisabled(found.Count == 0
            ? guestSearch.Trim().Length == 0 ? "No guests recorded yet." : "Nobody by that name or from that world."
            : $"{found.Count - staff} {(found.Count - staff == 1 ? "guest" : "guests")}{(staff > 0 ? $" // {staff} staff" : string.Empty)}");
        if (found.Count == 0)
        {
            ImGui.Spacing();
            return;
        }

        if (BeginGuestTable("guest_log_guests_table", 7, found.Count, sortable: true))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultSort, 150 * GetUiScale());
            ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("Nights", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
            ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
            ImGui.TableSetupColumn("Average", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
            ImGui.TableSetupColumn("First seen", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
            ImGui.TableSetupColumn("Last seen", ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.PreferSortDescending);
            ImGui.TableHeadersRow();
            var sort = ReadTableSort(0);
            var rows = Cached("search_rows", (stats, guestSearch, sort), () => sort.Column switch
            {
                1 => Sorted(found, guest => guest.World, sort.Descending, StringComparer.OrdinalIgnoreCase),
                2 => Sorted(found, guest => guest.Nights, sort.Descending),
                3 => Sorted(found, guest => guest.Total, sort.Descending),
                4 => Sorted(found, guest => guest.AverageStay, sort.Descending),
                5 => Sorted(found, guest => guest.FirstSeen, sort.Descending),
                6 => Sorted(found, guest => guest.LastSeen, sort.Descending),
                _ => Sorted(found, guest => guest.Name, sort.Descending, StringComparer.OrdinalIgnoreCase),
            });
            ForEachVisibleRow(rows, guest =>
            {
                ImGui.TableNextRow();
                ImGui.TableSetColumnIndex(0);
                if (guest.IsStaff)
                    ImGui.PushStyleColor(ImGuiCol.Text, CyberdeckTheme.Palette.TextMuted);
                if (ImGui.Selectable($"{guest.Name}{(guest.IsStaff ? " (staff)" : string.Empty)}##guest_{guest.Key}", false, ImGuiSelectableFlags.SpanAllColumns))
                    selectedGuestKey = guest.Key;
                DrawCell(1, guest.World);
                DrawCell(2, guest.Nights.ToString());
                DrawCell(3, Stay(guest.Total));
                DrawCell(4, Stay(guest.AverageStay));
                DrawCell(5, Date(guest.FirstSeen));
                DrawCell(6, Date(guest.LastSeen));
                if (guest.IsStaff)
                    ImGui.PopStyleColor();
            });
            ImGui.EndTable();
        }

        ImGui.Spacing();
    }

    private void DrawGuestProfile(GuestProfile profile, IReadOnlyDictionary<string, NetworkGuestObservation> visible)
    {
        var totals = profile.Totals;
        if (ImGui.SmallButton("< GUESTS"))
            selectedGuestKey = null;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, totals.Name);
        ImGui.TextDisabled($"{totals.World} // {totals.DataCenter}{(totals.IsStaff ? " // staff" : string.Empty)}");
        DrawNetworkMetrics(
            "guest_log_profile_metrics",
            [
                (totals.Nights == 1 ? "NIGHT" : "NIGHTS", totals.Nights.ToString("00")),
                ("TOTAL TIME", Stay(totals.Total)),
                ("AVERAGE STAY", Stay(totals.AverageStay)),
                ("USUALLY ARRIVES", Clock(DateTime.Today + profile.UsualArrival)),
                ($"{profile.UsualDayNights} OF {totals.Nights} {(totals.Nights == 1 ? "NIGHT" : "NIGHTS")}", profile.UsualDay.ToString()),
                ("FIRST SEEN", Date(totals.FirstSeen)),
            ]);
        ImGui.TextDisabled($"Last seen {Date(totals.LastSeen)} {Clock(totals.LastSeen)}");

        if (visible.TryGetValue(totals.Key, out var observation))
        {
            if (ImGui.Button("Target"))
                PluginService.Targets.Target = observation.Player;
            ImGui.SameLine();
        }
        if (ImGui.Button("Forget this guest"))
        {
            forgetGuestKey = totals.Key;
            forgetGuestPending = true;
        }
        DrawHoverTooltip("Deletes them and every visit of theirs from the log");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"VISITS // {profile.Visits.Count}");
        if (BeginGuestTable("guest_log_visits_table", 4, profile.Visits.Count, sortable: false, scrollX: false))
        {
            ImGui.TableSetupColumn("Date", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Arrived", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Left", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Minutes", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();
            ForEachVisibleRow(profile.Visits, visit =>
            {
                ImGui.TableNextRow();
                DrawCell(0, Date(visit.Arrived));
                DrawCell(1, Clock(visit.Arrived));
                DrawCell(2, visit.IsHere ? "here" : Clock(visit.Left));
                DrawCell(3, visit.IsStaff && !totals.IsStaff ? $"{Minutes(visit.Stay)} (staff)" : Minutes(visit.Stay));
            });
            ImGui.EndTable();
        }

        ImGui.Spacing();
    }

    /// <summary>Opens someone's page in the guests section from anywhere else in the log.</summary>
    private void ShowGuest(string key)
    {
        selectedGuestKey = key;
        showSelectedGuest = true;
    }

    // ---- trends ----------------------------------------------------------

    private void DrawGuestLogTrends(GuestStats stats)
    {
        if (stats.HasLegacyNights)
        {
            ImGui.Checkbox("Include nights from before the guest log", ref trendsIncludeOldNights);
            DrawHoverTooltip("Their counts include you and the staff, so they run a little high");
        }

        var includeOld = trendsIncludeOldNights;
        var trends = Cached("trends", (stats, includeOld), () => new GuestLogTrends(
            stats.Heatmap(includeOld),
            stats.BusiestTimes(includeOld, 5),
            stats.Trend(includeOld),
            stats.TopWorlds(10),
            stats.TopDataCenters(10),
            stats.RegularsByNights(10),
            stats.RegularsByTime(10)));
        if (trends.Nights.Count == 0)
        {
            ImGui.TextDisabled("No nights recorded yet.");
            ImGui.Spacing();
            return;
        }

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "AVERAGE GUESTS // WEEKDAY AND HOUR");
        DrawGuestHeatmap(trends.Heatmap);

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "BUSIEST TIMES");
        if (trends.Busiest.Count == 0)
            ImGui.TextDisabled("Not enough recorded yet.");
        foreach (var time in trends.Busiest)
        {
            ImGui.TextUnformatted($"{time.Day.ToString()[..3]} {time.Hour:00}:00-{(time.Hour + 1) % 24:00}:00");
            ImGui.SameLine();
            ImGui.TextDisabled($"usually {FormatGuestCount(time.Average)} // peak {time.Peak}");
        }
        ImGui.Spacing();

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "UNIQUE GUESTS // PER NIGHT");
        DrawNightBars(
            "unique",
            trends.Nights,
            point => point.Summary.Unique,
            point => $"{FormatGuestCount(point.Summary.Unique)}{(point.Summary.IsLegacy ? ", you and staff included" : string.Empty)}");

        var named = Cached("trends_named", trends, () => trends.Nights.Where(point => !point.Summary.IsLegacy).ToList());
        if (named.Count == 0)
        {
            DrawMutedWrapped("New guests, returning guests and regulars start with the first night in the guest log.");
            ImGui.Spacing();
            return;
        }

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "NEW GUESTS // PER NIGHT");
        DrawNightBars(
            "new",
            named,
            point => point.Summary.New ?? 0,
            point => $"{point.Summary.New ?? 0} new of {point.Summary.Unique}");

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "RETURN RATE // PERCENT SEEN BEFORE");
        DrawNightBars(
            "return",
            named,
            point => point.ReturnRate is { } rate ? rate * 100 : null,
            point => point.ReturnRate is { } rate
                ? $"{rate * 100:0} percent had been before"
                : point.Summary.Unique == 0 ? "No guests" : "First night of the log",
            100);

        DrawNamedCounts("TOP WORLDS", trends.Worlds);
        DrawNamedCounts("TOP DATA CENTERS", trends.DataCenters);
        DrawRegulars("REGULARS // BY NIGHTS", "nights", trends.RegularsByNights);
        DrawRegulars("REGULARS // BY TOTAL TIME", "time", trends.RegularsByTime);
        ImGui.Spacing();
    }

    private void DrawRegulars(string title, string id, IReadOnlyList<GuestTotals> regulars)
    {
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, title);
        if (regulars.Count == 0)
        {
            ImGui.TextDisabled("Nobody yet.");
            return;
        }

        var uiScale = GetUiScale();
        if (!ImGui.BeginTable($"guest_log_regulars_{id}", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Nights", ImGuiTableColumnFlags.WidthFixed, 48 * uiScale);
        ImGui.TableSetupColumn("Total", ImGuiTableColumnFlags.WidthFixed, 62 * uiScale);
        ImGui.TableHeadersRow();
        foreach (var guest in regulars)
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            if (ImGui.Selectable($"{guest.Name}##regular_{id}_{guest.Key}"))
                ShowGuest(guest.Key);
            DrawHoverTooltip($"{guest.World}\nClick for their visits");
            DrawCell(1, guest.Nights.ToString());
            DrawCell(2, Stay(guest.Total));
        }

        ImGui.EndTable();
    }

    private void DrawNightBars(
        string id,
        IReadOnlyList<NightTrend> points,
        Func<NightTrend, double?> value,
        Func<NightTrend, string> describe,
        int? maximum = null)
    {
        var shown = points.Skip(Math.Max(0, points.Count - MaximumGraphBars())).ToList();
        DrawNetworkBarGraph(
            $"guest_log_nights_{id}",
            shown
                .Select(point => new NetworkBar(
                    value(point),
                    $"{Date(point.Summary.Opened)} {Clock(point.Summary.Opened)}\n{describe(point)}",
                    point.Summary.IsOpen,
                    point.Summary.IsLegacy))
                .ToList(),
            Date(shown[0].Summary.Opened),
            shown.Count > 1 ? Date(shown[^1].Summary.Opened) : string.Empty,
            maximum);
        if (shown.Count < points.Count)
            ImGui.TextDisabled($"The last {shown.Count} of {points.Count} nights");
        ImGui.Spacing();
    }

    /// <summary>
    /// Seven rows of twenty-four hours, one hue from faint to full. An hour
    /// nobody watched is an empty frame, which is not the same as no guests.
    /// </summary>
    private void DrawGuestHeatmap(HeatCell[,] cells)
    {
        var uiScale = GetUiScale();
        var fontSize = ImGui.GetFontSize();
        var labelWidth = ImGui.CalcTextSize("Wed").X + (6 * uiScale);
        var gap = MathF.Max(1, uiScale);
        var origin = ImGui.GetCursorScreenPos();
        var width = MathF.Max(150 * uiScale, ImGui.GetContentRegionAvail().X);
        var cellWidth = MathF.Max(2, ((width - labelWidth) / 24) - gap);
        var cellHeight = MathF.Max(fontSize, 16 * uiScale);
        var gridTop = origin.Y + fontSize + (4 * uiScale);
        var height = (gridTop - origin.Y) + (7 * (cellHeight + gap));
        ImGui.InvisibleButton("##guest_log_heatmap", new Vector2(width, height));
        var hovered = ImGui.IsItemHovered();
        var mouse = ImGui.GetIO().MousePos;

        var busiest = 0d;
        foreach (var cell in cells)
            busiest = Math.Max(busiest, cell.Average);

        var drawList = ImGui.GetWindowDrawList();
        var textColor = ImGui.GetColorU32(CyberdeckTheme.Palette.TextMuted);
        for (var hour = 0; hour < 24; hour += 6)
            drawList.AddText(new Vector2(origin.X + labelWidth + (hour * (cellWidth + gap)), origin.Y), textColor, $"{hour:00}");

        for (var day = 0; day < 7; day++)
        {
            var top = gridTop + (day * (cellHeight + gap));
            drawList.AddText(
                new Vector2(origin.X, top + ((cellHeight - fontSize) * 0.5f)),
                textColor,
                GuestStats.DayAt(day).ToString()[..3]);
            for (var hour = 0; hour < 24; hour++)
            {
                var cell = cells[day, hour];
                var min = new Vector2(origin.X + labelWidth + (hour * (cellWidth + gap)), top);
                var max = min + new Vector2(cellWidth, cellHeight);
                if (cell.IsObserved)
                    drawList.AddRectFilled(min, max, ImGui.GetColorU32(HeatColor(cell.Average, busiest)), uiScale);
                else
                    drawList.AddRect(min, max, ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Border, 0.28f)), uiScale);

                if (!hovered || mouse.X < min.X || mouse.X >= max.X + gap || mouse.Y < min.Y || mouse.Y >= max.Y + gap)
                    continue;

                drawList.AddRect(min, max, ImGui.GetColorU32(CyberdeckTheme.Palette.Text), uiScale);
                ImGui.SetTooltip(
                    $"{GuestStats.DayAt(day)} {hour:00}:00-{(hour + 1) % 24:00}:00\n"
                    + (cell.IsObserved
                        ? $"{cell.Average.ToString("0.0", CultureInfo.InvariantCulture)} guests on average\nPeak {cell.Peak}\nWatched for {Stay(TimeSpan.FromMilliseconds(cell.ObservedMs))}"
                        : "Nobody watching"));
            }
        }

        ImGui.TextDisabled("0");
        ImGui.SameLine();
        var legendMin = ImGui.GetCursorScreenPos() + new Vector2(0, fontSize * 0.2f);
        var step = new Vector2(14 * uiScale, fontSize * 0.6f);
        for (var index = 0; index < 5; index++)
        {
            var min = legendMin + new Vector2(index * (step.X + gap), 0);
            drawList.AddRectFilled(min, min + step, ImGui.GetColorU32(HeatColor(index, 4)), uiScale);
        }
        ImGui.Dummy(new Vector2(5 * (step.X + gap), fontSize));
        ImGui.SameLine();
        ImGui.TextDisabled(FormatGuestCount(busiest));
        DrawMutedWrapped("An empty outline is an hour nobody was there to count.");
        ImGui.Spacing();
    }

    private static Vector4 HeatColor(double value, double maximum)
        => CyberdeckTheme.WithAlpha(
            CyberdeckTheme.Palette.Cyan,
            value <= 0 || maximum <= 0 ? 0.08f : 0.20f + (0.80f * (float)(value / maximum)));

    // ---- export and clear ------------------------------------------------

    private void DrawGuestLogData()
    {
        DrawMutedWrapped("Writes nights.csv and visits.csv beside the log and opens the folder. The files hold guests' names and are yours to delete: neither the time limit nor Forget reaches them.");
        if (ImGui.Button("Export CSV"))
            ExportGuestLog();
        ImGui.SameLine();
        if (ImGui.Button("Clear All"))
            clearGuestLogPending = true;
        DrawHoverTooltip("Deletes every night, guest and visit");
        ImGui.Spacing();
    }

    private void ExportGuestLog()
    {
        string folder;
        try
        {
            folder = guestLog.Export();
        }
        catch (Exception exception)
        {
            PluginService.Log.Warning(exception, "Could not export the guest log.");
            SetTransientFeedback("EXPORT FAILED // IS A CSV OPEN?");
            return;
        }

        SetTransientFeedback("GUEST LOG EXPORTED");
        try
        {
            using var explorer = Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception exception)
        {
            PluginService.Log.Warning(exception, "Could not open {Folder}.", folder);
            SetTransientFeedback("EXPORTED // FOLDER DID NOT OPEN");
        }
    }

    private void DrawForgetGuestPopup(GuestStats stats)
    {
        if (forgetGuestPending)
        {
            forgetGuestPending = false;
            ImGui.OpenPopup(ForgetGuestPopup);
        }

        if (!ImGui.BeginPopupModal(ForgetGuestPopup, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        var key = forgetGuestKey;
        if (key is null)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        ImGui.TextUnformatted($"Forget {key}?");
        ImGui.TextUnformatted("This deletes them and every visit of theirs.");
        ImGui.TextUnformatted("It cannot be undone.");
        if (guestLog.Tracker?.OpenVisits.Any(visit => string.Equals(visit.GuestKey, key, StringComparison.OrdinalIgnoreCase)) == true)
            ImGui.TextDisabled("They are here now, and will not be recorded\nagain tonight unless the plugin reloads.");
        ImGui.Spacing();
        if (DrawPopupChoice("FORGET"))
        {
            if (guestLog.Forget(key))
                SetTransientFeedback("GUEST FORGOTTEN");
            selectedGuestKey = null;
            forgetGuestKey = null;
        }

        ImGui.EndPopup();
    }

    private void DrawClearGuestLogPopup()
    {
        if (clearGuestLogPending)
        {
            clearGuestLogPending = false;
            ImGui.OpenPopup(ClearGuestLogPopup);
        }

        if (!ImGui.BeginPopupModal(ClearGuestLogPopup, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        var log = guestLog.Tracker?.Log;
        ImGui.TextUnformatted($"Delete {log?.Nights.Count ?? 0} nights and {log?.Guests.Count ?? 0} people?");
        ImGui.TextUnformatted("It cannot be undone. Exported files stay.");
        ImGui.Spacing();
        if (DrawPopupChoice("DELETE ALL"))
        {
            guestLog.ClearAll();
            selectedGuestKey = null;
            selectedNightId = null;
            SetTransientFeedback("GUEST LOG CLEARED");
        }

        ImGui.EndPopup();
    }

    /// <summary>The two buttons of a confirmation. True when it was confirmed; either one closes it.</summary>
    private bool DrawPopupChoice(string confirm)
    {
        var width = 110 * GetUiScale();
        var confirmed = ImGui.Button(confirm, new Vector2(width, 0));
        ImGui.SameLine();
        if (ImGui.Button("CANCEL", new Vector2(width, 0)) || confirmed)
            ImGui.CloseCurrentPopup();
        return confirmed;
    }

    // ---- settings --------------------------------------------------------

    private void DrawGuestLogSettings()
    {
        var enabled = config.GuestLogEnabled;
        if (ImGui.Checkbox("Keep guest log", ref enabled))
        {
            config.GuestLogEnabled = enabled;
            config.Save();
        }
        DrawMutedWrapped(
            "Records who visits The Grid and when, while you are there: names, worlds and times, in guest_log.json in the plugin's "
            + "config folder on this machine. Only the venue managers' decks keep one, and nothing in it is sent anywhere. "
            + "Off, nothing new is recorded and what is there stays until its time is up.");

        ImGui.TextUnformatted("Keep it for");
        foreach (var days in GuestLog.RetentionChoices)
        {
            if (days != GuestLog.RetentionChoices[0])
                ImGui.SameLine();
            if (ImGui.RadioButton($"{days} days", config.GuestLogRetentionDays == days) && config.GuestLogRetentionDays != days)
            {
                if (guestLog.PreviewRetention(days).Any)
                {
                    retentionPending = days;
                    retentionPopupPending = true;
                }
                else
                {
                    guestLog.SetRetention(days);
                }
            }
        }

        DrawShortenRetentionPopup();
    }

    private void DrawShortenRetentionPopup()
    {
        if (retentionPopupPending)
        {
            retentionPopupPending = false;
            ImGui.OpenPopup(ShortenRetentionPopup);
        }

        if (!ImGui.BeginPopupModal(ShortenRetentionPopup, ImGuiWindowFlags.AlwaysAutoResize))
            return;

        if (retentionPending is not { } days)
        {
            ImGui.CloseCurrentPopup();
            ImGui.EndPopup();
            return;
        }

        var trim = guestLog.PreviewRetention(days);
        ImGui.TextUnformatted($"Keeping {days} days deletes {trim.Nights} older nights now,");
        ImGui.TextUnformatted($"with {trim.Visits} visits, and {trim.Guests} people not seen since.");
        ImGui.TextUnformatted("It cannot be undone.");
        ImGui.Spacing();
        if (DrawPopupChoice("DELETE"))
            guestLog.SetRetention(days);
        ImGui.EndPopup();
    }

    // ---- graphs of a night -----------------------------------------------

    private IReadOnlyList<NightWindow> GetNightWindows(GuestStats stats, NightRecord night, string id)
    {
        var maximum = MaximumGraphBars();
        return Cached($"windows_{id}", (stats, night.Id, maximum), () => stats.Windows(night, maximum));
    }

    private void DrawNightTraffic(GuestStats stats, NightRecord night, string id)
    {
        var windows = GetNightWindows(stats, night, id);
        if (windows.Count == 0)
            return;

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"TRAFFIC // {Window(windows[0])} WINDOWS");
        DrawNetworkBarGraph(
            $"guest_log_traffic_{id}",
            windows
                .Select((window, index) => new NetworkBar(
                    window.IsObserved ? window.Average : null,
                    $"{Clock(window.Started)}-{Clock(window.Started + window.Length)}\n"
                    + (window.IsObserved
                        ? $"Usually {FormatGuestCount(window.Average)}\nPeak {FormatGuestCount(window.Peak)}"
                        : "Nobody watching"),
                    night.IsOpen && index == windows.Count - 1))
                .ToList(),
            Clock(windows[0].Started),
            Clock(windows[^1].Started + windows[^1].Length));
        ImGui.Spacing();
    }

    private void DrawNightArrivals(GuestStats stats, NightRecord night)
    {
        var windows = GetNightWindows(stats, night, "night");
        if (windows.Count == 0 || windows.All(window => window.Arrivals == 0))
            return;

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"ARRIVALS // {Window(windows[0])} WINDOWS");
        DrawNetworkBarGraph(
            "guest_log_arrivals",
            windows
                .Select((window, index) => new NetworkBar(
                    window.Arrivals,
                    $"{Clock(window.Started)}-{Clock(window.Started + window.Length)}\n{window.Arrivals} {(window.Arrivals == 1 ? "arrival" : "arrivals")}",
                    night.IsOpen && index == windows.Count - 1))
                .ToList(),
            Clock(windows[0].Started),
            Clock(windows[^1].Started + windows[^1].Length));
        ImGui.Spacing();
    }

    private static string Window(NightWindow window)
        => window.Length.TotalMinutes < 60
            ? $"{window.Length.TotalMinutes:0}-MINUTE"
            : $"{window.Length.TotalHours:0}-HOUR";

    /// <summary>Names with a count each, as bars of one length scale.</summary>
    private void DrawNamedCounts(string title, IReadOnlyList<NamedCount> counts)
    {
        if (counts.Count == 0)
            return;

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, title);
        var uiScale = GetUiScale();
        var highest = counts.Max(entry => entry.Count);
        var drawList = ImGui.GetWindowDrawList();
        foreach (var entry in counts)
        {
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            var height = ImGui.GetTextLineHeight() + (2 * uiScale);
            drawList.AddRectFilled(
                start,
                start + new Vector2(width * entry.Count / highest, height),
                ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Cyan, 0.18f)),
                2 * uiScale);
            var count = entry.Count.ToString();
            drawList.AddText(start + new Vector2(4 * uiScale, uiScale), ImGui.GetColorU32(CyberdeckTheme.Palette.Text), entry.Name);
            drawList.AddText(
                start + new Vector2(width - ImGui.CalcTextSize(count).X - (4 * uiScale), uiScale),
                ImGui.GetColorU32(CyberdeckTheme.Palette.Text),
                count);
            ImGui.Dummy(new Vector2(width, height));
        }

        ImGui.Spacing();
    }

    // ---- tables ----------------------------------------------------------

    /// <summary>
    /// A table that scrolls within the screen: as tall as its rows up to a
    /// dozen, and sideways when it is wider than the deck, with the first
    /// column staying put.
    /// </summary>
    private bool BeginGuestTable(string id, int columns, int rows, bool sortable, bool scrollX = true)
    {
        var flags = ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY;
        flags |= scrollX ? ImGuiTableFlags.ScrollX | ImGuiTableFlags.SizingFixedFit : ImGuiTableFlags.SizingStretchProp;
        if (sortable)
            flags |= ImGuiTableFlags.Sortable;
        var style = ImGui.GetStyle();
        var rowHeight = ImGui.GetTextLineHeight() + (style.CellPadding.Y * 2);
        var height = (rowHeight * (Math.Min(rows, GuestTableMaximumRows) + 1)) + (2 * GetUiScale());
        if (scrollX)
            height += style.ScrollbarSize;
        if (!ImGui.BeginTable(id, columns, flags, new Vector2(0, height)))
            return false;

        ImGui.TableSetupScrollFreeze(scrollX ? 1 : 0, 1);
        return true;
    }

    private static void ForEachVisibleRow<T>(IReadOnlyList<T> rows, Action<T> draw)
    {
        var clipper = ImGui.ImGuiListClipper();
        clipper.Begin(rows.Count);
        while (clipper.Step())
        {
            for (var index = clipper.DisplayStart; index < clipper.DisplayEnd; index++)
                draw(rows[index]);
        }
        clipper.End();
        clipper.Destroy();
    }

    private static void DrawCell(int column, string text)
    {
        if (ImGui.TableSetColumnIndex(column))
            ImGui.TextUnformatted(text);
    }

    private static (int Column, bool Descending) ReadTableSort(int defaultColumn)
    {
        var specs = ImGui.TableGetSortSpecs();
        return specs.IsNull || specs.SpecsCount == 0
            ? (defaultColumn, false)
            : (specs.Specs.ColumnIndex, specs.Specs.SortDirection == ImGuiSortDirection.Descending);
    }

    private static IReadOnlyList<T> Sorted<T, TKey>(IReadOnlyList<T> rows, Func<T, TKey> key, bool descending, IComparer<TKey>? comparer = null)
        => (descending ? rows.OrderByDescending(key, comparer) : rows.OrderBy(key, comparer)).ToList();

    /// <summary>What was worked out last for this section, or worked out anew when what it depends on has changed.</summary>
    private T Cached<T>(string section, object key, Func<T> compute)
        where T : class
    {
        if (guestLogCache.TryGetValue(section, out var entry) && entry.Key.Equals(key) && entry.Value is T known)
            return known;

        var value = compute();
        guestLogCache[section] = (key, value);
        return value;
    }

    // ---- text ------------------------------------------------------------

    private static string Clock(DateTimeOffset moment)
        => moment.ToString("HH:mm", CultureInfo.InvariantCulture);

    private static string Date(DateTimeOffset moment)
        => moment.ToString("ddd MMM dd", CultureInfo.InvariantCulture);

    private static string Minutes(TimeSpan span)
        => ((int)Math.Round(span.TotalMinutes)).ToString();

    private static string Stay(TimeSpan? span)
        => span switch
        {
            null => "--",
            { TotalMinutes: < 1 } => "<1m",
            { TotalHours: < 1 } value => $"{(int)value.TotalMinutes}m",
            { } value => $"{(int)value.TotalHours}h {value.Minutes:00}m",
        };

    private static string Count(int? value)
        => value?.ToString("00") ?? "--";

    private static string Ordinal(int number)
        => (number % 100) is >= 11 and <= 13
            ? $"{number}th"
            : (number % 10) switch
            {
                1 => $"{number}st",
                2 => $"{number}nd",
                3 => $"{number}rd",
                _ => $"{number}th",
            };

    private sealed record GuestLogTrends(
        HeatCell[,] Heatmap,
        IReadOnlyList<BusyTime> Busiest,
        IReadOnlyList<NightTrend> Nights,
        IReadOnlyList<NamedCount> Worlds,
        IReadOnlyList<NamedCount> DataCenters,
        IReadOnlyList<GuestTotals> RegularsByNights,
        IReadOnlyList<GuestTotals> RegularsByTime);

    /// <summary>A profile looked up and not found is worth remembering too.</summary>
    private sealed record GuestProfileLookup(GuestProfile? Profile);
}
