using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate.Stage;

/// <summary>How the stage's front edge shows the music (the owner, 2026-12-11: "instead of bars, also 'pixelated' like older boomboxes, and maybe some others, waveform, waveline").</summary>
internal enum EdgeStyle
{
    /// <summary>A bar per band each side of the logo, bass by the logo, with peak caps.</summary>
    Bars,

    /// <summary>The bars as stacked blocks, a boombox's level meter, coloured up the stack, the peak block held.</summary>
    Blocks,

    /// <summary>The music's loudness over the last second and a half, from the logo outward, mirrored about the middle.</summary>
    Waveform,

    /// <summary>The sound's own wave as a line, as an oscilloscope draws it.</summary>
    Waveline,
}

/// <summary>What an LED screen shows (the owner, 2026-12-11: the middle screen and the side screens each their own, "and also have few options of visualizers there").</summary>
internal enum ScreenShow
{
    Logo,

    /// <summary>The spectrum as columns of lit LED blocks, coloured up the screen, the peak held.</summary>
    Spectrum,

    /// <summary>The loudness over the last moments, from the middle outward, mirrored about the middle row.</summary>
    Waveform,

    /// <summary>The sound's wave as a pixel line.</summary>
    Waveline,
}

/// <summary>
/// The stage's LED visualisers: on the front edge (see <see cref="EdgeLayout"/>) and on the LED screens. Built of the LED
/// kit's solid bars (tools/PropBuilder ledkit), each in one of the kit's colours (<see cref="LedColours"/>). Every piece
/// stands at a spot of its own, laid out for the style, the screens' shows and the colours, which slide along a step
/// each bar while music plays (the owner, 2026-12-11). When any of them changes the pieces are laid out again: the new
/// ones stand hidden, and once they've all loaded they show and the old ones go in the same frame, so a change never
/// blinks. Every frame each piece is sized, placed or hidden from the music.
///
/// The pieces are solid models, not effects: the edge's band is a characterscroll drawn see-through, after every effect
/// and over them (the owner: "bars are behind characterscrolls", 2026-12-10), while a model writes depth first and
/// keeps it behind.
/// </summary>
internal sealed unsafe partial class StageRig
{
    // The kit's models: led_bar_00 .. 48. Bump with tools/PropBuilder/LedKitModel.cs's prefix. They glow LedGlow of their
    // colour (the owner, 2026-12-11: the edge "very bright" at 1): a change needs a new prefix, or the game keeps the old.
    private const string LedPrefix = "grid_led2_";
    private const float LedGlow = 0.4f;

    public const int EdgeBarsPerSide = 16;

    // The colours slide SlidePerBar of a colour along each bar of BeatsPerBar beats. A swap of pieces shows once all the
    // new ones have loaded, or after SwapAtMost seconds whatever; the prop makes and takes down so many a frame at most.
    private const int BeatsPerBar = 4, MostNewPerFrame = 48, MostGonePerFrame = 64;
    private const float SlidePerBar = 0.5f;
    private static readonly TimeSpan SwapAtMost = TimeSpan.FromSeconds(3);

    // Each bar fills this much of its share of the band; it never sinks under LeastBar (a glow on the line); a cap is
    // CapHeight tall. Bars fall back at most BarFall of their room a second (the analyser's own fall, so the edge looks
    // like the window's spectrum), and sink to rest when no music is heard.
    private const float BarFill = 0.7f, LeastBar = 0.04f, CapHeight = 0.035f, BarFall = 1.6f;

    // The blocks: rows up the band, each this much of its row. The line: this thick. The waveform: WaveLines thin lines
    // in each bar's share of the band, each WaveLineFill of its own share (the owner, 2026-12-11: one block a bar was
    // "too thick blocks"); a step of its history every HistoryStep seconds, one a line (48: a second and a half).
    private const int BlockRows = 8, WaveLines = 3;
    private const float BlockFill = 0.7f, LineThick = 0.035f, HistoryStep = 0.03f, WaveLineFill = 0.35f;

