using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate.Stage;

/// <summary>
/// The speaker wall behind the DJ (the owner, 2026-12-11: "build the speaker wall (in gear shaders, so got light on
/// them)" and "make them separately toggleable"): five stacks of the VFX project's (TrussModel.SpeakerWall.cs), stood
/// with the truss in the bg.shpk material the heads light, each shown or hidden on its own. Off until a DJ puts it up;
/// while any stack stands the back screen is down (with it up the floor sees 2 to 11 % of the stacks' faces).
/// With the speakers' lights:
///   rings    a glowing ring over each speaker's flange (StageRig.Rings.cs), from the Medium effects level.
///   panel    the middle stack's LED panel shows the spectrum in the screens' colours, its bars on the panel's pixels.
/// With the sound waves: one haze ring from the wall's middle on the beat, wider than the speakers' (one for all five
/// stacks: five side by side would run into each other).
/// </summary>
internal sealed unsafe partial class StageRig
{
    /// <summary>The wall's stacks as the windows name them, north to south: the floor's left to right.</summary>
    public static readonly (string Id, string Name)[] WallNames =
    [
        ("WALL1", "Left outer stack"), ("WALL2", "Left inner stack"), ("WALL3", "Middle stack (LED panel)"),
        ("WALL4", "Right inner stack"), ("WALL5", "Right outer stack"),
    ];

    // The panel's spectrum: a bar every PanelColumnsPerBar of its pixel columns, PanelBarFill of them lit; heights in
    // whole rows, at least one; the held peak a row's cap.
    private const int PanelColumnsPerBar = 2;
    private const float PanelBarFill = 0.75f, PanelCapRows = 0.6f;

    // The wall's wave: from the standing stacks' middle, WallWaveUp over their faces' middles (over the floor's sight
    // lines: the stage hides its own top below about 27.2 to 28.4), from WallWaveFrom to WallWaveTo out WallWaveOut.
    private const float WallWaveUp = 1.0f, WallWaveFrom = 1.0f, WallWaveTo = 3.0f, WallWaveOut = 3.5f;

    /// <summary>The wall's stacks, north to south: none before the layout is read.</summary>
    public string[] WallStacks { get; private set; } = [];

    /// <summary>The wall's stacks as the VFX project laid them out (for STAGE's scene).</summary>
    public IReadOnlyList<WallStack> WallLayout => layout?.Walls ?? [];

    /// <summary>Whether the speaker wall is up (each stack also by its own switch).</summary>
    public bool SpeakerWall { get; set; }

    /// <summary>The wall stands on this deck: up, on the venue's stage, with the truss shown.</summary>
    private bool WallHere => SpeakerWall && place?.Moments is not null && ShowTruss;

    /// <summary>Whether a stack stands now.</summary>
    public bool WallStands(string id) => WallHere && TrussLayout.IsWall(id) && IsOn(id);

    /// <summary>Whether any stack stands (the back screen comes down for it).</summary>
    public bool WallUp => WallHere && WallStacks.Any(IsOn);

    /// <summary>The standing stacks, one bit each in the layout's order (the LEDs are laid out again when it changes).</summary>
    private int WallMask()
    {
        var mask = 0;
        var walls = layout?.Walls ?? [];
        for (var i = 0; i < walls.Length && i < 31; i++)
            if (WallStands(walls[i].Id))
                mask |= 1 << i;
        return mask;
    }

    /// <summary>The stacks switched off, as the shared show carries them: their numbers run together ("24": WALL2 and WALL4).</summary>
    public string WallOff
    {
        get
        {
            var text = new StringBuilder();
            foreach (var id in lightsOff.Where(TrussLayout.IsWall).Order(StringComparer.Ordinal))
                text.Append(id[4..]);
            return text.ToString();
        }
        set
        {
            lightsOff.RemoveWhere(TrussLayout.IsWall);
            foreach (var digit in value.Where(char.IsAsciiDigit))
                if (WallStacks.Contains($"WALL{digit}"))
                    lightsOff.Add($"WALL{digit}");
        }
    }

    // The stacks the LEDs were laid out on, by the pieces' Speaker index, with their stands.
    private List<(WallStack Stack, TrussStand Stand)> wallLit = [];
    private readonly float[] panelShown = new float[64];

    /// <summary>The wall's LED pieces for a layout: the spectrum on the middle stack's panel.</summary>
    private void LayWall(List<LedPiece> laid, LedLayout layout, Vector3[] screenPalette)
    {
        wallLit = [];
        var walls = this.layout?.Walls ?? [];
        if (!layout.SpeakerLights || layout.Wall == 0)
            return;
        for (var i = 0; i < walls.Length && i < 31; i++)
        {
            if ((layout.Wall & (1 << i)) == 0 || !trussBySpot.TryGetValue("truss_" + walls[i].Id, out var stand))
                continue;
            var stack = walls[i];
            var index = wallLit.Count;
            wallLit.Add((stack, stand));
            void Add(PieceKind kind, int a, int b, int model)
                => laid.Add(new LedPiece
                {
                    Spot = new FurnitureSpot($"wall_{stack.Id}_{kind}_{a:00}_{b:00}_{model:00}", 4000 + laid.Count, stand.Spot.Position, stand.Spot.Rotation),
                    Kind = kind,
                    Model = model,
                    A = a,
                    B = b,
                    Screen = -1,
                    Speaker = index,
                });
            if (stack.Panel is { } panel)
            {
                var bars = PanelBars(panel);
                for (var b = 0; b < bars; b++)
                {
                    var colour = LedBar(LedColours.Nearest(StagePalettes.Along(screenPalette, b / (float)Math.Max(1, bars - 1))));
                    Add(PieceKind.WallBar, b, 0, colour);
                    Add(PieceKind.WallCap, b, 0, colour);
                }
            }
        }
    }

