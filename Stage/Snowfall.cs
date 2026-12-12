using System;
using System.Numerics;

namespace GridNrootUpdate.Stage;

/// <summary>How thick the snow falls; the names travel in the shared show.</summary>
internal enum SnowStrength
{
    Off,
    Light,
    Medium,
    Heavy,
}

/// <summary>
/// Snow over the venue's rooftop club (the owner, 2026-12-12: "snow (from christmas mod) to be in /grid admin panel as a
/// toggle"): the Christmas mod's own flakes, as an effect the deck stands by itself, so nobody needs that mod. Switched in
/// ADMIN and carried by the shared show, so it falls on every deck at the venue, rig or no rig.
///
/// Built by tools/Snow/build_snow.py, which lays every flake's way out over the house as it was built, down to the
/// surfaces it lands on: it belongs in the one place, At, and follows nothing. Its files are served apart from the rig's,
/// which come and go with the rig. Framework thread only.
/// </summary>
internal sealed class Snowfall : IDisposable
{
    // Must match tools/Snow/build_snow.py: where the flakes are laid out from (MANNEQUIN), and the effects' names.
    private static readonly Vector3 At = new(0f, 7f, -20f);

    private static string PathOf(SnowStrength strength) => strength switch
    {
        SnowStrength.Light => "vfx/gridstage/stage_snow_light.avfx",
        SnowStrength.Heavy => "vfx/gridstage/stage_snow_heavy.avfx",
        _ => "vfx/gridstage/stage_snow_medium.avfx",
    };

    private readonly Func<bool> atVenue;
    private readonly Func<StageEffects> effects;
    private readonly StageEffectFiles files = new("GridSnow", ["stageeffects/snow.json"], probes: false, inBackground: true);
    private readonly StageRig.Spawned snow = new();
    private uint territory;

    /// <param name="atVenue">Whether this deck draws the venue's show now (at the venue, its effects not off).</param>
    /// <param name="effects">This deck's own effects level: on Low the snow is the light one, whatever the show has.</param>
    public Snowfall(Func<bool> atVenue, Func<StageEffects> effects)
    {
        this.atVenue = atVenue;
        this.effects = effects;
    }

    /// <summary>What the show has.</summary>
    public SnowStrength Strength { get; set; }

    /// <summary>What ADMIN's switch turns on: the strength it had last.</summary>
    public SnowStrength Chosen { get; set; } = SnowStrength.Medium;

    /// <summary>What it is doing on this deck, for ADMIN.</summary>
    public string Status
        => Strength == SnowStrength.Off ? "No snow."
            : snow.Up ? "Snowing over the club."
            : !atVenue() || !VenueHouse.OnItsFloors ? "On: it falls inside the venue, with this deck's STAGE EFFECTS on."
            : files.Ready ? "On, but the game hasn't made the effect yet."
            : $"On, but not falling yet: {files.State}";

    /// <summary>Once a frame.</summary>
    public void Update()
    {
        // A loading screen or another zone: down while the scene still holds it.
        if (Strength == SnowStrength.Off || VenueHouse.Loading || !atVenue() || !VenueHouse.OnItsFloors
            || (snow.Up && PluginService.ClientState.TerritoryType != territory))
        {
            snow.Remove();
            if (Strength == SnowStrength.Off)
                files.Remove();
            return;
        }

        // Penumbra restarted: served again, and the snow made again from it.
        if (files.TakeRestart())
            snow.Remove();
        if (!files.Ensure())
            return;

        var path = PathOf(effects() == StageEffects.Low ? SnowStrength.Light : Strength);
        if (!files.Has(path) || !snow.Ensure(path))
            return;
        territory = PluginService.ClientState.TerritoryType;
        snow.Place(At, Quaternion.Identity, Vector3.One, Vector4.One);
    }

    public void Dispose()
    {
        snow.Remove();
        files.Dispose();
    }
}