    // The screens' visualisers: thin bars and lines across the LEDs (the owner, 2026-12-11: squares of LEDs were "too
    // big"), MiddleLines across the back screen and SideLines across the side ones; the spectrum has two bars for every
    // three lines. The LEDs inset Bezel of the width round the casing's front, their face at LedFace out from its middle;
    // the pieces stand PiecesOut more. The rest are fractions of the screen's width (bars and lines: of their share).
    private const int MiddleLines = 48, SideLines = 36;
    private const float Bezel = 0.012f, LedFace = 0.042f, PiecesOut = 0.004f;
    private const float ScreenBarFill = 0.55f, ScreenWaveFill = 0.45f, ScreenLineThick = 0.007f, ScreenCapHeight = 0.006f;
    private const float ScreenLeast = 0.003f, ScreenRoom = 0.92f;

    // The wave: Scope points along it, eased over ScopeEase seconds, its height kept to the sound's recent loudest.
    private const int Scope = 64;
    private const float ScopeEase = 0.05f, ScopeLeast = 0.05f, ScopeFall = 0.5f;

    private enum PieceKind { EdgeBar, EdgeCap, EdgeBlock, EdgeWave, EdgeLine, ScreenBar, ScreenCap, ScreenWave, ScreenLine, SpeakerMeter, WallBar, WallCap }

    /// <summary>A piece of the kit at its own spot: what it is, which bar or column and row it is, and its pose.</summary>
    private sealed class LedPiece
    {
        public required FurnitureSpot Spot;
        public required PieceKind Kind;
        public required int Model, A, B, Screen;

        /// <summary>The speaker it lights (an index into the speakers laid out with it), or -1.</summary>
        public int Speaker = -1;
        public readonly PartPose[] Pose = [PartPose.Hidden];
    }

    /// <summary>What the pieces are laid out for: when it changes they're laid out again.</summary>
    private readonly record struct LedLayout(
        bool Edge, EdgeStyle Style, bool Screens, ScreenShow Mid, ScreenShow Side, int EdgeColours, int ScreenColours, int Place, long Slide,
        bool SpeakerLights, int Wall);

    private readonly MusicFrame ledFrame = new();
    private readonly Dictionary<string, LedPiece> pieceById = new();
    private readonly float[] history = new float[EdgeBarsPerSide * WaveLines], scope = new float[Scope];
    private List<LedPiece> pieces = [];

    // A swap under way: the last layout's pieces still showing, and the new ones standing hidden until they've loaded.
    private List<LedPiece> leaving = [];
    private HashSet<string> pending = [];
    private DateTime swapSince;
    private long colourSlide, slideBar = long.MinValue;
    private List<FurnitureSpot> ledSpots = [];
    private List<EdgeBar> edgeBars = [];
    private float[] edgeShown = [];
    private LedLayout? ledLayout;
    private DateTime ledPosedFor;
    private float historyTimer, scopePeak = ScopeLeast;
    private int placeVersion;

    /// <summary>The visualiser on the stage's front edge (with the rig on the venue's stage).</summary>
    public bool EdgeSpectrum { get; set; } = true;

    public bool EdgePeaks { get; set; } = true;

    public EdgeStyle EdgeLook { get; set; } = EdgeStyle.Bars;

    /// <summary>What the edge shows, for the status line and the window.</summary>
    public string EdgeStatus => place is null ? "not up"
        : place.Edge is null ? "only on the venue's stage"
        : !string.IsNullOrEmpty(ledProp.LastError) ? ledProp.LastError
        : !ledFrame.Hearing ? $"{EdgeName(EdgeLook)}, {edgeBars.Count} bars, resting: no music heard (see MUSIC)"
        : $"{EdgeName(EdgeLook)}, {edgeBars.Count} bars";

    public static string EdgeName(EdgeStyle style) => style switch
    {
        EdgeStyle.Blocks => "Pixel blocks",
        EdgeStyle.Waveform => "Waveform",
        EdgeStyle.Waveline => "Waveline",
        _ => "Bars",
    };

    public static string ShowName(ScreenShow show) => show switch
    {
        ScreenShow.Spectrum => "Spectrum blocks",
        ScreenShow.Waveform => "Waveform",
        ScreenShow.Waveline => "Waveline",
        _ => "Logo",
    };

    private static int LedBar(int colour) => colour;

