using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate;

/// <summary>The Network screen: everyone in sight, and for the venue managers the guest log above it.</summary>
internal sealed partial class CyberdeckWindow
{
    private void DrawNetworkView()
    {
        var guests = NetworkGuestScanner.Capture();
        var localPlayer = NetworkGuestScanner.CaptureLocal();
        if (IsVenueManager(localPlayer))
        {
            DrawGuestLog(guests.ToDictionary(guest => guest.Identity, StringComparer.OrdinalIgnoreCase));
            DrawNeonSeparator();
            ImGui.Spacing();
        }

        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "LOCAL NETWORK");
        if (guests.Count == 0 && localPlayer is null)
        {
            ImGui.TextWrapped("No local player signals detected.");
            return;
        }

        var uiScale = GetUiScale();
        if (!ImGui.BeginTable("network_players", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
            return;

        ImGui.TableSetupColumn("Player", ImGuiTableColumnFlags.WidthStretch, 2.0f);
        ImGui.TableSetupColumn("World", ImGuiTableColumnFlags.WidthStretch, 1.0f);
        ImGui.TableSetupColumn("Status", ImGuiTableColumnFlags.WidthFixed, 82 * uiScale);
        ImGui.TableHeadersRow();

        if (localPlayer is not null)
            DrawNetworkPlayerRow(localPlayer, isLocal: true);
        foreach (var guest in guests)
            DrawNetworkPlayerRow(guest, isLocal: false);

        ImGui.EndTable();
    }

    /// <summary>Figures in a grid, two to a row on a narrow deck and three or four on a wide one.</summary>
    private void DrawNetworkMetrics(string id, IReadOnlyList<(string Label, string Value)> metrics)
    {
        var compact = ImGui.GetContentRegionAvail().X < (460 * GetUiScale());
        var columns = compact ? 2 : metrics.Count % 3 == 0 ? 3 : 4;
        if (!ImGui.BeginTable(id, columns, ImGuiTableFlags.Borders | ImGuiTableFlags.SizingStretchSame))
            return;

        for (var index = 0; index < metrics.Count; index++)
        {
            if (index % columns == 0)
                ImGui.TableNextRow();
            DrawNetworkMetricCell(metrics[index].Label, metrics[index].Value);
        }

        ImGui.EndTable();
    }

    private static void DrawNetworkMetricCell(string label, string value)
    {
        ImGui.TableNextColumn();
        var available = ImGui.GetContentRegionAvail().X;
        var valueSize = ImGui.CalcTextSize(value);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, (available - valueSize.X) * 0.5f));
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, value);
        var labelSize = ImGui.CalcTextSize(label);
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + MathF.Max(0, (available - labelSize.X) * 0.5f));
        ImGui.TextDisabled(label);
    }

    private static string FormatNetworkDuration(DateTimeOffset startedAt)
    {
        var elapsed = DateTimeOffset.UtcNow - startedAt;
        return elapsed.TotalHours >= 1
            ? $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}"
            : $"{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private static string FormatGuestCount(double value)
    {
        var rounded = Math.Max(0, (int)Math.Round(value, MidpointRounding.AwayFromZero));
        return $"{rounded} {(rounded == 1 ? "guest" : "guests")}";
    }

    /// <param name="Value">Null where there is nothing to show, which is not a bar of zero.</param>
    private readonly record struct NetworkBar(double? Value, string Tooltip, bool IsLive = false, bool IsMuted = false);

    /// <summary>How many bars a graph has room for at the deck's width.</summary>
    private int MaximumGraphBars()
    {
        var uiScale = GetUiScale();
        var plotWidth = MathF.Max(120 * uiScale, ImGui.GetContentRegionAvail().X) - (38 * uiScale);
        return Math.Max(6, Math.Min(48, (int)(plotWidth / MathF.Max(4, 6 * uiScale))));
    }

    /// <summary>The deck's bar graph: the traffic of a night, its arrivals, and the nights of the trends.</summary>
    private void DrawNetworkBarGraph(
        string id,
        IReadOnlyList<NetworkBar> bars,
        string firstLabel,
        string lastLabel,
        int? maximum = null)
    {
        if (bars.Count == 0)
            return;

        var uiScale = GetUiScale();
        var availableWidth = MathF.Max(120 * uiScale, ImGui.GetContentRegionAvail().X);
        var graphHeight = 132 * uiScale;
        var graphMin = ImGui.GetCursorScreenPos();
        var graphMax = graphMin + new Vector2(availableWidth, graphHeight);
        ImGui.InvisibleButton($"##{id}", new Vector2(availableWidth, graphHeight));
        var graphHovered = ImGui.IsItemHovered();

        var drawList = ImGui.GetWindowDrawList();
        drawList.AddRectFilled(
            graphMin,
            graphMax,
            ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Panel, 0.92f)),
            3 * uiScale);
        drawList.AddRect(
            graphMin,
            graphMax,
            ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Border, 0.72f)),
            3 * uiScale);

        var plotMin = graphMin + new Vector2(31, 8) * uiScale;
        var plotMax = graphMax - new Vector2(7, 22) * uiScale;
        var plotWidth = MathF.Max(1, plotMax.X - plotMin.X);
        var plotHeight = MathF.Max(1, plotMax.Y - plotMin.Y);
        var highest = bars.Max(bar => bar.Value ?? 0);
        var yMaximum = maximum ?? Math.Max(1, (int)Math.Ceiling(highest));

        var axisColor = ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.TextMuted, 0.72f));
        var gridColor = ImGui.GetColorU32(CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Border, 0.34f));
        // A scale of one guest has nothing to write halfway up.
        var divisions = yMaximum > 1 ? 2 : 1;
        for (var division = 0; division <= divisions; division++)
        {
            var progress = division / (float)divisions;
            var y = plotMax.Y - (plotHeight * progress);
            drawList.AddLine(new Vector2(plotMin.X, y), new Vector2(plotMax.X, y), gridColor, MathF.Max(1, uiScale));
            var label = (yMaximum * progress).ToString(yMaximum % 2 == 0 ? "0" : "0.#", System.Globalization.CultureInfo.InvariantCulture);
            var labelSize = ImGui.CalcTextSize(label);
            drawList.AddText(
                new Vector2(plotMin.X - labelSize.X - (5 * uiScale), y - (labelSize.Y * 0.5f)),
                axisColor,
                label);
        }

        drawList.AddLine(plotMin, new Vector2(plotMin.X, plotMax.Y), axisColor, MathF.Max(1, uiScale));
        drawList.AddLine(new Vector2(plotMin.X, plotMax.Y), plotMax, axisColor, MathF.Max(1, uiScale));

        var gap = MathF.Max(1, uiScale);
        // A single night is a bar, not a wall.
        var barWidth = MathF.Min(
            28 * uiScale,
            MathF.Max(2, (plotWidth - (gap * Math.Max(0, bars.Count - 1))) / bars.Count));
        var mouse = ImGui.GetIO().MousePos;
        for (var index = 0; index < bars.Count; index++)
        {
            var bar = bars[index];
            var barLeft = plotMin.X + (index * (barWidth + gap));
            var barRight = MathF.Min(plotMax.X, barLeft + barWidth);
            var value = bar.Value ?? 0;
            var hovered = graphHovered && mouse.X >= barLeft && mouse.X < barRight + gap && mouse.Y >= plotMin.Y && mouse.Y <= plotMax.Y;
            if (value > 0)
            {
                var color = hovered
                    ? CyberdeckTheme.Palette.Text
                    : bar.IsLive
                        ? CyberdeckTheme.Palette.Amber
                        : bar.IsMuted
                            ? CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.TextMuted, 0.60f)
                            : Math.Abs(value - highest) < 0.001
                                ? CyberdeckTheme.Palette.Magenta
                                : CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Cyan, 0.76f);
                var barTop = plotMax.Y - (float)(Math.Min(value, yMaximum) / yMaximum * plotHeight);
                drawList.AddRectFilled(new Vector2(barLeft, barTop), new Vector2(barRight, plotMax.Y), ImGui.GetColorU32(color));
            }

            if (hovered)
                ImGui.SetTooltip(bar.IsLive ? $"{bar.Tooltip}\nStill open" : bar.Tooltip);
        }

        drawList.AddText(new Vector2(plotMin.X, plotMax.Y + (4 * uiScale)), axisColor, firstLabel);
        // Under the end of the last bar, which a few bars leave short of the plot's edge.
        var barsEnd = MathF.Min(plotMax.X, plotMin.X + (bars.Count * (barWidth + gap)) - gap);
        drawList.AddText(
            new Vector2(
                MathF.Max(
                    plotMin.X + ImGui.CalcTextSize(firstLabel).X + (8 * uiScale),
                    barsEnd - ImGui.CalcTextSize(lastLabel).X),
                plotMax.Y + (4 * uiScale)),
            axisColor,
            lastLabel);
    }

    private void DrawNetworkPlayerRow(NetworkGuestObservation guest, bool isLocal)
    {
        ImGui.TableNextRow();
        ImGui.TableSetColumnIndex(0);
        if (isLocal)
        {
            ImGui.PushStyleColor(ImGuiCol.Text, CyberdeckTheme.Palette.Cyan);
        }
        else if (guest.IsFriend)
        {
            var glow = config.ReduceMotion
                ? 1.0f
                : 0.80f + MathF.Sin((float)ImGui.GetTime() * 3.0f) * 0.20f;
            ImGui.PushStyleColor(ImGuiCol.Text, CyberdeckTheme.WithAlpha(CyberdeckTheme.Palette.Amber, glow));
        }
        var playerLabel = isLocal
            ? $"YOU // {guest.Player.Name.TextValue}"
            : guest.IsFriend
                ? $"★ {guest.Player.Name.TextValue}"
                : guest.Player.Name.TextValue;
        if (ImGui.Selectable($"{playerLabel}##network_{guest.Identity}"))
            PluginService.Targets.Target = guest.Player;
        if (isLocal)
        {
            ImGui.PopStyleColor();
            DrawHoverTooltip("You // not counted as a guest");
        }
        else if (guest.IsFriend)
        {
            ImGui.PopStyleColor();
            DrawHoverTooltip("★ Friend");
        }

        ImGui.TableSetColumnIndex(1);
        ImGui.TextUnformatted(guest.HomeWorld);

        ImGui.TableSetColumnIndex(2);
        var hasStatus = false;
        if (guest.HasWeapon)
        {
            DrawNetworkStatusIcon(
                "weapon.png",
                "Weapon",
                guest.OffhandOut ? "Weapon/offhand drawn" : "Weapon drawn",
                CyberdeckTheme.Palette.Amber);
            hasStatus = true;
        }
        if (!string.IsNullOrWhiteSpace(guest.MinionName))
        {
            if (hasStatus)
                ImGui.SameLine();
            DrawNetworkStatusIcon(
                "minion.png",
                "Minion",
                $"Visible minion: {guest.MinionName}",
                CyberdeckTheme.Palette.Cyan);
            hasStatus = true;
        }
        if (guest.IsPartyMember)
        {
            if (hasStatus)
                ImGui.SameLine();
            ImGui.TextColored(CyberdeckTheme.Palette.Success, "P");
            DrawHoverTooltip("Party member");
            hasStatus = true;
        }
        if (!hasStatus)
            ImGui.TextDisabled("—");
    }

    private void DrawNetworkStatusIcon(string imageName, string fallbackText, string tooltip, Vector4 tint)
    {
        var wrap = GetTextureWrap(imageName);
        if (wrap is not null)
        {
            var maxSize = 18 * GetUiScale();
            var scale = MathF.Min(maxSize / MathF.Max(1, wrap.Width), maxSize / MathF.Max(1, wrap.Height));
            var size = new Vector2(wrap.Width * scale, wrap.Height * scale);
            ImGui.Image(wrap.Handle, size, Vector2.Zero, Vector2.One, tint);
        }
        else
            ImGui.TextUnformatted(fallbackText);

        DrawHoverTooltip(tooltip);
    }
}
