using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Configuration;

namespace GridNrootUpdate;

public sealed class PluginConfig : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    /// <summary>Where The Grid is: the large house at Mist, Ward 29, Plot 2, on Raiden (Light), since 2026-11-27.</summary>
    public const string CurrentVenueAddress = "Light Raiden Mist W29 P2";

    /// <summary>
    /// Where the venue used to be. The address is not editable anywhere in the
    /// deck, and a saved setting wins over the default, so an install that saved
    /// one of these would keep navigating to, and recognising, the old house.
    /// </summary>
    private static readonly string[] FormerVenueAddresses = ["Light Raiden Mist W2 P6"];

    public string VenueAddress { get; set; } = CurrentVenueAddress;
    public string DiscordUrl { get; set; } = "https://discord.gg/kxZMbP3C5B";
    public bool AutoOpenOnVenueAddress { get; set; } = true;
    public bool NetworkAlertBadge { get; set; } = true;
    public bool TarotHost { get; set; } = false;
    public bool ReduceMotion { get; set; } = false;
    public bool FullAuto { get; set; } = true;
    public bool FirstRunCompleted { get; set; } = false;

    /// <summary>
    /// Whether the deck reads venue content from the relay.
    ///
    /// On by default now that the relay is live and populated. It stays a
    /// setting because the deck has to keep working without it: turning this
    /// off falls back to the profiles and drinks bundled in the plugin, which
    /// is also what happens whenever the relay cannot be reached.
    /// </summary>
    public bool BackendEnabled { get; set; } = true;

    /// <summary>
    /// Where venue content is read from.
    ///
    /// Not editable in the interface. The deck trusts whatever this returns —
    /// profile text, links, and media URLs are all rendered — so a player who
    /// could be talked into pointing it somewhere else ("paste this for the
    /// beta menu") would be handing that trust to a stranger. Only the venue
    /// relay and a loopback address are accepted; see BackendClient.
    /// </summary>
    public string BackendBaseUrl { get; set; } = VenueRelayUrl;

    /// <summary>The venue's own relay. Changing this is a code change, deliberately.</summary>
    public const string VenueRelayUrl = "https://api.nroot.io";

    /// <summary>Chime when a tell arrives carrying the venue prefix.</summary>
    public bool MessageToneEnabled { get; set; } = true;

    // Remembers whether the home banner is folded away, per install.
    public bool NewsBannerCollapsed { get; set; } = false;

    // Publication time of the newest announcement the player has actually seen,
    // used for the unread badge. A timestamp rather than an id, so a pinned post
    // sitting at the top of the feed does not distort the count.
    public long LastSeenNewsUnixMs { get; set; }

    /// <summary>Rings when a broadcast the deck has not announced before arrives.</summary>
    public bool BroadcastToneEnabled { get; set; } = true;

    /// <summary>Opens the deck on a new broadcast, unless the moment is a bad one.</summary>
    public bool AutoOpenOnBroadcast { get; set; } = true;

    /// <summary>
    /// Whether the venue's furniture is applied while you are there.
    ///
    /// The mannequin assignment cannot carry these: housing VFX, the skybox and
    /// the room textures resolve through Penumbra's Base collection, which is the
    /// player's own. So the deck borrows Base rather than editing it — temporary
    /// settings that are never written to their config and are taken off again on
    /// the way out. On by default because a venue whose lights do not come up is
    /// the thing everyone reports; the setting exists because borrowing someone's
    /// Base collection at all should be refusable.
    /// </summary>
    public bool VenueFurnitureEnabled { get; set; } = true;

    /// <summary>
    /// Whether the venue's activation zones are drawn and clickable.
    ///
    /// The zones are an overlay on the game world, so someone filming or who
    /// simply prefers a clean screen has to be able to turn them off.
    /// </summary>
    public bool VenueZonesEnabled { get; set; } = true;

    /// <summary>
    /// Whether the arcade shares high scores with The Grid's relay.
    ///
    /// On, the cabinets show the venue-wide tables and a score that makes one
    /// is posted: the name signed at the cabinet and the score, nothing else.
    /// It is a setting because posting anything at all is the player's call;
    /// off, scores stay in a file on this machine, as they did before.
    /// </summary>
    public bool ArcadeScoresShared { get; set; } = true;

    /// <summary>
    /// Penumbra mod directories the updater must leave alone.
    ///
    /// For the venue crew: an edition under development sits beside the release
    /// pack under a family name, and without this the handover switched it off
    /// at every start and reported it as kept. A listed pack is never deleted,
    /// never switched off, never counted as an older edition, and never taken
    /// for the installed pack by name. The pack the deck installed itself is
    /// managed regardless of this list.
    /// </summary>
    public List<string> ProtectedModDirectories { get; set; } = [];

    /// <summary>
    /// Whether Penumbra's Male Non-Player Characters assignment has been looked at
    /// for the Grid collection that the builds of 26 May to 2 June 2026 put there.
    /// Set once it is known to be clear, so a later assignment of the player's own
    /// is never touched; see Plugin.ClearLeftoverMaleNpcAssignment.
    /// </summary>
    public bool MaleNpcAssignmentChecked { get; set; }

    public bool IsProtectedMod(string? modDirectory)
        => !string.IsNullOrEmpty(modDirectory) &&
           ProtectedModDirectories.Contains(modDirectory, StringComparer.OrdinalIgnoreCase);

    public void SetProtectedMod(string modDirectory, bool isProtected)
    {
        ProtectedModDirectories.RemoveAll(entry => string.Equals(entry, modDirectory, StringComparison.OrdinalIgnoreCase));
        if (isProtected)
            ProtectedModDirectories.Add(modDirectory);
    }

    /// <summary>
    /// Newest broadcast this deck has already announced.
    ///
    /// Deliberately not <see cref="LastSeenNewsUnixMs"/>, which records that the
    /// reader opened the Broadcast screen. Sharing one marker would mean a deck
    /// whose owner never opens that screen announces the same post on every
    /// refresh, forever.
    /// </summary>
    public long LastAnnouncedNewsUnixMs { get; set; }
    public float UiScale { get; set; } = 0;
    public CyberdeckThemeId Theme { get; set; } = CyberdeckThemeId.Grid;
    public Vector4 CustomThemeBackground { get; set; } = new(0x07 / 255f, 0x10 / 255f, 0x17 / 255f, 1f);
    public Vector4 CustomThemePrimary { get; set; } = new(0x31 / 255f, 0xE6 / 255f, 0xDF / 255f, 1f);
    public Vector4 CustomThemeSecondary { get; set; } = new(0xFF / 255f, 0x3E / 255f, 0xB5 / 255f, 1f);
    public Vector4 CustomThemeText { get; set; } = new(0xD5 / 255f, 0xFB / 255f, 0xF7 / 255f, 1f);
    public int IntrusionDifficulty { get; set; } = 1;
    public int IntrusionBestCasualScore { get; set; }
    public int IntrusionBestStandardScore { get; set; }
    public int IntrusionBestBlackIceScore { get; set; }
    public int IntrusionSuccessfulBreaches { get; set; }
    public List<string> CipherSolvedIntercepts { get; set; } = [];
    public Dictionary<string, int> CipherHintLevels { get; set; } = [];
    public int CipherVaultVersion { get; set; }
    public bool CipherDecoyTriggered { get; set; }
    public int CipherTracePenalty { get; set; }
    public int CipherRunSeed { get; set; }
    public bool CipherRunActive { get; set; }
    public bool CipherRunCompleted { get; set; }
    public bool CipherRunCompromised { get; set; }
    public int CipherTraceLevel { get; set; }
    public int CipherBestScore { get; set; }
    public string CipherBestGrade { get; set; } = string.Empty;
    public bool CipherPrizeUnlocked { get; set; }
    public int CipherAbortedRuns { get; set; }
    public int CipherAuthFailedAttempts { get; set; }
    public long CipherLockoutUntilUnixMs { get; set; }
    public long CipherRunStartedUnixMs { get; set; }

    /// <summary>
    /// Whether a venue manager's deck keeps its visitor log (guest_log.json in
    /// the config folder). Does nothing on anyone else's deck: theirs never
    /// records.
    /// </summary>
    public bool GuestLogEnabled { get; set; } = true;

    /// <summary>How long the visitor log is kept: 30, 90 or 180 days.</summary>
    public int GuestLogRetentionDays { get; set; } = GuestLog.DefaultRetentionDays;

    /// <summary>
    /// The anonymous session history every deck kept through 2.0.7. Nothing
    /// writes it now: a manager's deck takes it into the guest log, any other
    /// deck clears it. See <see cref="GuestLogService"/>.
    /// </summary>
    public NetworkSessionCheckpoint? ActiveNetworkSession { get; set; }
    public List<NetworkSessionSummary> NetworkSessionHistory { get; set; } = [];

    /// <summary>When a deck no manager has logged in on clears that history; zero until it has been found there.</summary>
    public long OldHistoryKeptUntilUnixMs { get; set; }

    /// <summary>
    /// Whether Stage Control follows the venue's shared show at the venue, and
    /// a DJ's or a manager's changes go to every deck.
    /// See Stage/StageShare.cs.
    /// </summary>
    public bool StageFollowsVenue { get; set; } = true;

    /// <summary>
    /// What Stage Control listens to (0 the game, 1 the whole PC) and its gain in dB: each deck's own, as they depend
    /// on its PC, never shared. See Stage/StageControl.cs.
    /// </summary>
    public int StageMusicSource { get; set; }

    public float StageGainDb { get; set; }

    /// <summary>Whether this deck's player chose its gain (a slider or FIT); until then it starts at Stage Control's base gain.</summary>
    public bool StageGainChosen { get; set; }

    /// <summary>
    /// How much of the stage show this deck draws: 0 off, 1 low, 2 medium, 3 full (the default). Each deck's own, as it
    /// depends on its PC. See Stage/StageEffects.cs.
    /// </summary>
    public int StageEffects { get; set; } = 3;

    /// <summary>Whether Stage Control listens to the music by itself while the stage's lights are up (on by default).</summary>
    public bool StageListen { get; set; } = true;

    /// <summary>
    /// A DJ's or a manager's own STAGE presets, saved on this deck (the owner, 2026-12-11: "save it into preset
    /// locally"): each the show's settings as the shared show carries them. See Stage/StageControl.cs.
    /// </summary>
    public List<SavedStagePreset> StagePresets { get; set; } = [];

    /// <summary>
    /// The venue's crew, DJs and staff, as the relay's stage hall last told a
    /// manager's deck: the guest log never counts them as guests. Kept so the
    /// log knows them with the relay down. Only a manager's deck is sent it.
    /// </summary>
    public List<string> CrewCharacterNames { get; set; } = [];

    public List<ModMapping> Mappings { get; set; } =
    [
        ModMapping.CreateDefault(),
    ];

    public void Save()
        => PluginService.PluginInterface.SavePluginConfig(this);

    public ModMapping GetPrimaryMapping()
    {
        NetworkSessionHistory ??= [];
        ProtectedModDirectories ??= [];
        CrewCharacterNames ??= [];
        GuestLogRetentionDays = GuestLog.NormalizeRetention(GuestLogRetentionDays);

        if (Mappings.Count == 0)
            Mappings.Add(ModMapping.CreateDefault());

        if (Mappings.Count > 1)
            Mappings.RemoveRange(1, Mappings.Count - 1);

        if (Mappings[0].ModDirectory == "TheGrid")
            Mappings[0].ModDirectory = "n_root_the_grid";

        if (string.IsNullOrWhiteSpace(Mappings[0].ModName))
            Mappings[0].ModName = "n_root_the_grid";

        if (string.IsNullOrWhiteSpace(Mappings[0].PenumbraFolderPath))
            Mappings[0].PenumbraFolderPath = "TheGrid";

        // The venue moved house. An install that saved an old address moves with it.
        if (string.IsNullOrWhiteSpace(VenueAddress) ||
            FormerVenueAddresses.Any(former => string.Equals(former, VenueAddress.Trim(), StringComparison.OrdinalIgnoreCase)))
            VenueAddress = CurrentVenueAddress;

        // A stored relay address from an older build wins over the default,
        // which means an install that once pointed at a developer's machine
        // would stay there forever — and since the address is no longer shown
        // as a field, there is no way to correct it from inside the game.
        // Anything that is not the venue relay is reset here.
        if (!string.Equals(BackendBaseUrl, VenueRelayUrl, StringComparison.OrdinalIgnoreCase))
            BackendBaseUrl = VenueRelayUrl;

        // Raise the priority stored by builds that defaulted it to zero. Not a
        // user setting — it is not editable anywhere — so there is no choice here
        // to overwrite, and leaving it at zero would mean existing installs never
        // get the fix that the new default exists for.
        if (Mappings[0].Priority <= 0)
            Mappings[0].Priority = ModMapping.DefaultPriority;

        // Migrate the old beta-specific asset pattern to "any .pmp".
        if (string.IsNullOrWhiteSpace(Mappings[0].AssetPattern)
            || string.Equals(Mappings[0].AssetPattern, ModMapping.LegacyAssetPattern, StringComparison.OrdinalIgnoreCase))
            Mappings[0].AssetPattern = ModMapping.DefaultAssetPattern;

        return Mappings[0];
    }
}

/// <summary>A STAGE preset saved on this deck: its name, and the show's settings as the shared show carries them.</summary>
public sealed class SavedStagePreset
{
    public string Name { get; set; } = string.Empty;

    public string Settings { get; set; } = "{}";
}