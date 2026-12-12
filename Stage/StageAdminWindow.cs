using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>
/// ADMIN (/grid admin): the owner's own moments, kept out of STAGE (the owner, 2026-12-11: "another admin menu where I
/// can do different stuff... like maybe firing huge firework"; "Just me"). For now the fireworks: a volley of the game's
/// festival fireworks over the stage, or the screens counting down from 10 with the volley bursting on zero. Both go to
/// every deck at the venue as counts in the shared show, like a DJ's moments, when this deck drives the show. And the
/// snow over the club (2026-12-12), a setting of the same show: it needs no rig, and stays on until it's switched off.
/// </summary>
internal sealed class StageAdminWindow
{
    private readonly StageControl stage;
    private readonly Func<float> uiScale;
    private bool open, focus;
    private string said = string.Empty;

    public StageAdminWindow(StageControl stage, Func<float> uiScale)
    {
        this.stage = stage;
        this.uiScale = uiScale;
    }

    public bool IsOpen => open;

    public void Open()
    {
        open = true;
        focus = true;
    }

    public void Draw()
    {
        // The owner's alone: closed on anyone else's character.
        if (!open || !StageControl.IsOwner())
            return;

        var scale = uiScale();
        using var fontScale = CyberdeckTheme.PushFontScale(scale);
        using var theme = CyberdeckTheme.Push(scale);
        ImGui.SetNextWindowSize(new Vector2(380, 380) * scale, ImGuiCond.FirstUseEver);
        if (focus)
        {
            ImGui.SetNextWindowFocus();
            focus = false;
        }

        if (!ImGui.Begin("ADMIN###grid_admin", ref open))
        {
            ImGui.End();
            return;
        }

        var rig = stage.Rig;
        if (stage.Share.Drives)
            ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "Plays at every deck at the venue.");
        else
            ImGui.TextColored(CyberdeckTheme.Palette.Magenta, "This deck only: it isn't driving the shared show.");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("What's set or fired here goes to every deck at the venue while this deck drives the shared show\n(linked as a manager or the DJ in STAGE). Unlinked, it plays here alone.");

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "FIREWORKS");
        if (!rig.HasMoments)
            ImGui.TextColored(CyberdeckTheme.Palette.Magenta, "Hang the rig on the venue's stage first (STAGE).");
        var size = rig.FireworkSize;
        ImGui.SetNextItemWidth(200 * scale);
        if (ImGui.SliderFloat("Size", ref size, StageRig.LeastFireworkSize, StageRig.MostFireworkSize, "%.2f"))
            rig.FireworkSize = size;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Of the game's festival fireworks, which burst 150 yalms up at 1:\ntheir climb and their bursts alike. They burst over the stage's back at any size.");

        Shot(rig, StageShot.Fireworks, "FIRE FIREWORKS", "A volley of eight over the stage, two a second.");
        ImGui.SameLine();
        Shot(rig, StageShot.Countdown, "COUNTDOWN", $"The screens count down from {StageRig.CountFrom}, a pip each second and a long beep on zero;\nthe rockets go up in time to burst on zero.");
        if (rig.CountShown > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(CyberdeckTheme.Palette.Magenta, rig.CountShown.ToString());
        }

        if (said.Length > 0)
        {
            ImGui.Spacing();
            ImGui.TextWrapped(said);
        }

        ImGui.Spacing();
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SNOW");
        DrawSnow(stage.Snow, scale);

        ImGui.End();
    }

    private static void DrawSnow(Snowfall snow, float scale)
    {
        var on = snow.Strength != SnowStrength.Off;
        if (ImGui.Checkbox("Snow over the club###admin_snow", ref on))
            snow.Strength = on ? snow.Chosen : SnowStrength.Off;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("The Christmas mod's snow, falling on the rooftop club on every deck: nobody needs the mod.\nIt needs no rig, and stays on until you switch it off.\nA deck with STAGE EFFECTS on Low draws the light snow; on Off, none.");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(110 * scale);
        if (ImGui.BeginCombo("###admin_snow_strength", (on ? snow.Strength : snow.Chosen).ToString()))
        {
            foreach (var strength in new[] { SnowStrength.Light, SnowStrength.Medium, SnowStrength.Heavy })
            {
                if (!ImGui.Selectable(strength.ToString(), strength == (on ? snow.Strength : snow.Chosen)))
                    continue;
                snow.Chosen = strength;
                if (on)
                    snow.Strength = strength;
            }
            ImGui.EndCombo();
        }
        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, snow.Status);
    }

    private void Shot(StageRig rig, StageShot shot, string label, string about)
    {
        var wait = rig.CooldownLeft(shot);
        ImGui.BeginDisabled(wait > 0f || !rig.HasMoments);
        if (ImGui.Button(wait > 0f ? $"{label} ({MathF.Ceiling(wait):0})###admin{shot}" : $"{label}###admin{shot}"))
            said = rig.Fire(shot);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip(about);
    }
}
