using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

// The arcade module implements the internal contract below and reuses the
// deck's theme, so it is let in as a friend rather than widening the
// plugin's public surface.
[assembly: InternalsVisibleTo("GridArcade")]

namespace GridNrootUpdate;

/// <summary>
/// The arcade games, as the deck sees them.
///
/// The games are a separate assembly, GridArcade.dll, built from a private
/// repository and shipped in the release package beside this plugin. This
/// repository holds only this contract and the loader, so it builds and runs
/// without the module: the arcade cabinets then simply have no zones.
/// </summary>
internal interface IGridArcade : IDisposable
{
    /// <summary>The name shown on a cabinet's marker, or null when that cabinet runs nothing.</summary>
    string? CabinetTitle(int cabinet);

    bool IsOpen { get; }

    void Open(int cabinet);

    void Close();

    /// <summary>Called every frame from the deck's own draw, for the arcade's windows.</summary>
    void Draw();
}

/// <summary>
/// The arcade's pool table, for a module that has one. Kept apart from
/// <see cref="IGridArcade"/> so a module without it still loads, and so the
/// deck can tell whether there is a table to open.
/// </summary>
internal interface IGridArcadePool
{
    /// <summary>Whether the pool table's window is open.</summary>
    bool PoolOpen { get; }

    /// <summary>Shows the pool table, at its menu: online play or practice. Closes any cabinet that is open.</summary>
    void OpenPool();

    /// <summary>Closes the pool table. A game in play is left, which hands it to the opponent.</summary>
    void ClosePool();
}

/// <summary>
/// What the pool table shows, for the venue's Billiard Tables in the world (see PoolTables), for a module that can
/// say. Apart from <see cref="IGridArcadePool"/> for the same reason the other contracts are apart: a module built
/// before it still loads, and its tables simply stand racked.
/// </summary>
internal interface IGridArcadePoolView
{
    /// <summary>The look the player picked with the pool table's CLOTH button: GRID, MIDNIGHT, CLUB or CYBERSPACE.</summary>
    string PoolCloth { get; }

    /// <summary>
    /// The game on the pool window's table this frame, played or watched. False, with <paramref name="table"/> left
    /// as it was, when the window shows no game: closed, at its menu or the hall, or waiting for an opponent.
    /// </summary>
    bool ReadLiveTable(ArcadePoolTable table);

    /// <summary>A table racked for eight-ball, the cue ball behind the head string: what a table with no game shows.</summary>
    void ReadRackedTable(ArcadePoolTable table);
}

/// <summary>
/// A pool table as the world draws it, filled in by the arcade module. In the table's own units: x along the bed
/// from the head rail, 0 to <see cref="Length"/>, and y across it, 0 to <see cref="Width"/>, from the long rail the
/// pool window shows at its top. A ball's turn takes it from its own frame (its markings) to the window's: x along,
/// y across, z down into the cloth.
/// </summary>
internal sealed class ArcadePoolTable
{
    public const int BallCount = 16;
    public const float Length = 2.54f, Width = 1.27f;

    /// <summary>Free pyramid's table: ivory numbered balls and a yellow one, smaller on the same cloth.</summary>
    public bool Pyramid;

    public float BallRadius;

    /// <summary>The balls by number, the cue ball (or pyramid's yellow) first.</summary>
    public readonly ArcadePoolBall[] Balls = new ArcadePoolBall[BallCount];

    /// <summary>Whether a cue is out, and where: a shot being lined up, or its stroke.</summary>
    public bool CueShown;

    public ArcadePoolCue Cue;
}

internal struct ArcadePoolBall
{
    /// <summary>On the cloth, or on its way into a pocket.</summary>
    public bool Shown;

    public float X, Y;

    /// <summary>How far into its pocket a falling ball has gone, 0 to 1; 0 on the cloth.</summary>
    public float Sink;

    public System.Numerics.Quaternion Turn;
}

internal struct ArcadePoolCue
{
    /// <summary>The centre of the ball it strikes.</summary>
    public float X, Y;

    /// <summary>The way the shot goes, in radians in the table's frame.</summary>
    public float Angle;

    /// <summary>From the struck ball's centre back to the cue's tip.</summary>
    public float Tip;

    /// <summary>The opponent's cue (magenta), or for a watcher the second seat's; the player's own, or the first seat's, is cyan.</summary>
    public bool Opponent;
}

