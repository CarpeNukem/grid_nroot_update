using System;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Interface;
using Dalamud.Interface.ImGuiNotification;

namespace GridNrootUpdate;

/// <summary>
/// Tells the player when a new version is out (the owner, 2026-12-12: "I want mod to notify when new version is out"): of
/// the deck, which nothing announced, and of the venue mod while they play. The venue mod was looked at only on logging in
/// and on arriving at the venue, so a release made in between went unseen.
///
/// It looks a little after logging in and every half hour after, and says each version once until the deck is loaded
/// again: a line in chat and one of Dalamud's notifications. A newer deck also stays on the deck's home screen until it is
/// updated. Nothing is installed from here.
/// </summary>
internal sealed class NewVersions : IDisposable
{
    private static readonly TimeSpan FirstLook = TimeSpan.FromSeconds(45), LookEvery = TimeSpan.FromMinutes(30);
    private const string DeckName = "The Grid Cyberdeck";

    private readonly GitHubReleaseClient github;
    private readonly Func<(ModMapping Mapping, bool Busy)> pack;
    private readonly Func<bool> installsByItself;
    private readonly Action<ReleaseAssetInfo> packFound;
    private readonly CancellationTokenSource stop = new();
    private readonly object saying = new();
    private string? saidDeck, saidPack;
    private volatile string? newerDeck;

    /// <param name="pack">The venue mod the deck manages, and whether it is being checked or installed now.</param>
    /// <param name="installsByItself">Whether the deck installs the venue mod's updates by itself.</param>
    /// <param name="packFound">A newer venue mod is out: the home screen's button offers it.</param>
    public NewVersions(GitHubReleaseClient github, Func<(ModMapping Mapping, bool Busy)> pack, Func<bool> installsByItself, Action<ReleaseAssetInfo> packFound)
    {
        this.github = github;
        this.pack = pack;
        this.installsByItself = installsByItself;
        this.packFound = packFound;
        _ = Task.Run(() => Watch(stop.Token));
    }

    /// <summary>The deck's own version, as it is written everywhere: 2.1.0.</summary>
    public static string DeckVersion { get; } = typeof(NewVersions).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>A newer deck than this one that is out, for the home screen; null while there is none.</summary>
    public string? NewerDeck => newerDeck;

    /// <summary>The venue mod's update check said this version itself: not said again.</summary>
    public void PackAnnounced(string version)
    {
        lock (saying)
            saidPack = version;
    }

    /// <summary>Dalamud's plugin installer, at the deck.</summary>
    public static void OpenInstaller()
        => PluginService.PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, DeckName);

    /// <summary>The notice as a player gets it, for the published deck whatever this one is (/grid debug new-version).</summary>
    public async Task TryOut()
    {
        try
        {
            SayDeck(await github.GetLatestDeckVersionAsync(stop.Token).ConfigureAwait(false));
        }
        catch (Exception exception)
        {
            PluginService.Log.Warning(exception, "Could not read the published deck version.");
        }
    }

    private async Task Watch(CancellationToken token)
    {
        try
        {
            while (true)
            {
                await Task.Delay(FirstLook, token).ConfigureAwait(false);
                while (await PluginService.Framework.RunOnFrameworkThread(() => PluginService.ClientState.IsLoggedIn).ConfigureAwait(false))
                {
                    await LookForDeck(token).ConfigureAwait(false);
                    await LookForPack(token).ConfigureAwait(false);
                    await Task.Delay(LookEvery, token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            PluginService.Log.Warning(exception, "The watch for new versions stopped.");
        }
    }

    private async Task LookForDeck(CancellationToken token)
    {
        try
        {
            var latest = await github.GetLatestDeckVersionAsync(token).ConfigureAwait(false);
            if (!IsNewer(latest, DeckVersion))
            {
                newerDeck = null;
                return;
            }
            // The owner's own copy is built, not updated: installing the release over it would switch it off.
            if (PluginService.PluginInterface.IsDev)
            {
                PluginService.Log.Information("Cyberdeck v{Latest} is out; this is a development copy (v{Own}), so nothing is said.", latest, DeckVersion);
                return;
            }
            newerDeck = latest;
            lock (saying)
            {
                if (saidDeck == latest)
                    return;
                saidDeck = latest;
            }
            SayDeck(latest);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            PluginService.Log.Debug(exception, "Could not look for a newer deck; trying again later.");
        }
    }

    private async Task LookForPack(CancellationToken token)
    {
        try
        {
            // Not installed by the deck yet: the check on logging in offers that already.
            var (mapping, busy) = pack();
            if (busy || string.IsNullOrWhiteSpace(mapping.LastAppliedVersion))
                return;
            var latest = await github.GetLatestReleaseAssetInfoAsync(mapping, token).ConfigureAwait(false);
            (mapping, busy) = pack();
            if (busy || !IsNewer(latest.Version, mapping.LastAppliedVersion))
                return;
            packFound(latest);
            lock (saying)
            {
                if (saidPack == latest.Version)
                    return;
                saidPack = latest.Version;
            }
            Say(
                $"The Grid mod v{latest.Version} is out",
                installsByItself()
                    ? "It installs by itself when you next come to the venue, or press Update on the deck's home screen."
                    : "Press Update on the deck's home screen to install it.",
                null);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            PluginService.Log.Debug(exception, "Could not look for a newer venue mod; trying again later.");
        }
    }

    private static void SayDeck(string version)
        => Say(
            $"{DeckName} v{version} is out",
            $"You have v{DeckVersion}. Update it in Dalamud's plugin installer (/xlplugins).",
            OpenInstaller);

    private static void Say(string title, string what, Action? onClick)
        => PluginService.Framework.RunOnFrameworkThread(() =>
        {
            PluginService.Chat.Print($"{title}. {what}", "TheGrid");
            var notice = PluginService.Notifications.AddNotification(new Notification
            {
                Title = title,
                Content = onClick is null ? what : $"{what} Click here to open it.",
                Type = NotificationType.Info,
                InitialDuration = TimeSpan.FromSeconds(20),
                Minimized = false,
            });
            if (onClick is null)
                return;
            notice.Click += _ =>
            {
                onClick();
                notice.DismissNow();
            };
        });

    private static bool IsNewer(string latest, string own)
        => ModVersion.TryParse(latest, out var theirs) && ModVersion.TryParse(own, out var ours) && theirs.CompareTo(ours) > 0;

    public void Dispose()
        => stop.Cancel();
}
