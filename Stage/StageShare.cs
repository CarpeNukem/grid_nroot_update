using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace GridNrootUpdate.Stage;

/// <summary>This deck's part in the venue's show, as the relay's stage hall told it.</summary>
internal enum StageRole
{
    /// <summary>Not linked, or not told yet.</summary>
    Unknown,
    Guest,
    Staff,
    Dj,
    Manager,
}

/// <summary>
/// The lights switched off, as the shared show carries them: each id in a letter and its number, run together
/// ("H1H3L2SN": heads MH1 and MH3, laser LZ2, the north screen), so all fifteen fit the
/// <see cref="StageShare.MostTextChars"/> the relay passes in one setting. Written out ("MH1 MH3 LZ2 screen_north") a few
/// lights and screens went past that, and the relay turned the whole show down (2026-12-11: 38 times that day, and the
/// other decks stopped following). The written-out form, from decks before that, is still read.
/// </summary>
internal static class LightsOffText
{
    private static readonly Regex Token = new(@"H\d+|L\d+|S[A-Z]", RegexOptions.CultureInvariant);

    /// <summary>The rig's ids (space between) in the short form.</summary>
    public static string Compact(string ids)
    {
        var text = new StringBuilder();
        foreach (var id in ids.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (id.Length > 2 && id.StartsWith("MH", StringComparison.Ordinal) && id[2..].All(char.IsAsciiDigit))
                text.Append('H').Append(id[2..]);
            else if (id.Length > 2 && id.StartsWith("LZ", StringComparison.Ordinal) && id[2..].All(char.IsAsciiDigit))
                text.Append('L').Append(id[2..]);
            else if (id.StartsWith("screen_", StringComparison.Ordinal) && id.Length > 7 && char.IsAsciiLetter(id[7]))
                text.Append('S').Append(char.ToUpperInvariant(id[7]));
        }
        return text.ToString();
    }

    /// <summary>The rig's ids (space between) from the short form, or the written-out one as it was.</summary>
    public static string Expand(string text)
    {
        if (text.Contains(' ') || text.Contains('_') || text.Contains("MH", StringComparison.Ordinal) || text.Contains("LZ", StringComparison.Ordinal))
            return text;
        return string.Join(' ', Token.Matches(text).Select(m => m.Value[0] switch
        {
            'H' => "MH" + m.Value[1..],
            'L' => "LZ" + m.Value[1..],
            _ => m.Value[1] switch
            {
                'B' => "screen_back",
                'N' => "screen_north",
                'S' => "screen_south",
                _ => string.Empty,
            },
        }).Where(id => id.Length > 0));
    }
}

/// <summary>
/// What the stage link needs from the stage: the shared settings read and set as the hall carries them, and the rig on
/// the venue's stage. The stage's own <see cref="StageShowHost"/> in the deck, a fake one in the tests.
/// </summary>
internal interface IStageShowHost
{
    /// <summary>
    /// The settings every deck shares, as a JSON object, always written in the same order so the same settings give the
    /// same text; <paramref name="hung"/> is whether the show has the rig on the stage.
    /// </summary>
    string CaptureSettings(bool hung);

    /// <summary>
    /// Takes a show's settings, each kept to the range Stage Control's own controls allow; a setting this deck doesn't
    /// know, or one out of shape, is left as it is. <paramref name="arriving"/>: the show playing when the deck arrived,
    /// not a change, so a one-off moment it counts has played already. Returns whether the show has the rig on the stage,
    /// or null when it doesn't say.
    /// </summary>
    bool? ApplySettings(JsonElement settings, bool arriving);

    /// <summary>
    /// Whether a change made since the last look should go out without settling: a DJ's one-off moment, which every deck
    /// should play together. True once for each.
    /// </summary>
    bool TakeUrgent();

    /// <summary>
    /// The player's own choice since the last look: the rig hung on the stage (true) or taken down (false); null when
    /// they made none. The rig coming down by itself (a loading screen, an error) is no choice, and never goes out.
    /// </summary>
    bool? TakeStageChoice();

    bool RigUp { get; }

    bool RigOnStage { get; }

    /// <summary>Hangs the rig on the venue's stage; what happened, for the log.</summary>
    string HangOnStage();

    void TakeDown();
}

