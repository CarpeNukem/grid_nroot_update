using System;
using System.Linq;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>
/// How much of the stage show this deck draws (the owner, 2026-12-11: guests shouldn't need /grid stage, so "some small
/// settings on main window, like 'effects level' ... with hover hint that it hits performance"). Each deck's own, never
/// shared: it depends on the PC. The show itself is the same at every level; a lower one leaves the heavier parts out.
/// </summary>
internal enum StageEffects
{
    /// <summary>No stage show on this deck: the venue as built. The deck stops following the venue's show until it's back on.</summary>
    Off,

    /// <summary>No real lights (the beams, lasers and LEDs still glow), no haze or fog, the screens on their logos.</summary>
    Low,

    /// <summary>Everything, but the stage's lights cast no shadows.</summary>
    Medium,

    /// <summary>Everything, the stage's lights casting shadows as the show has them.</summary>
    Full,
}

/// <summary>The STAGE EFFECTS row on the deck's home screen: the level, and what each costs on hover.</summary>
internal static class StageEffectsRow
{
    public static StageEffects Of(PluginConfig config)
        => Enum.IsDefined((StageEffects)config.StageEffects) ? (StageEffects)config.StageEffects : StageEffects.Full;

    public static string Name(StageEffects level) => level switch
    {
        StageEffects.Off => "Off",
        StageEffects.Low => "Low",
        StageEffects.Medium => "Medium",
        _ => "Full",
    };

    private const string Hint =
        "How much of the DJ stage's show your deck draws at the venue: its lights, lasers, LED screens and dance floor.\n" +
        "Higher levels cost frame rate. Turn it down if the game slows at the venue.\n\n" +
        "Full: everything. The stage's lights cast shadows, the heaviest part.\n" +
        "Medium: the lights without shadows.\n" +
        "Low: no real lights (the beams, lasers and LEDs still glow), no haze or fog, logos on the screens.\n" +
        "Off: no stage show; the venue as built.";

    public static void Draw(PluginConfig config, float uiScale)
    {
        var level = Of(config);
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "STAGE EFFECTS");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Hint);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110f * uiScale);
        if (ImGui.BeginCombo("##stage_effects", Name(level)))
        {
            foreach (var choice in Enum.GetValues<StageEffects>().Reverse())
            {
                if (ImGui.Selectable(Name(choice), choice == level) && choice != level)
                {
                    config.StageEffects = (int)choice;
                    config.Save();
                }
            }
            ImGui.EndCombo();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Hint);
    }
}