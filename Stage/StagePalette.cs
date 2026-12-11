using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>What on the stage takes its colours from one choice (the owner, 2026-12-11: "choose colors or color gammas for all effects").</summary>
internal enum ColourGroup
{
    /// <summary>The moving heads: their light, beams and lenses, and the truss's LED strips.</summary>
    Lights,
    Lasers,

    /// <summary>The visualiser on the stage's front edge.</summary>
    Edge,

    /// <summary>The visualisers on the LED screens (a logo keeps its own colours).</summary>
    Screens,
    Fog,

    /// <summary>The mirror ball's rays and spots.</summary>
    Mirror,

    /// <summary>The one-off moments: CO2, sparks, flames.</summary>
    Pyro,

    /// <summary>The dance floor's tiles, while they play a pattern.</summary>
    Floor,
}

/// <summary>A set of colours the show moves through: a name, and one colour or more, each channel 0 to 1.</summary>
internal sealed record StagePalette(string Id, string Name, Vector3[] Colours);

/// <summary>
/// The palettes a DJ picks from, by an id that travels in the shared show (the same on every client): the Grid's own,
/// a few sets, and single colours; and the DJ's own three colours. A group follows the show's palette ("show"), or
/// takes its own; the moments may also stay their natural colours.
/// </summary>
internal static class StagePalettes
{
    public const string Show = "show", Natural = "natural", Custom = "custom", Grid = "grid", White = "white";

    public static readonly StagePalette[] All =
    [
        new(Grid, "The Grid", [new(0f, 0.9f, 1f), new(1f, 0.1f, 0.75f), new(0.55f, 0.2f, 1f)]),
        new("fire", "Fire", [new(1f, 0.08f, 0f), new(1f, 0.45f, 0f), new(1f, 0.78f, 0.1f)]),
        new("ice", "Ice", [new(0.1f, 0.35f, 1f), new(0f, 0.85f, 1f), new(0.75f, 0.92f, 1f)]),
        new("toxic", "Toxic", [new(0.15f, 1f, 0.1f), new(0.65f, 1f, 0f), new(1f, 0.95f, 0.1f)]),
        new("sunset", "Sunset", [new(1f, 0.2f, 0.5f), new(1f, 0.5f, 0.1f), new(0.6f, 0.15f, 1f)]),
        new("ocean", "Ocean", [new(0f, 0.8f, 0.6f), new(0f, 0.4f, 1f), new(0.2f, 1f, 0.9f)]),
        new("vapour", "Vaporwave", [new(1f, 0.45f, 0.85f), new(0.3f, 0.95f, 1f), new(0.65f, 0.4f, 1f)]),
        new("boombox", "Boombox", [new(0.1f, 1f, 0.1f), new(1f, 0.9f, 0f), new(1f, 0.1f, 0f)]),
        new("rainbow", "Rainbow",
        [
            new(1f, 0.05f, 0.05f), new(1f, 0.5f, 0f), new(1f, 0.95f, 0f), new(0.1f, 1f, 0.15f), new(0f, 0.9f, 1f),
            new(0.1f, 0.3f, 1f), new(0.6f, 0.15f, 1f),
        ]),
        new(White, "White", [Vector3.One]),
        new("red", "Red", [new(1f, 0.05f, 0.05f)]),
        new("orange", "Orange", [new(1f, 0.45f, 0f)]),
        new("yellow", "Yellow", [new(1f, 0.9f, 0.05f)]),
        new("green", "Green", [new(0.1f, 1f, 0.15f)]),
        new("cyan", "Cyan", [new(0f, 0.9f, 1f)]),
        new("blue", "Blue", [new(0.1f, 0.3f, 1f)]),
        new("violet", "Violet", [new(0.55f, 0.2f, 1f)]),
        new("magenta", "Magenta", [new(1f, 0.1f, 0.75f)]),
        new("pink", "Pink", [new(1f, 0.4f, 0.7f)]),
    ];

    public static StagePalette? Find(string id) => All.FirstOrDefault(p => p.Id == id);

    /// <summary>A palette's id, or the DJ's own colours.</summary>
    public static bool IsPalette(string id) => id == Custom || Find(id) is not null;

