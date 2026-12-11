using System.Linq;
using System.Numerics;
using GridNrootUpdate.Stage;
using Xunit;

namespace GridNrootUpdate.Tests;

/// <summary>The show's palettes (Stage/StagePalette.cs): what travels, and which of the LED kit's colours a colour shows as.</summary>
public sealed class StagePaletteTests
{
    [Fact]
    public void The_djs_own_colours_travel_as_hex_and_come_back()
    {
        Vector3[] mine = [new(1f, 0f, 0.5f), new(0f, 1f, 0f), new(0.2f, 0.4f, 0.6f)];
        var text = StagePalettes.ToText(mine);
        Assert.Equal("FF0080 00FF00 336699", text);
        var back = StagePalettes.FromText(text)!;
        Assert.Equal(3, back.Length);
        for (var i = 0; i < 3; i++)
            Assert.True(Vector3.Distance(mine[i], back[i]) < 0.003f);
    }

    [Theory]
    [InlineData("")]
    [InlineData("FF0080 00FF00 336699 FFFFFF")]
    [InlineData("FF008")]
    [InlineData("GG0080")]
    [InlineData("-F0080")]
    public void Anything_else_is_refused(string text)
        => Assert.Null(StagePalettes.FromText(text));

    [Fact]
    public void Every_palette_id_fits_the_relay()
    {
        foreach (var palette in StagePalettes.All)
            Assert.Matches("^[A-Za-z0-9 _.-]{1,32}$", palette.Id);
        Assert.Equal(StagePalettes.All.Length, StagePalettes.All.Select(p => p.Id).Distinct().Count());
    }

    [Fact]
    public void The_grids_colours_show_as_their_nearest_hues()
    {
        // 1 + hue / 15 degrees: cyan 180, magenta 315, violet 270.
        Assert.Equal(13, LedColours.Nearest(new Vector3(0f, 0.9f, 1f)));
        Assert.Equal(22, LedColours.Nearest(new Vector3(1f, 0.1f, 0.75f)));
        Assert.Equal(19, LedColours.Nearest(new Vector3(0.55f, 0.2f, 1f)));
    }

    [Fact]
    public void Pale_colours_show_pale_and_grey_shows_white()
    {
        Assert.Equal(0, LedColours.Nearest(Vector3.One));
        Assert.Equal(0, LedColours.Nearest(new Vector3(0.5f, 0.5f, 0.5f)));
        Assert.Equal(0, LedColours.Nearest(Vector3.Zero));
        // Ice's last, a pale blue: hue 199, so the pale 195.
        Assert.Equal(1 + LedColours.Hues + 13, LedColours.Nearest(new Vector3(0.75f, 0.92f, 1f)));
        Assert.InRange(LedColours.Nearest(new Vector3(1f, 0.05f, 0.05f)), 1, LedColours.Hues);
    }

    [Fact]
    public void Round_a_palette_comes_back_to_its_first_colour_without_a_seam()
    {
        var grid = StagePalettes.Find(StagePalettes.Grid)!.Colours;
        var n = grid.Length;
        for (var i = 0; i < n; i++)
            Assert.True(Vector3.Distance(grid[i], StagePalettes.Around(grid, i / (float)n)) < 1e-4f);
        Assert.True(Vector3.Distance(grid[0], StagePalettes.Around(grid, 1f)) < 1e-4f);
        Assert.True(Vector3.Distance(grid[0], StagePalettes.Around(grid, -2f)) < 1e-4f);
        // Halfway from the last colour back to the first.
        Assert.True(Vector3.Distance(StagePalettes.Blend(grid[n - 1], grid[0], 0.5f), StagePalettes.Around(grid, (n - 0.5f) / n)) < 1e-4f);
        // Small steps round never jump.
        for (var k = 0; k < 400; k++)
            Assert.True(Vector3.Distance(StagePalettes.Around(grid, k / 400f), StagePalettes.Around(grid, (k + 1) / 400f)) < 0.05f);
    }

    [Fact]
    public void Along_a_palette_passes_through_each_colour()
    {
        var grid = StagePalettes.Find(StagePalettes.Grid)!.Colours;
        Assert.Equal(grid[0], StagePalettes.Along(grid, 0f));
        Assert.Equal(grid[1], StagePalettes.Along(grid, 0.5f));
        Assert.Equal(grid[2], StagePalettes.Along(grid, 1f));
        Assert.Equal(grid[2], StagePalettes.Along(grid, 7f));
        Assert.Equal(Vector3.One, StagePalettes.Along([Vector3.One], 0.3f));
    }

    [Fact]
    public void Groups_follow_the_show_but_the_mirror_ball_and_the_moments()
    {
        var scheme = new StageColours();
        Assert.Same(scheme.ShowColours, scheme.For(ColourGroup.Lights));
        Assert.Equal([Vector3.One], scheme.For(ColourGroup.Mirror)!);
        Assert.Null(scheme.For(ColourGroup.Pyro));

        scheme.Show = "fire";
        Assert.Same(StagePalettes.Find("fire")!.Colours, scheme.For(ColourGroup.Edge));
        scheme.Choose(ColourGroup.Lasers, StagePalettes.Custom);
        Assert.Same(scheme.CustomColours, scheme.For(ColourGroup.Lasers));
    }

    [Fact]
    public void Only_the_moments_keep_natural_colours_and_unknown_palettes_are_refused()
    {
        var scheme = new StageColours();
        scheme.Choose(ColourGroup.Lights, StagePalettes.Natural);
        scheme.Choose(ColourGroup.Edge, "plaid");
        Assert.Equal(StagePalettes.Show, scheme.Choice(ColourGroup.Lights));
        Assert.Equal(StagePalettes.Show, scheme.Choice(ColourGroup.Edge));

        scheme.Show = "plaid";
        Assert.Equal(StagePalettes.Grid, scheme.Show);
    }

    [Fact]
    public void A_palette_of_vivid_colours_never_shows_white_or_pale_on_the_leds()
    {
        // The owner, 2026-12-11: white on the edge with no white picked. Every palette whose own colours are vivid
        // stays vivid all the way round, and the pinks picked as pinks show as pinks.
        foreach (var palette in StagePalettes.All.Where(p => p.Colours.Length > 1))
        {
            if (palette.Colours.Any(c => LedColours.Nearest(c) is 0 or > LedColours.Hues))
                continue;
            for (var k = 0; k < 600; k++)
            {
                var led = LedColours.Nearest(StagePalettes.Around(palette.Colours, k / 600f));
                Assert.True(led is >= 1 and <= LedColours.Hues, $"{palette.Name} at {k / 600f:0.000} shows LED colour {led}");
            }
        }
        Assert.InRange(LedColours.Nearest(new Vector3(1f, 0.4f, 0.7f)), 1, LedColours.Hues);
        Assert.InRange(LedColours.Nearest(new Vector3(1f, 0.45f, 0.85f)), 1, LedColours.Hues);
    }
}