/// <summary>
/// The arcade's card tables, for a module that has them: a card room where
/// the player picks a game, and each game's table, opened by its id
/// ("blackjack", "blackice"). At the venue every Everkeep Dining Table on the
/// top floor opens the card room. Apart from the other contracts for the same reasons as
/// <see cref="IGridArcadePool"/>. The relay's card hall deals at every table;
/// the module only shows it and sends what the player chose.
/// </summary>
internal interface IGridArcadeCards
{
    /// <summary>The card games this module has, by id.</summary>
    IReadOnlyList<string> CardGames { get; }

    /// <summary>Whether the card room, where a game is picked, is open.</summary>
    bool CardRoomOpen { get; }

    /// <summary>Shows the card room, to pick a game. Closes any cabinet or table that is open.</summary>
    void OpenCardRoom();

    /// <summary>The game whose table is open, or null when none is.</summary>
    string? OpenCardGame { get; }

    /// <summary>Shows a game's table, at its menu. Closes any cabinet or other table that is open. An id the module does not have opens nothing.</summary>
    void OpenCardTable(string game);

    /// <summary>Closes the card room and any card table, which gives up the player's seat there.</summary>
    void CloseCardTable();
}

/// <summary>
/// The deck's WebSocket to The Grid's relay, for the arcade's games that are
/// played between decks.
///
/// The deck owns the network here as it does for the boards: the module asks
/// for a socket to one of the relay's routes, and the deck decides where that
/// is. It only ever connects to the venue relay, or to a loopback relay while
/// developing, whatever path the module names.
/// </summary>
internal interface IArcadeLink
{
    /// <summary>Whether the deck talks to the relay at all. When false, <see cref="Connect"/> returns a socket that is already closed.</summary>
    bool Enabled { get; }

    /// <summary>
    /// Opens a socket to a relay route such as "/v1/pool", with the query
    /// given. Returns at once; the socket connects in the background and its
    /// <see cref="IArcadeSocket.State"/> says when it is open.
    /// </summary>
    IArcadeSocket Connect(string path, IReadOnlyDictionary<string, string> query);
}

internal enum ArcadeSocketState
{
    Connecting,
    Open,
    Closed,
}

/// <summary>
/// One WebSocket to the relay, read and written from the draw thread without
/// ever blocking it. Text messages only.
/// </summary>
internal interface IArcadeSocket : IDisposable
{
    ArcadeSocketState State { get; }

    /// <summary>Why the socket closed, as a sentence for the player. Null while it is open, or when the module closed it.</summary>
    string? Error { get; }

    /// <summary>Queues a message to send. False when the socket is not open, in which case nothing is sent.</summary>
    bool Send(string text);

    /// <summary>Takes the next message received, oldest first, if one is waiting.</summary>
    bool TryReceive(out string text);

    /// <summary>Closes the socket. Messages already queued may not be sent.</summary>
    void Close();
}

/// <summary>A drink on the venue's menu, as the arcade sees it.</summary>
/// <param name="Price">The price as the menu prints it, such as "10 000".</param>
/// <param name="Ingredients">The menu's ingredient line, comma separated, exactly as guests read it.</param>
internal sealed record ArcadeDrink(string Name, string Price, string Ingredients);

/// <summary>A line on one of The Grid's shared high-score boards: the name signed at a cabinet, and the score.</summary>
internal readonly record struct ArcadeBoardLine(string Initials, int Score);

/// <summary>A score the module wants on a shared board.</summary>
/// <param name="Id">The module's own id for this score, 32 hex characters, so the relay recognises one sent twice.</param>
/// <param name="Board">The board it belongs on: the game's id.</param>
internal sealed record ArcadeSubmission(string Id, string Board, string Initials, int Score);

/// <summary>
/// The Grid's shared high-score boards, as the arcade module sees them.
///
/// The deck owns the network, so the module asks here rather than calling the
/// relay itself. Two rules keep this cheap for the relay, and the module is
/// expected to keep to them: the boards arrive with the catalogue the deck
/// already fetches, so reading one never causes a request; and a score is
/// submitted only when it would make its board, several at once if several
/// are waiting.
/// </summary>
internal interface IArcadeScoreboard
{
    /// <summary>Whether this deck shares scores at all. When false, nothing is shown from the relay and nothing may be submitted.</summary>
    bool Enabled { get; }

    /// <summary>How many scores a board keeps. A score makes a board that holds fewer, or whose last line it beats.</summary>
    int Depth { get; }