/// <summary>
/// The deck's link to the venue's stage hall on the relay (backend/src/stage): every deck at the venue plays the show a
/// DJ or a manager last set in their Stage Control.
///
/// Only the settings travel, once a change, after it settles: the program, beams, lasers, colours, flash shape, and
/// whether the rig stands on the stage (the owner: "it's just you select program as a DJ and it syncs to all decks",
/// 2026-12-10). Each deck plays the show from the music it hears itself, so no beat crosses the relay, and the show
/// looks right with the relay down: the last settings simply stay.
///
/// The hall says who this deck is: manager (the deck's own three), DJ or staff (the crew list in admin), or guest.
/// Managers and DJs drive: their changes go to every deck. A manager's deck is also sent the crew list, for its guest
/// log, and keeps it.
///
/// It connects only at the venue, with following on, as the character logged in. Every connect is a request on the
/// relay's free plan, so a failed one is retried after 1.5, 3, 5, 8, 12 and 16 seconds, a little later at random on
/// each deck, and then not for five minutes, or until the deck comes back to the venue. A link that held for a minute
/// starts that count afresh when it drops.
///
/// Free of the game's types, so the tests run it against a fake link, or a relay on this machine. Stepped once a frame
/// on the framework thread.
/// </summary>
internal sealed class StageShare : IDisposable
{
    public const string Route = "/v1/stage";
    public const int ProtocolVersion = 1;

    /// <summary>How long a change has to stay put before it is sent: a slider drag goes once, when it stops.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(0.5);

    /// <summary>The least time between two changes sent. The hall closes a socket sending more than 20 in 10 seconds.</summary>
    public static readonly TimeSpan LeastBetweenSets = TimeSpan.FromSeconds(1);

    /// <summary>After the last quick retry fails, the next try is this much later.</summary>
    public static readonly TimeSpan Rest = TimeSpan.FromMinutes(5);

    /// <summary>A link open this long counts as having worked: when it drops, the retries start again from the quickest.</summary>
    public static readonly TimeSpan SteadyFor = TimeSpan.FromMinutes(1);

    public static readonly IReadOnlyList<double> RetrySeconds = [1.5, 3, 5, 8, 12, 16];

    // What the relay's hall passes (backend/src/stage/protocol.ts parseSettings; keep in step): at most this many
    // settings, this long as JSON, each named and, as text, written as below. Past any of them it turns down the whole show.
    public const int MostSettings = 64, MostSettingsChars = 2048, MostTextChars = 32;
    private static readonly Regex SettingName = new("^[A-Za-z][A-Za-z0-9]{0,31}$", RegexOptions.CultureInvariant);
    private static readonly Regex SettingText = new("^[A-Za-z0-9 _.-]{0,32}$", RegexOptions.CultureInvariant);

    /// <summary>How often a driver's settings are looked at for a change.</summary>
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(0.25);

    /// <summary>How soon a rig that came down by itself, with the show's on the stage, is hung again (and tried again).</summary>
    public static readonly TimeSpan RehangEvery = TimeSpan.FromSeconds(3);

    /// <summary>Hung again at most this often in a row, each falling within <see cref="SteadyFor"/>: a rig that keeps failing is left down.</summary>
    public const int MostRehangs = 5;

    private readonly IStageShowHost host;
    private readonly IArcadeLink link;
    private readonly Func<bool> atVenue;
    private readonly Func<string?> character;
    private readonly Action<bool> followChanged;
    private readonly Action<IReadOnlyList<string>> crewHeard;
    private readonly Action<string> log;
    private readonly Func<DateTime> clock;
    private readonly Random random;

    private IArcadeSocket? socket;
    private string? linkedAs;
    private DateTime openedAt;
    private DateTime nextTry;
    private int failures;
    private bool resting;
    private bool wasAtVenue;
    private bool follow;

    /// <summary>The show as this deck last took it or sent it, read back from the stage; null before there is one.</summary>
    private string? shared;