    private WorldProp MakeLedProp()
    {
        var models = Enumerable.Range(0, LedColours.Count).Select(c => $"led_bar_{c:00}").ToArray();
        return new WorldProp(
            new PropSpec
            {
                Tag = "GridStageLeds",
                Folder = Folder,
                Prefix = LedPrefix,
                FurnitureIds = [],
                Models = models,
                Textures = ["ledbar_d", "ledbar_s", "flat_n"],
                Materials = [new PropMaterial("ledbar", "ledbar_d", "flat_n", "ledbar_s", LedGlow)],
                Resource = Embedded,
                HideFurnishing = false,
                ShouldShow = () => place is not null && ledSpots.Count > 0,
                Places = () => ledSpots,
                ModelsAt = spot => pieceById.TryGetValue(spot.Id, out var piece) ? [piece.Model] : [],
                Poses = LedPosesAt,
                PosesByUse = true,
                MostNewPerFrame = MostNewPerFrame,
                MostGonePerFrame = MostGonePerFrame,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log);
    }

    /// <summary>The edge's bars for a new place (none for null); the pieces are laid out again on the next frame.</summary>
    private void LayOutEdge(StageEdge? edge)
    {
        edgeBars = edge is null ? [] : EdgeLayout.Bars(edge, EdgeBarsPerSide, BarFill);
        edgeShown = new float[edgeBars.Count];
        placeVersion++;
        ledLayout = null;
        ledPosedFor = default;
        // A new place starts afresh: nothing of the old one carries over.
        pieces = [];
        leaving = [];
        pending.Clear();
        pieceById.Clear();
        ledSpots = [];
    }

    // A spot laid out no more, until the prop takes it down (within a second): hidden, never stood at its own size.
    private static readonly PartPose[] NoPiece = [PartPose.Hidden];

    private IReadOnlyList<PartPose> LedPosesAt(FurnitureSpot spot)
    {
        PoseLeds();
        return pieceById.TryGetValue(spot.Id, out var piece) ? piece.Pose : NoPiece;
    }

    /// <summary>Once a frame (the rig's update): the colours slid on a bar, the pieces laid out again if what they show changed, a swap finished.</summary>
    private void UpdateLeds()
    {
        // A step along each bar while music plays (or a change is shown), once the last step's pieces have stood.
        var bar = (long)Math.Floor(moment.Beats / BeatsPerBar);
        if (bar != slideBar)
        {
            if (slideBar != long.MinValue && (visualiser.Hearing || Previewing) && pending.Count == 0)
                colourSlide++;
            slideBar = bar;
        }

        var colours = visualiser.Scheme;
        var wanted = new LedLayout(
            EdgeSpectrum && place?.Edge is not null,
            EdgeLook,
            Screens && place?.Moments is not null,
            MidShown,
            SideShown,
            Hash(colours.For(ColourGroup.Edge)),
            Hash(colours.For(ColourGroup.Screens)),
            placeVersion,
            colourSlide,
            SpeakerLightsShown,
            WallMask());
        if (ledLayout != wanted)
        {
            ledLayout = wanted;
            LayOutPieces(wanted);
        }
        FinishSwap();
    }

    /// <summary>Shows the new pieces and drops the old in one frame, once every new one has loaded (or it's waited long enough).</summary>
    private void FinishSwap()
    {
        if (pending.Count == 0)
            return;
        if (!pending.All(ledProp.IsLoaded) && DateTime.UtcNow - swapSince < SwapAtMost)
            return;
        pending.Clear();
        DropLeaving();
        ledPosedFor = default;
    }

    private void DropLeaving()
    {
        if (leaving.Count == 0)
            return;
        foreach (var piece in leaving)
            pieceById.Remove(piece.Spot.Id);
        leaving = [];
        ledSpots = pieces.Select(p => p.Spot).ToList();
        ledProp.ScanSoon();
    }

    private static int Hash(Vector3[]? colours)
    {
        var hash = new HashCode();
        foreach (var colour in colours ?? [])
            hash.Add(colour);
        return hash.ToHashCode();
    }

    private void LayOutPieces(LedLayout layout)
    {
        var laid = new List<LedPiece>();
        var colours = visualiser.Scheme;
        // A palette laid out from 0 to 1, slid round by the bars played: at no slide, its first colour to its last.
        Vector3 Slid(Vector3[]? palette, float t)
        {
            var p = palette ?? colours.ShowColours;
            return p.Length < 2 ? StagePalettes.Along(p, t) : StagePalettes.Around(p, (t * (p.Length - 1) + layout.Slide * SlidePerBar) / p.Length);
        }
        int Colour(Vector3[]? palette, float t) => LedColours.Nearest(Slid(palette, t));

        if (layout.Edge)
        {
            var palette = colours.For(ColourGroup.Edge);
            for (var i = 0; i < edgeBars.Count; i++)
            {
                var bar = edgeBars[i];
                var along = bar.Band / (float)(EdgeBarsPerSide - 1);
                var colour = Colour(palette, along);
                switch (layout.Style)
                {
                    case EdgeStyle.Blocks:
                        for (var row = 0; row < BlockRows; row++)
                            laid.Add(EdgePiece(PieceKind.EdgeBlock, i, row, LedBar(Colour(palette, row / (float)(BlockRows - 1)))));
                        break;
                    case EdgeStyle.Waveform:
                        for (var line = 0; line < WaveLines; line++)
                            laid.Add(EdgePiece(PieceKind.EdgeWave, i, line, LedBar(colour)));
                        break;
                    case EdgeStyle.Waveline:
                        // A segment from each bar to the next one out (none from the last of a side).
                        if (bar.Band < EdgeBarsPerSide - 1 && i + 1 < edgeBars.Count)
                            laid.Add(EdgePiece(PieceKind.EdgeLine, i, 0, LedBar(colour)));
                        break;
                    default:
                        // The peak cap in its bar's colour: nothing white the DJ didn't pick (it was paled 45 % to white).
                        laid.Add(EdgePiece(PieceKind.EdgeBar, i, 0, LedBar(colour)));
                        laid.Add(EdgePiece(PieceKind.EdgeCap, i, 0, LedBar(colour)));
                        break;
                }
            }
        }

        var screens = place?.Moments?.Screens ?? [];
        if (layout.Screens)
        {
            var palette = colours.For(ColourGroup.Screens);
            for (var s = 0; s < screens.Length; s++)
            {
                var screen = screens[s];
                var show = IsMiddle(screen) ? layout.Mid : layout.Side;
                // The back screen is down while the speaker wall stands.
                if (show == ScreenShow.Logo || (IsMiddle(screen) && layout.Wall != 0))
                    continue;
                var lines = LinesOn(screen);
                void Add(PieceKind kind, int a, int model)
                    => laid.Add(new LedPiece
                    {
                        Spot = new FurnitureSpot($"screen_{screen.Id}_{kind}_{a:00}_{model:00}", 1000 + laid.Count, screen.At, screen.Yaw),
                        Kind = kind,
                        Model = model,
                        A = a,
                        B = 0,
                        Screen = s,
                    });
                switch (show)
                {
                    case ScreenShow.Spectrum:
                    {
                        // Bass to the left, the colours across; the held peaks in their bar's colour.
                        var bars = SpectrumBars(lines);
                        for (var b = 0; b < bars; b++)
                        {
                            var t = b / (float)(bars - 1);
                            Add(PieceKind.ScreenBar, b, LedBar(Colour(palette, t)));
                            Add(PieceKind.ScreenCap, b, LedBar(Colour(palette, t)));
                        }
                        break;
                    }
                    case ScreenShow.Waveform:
                        // The newest in the middle; the colours out from it.
                        for (var line = 0; line < lines; line++)
                            Add(PieceKind.ScreenWave, line, LedBar(Colour(palette, MathF.Abs(line - (lines - 1) / 2f) / ((lines - 1) / 2f))));
                        break;
                    default:
                        for (var segment = 0; segment < lines; segment++)
                            Add(PieceKind.ScreenLine, segment, LedBar(Colour(palette, segment / (float)(lines - 1))));
                        break;
                }
            }
        }

        LaySpeakers(laid, layout, colours.For(ColourGroup.Edge) ?? colours.ShowColours);
        LayWall(laid, layout, colours.For(ColourGroup.Screens) ?? colours.ShowColours);

        // What shows now (the last layout, less what was still waiting, and what was leaving) stays until the new pieces
        // have loaded; pieces in both carry on as they are.
        var shown = pieces.Where(p => !pending.Contains(p.Spot.Id)).Concat(leaving).ToList();
        var shownIds = shown.Select(p => p.Spot.Id).ToHashSet();
        var newIds = laid.Select(p => p.Spot.Id).ToHashSet();
        leaving = shown.Where(p => !newIds.Contains(p.Spot.Id)).ToList();
        pending = newIds.Where(id => !shownIds.Contains(id)).ToHashSet();
        swapSince = DateTime.UtcNow;

        pieces = laid;
        pieceById.Clear();
        foreach (var piece in laid)
            pieceById[piece.Spot.Id] = piece;
        foreach (var piece in leaving)
            pieceById[piece.Spot.Id] = piece;
        ledSpots = laid.Select(p => p.Spot).Concat(leaving.Select(p => p.Spot)).ToList();
        if (pending.Count == 0)
            DropLeaving();
        ledProp.ScanSoon();
        ledPosedFor = default;
    }

    private static int LinesOn(ScreenSpot screen) => IsMiddle(screen) ? MiddleLines : SideLines;

    private static int SpectrumBars(int lines) => lines * 2 / 3;

    private LedPiece EdgePiece(PieceKind kind, int bar, int row, int model)
    {
        var b = edgeBars[bar];
        var id = $"edge_{kind}_{bar:00}_{row:00}_{model:00}";
        return new LedPiece { Spot = new FurnitureSpot(id, 1 + bar, b.Foot, b.Yaw), Kind = kind, Model = model, A = bar, B = row, Screen = -1 };
    }

    private static bool IsMiddle(ScreenSpot screen) => screen.Id == "back";

    /// <summary>Whether the screens show their logos for want of music (as the heads look down).</summary>
    private bool ScreensResting => quietFor >= QuietBeforeRest;

    /// <summary>Every piece sized, placed or hidden from the music, once a frame.</summary>
    private void PoseLeds()
    {
        var frame = PluginService.Framework.LastUpdateUTC;
        if (frame == ledPosedFor)
            return;
        var dt = ledPosedFor == default ? 0f : Math.Clamp((float)(frame - ledPosedFor).TotalSeconds, 0f, 0.25f);
        ledPosedFor = frame;
        if (pieces.Count == 0 && leaving.Count == 0)
            return;

        visualiser.Analyser.Read(ledFrame);
        if (!ledFrame.Hearing && previewLeft > 0f)
            DemoMusic.Fill(ledFrame, previewTime);
        var hearing = ledFrame.Hearing;
        var edge = place?.Edge;

        // The edge's bars fall back gently; the waveform's history steps on; the wave eases and keeps its height.
        for (var i = 0; i < edgeBars.Count; i++)
        {
            var wanted = hearing ? EdgeLayout.Level(ledFrame.Bands, edgeBars[i].Band, EdgeBarsPerSide) : 0f;
            edgeShown[i] = wanted >= edgeShown[i] ? wanted : MathF.Max(wanted, edgeShown[i] - BarFall * dt);
        }
        historyTimer += dt;
        if (historyTimer >= HistoryStep)
        {
            historyTimer %= HistoryStep;
            Array.Copy(history, 0, history, 1, history.Length - 1);
            history[0] = hearing ? Math.Clamp(0.55f * ledFrame.Level + 0.45f * ledFrame.Kick, 0f, 1f) : 0f;
        }
        var loudest = 0f;
        for (var k = 0; k < Scope; k++)
        {
            var sample = hearing ? ledFrame.Wave[(int)((k + 0.5f) * MusicFrame.WaveLength / Scope)] : 0f;
            loudest = MathF.Max(loudest, MathF.Abs(sample));
            scope[k] += (sample - scope[k]) * (1f - MathF.Exp(-dt / ScopeEase));
        }
        scopePeak = MathF.Max(MathF.Max(loudest, ScopeLeast), scopePeak - ScopeFall * dt);
        var scopeScale = 0.9f / scopePeak;

        var screens = place?.Moments?.Screens ?? [];
        // The screens' visualisers rest while no music is heard, and while a countdown has the screens.
        var resting = ScreensResting || CountShown > 0;
        StepWallPanel(hearing, dt);
        PartPose PoseOf(LedPiece piece)
        {
            if (piece.Kind is PieceKind.WallBar or PieceKind.WallCap)
                return WallPose(piece, hearing);
            if (piece.Speaker >= 0)
                return SpeakerPose(piece, hearing);
            if (piece.Screen >= 0)
                return piece.Screen < screens.Length && !resting && ScreenUp($"screen_{screens[piece.Screen].Id}")
                    ? ScreenPose(piece, screens[piece.Screen], hearing, scopeScale)
                    : PartPose.Hidden;
            return edge is null || piece.A >= edgeBars.Count ? PartPose.Hidden : EdgePose(piece, edge, hearing, scopeScale);
        }
        // The new pieces stand hidden until a swap shows them all at once.
        foreach (var piece in pieces)
            piece.Pose[0] = pending.Contains(piece.Spot.Id) ? PartPose.Hidden : PoseOf(piece);
        foreach (var piece in leaving)
            piece.Pose[0] = PoseOf(piece);
    }

    private PartPose EdgePose(LedPiece piece, StageEdge edge, bool hearing, float scopeScale)
    {
        var bar = edgeBars[piece.A];
        var level = edgeShown[piece.A];
        var room = MathF.Max(0.01f, edge.Height - LeastBar);
        switch (piece.Kind)
        {
            case PieceKind.EdgeBar:
                return new PartPose(Vector3.Zero, Quaternion.Identity, true, new Vector3(bar.Width, LeastBar + level * room, 1f));

            case PieceKind.EdgeCap:
            {
                if (!EdgePeaks || !hearing)
                    return PartPose.Hidden;
                var peak = LeastBar + EdgeLayout.Level(ledFrame.Peaks, bar.Band, EdgeBarsPerSide) * room;
                var foot = MathF.Min(MathF.Max(peak, LeastBar + level * room) + 0.02f, edge.Height - CapHeight);
                return new PartPose(new Vector3(0f, foot, 0f), Quaternion.Identity, true, new Vector3(bar.Width, CapHeight, 1f));
            }

            case PieceKind.EdgeBlock:
            {
                // At least the bottom block lit (the resting glow on the line), the held peak's block too.
                var lit = hearing ? Math.Clamp((int)MathF.Ceiling(level * BlockRows), 1, BlockRows) : 1;
                var peakRow = hearing && EdgePeaks
                    ? Math.Min(BlockRows - 1, (int)(EdgeLayout.Level(ledFrame.Peaks, bar.Band, EdgeBarsPerSide) * BlockRows))
                    : -1;
                if (piece.B >= lit && piece.B != peakRow)
                    return PartPose.Hidden;
                var pitch = edge.Height / BlockRows;
                return new PartPose(new Vector3(0f, piece.B * pitch, 0f), Quaternion.Identity, true, new Vector3(bar.Width, pitch * BlockFill, 1f));
            }

            case PieceKind.EdgeWave:
            {
                // The bar's share of the band split in WaveLines, the first by the logo: each a thin line, its age in the history.
                var share = bar.Width / BarFill / WaveLines;
                var outward = Vector3.Transform(bar.Way, Quaternion.Inverse(Quaternion.CreateFromAxisAngle(Vector3.UnitY, bar.Yaw))).X >= 0f ? 1f : -1f;
                var x = (piece.B - (WaveLines - 1) / 2f) * share * outward;
                var height = LeastBar + history[Math.Min(bar.Band * WaveLines + piece.B, history.Length - 1)] * room;
                return new PartPose(new Vector3(x, (edge.Height - height) / 2f, 0f), Quaternion.Identity, true, new Vector3(share * WaveLineFill, height, 1f));
            }

            default: // EdgeLine: from this bar's point to the next bar's, out from the logo.
            {
                var next = edgeBars[piece.A + 1];
                var here = new Vector3(0f, LinePoint(edge, bar.Band, scopeScale), 0f);
                var yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, bar.Yaw);
                var there = Vector3.Transform(next.Foot - bar.Foot, Quaternion.Inverse(yaw)) + new Vector3(0f, LinePoint(edge, next.Band, scopeScale), 0f);
                var way = there - here;
                var length = way.Length();
                if (length < 1e-4f)
                    return PartPose.Hidden;
                return new PartPose(here, UpTo(way / length), true, new Vector3(LineThick, length, 1f));
            }
        }
    }