    /// <summary>The colour <paramref name="t"/> (0 to 1) of the way along a palette, through each of its colours in turn.</summary>
    public static Vector3 Along(Vector3[] colours, float t)
    {
        if (colours.Length == 0)
            return Vector3.One;
        if (colours.Length == 1)
            return colours[0];
        var x = Math.Clamp(t, 0f, 1f) * (colours.Length - 1);
        var i = Math.Min((int)x, colours.Length - 2);
        return Blend(colours[i], colours[i + 1], x - i);
    }

    /// <summary>
    /// The colour <paramref name="t"/> of the way from one colour to another, round the colour wheel the short way, its
    /// saturation and brightness moving between theirs. Mixed as light (straight between them) two colours far apart
    /// on the wheel pass through a pale grey: The Grid's cyan to its magenta went through a lavender the LEDs showed
    /// white (the owner, 2026-12-11: "why there is white ... if I don't have any white in selected colors"). Round the
    /// wheel it passes through blue and violet instead, as vivid as the two.
    /// </summary>
    public static Vector3 Blend(Vector3 from, Vector3 to, float t)
    {
        if (t <= 0f)
            return from;
        if (t >= 1f)
            return to;
        var (h1, s1, v1) = ToHsv(from);
        var (h2, s2, v2) = ToHsv(to);
        // A grey has no hue of its own: it takes the other's.
        if (s1 <= 1e-4f)
            h1 = h2;
        else if (s2 <= 1e-4f)
            h2 = h1;
        var turn = h2 - h1;
        if (turn > 0.5f)
            turn -= 1f;
        else if (turn < -0.5f)
            turn += 1f;
        var hue = h1 + turn * t;
        return FromHsv(hue - MathF.Floor(hue), s1 + (s2 - s1) * t, v1 + (v2 - v1) * t);
    }

    private static (float H, float S, float V) ToHsv(Vector3 c)
    {
        var most = MathF.Max(c.X, MathF.Max(c.Y, c.Z));
        var least = MathF.Min(c.X, MathF.Min(c.Y, c.Z));
        var range = most - least;
        if (most <= 1e-6f || range <= 1e-6f)
            return (0f, 0f, most);
        float h;
        if (most == c.X)
            h = (c.Y - c.Z) / range;
        else if (most == c.Y)
            h = 2f + (c.Z - c.X) / range;
        else
            h = 4f + (c.X - c.Y) / range;
        h /= 6f;
        return (h - MathF.Floor(h), range / most, most);
    }

    private static Vector3 FromHsv(float h, float s, float v)
    {
        var x = h * 6f;
        var sector = (int)MathF.Floor(x) % 6;
        var f = x - MathF.Floor(x);
        float p = v * (1f - s), q = v * (1f - s * f), u = v * (1f - s * (1f - f));
        return sector switch
        {
            0 => new(v, u, p),
            1 => new(q, v, p),
            2 => new(p, v, u),
            3 => new(p, q, v),
            4 => new(u, p, v),
            _ => new(v, p, q),
        };
    }

    /// <summary>
    /// The colour <paramref name="t"/> of the way round a palette, its last colour leading back to its first: for colours
    /// that slide along, with no seam. 0 is its first colour, (n - 1) / n its last; whole turns come back round.
    /// </summary>
    public static Vector3 Around(Vector3[] colours, float t)
    {
        if (colours.Length == 0)
            return Vector3.One;
        if (colours.Length == 1)
            return colours[0];
        var x = (t - MathF.Floor(t)) * colours.Length;
        var i = Math.Min((int)x, colours.Length - 1);
        return Blend(colours[i], colours[(i + 1) % colours.Length], x - i);
    }

    /// <summary>Colours as the shared show carries them: hex RGB, space between ("00E6FF FF1ABF 8C33FF").</summary>
    public static string ToText(Vector3[] colours)
        => string.Join(' ', colours.Select(c => $"{Byte(c.X):X2}{Byte(c.Y):X2}{Byte(c.Z):X2}"));

