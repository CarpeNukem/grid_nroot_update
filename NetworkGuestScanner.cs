using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Utility;

namespace GridNrootUpdate;

internal sealed record NetworkGuestObservation(
    IPlayerCharacter Player,
    string Identity,
    string DisplayName,
    string HomeWorld,
    string DataCenter,
    bool HasHomeWorld,
    bool IsFriend,
    bool IsPartyMember,
    bool WeaponOut,
    bool OffhandOut,
    string? MinionName)
{
    public bool HasWeapon => WeaponOut || OffhandOut;
}

internal static class NetworkGuestScanner
{
    /// <summary>Name@World of the character logged in, or null while there is none or its home world has not loaded.</summary>
    public static string? LocalIdentity()
    {
        var player = PluginService.Objects.LocalPlayer;
        var name = player?.Name.TextValue;
        var world = player?.HomeWorld.ValueNullable?.Name.ExtractText();
        return string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(world) ? null : $"{name}@{world}";
    }

    /// <summary>
    /// Everyone in sight as the guest log takes them: never the local player,
    /// nor their double in group pose, and nobody whose home world has not
    /// loaded, who would be logged under a world they are not from.
    /// </summary>
    public static List<AttendancePerson> CaptureAttendance(string localIdentity, VenueRoster roster)
        => Capture()
            .Where(guest => guest.HasHomeWorld &&
                            !string.Equals(guest.Identity, localIdentity, StringComparison.OrdinalIgnoreCase))
            .Select(guest => new AttendancePerson(
                guest.Identity,
                guest.Player.Name.TextValue,
                guest.HomeWorld,
                guest.DataCenter,
                roster.IsStaff(guest.Identity)))
            .ToList();

    public static NetworkGuestObservation? CaptureLocal()
    {
        var player = PluginService.Objects.LocalPlayer;
        if (player is null || string.IsNullOrWhiteSpace(player.Name.TextValue))
            return null;

        var companion = PluginService.Objects.FirstOrDefault(obj =>
            obj is not null &&
            obj.ObjectKind == ObjectKind.Companion &&
            obj.OwnerId == player.EntityId);
        return CreateObservation(player, companion);
    }

    public static List<NetworkGuestObservation> Capture()
    {
        var localPlayerId = PluginService.Objects.LocalPlayer?.GameObjectId;
        var companionsByOwner = PluginService.Objects
            .Where(obj => obj is not null && obj.ObjectKind == ObjectKind.Companion)
            .GroupBy(obj => obj!.OwnerId)
            .ToDictionary(group => group.Key, group => group.First()!);

        return PluginService.Objects
            .OfType<IPlayerCharacter>()
            .Where(player => player.ObjectKind == ObjectKind.Pc &&
                             !string.IsNullOrWhiteSpace(player.Name.TextValue) &&
                             (localPlayerId is null || player.GameObjectId != localPlayerId.Value))
            .GroupBy(GetIdentity, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var player = group.First();
                companionsByOwner.TryGetValue(player.EntityId, out var companion);
                return CreateObservation(player, companion);
            })
            .OrderBy(guest => guest.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static NetworkGuestObservation CreateObservation(
        IPlayerCharacter player,
        IGameObject? companion)
    {
        var world = player.HomeWorld.ValueNullable;
        var homeWorld = world?.Name.ExtractText();
        var hasHomeWorld = !string.IsNullOrWhiteSpace(homeWorld);
        if (!hasHomeWorld)
            homeWorld = player.CurrentWorld.ValueNullable?.Name.ExtractText();
        if (string.IsNullOrWhiteSpace(homeWorld))
            homeWorld = "Unknown World";

        var dataCenter = world?.DataCenter.ValueNullable?.Name.ExtractText();
        if (string.IsNullOrWhiteSpace(dataCenter))
            dataCenter = "Unknown DC";

        string? minionName = null;
        if (companion is not null)
        {
            minionName = companion.Name.TextValue;
            if (string.IsNullOrWhiteSpace(minionName))
                minionName = player.CurrentMinion?.ValueNullable?.Singular.ExtractText();
        }

        return new NetworkGuestObservation(
            player,
            GetIdentity(player),
            $"{player.Name.TextValue}@{homeWorld}",
            homeWorld,
            dataCenter,
            hasHomeWorld,
            player.StatusFlags.HasFlag(StatusFlags.Friend),
            player.StatusFlags.HasFlag(StatusFlags.PartyMember),
            player.StatusFlags.HasFlag(StatusFlags.WeaponOut),
            player.StatusFlags.HasFlag(StatusFlags.OffhandOut),
            minionName);
    }

    private static string GetIdentity(IPlayerCharacter player)
    {
        var homeWorld = player.HomeWorld.ValueNullable?.Name.ExtractText();
        if (string.IsNullOrWhiteSpace(homeWorld))
            homeWorld = player.CurrentWorld.ValueNullable?.Name.ExtractText() ?? "Unknown World";
        return $"{player.Name.TextValue}@{homeWorld}";
    }
}