    /// <summary>The wave's height at a bar of the edge: the middle of the band, the wave above and below it.</summary>
    private float LinePoint(StageEdge edge, int band, float scopeScale)
    {
        var k = Math.Min(Scope - 1, band * Scope / EdgeBarsPerSide);
        var half = edge.Height / 2f - LineThick;
        return edge.Height / 2f + Math.Clamp(scope[k] * scopeScale, -1f, 1f) * half;
    }

    /// <summary>A screen's bar, peak, line of the waveform or piece of the wave, on its LEDs (the screen's own frame: x across, y up, z out).</summary>
    private PartPose ScreenPose(LedPiece piece, ScreenSpot screen, bool hearing, float scopeScale)
    {
        var w = screen.Width;
        var left = -w * (0.5f - Bezel);
        var across = w * (1f - 2f * Bezel);
        var bottom = w * Bezel;
        var tall = w * (0.5f - 2f * Bezel);
        var z = LedFace + PiecesOut;
        var lines = LinesOn(screen);
        switch (piece.Kind)
        {
            case PieceKind.ScreenBar:
            {
                var bars = SpectrumBars(lines);
                var share = across / bars;
                var level = hearing ? Share(ledFrame.Bands, piece.A, bars) : 0f;
                var height = MathF.Max(ScreenLeast * w, level * tall * ScreenRoom);
                return new PartPose(new Vector3(left + (piece.A + 0.5f) * share, bottom, z), Quaternion.Identity, true, new Vector3(share * ScreenBarFill, height, 1f));
            }
            case PieceKind.ScreenCap:
            {
                var bars = SpectrumBars(lines);
                var share = across / bars;
                var peak = hearing ? Share(ledFrame.Peaks, piece.A, bars) : 0f;
                if (peak <= 0.02f)
                    return PartPose.Hidden;
                var level = Share(ledFrame.Bands, piece.A, bars);
                var cap = ScreenCapHeight * w;
                var foot = MathF.Min(bottom + MathF.Max(peak, level) * tall * ScreenRoom + cap, bottom + tall - cap);
                return new PartPose(new Vector3(left + (piece.A + 0.5f) * share, foot, z), Quaternion.Identity, true, new Vector3(share * ScreenBarFill, cap, 1f));
            }
            case PieceKind.ScreenWave:
            {
                // The newest in the middle, older outward both ways, centred on the middle row.
                var share = across / lines;
                var half = (lines - 1) / 2f;
                var age = MathF.Abs(piece.A - half) / MathF.Max(1f, half);
                var level = hearing ? history[Math.Min(history.Length - 1, (int)(age * history.Length))] : 0f;
                var height = MathF.Max(ScreenLeast * w, level * tall * ScreenRoom);
                return new PartPose(new Vector3(left + (piece.A + 0.5f) * share, bottom + (tall - height) / 2f, z), Quaternion.Identity, true, new Vector3(share * ScreenWaveFill, height, 1f));
            }
            default: // ScreenLine: from the wave's point at this segment's start to the next one's.
            {
                var thick = ScreenLineThick * w;
                Vector3 Point(int k)
                {
                    var sample = hearing ? scope[Math.Min(Scope - 1, k * Scope / (lines + 1))] : 0f;
                    return new Vector3(left + k * across / lines, bottom + tall / 2f + Math.Clamp(sample * scopeScale, -1f, 1f) * (tall / 2f - thick), z);
                }
                var here = Point(piece.A);
                var way = Point(piece.A + 1) - here;
                var length = way.Length();
                return length < 1e-4f ? PartPose.Hidden : new PartPose(here, UpTo(way / length), true, new Vector3(thick, length, 1f));
            }
        }
    }

    /// <summary>A column's level, 0 to 1: the loudest of the bands it stands for, the bands shared out evenly.</summary>
    private static float Share(float[] bands, int column, int columns)
    {
        var from = column * bands.Length / columns;
        var to = Math.Max(from + 1, (column + 1) * bands.Length / columns);
        var level = 0f;
        for (var i = from; i < Math.Min(to, bands.Length); i++)
            level = MathF.Max(level, bands[i]);
        return Math.Clamp(level, 0f, 1f);
    }
}