    /// <summary>Colours read from <see cref="ToText"/>'s form: one to three, or null for anything else.</summary>
    public static Vector3[]? FromText(string? text)
    {
        var words = (text ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 1 or > 3)
            return null;
        var colours = new Vector3[words.Length];
        for (var i = 0; i < words.Length; i++)
        {
            if (words[i].Length != 6 || !int.TryParse(words[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                return null;
            colours[i] = new Vector3((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF) / 255f;
        }
        return colours;
    }

    private static int Byte(float channel) => (int)MathF.Round(Math.Clamp(channel, 0f, 1f) * 255f);
}

/// <summary>
/// The show's colours: its palette, which group follows it and which has its own, and the DJ's own three colours. The
/// visualiser moves through a palette with the music (see <see cref="StageVisualiser.ColourOf"/>); the edge and the
/// screens lay a palette out along their LEDs.
/// </summary>
internal sealed class StageColours
{
    private readonly Dictionary<ColourGroup, string> choices = Enum.GetValues<ColourGroup>().ToDictionary(g => g, Default);
    private string show = StagePalettes.Grid;

    /// <summary>The DJ's own colours (picked with colour pickers), three of them; changed in place, so whatever follows them sees the change.</summary>
    public Vector3[] CustomColours { get; } = [.. StagePalettes.All[0].Colours];

    /// <summary>The show's palette: what every group that follows the show takes.</summary>
    public string Show
    {
        get => show;
        set => show = StagePalettes.IsPalette(value) ? value : StagePalettes.Grid;
    }

    public string Choice(ColourGroup group) => choices[group];

    /// <summary>Sets a group's colours: <see cref="StagePalettes.Show"/>, a palette, or (the moments only) their natural colours.</summary>
    public void Choose(ColourGroup group, string id)
    {
        if (Allowed(group, id))
            choices[group] = id;
    }

    public static bool Allowed(ColourGroup group, string id)
        => id == StagePalettes.Show || StagePalettes.IsPalette(id) || (id == StagePalettes.Natural && group == ColourGroup.Pyro);

    /// <summary>Everything follows the show, but the mirror ball, white as under a white pin spot, and the moments, their natural colours.</summary>
    public static string Default(ColourGroup group) => group switch
    {
        ColourGroup.Mirror => StagePalettes.White,
        ColourGroup.Pyro => StagePalettes.Natural,
        _ => StagePalettes.Show,
    };

    public Vector3[] ShowColours => Palette(show);

    /// <summary>A group's colours; null when it keeps its natural ones.</summary>
    public Vector3[]? For(ColourGroup group) => choices[group] switch
    {
        StagePalettes.Show => ShowColours,
        StagePalettes.Natural => null,
        var id => Palette(id),
    };

    public Vector3[] Palette(string id) => id == StagePalettes.Custom ? CustomColours : StagePalettes.Find(id)?.Colours ?? StagePalettes.All[0].Colours;

    /// <summary>A palette's name for the window.</summary>
    public static string Name(string id) => id switch
    {
        StagePalettes.Show => "Show colours",
        StagePalettes.Natural => "Natural",
        StagePalettes.Custom => "Your colours",
        _ => StagePalettes.Find(id)?.Name ?? id,
    };
}

/// <summary>
/// The LED kit's colours (tools/PropBuilder/LedKitModel.cs, built the same way): 0 white, 1 to 24 the hues every 15
/// degrees at full saturation (1 red), 25 to 48 the same hues pale. A piece shows the one nearest the colour wanted.
/// </summary>
internal static class LedColours
{
    public const int Hues = 24, Count = 1 + 2 * Hues;

    // Under this saturation a colour shows white; under the next, pale. The pale pieces glow nearly white in the game,
    // so only a colour picked pale shows pale: 0.72 (halfway to the pale pieces' saturation) made Vaporwave's and Pink's
    // pinks, and every blend that dulled on the way, white on the edge (the owner, 2026-12-11).
    private const float WhiteBelow = 0.2f, PaleBelow = 0.5f;

    public static int Nearest(Vector3 colour)
    {
        var most = MathF.Max(colour.X, MathF.Max(colour.Y, colour.Z));
        var least = MathF.Min(colour.X, MathF.Min(colour.Y, colour.Z));
        if (most <= 1e-4f)
            return 0;
        var saturation = (most - least) / most;
        if (saturation < WhiteBelow)
            return 0;
        var range = most - least;
        float hue;
        if (most == colour.X)
            hue = (colour.Y - colour.Z) / range;
        else if (most == colour.Y)
            hue = 2f + (colour.Z - colour.X) / range;
        else
            hue = 4f + (colour.X - colour.Y) / range;
        var step = (int)MathF.Round((hue * 60f + 360f) % 360f / (360f / Hues)) % Hues;
        return saturation < PaleBelow ? 1 + Hues + step : 1 + step;
    }
}
