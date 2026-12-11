using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>
/// Stage Control's PERFORMANCE: what the show costs this PC (the owner, 2026-12-11: "how we can measure performance
/// drop"). The game's frames, the deck's own time a frame part by part, what the stage has standing, and a sweep through
/// the STAGE EFFECTS levels that measures each.
/// </summary>
internal sealed partial class StageControlWindow
{
    private const string FramesHint =
        "The game's frames over the last 5 seconds. The slowest 1 % is the slowest frame in every 100, averaged: " +
        "stutter shows there while the average hides it.\n\n" +
        "With the game's frame rate capped (System Configuration > Display Settings > Frame Rate Threshold), a cost under " +
        "the cap doesn't show: set it to none while measuring.";

    private const string DeckHint =
        "The deck's own CPU time a frame, part by part (the last second). The game drawing the stage's lights, shadows, " +
        "effects and models isn't in here: that shows only in the frame time above, and in the sweep.";

    private void DrawPerformance(float scale)
    {
        if (!ImGui.CollapsingHeader("PERFORMANCE###stage_performance", ImGuiTreeNodeFlags.DefaultOpen))
            return;

        var perf = stage.Performance;
        var live = perf.Live;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "FRAMES");
        ImGui.SameLine();
        if (live.Frames == 0)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "measuring...");
        else
        {
            ImGui.TextUnformatted($"{live.Fps:0.0} fps   {live.FrameMs:0.00} ms a frame   slowest 1 %:");
            ImGui.SameLine();
            // Stutter: the slowest frames half again as long as the average, or more.
            ImGui.TextColored(live.SlowestMs > live.FrameMs * 1.5f ? CyberdeckTheme.Palette.Amber : CyberdeckTheme.Palette.Text, $"{live.SlowestMs:0.00} ms");
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(FramesHint);

        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "THE DECK");
        ImGui.SameLine();
        var share = live.FrameMs > 0f ? live.DeckMs / live.FrameMs : 0f;
        ImGui.TextUnformatted($"{live.DeckMs:0.000} ms a frame ({share:0.0%} of it), slowest {live.DeckPeakMs:0.00} ms");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(DeckHint);

        var counts = perf.Counts;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "STANDING");
        ImGui.SameLine();
        ImGui.TextUnformatted($"{counts.Lights} real lights ({counts.Shadowed} with shadows)   {counts.Effects} effects   {counts.Models} models");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("What the stage has in the scene now: the rig's and the test light's real lights, the effects (beams, lens glows, lasers, haze, rings...) and the models (heads, truss, LEDs, screens, mirror ball).");
        ImGui.SameLine();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"at STAGE EFFECTS {StageEffectsRow.Name(stage.Effects)}");

        DrawParts(scale);
        ImGui.Spacing();
        DrawSweep(scale);
    }

    private void DrawParts(float scale)
    {
        var parts = stage.Performance.Parts.Where(p => p.PeakMs > 0f).OrderByDescending(p => p.AverageMs).ToArray();
        if (parts.Length == 0)
            return;
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(4, 2) * scale);
        var height = MathF.Min(parts.Length, 10) * ImGui.GetTextLineHeightWithSpacing() + ImGui.GetFrameHeightWithSpacing();
        if (!ImGui.BeginTable("stage_perf_parts", 3, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY,
                new Vector2(0, height)))
        {
            ImGui.PopStyleVar();
            return;
        }
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableSetupColumn("Part", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("ms a frame", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("ms a frame").X);
        ImGui.TableSetupColumn("slowest", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("slowest  ").X);
        ImGui.TableHeadersRow();
        foreach (var (name, average, peak) in parts)
        {
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TextUnformatted(name);
            ImGui.TableSetColumnIndex(1);
            // A part over a millisecond a frame on average is worth a look; over 5 in one frame, a hitch.
            ImGui.TextColored(average >= 1f ? CyberdeckTheme.Palette.Amber : CyberdeckTheme.Palette.Text, $"{average:0.000}");
            ImGui.TableSetColumnIndex(2);
            ImGui.TextColored(peak >= 5f ? CyberdeckTheme.Palette.Amber : CyberdeckTheme.Palette.TextMuted, $"{peak:0.00}");
        }
        ImGui.EndTable();
        ImGui.PopStyleVar();
    }

    private void DrawSweep(float scale)
    {
        var perf = stage.Performance;
        if (perf.Sweeping)
        {
            ImGui.ProgressBar(perf.SweepProgress, new Vector2(-1, 0), perf.SweepState);
            if (ImGui.Button("STOP SWEEP"))
                perf.CancelSweep("stopped from Stage Control");
            ImGui.SameLine();
            ImGui.TextColored(CyberdeckTheme.Palette.Amber, "Stand still, camera on the stage. Your level comes back after.");
        }
        else
        {
            var rigUp = stage.Rig.IsUp;
            ImGui.BeginDisabled(!rigUp);
            using (CyberdeckTheme.PushAccentButton())
            {
                if (ImGui.Button("SWEEP EFFECTS LEVELS"))
                    perf.StartSweep();
            }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip(rigUp
                    ? $"Steps STAGE EFFECTS through Full, Medium, Low and Off: {StagePerformance.SettleSeconds:0} s to settle, then {StagePerformance.MeasureSeconds:0} s measured at each " +
                      $"(about {SweepSeconds():0} s in all). Then your own level comes back, the rig is hung again if Off took it down, and the table goes to the log."
                    : "Hang the rig first: on the stage, or over you.");
            ImGui.SameLine();
            if (ImGui.Button("SNAPSHOT TO LOG"))
                perf.Snapshot();
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Writes the numbers above, every part, and the last sweep to the Dalamud log ([stage perf]).");
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted,
                "For the sweep: stand still with the camera on the stage, the music playing, and the game's frame rate uncapped.");
        }

        var results = perf.Results;
        if (results.Count == 0)
            return;
        DrawSweepTable(scale);
        if (!perf.Sweeping && perf.SweptAt != default)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, $"Swept at {perf.SweptAt:HH:mm}, written to the log.");
        if (perf.SweepNote.Length > 0)
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, perf.SweepNote);
    }

    private void DrawSweepTable(float scale)
    {
        var results = stage.Performance.Results;
        // What each level costs over Off: the frame time it adds (once Off is measured, the last).
        var off = results.FirstOrDefault(r => r.Level == StageEffects.Off);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(4, 2) * scale);
        if (!ImGui.BeginTable("stage_perf_sweep", 8, ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp))
        {
            ImGui.PopStyleVar();
            return;
        }
        ImGui.TableSetupColumn("Level", ImGuiTableColumnFlags.WidthStretch);
        foreach (var name in new[] { "fps", "frame ms", "over Off", "slow 1%", "deck ms", "lights", "effects" })
            ImGui.TableSetupColumn(name, ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize(name + " ").X);
        ImGui.TableHeadersRow();
        foreach (var r in results)
        {
            var f = r.Frames;
            ImGui.TableNextRow();
            ImGui.TableSetColumnIndex(0);
            ImGui.TextUnformatted(StageEffectsRow.Name(r.Level));
            ImGui.TableSetColumnIndex(1);
            ImGui.TextUnformatted($"{f.Fps:0.0}");
            ImGui.TableSetColumnIndex(2);
            ImGui.TextUnformatted($"{f.FrameMs:0.00}");
            ImGui.TableSetColumnIndex(3);
            if (off is not null && r.Level != StageEffects.Off)
            {
                var added = f.FrameMs - off.Frames.FrameMs;
                ImGui.TextColored(added >= 2f ? CyberdeckTheme.Palette.Amber : CyberdeckTheme.Palette.Text, $"{added:+0.00;-0.00}");
            }
            else
                ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "-");
            ImGui.TableSetColumnIndex(4);
            ImGui.TextUnformatted($"{f.SlowestMs:0.00}");
            ImGui.TableSetColumnIndex(5);
            ImGui.TextUnformatted($"{f.DeckMs:0.000}");
            ImGui.TableSetColumnIndex(6);
            ImGui.TextUnformatted($"{r.Counts.Lights}/{r.Counts.Shadowed}");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip($"{r.Counts.Lights} real lights, {r.Counts.Shadowed} casting shadows; {r.Counts.Models} models.");
            ImGui.TableSetColumnIndex(7);
            ImGui.TextUnformatted($"{r.Counts.Effects}");
        }
        ImGui.EndTable();
        ImGui.PopStyleVar();
    }

    private static float SweepSeconds()
        => (StagePerformance.SettleSeconds + StagePerformance.MeasureSeconds) * StagePerformance.SweepLevels.Length;
}
