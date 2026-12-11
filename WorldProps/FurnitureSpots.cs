using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using HousingFurniture = Lumina.Excel.Sheets.HousingFurniture;

namespace GridNrootUpdate.WorldProps;

/// <summary>
/// A furnishing placed in the house. <see cref="Id"/> comes from where it stands (a tenth of a yalm), so every
/// player's plugin names the same furnishing the same way: use it to share state (a game per table) through a server.
/// </summary>
public readonly record struct FurnitureSpot(string Id, int Number, Vector3 Position, float Rotation)
{
    /// <summary>The furnishing's own x axis on the floor (along it).</summary>
    public Vector3 Right => new(MathF.Cos(Rotation), 0, -MathF.Sin(Rotation));

    /// <summary>The furnishing's own z axis on the floor (towards its front).</summary>
    public Vector3 Forward => new(MathF.Sin(Rotation), 0, MathF.Cos(Rotation));

    /// <summary>A point in the furnishing's frame, in the world.</summary>
    public Vector3 At(float x, float y, float z) => Position + Right * x + Forward * z + new Vector3(0, y, 0);

    public Vector3 At(Vector3 local) => At(local.X, local.Y, local.Z);
}

/// <summary>Finds placed furnishings by item id in the house the player is in. Framework thread only.</summary>
public sealed unsafe class FurnitureSpots(IDataManager data, IPluginLog log)
{
    // HousingFurniture rows start here; anything lower is an item id.
    private const uint FurnitureRowBase = 0x30000;

    private readonly Dictionary<uint, (uint Row, uint Item)> resolved = new();

    /// <summary>Whether the player is inside a house (an apartment, a room, a house interior).</summary>
    public static bool InHouse()
    {
        var housing = HousingManager.Instance();
        return housing != null && housing->IndoorTerritory != null;
    }

    /// <summary>The furnishings of these kinds here, numbered from west to east (then north to south), the same for everyone.</summary>
    public List<FurnitureSpot> Find(IReadOnlyCollection<uint> ids)
    {
        var housing = HousingManager.Instance();
        if (housing == null || housing->IndoorTerritory == null || ids.Count == 0)
            return [];
        var kinds = ids.Select(Resolve).Where(kind => kind.Row != 0 || kind.Item != 0).ToArray();
        if (kinds.Length == 0)
            return [];

        // The spawned furniture objects: each one's BaseId is its HousingFurniture row.
        var found = new List<(Vector3 Position, float Rotation)>();
        var objects = housing->IndoorTerritory->FurnitureManager.ObjectManager.ObjectArray.Objects;
        for (var i = 0; i < objects.Length; i++)
        {
            var obj = objects[i].Value;
            if (obj != null && Matches(obj->BaseId, kinds))
                found.Add((obj->Position, obj->Rotation));
        }
        // The placed-furniture list: filled in some states where the objects aren't (while furnishing, for one).
        if (found.Count == 0)
            foreach (var pointer in housing->IndoorTerritory->FurnitureManager.FurnitureVector.AsSpan())
            {
                var furniture = pointer.Value;
                if (furniture != null && Matches(furniture->Id, kinds))
                    found.Add((furniture->Position, furniture->Rotation));
            }

        return found
            .OrderBy(f => MathF.Round(f.Position.X * 10)).ThenBy(f => MathF.Round(f.Position.Z * 10))
            .Select((f, i) => new FurnitureSpot(IdOf(f.Position), i + 1, f.Position, f.Rotation))
            .ToList();
    }

    /// <summary>"t" and the place in tenths of a yalm: "t-123_456".</summary>
    public static string IdOf(Vector3 position) => $"t{(int)MathF.Round(position.X * 10)}_{(int)MathF.Round(position.Z * 10)}";

    /// <summary>The HousingFurniture row and item of an item id or a row; zeros when it's neither.</summary>
    public (uint Row, uint Item) Resolve(uint id)
    {
        if (resolved.TryGetValue(id, out var known))
            return known;
        var result = (Row: 0u, Item: 0u);
        try
        {
            var sheet = data.GetExcelSheet<HousingFurniture>();
            if (id >= FurnitureRowBase && sheet.GetRowOrDefault(id) is { } row)
                result = (id, row.Item.RowId);
            else if (id is > 0 and < FurnitureRowBase && sheet.FirstOrDefault(r => r.Item.RowId == id) is { RowId: > 0 } match)
                result = (match.RowId, id);
        }
        catch (Exception ex)
        {
            log.Debug(ex, $"Couldn't look up housing furniture {id}.");
            return result;
        }
        if (result.Row == 0)
            log.Warning($"{id} is no housing furnishing.");
        resolved[id] = result;
        return result;
    }

    private static bool Matches(uint id, (uint Row, uint Item)[] kinds)
    {
        foreach (var (row, item) in kinds)
            if ((row != 0 && (id == row || id == (row & 0xFFFF))) || (item != 0 && id == item))
                return true;
        return false;
    }
}