    /// <summary>Why the hall would turn these settings down, as it checks them; null when it would take them.</summary>
    public static string? Unfit(string settings)
    {
        if (settings.Length > MostSettingsChars)
            return $"the show is {settings.Length} characters, past the relay's {MostSettingsChars}.";
        using var document = JsonDocument.Parse(settings);
        var count = 0;
        foreach (var setting in document.RootElement.EnumerateObject())
        {
            if (++count > MostSettings)
                return $"it has more than the relay's {MostSettings} settings.";
            if (!SettingName.IsMatch(setting.Name))
                return $"the setting {setting.Name} has a name the relay won't take.";
            if (setting.Value.ValueKind == JsonValueKind.String && !SettingText.IsMatch(setting.Value.GetString() ?? string.Empty))
                return $"{setting.Name} is \"{setting.Value.GetString()}\", longer than {MostTextChars} characters or with ones the relay won't take.";
            if (setting.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                return $"{setting.Name} isn't a number, a switch or a word.";
        }
        return null;
    }

    /// <summary>
    /// Whether the show has the rig on the stage, as this deck knows it: from the venue's show, or the player's own
    /// choice. Never from the rig coming down by itself: before 2026-12-11 a DJ's deck sent that to every deck as the
    /// lights going down, so a DJ walking in from the yard ended another's set.
    /// </summary>
    private bool showHung;
    private DateTime nextHang;
    private DateTime rehungAt;
    private int rehangs;
    private string? pending;
    private bool urgent;
    private DateTime pendingSince;
    private DateTime lastSet;
    private DateTime lookedAt;

    public StageShare(
        IStageShowHost host,
        IArcadeLink link,
        Func<bool> atVenue,
        Func<string?> character,
        bool follow,
        Action<bool> followChanged,
        Action<IReadOnlyList<string>> crewHeard,
        Action<string> log,
        Func<DateTime>? clock = null,
        Random? random = null)
    {
        this.host = host;
        this.link = link;
        this.atVenue = atVenue;
        this.character = character;
        this.follow = follow;
        this.followChanged = followChanged;
        this.crewHeard = crewHeard;
        this.log = log;
        this.clock = clock ?? (() => DateTime.UtcNow);
        this.random = random ?? Random.Shared;
    }

    /// <summary>Whether this deck follows the venue's show (and, when it drives, leads it). Off: it plays its own settings, unlinked.</summary>
    public bool Follow
    {
        get => follow;
        set
        {
            if (follow == value)
                return;
            follow = value;
            followChanged(value);
            if (!value)
                Unlink();
            else
                LinkNow();
        }
    }

    public StageRole Role { get; private set; }

    /// <summary>Whether this deck's changes go to every deck: a DJ's or a manager's.</summary>
    public bool Drives => Role is StageRole.Dj or StageRole.Manager;

    /// <summary>Open, and told who it is.</summary>
    public bool Linked { get; private set; }

    /// <summary>Who set the show playing, and when; null before anyone has tonight (or ever).</summary>
    public string? ShowBy { get; private set; }

    public DateTimeOffset? ShowAt { get; private set; }

    /// <summary>The show's number at the hall, counting every change.</summary>
    public long ShowNumber { get; private set; }

    /// <summary>The last thing the hall turned down, as it put it; cleared by the next show.</summary>
    public string? Refusal { get; private set; }

    /// <summary>Why the link is down, when it failed; null while linked or never tried.</summary>
    public string? LinkError { get; private set; }

    /// <summary>Changes this deck has sent, for Stage Control and the tests.</summary>
    public int ChangesSent { get; private set; }

    /// <summary>Whether a try is waiting that LINK NOW would bring forward.</summary>
    public bool Waiting => socket is null && nextTry > clock() && WantLink();

    /// <summary>What the link is doing, as a sentence for Stage Control.</summary>
    public string Status
    {
        get
        {
            if (!follow)
                return "Off: this deck plays its own settings.";
            if (!link.Enabled)
                return "Off: the deck isn't using the venue relay (Settings).";
            if (!atVenue())
                return "Links at the venue.";
            if (character() is null)
                return "Waiting for your character.";
            if (Linked)
            {
                return Role switch
                {
                    StageRole.Manager => "Linked as a manager: your changes go to every deck at the venue.",
                    StageRole.Dj => "Linked as a DJ: your changes go to every deck at the venue.",
                    StageRole.Staff => "Linked as staff: following the venue's show.",
                    _ => "Linked: following the venue's show.",
                };
            }
            if (socket is not null || nextTry <= clock())
                return "Linking to the venue's stage...";

            var wait = Math.Max(1, (int)Math.Ceiling((nextTry - clock()).TotalSeconds));
            var why = LinkError ?? "The link dropped.";
            return resting
                ? $"{why} Trying again in {(wait + 59) / 60} min, or on coming back to the venue."
                : $"{why} Trying again in {wait} s.";
        }
    }

    /// <summary>Tries again at once, with the quick retries afresh.</summary>
    public void LinkNow()
    {
        failures = 0;
        resting = false;
        nextTry = default;
    }

    /// <summary>One step, once a frame: links or unlinks, reads what the hall sent, and sends a driver's settled change.</summary>
    public void Tick()
    {
        var now = clock();
        var here = atVenue();
        if (here && !wasAtVenue)
            LinkNow();
        wasAtVenue = here;

        if (host.TakeStageChoice() is { } chosen)
            showHung = chosen;

        var me = character();
        if (!WantLink())
        {
            Unlink();
            return;
        }

        if (socket is not null && !string.Equals(linkedAs, me, StringComparison.Ordinal))
            Unlink();

        if (socket is null)
        {
            if (now >= nextTry)
                Open(me!);
            return;
        }

        switch (socket.State)
        {
            case ArcadeSocketState.Connecting:
                return;
            case ArcadeSocketState.Closed:
                // What came before the close first: it may have closed the link itself.
                Read();
                if (socket is not null)
                    Dropped(now);
                return;
        }

        if (openedAt == default)
            openedAt = now;
        Read();
        if (socket is not { State: ArcadeSocketState.Open })
            return;
        KeepHung(now);
        SendChange(now);
    }

    /// <summary>
    /// The show has the rig on the stage, but this deck's came down by itself (a loading screen between the house's
    /// floors, in from the yard, an error): hung again once it can be, never over a try-out over the player.
    /// </summary>
    private void KeepHung(DateTime now)
    {
        if (host.RigOnStage)
        {
            if (rehangs > 0 && now - rehungAt >= SteadyFor)
                rehangs = 0;
            return;
        }

        if (!Linked || !showHung || host.RigUp || now < nextHang || rehangs >= MostRehangs)
            return;
        nextHang = now + RehangEvery;
        var said = host.HangOnStage();
        if (!host.RigOnStage)
            return;
        rehangs++;
        rehungAt = now;
        log($"this deck's rig had come down by itself (a loading screen?); hung on the stage again, as the show has it: {said}");
    }

    public void Dispose()
        => Unlink();

    private bool WantLink()
        => follow && link.Enabled && atVenue() && character() is not null;

    private void Open(string me)
    {
        linkedAs = me;
        openedAt = default;
        socket = link.Connect(Route, new Dictionary<string, string>
        {
            ["name"] = me,
            ["v"] = ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        log($"linking to the venue's stage as {me}.");
    }

    private void Dropped(DateTime now)
    {
        LinkError = socket?.Error ?? "The relay closed the link.";
        var steady = openedAt != default && now - openedAt >= SteadyFor;
        CloseSocket();
        if (steady)
        {
            failures = 0;
            resting = false;
        }

        if (failures < RetrySeconds.Count)
        {
            // A little later at random on each deck, so a relay restart doesn't bring every deck back at once.
            nextTry = now + TimeSpan.FromSeconds(RetrySeconds[failures] * (1 + 0.25 * random.NextDouble()));
            failures++;
        }
        else
        {
            nextTry = now + Rest;
            failures = 0;
            resting = true;
        }

        log($"the stage link dropped ({LinkError}); trying again at {nextTry:HH:mm:ss} UTC.");
    }

    /// <summary>Closes the link without counting a failure: following turned off, the venue left, or another character.</summary>
    private void Unlink()
    {
        if (socket is null)
            return;
        CloseSocket();
        log("unlinked from the venue's stage.");
    }

    private void CloseSocket()
    {
        socket?.Dispose();
        socket = null;
        openedAt = default;
        Linked = false;
        Role = StageRole.Unknown;
        pending = null;
    }

    private void Read()
    {
        while (socket is not null && socket.TryReceive(out var text))
        {
            try
            {
                using var message = JsonDocument.Parse(text);
                Handle(message.RootElement);
            }
            catch (JsonException)
            {
                log("the stage hall sent something unreadable; ignored.");
            }
        }
    }

    private void Handle(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("t", out var kind))
            return;

        switch (kind.GetString())
        {
            case "welcome":
                if (!message.TryGetProperty("v", out var version) || !version.TryGetInt32(out var v) || v != ProtocolVersion)
                {
                    // A relay speaking another version: don't keep knocking until the deck is updated.
                    LinkError = "The relay's stage hall speaks another version of the link: update the deck.";
                    CloseSocket();
                    nextTry = clock() + Rest;
                    resting = true;
                    return;
                }

                Role = RoleOf(message);
                Linked = true;
                LinkError = null;
                HearCrew(message);
                // On arrival the venue's show wins, whoever set it, the deck's own last change included.
                TakeShow(message.TryGetProperty("show", out var show) ? show : default, arriving: true);
                log($"linked to the venue's stage as {RoleName(Role)}; {(ShowBy is null ? "no show set yet" : $"show {ShowNumber} by {ShowBy}")}.");
                break;

            case "show":
                TakeShow(message, arriving: false);
                break;

            case "role":
                var was = Role;
                Role = RoleOf(message);
                HearCrew(message);
                if (Role != was)
                    log($"the venue's stage now has this deck as {RoleName(Role)}.");
                break;

            case "error":
                Refusal = message.TryGetProperty("message", out var said) && said.ValueKind == JsonValueKind.String ? said.GetString() : "The stage hall turned that down.";
                log($"the stage hall said: {Refusal}");
                break;
        }
    }

    /// <summary>
    /// A show from the hall: on arrival, the one playing; then every change, this deck's own included. Its own come back
    /// to it as sent, and aren't taken again, so a change made meanwhile isn't undone.
    /// </summary>
    private void TakeShow(JsonElement show, bool arriving)
    {
        // A welcome's show is null before anyone has set one, and a show frame's settings are.
        var settings = show.ValueKind == JsonValueKind.Object && show.TryGetProperty("settings", out var given) ? given : default;
        if (show.ValueKind == JsonValueKind.Null || settings.ValueKind == JsonValueKind.Null)
        {
            // No show yet: decks play their own settings. A driver's go out with the first thing they change, not on
            // arriving, so two drivers arriving together don't each push their own over the other's.
            ShowBy = null;
            ShowAt = null;
            ShowNumber = 0;
            showHung = host.RigOnStage;
            shared = host.CaptureSettings(showHung);
            pending = null;
            return;
        }

        if (settings.ValueKind != JsonValueKind.Object)
            return;

        var by = show.TryGetProperty("by", out var who) && who.ValueKind == JsonValueKind.String ? who.GetString() : null;
        ShowBy = by;
        ShowAt = show.TryGetProperty("at", out var at) && at.TryGetInt64(out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null;
        ShowNumber = show.TryGetProperty("seq", out var seq) && seq.TryGetInt64(out var number) ? number : 0;
        Refusal = null;

        if (!arriving && string.Equals(by, linkedAs, StringComparison.OrdinalIgnoreCase))
            return;

        var hung = host.ApplySettings(settings, arriving);
        if (hung is { } onStage)
        {
            showHung = onStage;
            rehangs = 0;
            nextHang = clock() + RehangEvery;
            if (onStage && !host.RigOnStage)
                log($"the show (number {ShowNumber}, by {by ?? "someone"}) hangs the rig on the stage: {host.HangOnStage()}");
            else if (!onStage && host.RigOnStage)
            {
                host.TakeDown();
                log($"the show (number {ShowNumber}, by {by ?? "someone"}) takes the rig down.");
            }
        }

        shared = host.CaptureSettings(showHung);
        pending = null;
    }

    /// <summary>A driver's change, once it has settled, to every deck.</summary>
    private void SendChange(DateTime now)
    {
        if (!Linked || !Drives || now - lookedAt < LookEvery)
            return;
        lookedAt = now;

        // A one-off moment goes out at once, not after settling (still no sooner than LeastBetweenSets after the last).
        urgent |= host.TakeUrgent();
        var settings = host.CaptureSettings(showHung);
        if (settings == shared)
        {
            pending = null;
            urgent = false;
            return;
        }

        if (settings != pending)
        {
            pending = settings;
            pendingSince = now;
            if (!urgent)
                return;
        }

        if ((!urgent && now - pendingSince < Settle) || now - lastSet < LeastBetweenSets)
            return;

        // Settings the hall would turn down aren't sent: the deck says which, once, rather than the hall's "not stage settings".
        if (Unfit(settings) is { } unfit)
        {
            var said = $"This deck's show can't go to the other decks: {unfit}";
            if (Refusal != said)
            {
                Refusal = said;
                log(said);
            }
            shared = settings;
            pending = null;
            return;
        }

        if (!socket!.Send($"{{\"t\":\"set\",\"settings\":{settings}}}"))
            return;
        lastSet = now;
        urgent = false;
        shared = settings;
        pending = null;
        ChangesSent++;
    }

    private void HearCrew(JsonElement message)
    {
        if (!message.TryGetProperty("crew", out var crew) || crew.ValueKind != JsonValueKind.Array)
            return;

        var names = new List<string>();
        foreach (var member in crew.EnumerateArray())
        {
            if (member.ValueKind == JsonValueKind.Object
                && member.TryGetProperty("name", out var name)
                && name.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(name.GetString()))
                names.Add(name.GetString()!);
        }

        crewHeard(names);
    }

    private static StageRole RoleOf(JsonElement message)
        => (message.TryGetProperty("role", out var role) && role.ValueKind == JsonValueKind.String ? role.GetString() : null) switch
        {
            "manager" => StageRole.Manager,
            "dj" => StageRole.Dj,
            "staff" => StageRole.Staff,
            "guest" => StageRole.Guest,
            _ => StageRole.Unknown,
        };

    private static string RoleName(StageRole role)
        => role switch
        {
            StageRole.Manager => "a manager",
            StageRole.Dj => "a DJ",
            StageRole.Staff => "staff",
            StageRole.Guest => "a guest",
            _ => "someone unknown",
        };
}
