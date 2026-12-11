using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GridNrootUpdate.WorldProps;

namespace GridNrootUpdate;

/// <summary>
/// The card-table look: the Grid's own card table, with its felt, neon and logo, stands on every Everkeep Dining
/// Table the card room opens from, and the dining table under it is hidden. It is drawn by this deck alone, so a
/// guest without the deck sees the dining table, and it has no collision of its own: it is built to the dining
/// table's collision box, which is what players still bump into.
///
/// The tables it stands on are exactly the ones with a CARDS zone (the owner's choice, 2026-12-08): at the venue, on
/// the house's top floor, while the arcade module has card games. The files are built by tools/PropBuilder
/// ("cardtable") into WorldProps/Assets and embedded here; see <see cref="WorldProp"/> for how they reach the game.
/// </summary>
internal sealed class CardTables : IDisposable
{
    // Must match tools/PropBuilder/CardTable.cs (Folder and Prefix): the model names its materials by these paths.
    // Bump the prefix with every new look, there and here, or the game keeps showing the files it already loaded.
    private const string Folder = "bgcommon/hou/indoor/general/1600";
    private const string Prefix = "grid_ct4_";

    // On in every build: guests got it with 2.1.0 (the owner, 2026-12-12). The first look (grid_ct1_) was seen working
    // in game on 2026-12-08.
    private const bool OnByDefault = true;

    private readonly WorldProp table;

    /// <param name="wanted">Whether the look is wanted here and now (at the venue, with card games). Asked every frame.</param>
    public CardTables(Func<bool> wanted)
    {
        table = new WorldProp(
            new PropSpec
            {
                Tag = "GridCardTables",
                Folder = Folder,
                Prefix = Prefix,
                FurnitureIds = [VenueZones.EverkeepDiningTableFurnitureRow],
                Models = ["table"],
                Textures = ["felt_d", "felt_s", "kit_d", "kit_s", "flat_n"],
                Materials =
                [
                    new("felt", "felt_d", "flat_n", "felt_s"),
                    new("kit", "kit_d", "flat_n", "kit_s"),
                ],
                Resource = Embedded,
                ShouldShow = wanted,
                Choose = OpeningCardRoom,
            },
            PluginService.PluginInterface,
            PluginService.Framework,
            PluginService.Condition,
            PluginService.ClientState,
            PluginService.Data,
            PluginService.Log)
        {
            Enabled = OnByDefault,
        };
    }

    /// <summary>Off: every card table comes down and the dining tables show again.</summary>
    public bool Enabled
    {
        get => table.Enabled;
        set => table.Enabled = value;
    }

    /// <summary>What the look sees, a line per table, for the debug command.</summary>
    public string Status() => table.Status();

    /// <summary>The tables the card room opens from: those on the top floor, as the zones count it.</summary>
    private static List<FurnitureSpot> OpeningCardRoom(List<FurnitureSpot> found)
    {
        var top = VenueZones.TopFloor(VenueZones.CardsAnchor)?.Top;
        return found.Where(spot => VenueZones.OpensCardRoom(spot.Position.Y, top)).ToList();
    }

    /// <summary>One of the table's files, embedded as props/name (see the .csproj).</summary>
    private static byte[] Embedded(string name)
    {
        using var stream = typeof(CardTables).Assembly.GetManifestResourceStream("props/" + name)
                           ?? throw new InvalidOperationException($"{name} isn't in the deck: build it with tools/PropBuilder (cardtable) into WorldProps/Assets.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public void Dispose() => table.Dispose();
}
