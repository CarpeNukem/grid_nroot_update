using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using GridNrootUpdate.Stage;
using Xunit;
using Xunit.Abstractions;

namespace GridNrootUpdate.Tests;

/// <summary>
/// Decks against a real stage hall on this machine (backend: npm run dev), through the deck's own relay socket. Run
/// only when STAGE_RELAY_URL names it, such as http://127.0.0.1:8787; otherwise each says so and passes. With
/// STAGE_RELAY_DJ naming a character on the local crew list as a DJ, that DJ drives too.
/// </summary>
public sealed class LiveRelayTests(ITestOutputHelper output)
{
    private const string Manager = "Carpe Nukem@Raiden";
    private const string Guest = "Just Visiting@Raiden";

    private static readonly string? Relay = Environment.GetEnvironmentVariable("STAGE_RELAY_URL");
    private static readonly string? Dj = Environment.GetEnvironmentVariable("STAGE_RELAY_DJ");

    [Fact]
    public void Live_the_drivers_changes_reach_every_deck_and_a_guests_go_nowhere()
    {
        if (string.IsNullOrWhiteSpace(Relay))
        {
            output.WriteLine("Not run: set STAGE_RELAY_URL to a relay on this machine.");
            return;
        }

        using var relay = new ArcadeRelayLink(() => Relay!, () => true);
        var managerStage = new FakeStage();
        var guestStage = new FakeStage();
        var djStage = new FakeStage();
        string[] crew = [];
        using var manager = Deck(relay, managerStage, Manager, heard => crew = [.. heard]);
        using var guest = Deck(relay, guestStage, Guest);
        using var dj = Dj is null ? null : Deck(relay, djStage, Dj);
        var decks = new[] { manager, guest, dj }.OfType<StageShare>().ToArray();

        Until("every deck linked", () => decks.All(deck => deck.Linked), decks);
        Assert.Equal(StageRole.Manager, manager.Role);
        Assert.Equal(StageRole.Guest, guest.Role);
        output.WriteLine($"Linked. Show {manager.ShowNumber} by {manager.ShowBy ?? "nobody yet"}; the manager heard a crew of {crew.Length}.");

        // The manager changes the program: every deck takes it.
        var next = managerStage.Program == "Circles" ? "Down" : "Circles";
        managerStage.Program = next;
        managerStage.Speed = 1.25;
        Until($"the guest playing {next}", () => guestStage.Program == next && guestStage.Speed == 1.25, decks);
        Assert.Equal(Manager, guest.ShowBy);
        output.WriteLine($"The manager's {next} reached the guest as show {guest.ShowNumber}.");

        // A guest's own change stays on their screen.
        guestStage.Program = "Fan";
        Run(TimeSpan.FromSeconds(2), decks);
        Assert.Equal(next, managerStage.Program);
        Assert.Equal(0, guest.ChangesSent);

        if (dj is null)
        {
            output.WriteLine("No STAGE_RELAY_DJ: the crew DJ was not tried.");
            return;
        }

        Assert.Equal(StageRole.Dj, dj.Role);
        Assert.Contains(Dj, crew);
        var djNext = djStage.Program == "Down" ? "Fan" : "Down";
        djStage.Program = djNext;
        Until($"the manager and guest playing the DJ's {djNext}", () => managerStage.Program == djNext && guestStage.Program == djNext, decks);
        Assert.Equal(Dj, manager.ShowBy);
        output.WriteLine($"The DJ's {djNext} reached the manager and the guest as show {manager.ShowNumber}.");
    }

    private static StageShare Deck(ArcadeRelayLink relay, FakeStage stage, string name, Action<string[]>? crewHeard = null)
        => new(stage, relay, () => true, () => name, true, _ => { }, heard => crewHeard?.Invoke([.. heard]), _ => { });

    private static void Until(string what, Func<bool> done, StageShare[] decks)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(15))
                throw new TimeoutException($"Waited 15 s for {what}. {string.Join(" | ", decks.Select(deck => deck.Status))}");
            Run(TimeSpan.FromMilliseconds(20), decks);
        }
    }

    private static void Run(TimeSpan time, StageShare[] decks)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            foreach (var deck in decks)
                deck.Tick();
            Thread.Sleep(10);
        }
        while (clock.Elapsed < time);
    }
}