    private int PanelBars(WallPanel panel) => Math.Clamp(panel.Columns / PanelColumnsPerBar, 1, panelShown.Length);

    /// <summary>Once a frame, before the pieces are posed: the panel's bars fall back gently, as the edge's.</summary>
    private void StepWallPanel(bool hearing, float dt)
    {
        var panel = wallLit.Select(w => w.Stack.Panel).FirstOrDefault(p => p is not null);
        if (panel is null)
            return;
        var bars = PanelBars(panel);
        for (var b = 0; b < bars; b++)
        {
            var wanted = hearing ? Share(ledFrame.Bands, b, bars) : 0f;
            panelShown[b] = wanted >= panelShown[b] ? wanted : MathF.Max(wanted, panelShown[b] - BarFall * dt);
        }
    }

    private PartPose WallPose(LedPiece piece, bool hearing)
    {
        if (piece.Speaker < 0 || piece.Speaker >= wallLit.Count)
            return PartPose.Hidden;
        var (stack, stand) = wallLit[piece.Speaker];
        if (!WallStands(stack.Id))
            return PartPose.Hidden;
        switch (piece.Kind)
        {
            default: // WallBar, WallCap: on the panel's pixels.
            {
                if (stack.Panel is not { } panel)
                    return PartPose.Hidden;
                var bars = PanelBars(panel);
                var pitch = panel.Width / panel.Columns;
                var rowPitch = panel.Height / panel.Rows;
                var yaw = Quaternion.Inverse(Quaternion.CreateFromAxisAngle(Vector3.UnitY, stand.Spot.Rotation));
                var middle = Vector3.Transform(panel.Middle - stand.Spot.Position, yaw);
                var across = Vector3.Transform(panel.Across, yaw);
                // Out of the panel: across × up is its facing (west, at the floor).
                var out_ = Vector3.Transform(Vector3.Cross(panel.Across, panel.Up), yaw);
                var foot = middle - new Vector3(0f, panel.Height / 2f, 0f)
                    + across * (-panel.Width / 2f + (piece.A + 0.5f) * PanelColumnsPerBar * pitch)
                    + out_ * panel.DrawOut;
                var width = PanelColumnsPerBar * pitch * PanelBarFill;
                if (piece.Kind == PieceKind.WallBar)
                {
                    var rows = Math.Clamp((int)MathF.Round(panelShown[piece.A] * panel.Rows), 1, panel.Rows);
                    return new PartPose(foot, Quaternion.Identity, true, new Vector3(width, rows * rowPitch - rowPitch * 0.15f, 1f));
                }
                var peak = hearing ? Share(ledFrame.Peaks, piece.A, bars) : 0f;
                if (peak <= 0.02f)
                    return PartPose.Hidden;
                var lit = Math.Clamp((int)MathF.Round(panelShown[piece.A] * panel.Rows), 1, panel.Rows);
                var row = Math.Clamp(Math.Max(lit + 1, (int)MathF.Round(peak * panel.Rows)), 1, panel.Rows - 1);
                return new PartPose(foot + new Vector3(0f, row * rowPitch, 0f), Quaternion.Identity, true, new Vector3(width, rowPitch * PanelCapRows, 1f));
            }
        }
    }

    /// <summary>The bands' level at t (0 the lowest band, 1 the highest), the two nearest mixed.</summary>
    private static float Level(float[] bands, float t)
    {
        if (bands.Length == 0)
            return 0f;
        var at = Math.Clamp(t, 0f, 1f) * (bands.Length - 1);
        var low = (int)MathF.Floor(at);
        var high = Math.Min(bands.Length - 1, low + 1);
        return Math.Clamp(bands[low] + (bands[high] - bands[low]) * (at - low), 0f, 1f);
    }

    // The wall's waves: one for each of the speakers' slots.
    private readonly Spawned[] wallWaves = Enumerable.Range(0, WaveSlots).Select(_ => new Spawned()).ToArray();

    /// <summary>The wall's wave on the beat, with the speakers' (the same ages and colours), from the standing stacks' middle.</summary>
    private void UpdateWallWaves(bool show)
    {
        var standing = (layout?.Walls ?? []).Where(w => WallStands(w.Id)).ToList();
        if (!show || standing.Count == 0)
        {
            RemoveWallWaves();
            return;
        }
        var face = standing.Aggregate(Vector3.Zero, (sum, w) => sum + w.Face) / standing.Count;
        var facing = Vector3.Normalize(standing.Aggregate(Vector3.Zero, (sum, w) => sum + w.Facing));
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(facing.X, facing.Z));
        for (var slot = 0; slot < WaveSlots; slot++)
        {
            var effect = wallWaves[slot];
            var age = waveAge[slot];
            if (float.IsNaN(age) || age >= WaveSeconds)
            {
                effect.Remove();
                continue;
            }
            var p = age / WaveSeconds;
            var spread = 1f - (1f - p) * (1f - p);
            var centre = face + new Vector3(0f, WallWaveUp, 0f) + facing * (WaveFront + WallWaveOut * spread);
            var colour = Additive(waveColour[slot], WaveStrength * MathF.Pow(1f - p, WaveFade));
            if (effect.Ensure(WaveEffect))
                effect.Place(centre, turn, new Vector3(WallWaveFrom + (WallWaveTo - WallWaveFrom) * spread), new Vector4(colour, 1f));
        }
    }

    private void RemoveWallWaves()
    {
        foreach (var effect in wallWaves)
            effect.Remove();
    }
}
