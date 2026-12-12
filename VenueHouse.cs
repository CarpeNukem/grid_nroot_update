using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace GridNrootUpdate;

/// <summary>Where this character is, for what the deck stands in the venue's own rooms.</summary>
internal static class VenueHouse
{
    /// <summary>On a loading screen: whatever the deck stands comes down now, while the scene still holds it.</summary>
    public static bool Loading
        => PluginService.Condition[ConditionFlag.BetweenAreas] || PluginService.Condition[ConditionFlag.BetweenAreas51];

    /// <summary>On a house's own floors, not in its yard, a private chamber or the workshop, where the venue's places are somewhere else.</summary>
    public static unsafe bool OnItsFloors
    {
        get
        {
            var housing = HousingManager.Instance();
            return housing is not null && housing->IsInside() && !housing->IsInWorkshop() && housing->GetCurrentRoom() <= 0;
        }
    }
}
