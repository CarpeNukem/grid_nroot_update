using Dalamud.Bindings.ImGui;

namespace GridNrootUpdate.Stage;

/// <summary>Stage Control's SHARED SHOW: the link to the venue's stage hall, and who set the show playing.</summary>
internal sealed partial class StageControlWindow
{
    private void DrawShare()
    {
        var share = stage.Share;
        ImGui.TextColored(CyberdeckTheme.Palette.Cyan, "SHARED SHOW");
        ImGui.SameLine();
        var follow = share.Follow;
        if (ImGui.Checkbox("Follow the venue's show", ref follow))
            share.Follow = follow;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("At the venue, every deck plays the settings a DJ or a manager last set. Off: your own settings, and no link to the relay.");

        var trouble = share is { Follow: true, Linked: false, LinkError: not null };
        ImGui.TextColored(trouble ? CyberdeckTheme.Palette.Amber : CyberdeckTheme.Palette.TextMuted, share.Status);
        if (share.Waiting)
        {
            ImGui.SameLine();
            if (ImGui.SmallButton("LINK NOW"))
                share.LinkNow();
        }

        if (share.Linked)
        {
            var by = share.ShowBy is null
                ? "No show set yet: each deck plays its own settings."
                : $"Lights set by {share.ShowBy}" + (share.ShowAt is { } at ? $" at {at.ToLocalTime():HH:mm}." : ".");
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, by);
            ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, share.Drives
                ? "What you change below goes out half a second after you stop. The beat stays each deck's own, from the music it hears."
                : "What you change below stays on your screen until the next change from the DJ.");
        }

        if (share.Refusal is { } refusal)
            ImGui.TextColored(CyberdeckTheme.Palette.Error, refusal);

        ImGui.TextColored(CyberdeckTheme.Palette.TextMuted, "Your own: real lights, shadows, beat timing, gain and the test light.");
    }
}