    /// <summary>The most scores one <see cref="Submit"/> may carry.</summary>
    int MaxBatch { get; }

    /// <summary>
    /// A board, best first, as the deck last received it. Empty when nobody is
    /// on it yet; null when the deck has no boards at all, because sharing is
    /// off or the relay has never been reached, in which case the module shows
    /// its own table and submits nothing.
    /// </summary>
    IReadOnlyList<ArcadeBoardLine>? Board(string board);

    /// <summary>Tells the deck someone sat down at a cabinet, so it can bring the boards up to date if its copy is old. Returns at once.</summary>
    void CabinetOpened();

    /// <summary>
    /// Sends scores to the relay in one request. Returns at once.
    /// <paramref name="answered"/> is called later, off the draw thread: true
    /// when the relay took a decision on them, placed or not, and they must
    /// not be sent again; false when it could not be reached and they should
    /// be offered again another time.
    /// </summary>
    void Submit(IReadOnlyList<ArcadeSubmission> scores, Action<bool> answered);
}

/// <summary>
/// The character the player is logged in as, which is who they are at the
/// tables played between decks: the name the game shows over their head, and
/// their home world, so two characters of the same name on different worlds
/// are two players.
/// </summary>
internal sealed record ArcadeCharacter(string Name, string World);

/// <summary>What the deck hands the arcade module when it loads it.</summary>
/// <param name="DataDirectory">The deck's own config folder, for anything the module keeps between sessions, such as high scores.</param>
/// <param name="Menu">
/// The drinks card the deck is showing right now: the relay's when it has
/// loaded, the bundled one otherwise. A function rather than a list, so a game
/// asks when it starts and gets tonight's menu.
/// </param>
/// <param name="Scoreboard">The Grid's shared high-score boards. Null on a deck that has none, where scores stay on this machine.</param>
/// <param name="Link">WebSockets to the relay, for games played between decks. Null on a deck that has none, where those games are offline only.</param>
/// <param name="Character">
/// The character logged in right now, or null at the title screen or between
/// characters. The tables played between decks seat players as their
/// character rather than by a name typed in; the cabinets' high scores still
/// take initials.
/// </param>
internal sealed record ArcadeHost(
    PluginConfig Config,
    string DataDirectory,
    Func<IReadOnlyList<ArcadeDrink>>? Menu = null,
    IArcadeScoreboard? Scoreboard = null,
    IArcadeLink? Link = null,
    Func<ArcadeCharacter?>? Character = null);

internal static class ArcadeModule
{
    internal const string FileName = "GridArcade.dll";

    /// <summary>
    /// Loads the module from beside the plugin, if it is there.
    ///
    /// The file is read into memory and loaded into the plugin's own load
    /// context. That context is where the module finds this assembly, so the
    /// contract it implements is the same type the deck asks for; and loading
    /// from bytes leaves the file unlocked, so it can be rebuilt while the
    /// game runs, the same way Dalamud loads dev plugins.
    /// </summary>
    public static IGridArcade? TryLoad(string? directory, ArcadeHost host, out string status)
    {
        if (string.IsNullOrEmpty(directory))
        {
            status = "not installed (plugin folder unknown)";
            return null;
        }

        var path = Path.Combine(directory, FileName);
        if (!File.Exists(path))
        {
            status = "not installed";
            return null;
        }

        try
        {
            var context = AssemblyLoadContext.GetLoadContext(typeof(ArcadeModule).Assembly) ?? AssemblyLoadContext.Default;
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            var assembly = context.LoadFromStream(stream);
            var type = assembly.GetTypes().FirstOrDefault(candidate =>
                typeof(IGridArcade).IsAssignableFrom(candidate) && candidate is { IsAbstract: false, IsInterface: false });
            if (type is null)
            {
                status = $"{FileName} has no arcade in it";
                return null;
            }

            var arcade = (IGridArcade)Activator.CreateInstance(
                type,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                binder: null,
                args: [host],
                culture: null)!;
            status = $"loaded {assembly.GetName().Version}";
            return arcade;
        }
        catch (Exception exception)
        {
            // A module built against an older deck can fail here. The deck
            // carries on without the arcade rather than failing to load.
            PluginService.Log.Warning(exception, "Could not load the arcade module from {Path}.", path);
            status = $"failed to load: {exception.GetBaseException().Message}";
            return null;
        }
    }
}
