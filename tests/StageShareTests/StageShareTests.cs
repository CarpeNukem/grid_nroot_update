using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using GridNrootUpdate.Stage;
using Xunit;

namespace GridNrootUpdate.Tests;

public sealed class StageShareTests
{
    private const string Dj = "Neon Pulse@Raiden";
    private const string ShowByOther = """{"settings":{"hung":true,"program":"Circles","speed":1.5},"by":"Rhas J'ae@Raiden","at":1765390000000,"seq":4}""";

    private readonly FakeLink link = new();
    private readonly FakeStage stage = new();
    private readonly List<IReadOnlyList<string>> crews = [];
    private DateTime now = new(2026, 12, 10, 21, 0, 0, DateTimeKind.Utc);
    private bool atVenue = true;
    private string? character = Dj;
    private bool savedFollow = true;

    private StageShare NewShare(bool follow = true)
        => new(stage, link, () => atVenue, () => character, follow, value => savedFollow = value, crews.Add, _ => { }, () => now, new NoJitter());

    private void Pass(double seconds, StageShare share, double step = 0.1)
    {
        for (var passed = 0.0; passed < seconds - 1e-9; passed += step)
        {
            now += TimeSpan.FromSeconds(step);
            share.Tick();
        }
    }

    private static JsonElement Settings(string set)
    {
        using var message = JsonDocument.Parse(set);
        Assert.Equal("set", message.RootElement.GetProperty("t").GetString());
        return message.RootElement.GetProperty("settings").Clone();
    }

    // ------------------------------------------------------------------ linking

    [Fact]
    public void Links_at_the_venue_as_the_character_logged_in()
    {
        using var share = NewShare();
        share.Tick();

        var (path, query) = Assert.Single(link.Connects);
        Assert.Equal("/v1/stage", path);
        Assert.Equal(Dj, query["name"]);
        Assert.Equal("1", query["v"]);
    }

    [Fact]
    public void Stays_unlinked_away_from_the_venue_without_a_character_or_with_following_off()
    {
        atVenue = false;
        using (var away = NewShare())
            away.Tick();
        atVenue = true;
        character = null;
        using (var nobody = NewShare())
            nobody.Tick();
        character = Dj;
        using (var off = NewShare(follow: false))
            off.Tick();
        link.Enabled = false;
        using (var relayOff = NewShare())
        {
            relayOff.Tick();
            Assert.Contains("isn't using the venue relay", relayOff.Status);
        }

        Assert.Empty(link.Connects);
    }

    [Fact]
    public void Unlinks_on_leaving_the_venue()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest");
        share.Tick();
        Assert.True(share.Linked);

        atVenue = false;
        share.Tick();

        Assert.True(link.Last.Disposed);
        Assert.False(share.Linked);
        Assert.Equal(StageRole.Unknown, share.Role);
    }

    [Fact]
    public void Retries_after_1_5_3_5_8_12_and_16_seconds_then_rests_five_minutes()
    {
        using var share = NewShare();
        share.Tick();
        var gaps = new List<double>();
        var droppedAt = now;
        for (var attempt = 0; attempt < 7; attempt++)
        {
            link.Last!.Drop("Could not reach the relay.");
            share.Tick();
            droppedAt = now;
            var before = link.Connects.Count;
            while (link.Connects.Count == before)
            {
                now += TimeSpan.FromMilliseconds(100);
                share.Tick();
            }

            gaps.Add(Math.Round((now - droppedAt).TotalSeconds, 1));
        }

        Assert.Equal(new[] { 1.5, 3, 5, 8, 12, 16, 300 }, gaps);
        Assert.Equal(8, link.Connects.Count);
    }

    [Fact]
    public void Coming_back_to_the_venue_tries_again_at_once()
    {
        using var share = NewShare();
        share.Tick();
        for (var attempt = 0; attempt < 7; attempt++)
        {
            link.Last!.Drop("Could not reach the relay.");
            share.Tick();
            if (attempt < 6)
                Pass(20, share);
        }

        Assert.Contains("Trying again in 5 min", share.Status);
        var tries = link.Connects.Count;

        atVenue = false;
        share.Tick();
        atVenue = true;
        share.Tick();

        Assert.Equal(tries + 1, link.Connects.Count);
    }

    [Fact]
    public void A_link_that_held_a_minute_retries_quickly_when_it_drops()
    {
        using var share = NewShare();
        share.Tick();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            link.Last!.Drop("Could not reach the relay.");
            share.Tick();
            Pass(20, share);
        }

        link.Last!.Welcome("guest");
        Pass(61, share, step: 1);
        link.Last.Drop("The relay restarted. Connect again to carry on.");
        share.Tick();
        var droppedAt = now;
        var before = link.Connects.Count;
        while (link.Connects.Count == before)
        {
            now += TimeSpan.FromMilliseconds(100);
            share.Tick();
        }

        Assert.Equal(1.5, Math.Round((now - droppedAt).TotalSeconds, 1));
    }

    [Fact]
    public void Link_now_brings_a_waiting_try_forward()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Drop("Could not reach the relay.");
        share.Tick();
        Assert.True(share.Waiting);

        share.LinkNow();
        share.Tick();

        Assert.Equal(2, link.Connects.Count);
    }

    [Fact]
    public void Following_off_unlinks_and_is_saved_and_on_links_again()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest");
        share.Tick();

        share.Follow = false;
        share.Tick();
        Assert.False(savedFollow);
        Assert.True(link.Last.Disposed);
        Assert.Single(link.Connects);

        share.Follow = true;
        share.Tick();
        Assert.True(savedFollow);
        Assert.Equal(2, link.Connects.Count);
    }

    [Fact]
    public void A_relay_speaking_another_version_is_left_alone_for_five_minutes()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", version: 2);
        share.Tick();

        Assert.False(share.Linked);
        Assert.Contains("update the deck", share.Status);
        Pass(299, share, step: 1);
        Assert.Single(link.Connects);
    }

    // ---------------------------------------------------------------- the show

    [Fact]
    public void A_guest_takes_the_show_playing_and_hangs_the_rig_on_the_stage()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", ShowByOther);
        share.Tick();

        Assert.Equal(StageRole.Guest, share.Role);
        Assert.False(share.Drives);
        Assert.Equal("Circles", stage.Program);
        Assert.Equal(1.5, stage.Speed);
        Assert.Equal(1, stage.Hangs);
        Assert.Equal("Rhas J'ae@Raiden", share.ShowBy);
        Assert.Equal(4, share.ShowNumber);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1765390000000), share.ShowAt);
    }

    [Fact]
    public void Before_any_show_each_deck_keeps_its_own()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest");
        share.Tick();

        Assert.Equal(0, stage.Applied);
        Assert.Null(share.ShowBy);
        Assert.True(share.Linked);
    }

    [Fact]
    public void A_guest_never_sends()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", ShowByOther);
        share.Tick();

        stage.Program = "Down";
        Pass(5, share);

        Assert.Empty(link.Last.Sent);
        Assert.Equal("Down", stage.Program);
    }

    [Fact]
    public void Staff_never_send_either()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("staff", ShowByOther);
        share.Tick();

        stage.Program = "Down";
        Pass(5, share);

        Assert.Equal(StageRole.Staff, share.Role);
        Assert.Empty(link.Last.Sent);
    }

    [Fact]
    public void A_djs_change_goes_out_once_after_it_settles()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();
        Assert.True(share.Drives);

        // A slider dragged for a second: one change, its last value, when it stops.
        for (var step = 0; step <= 10; step++)
        {
            stage.Speed = 1 + step / 10.0;
            Pass(0.1, share);
        }

        Assert.Empty(link.Last.Sent);
        Pass(1, share);

        var settings = Settings(Assert.Single(link.Last.Sent));
        Assert.Equal(2.0, settings.GetProperty("speed").GetDouble(), 3);
        Assert.Equal("Circles", settings.GetProperty("program").GetString());
        Assert.True(settings.GetProperty("hung").GetBoolean());
        Assert.Equal(1, share.ChangesSent);

        // Nothing more while nothing changes.
        Pass(5, share);
        Assert.Single(link.Last.Sent);
    }

    [Fact]
    public void A_djs_one_off_goes_out_at_once()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();

        // A shot fired (the fake's program stands in for its count): out on the next look, without settling.
        stage.Program = "Down";
        stage.Urgent = true;
        Pass(0.3, share);

        var settings = Settings(Assert.Single(link.Last.Sent));
        Assert.Equal("Down", settings.GetProperty("program").GetString());

        // A slider after it settles as before.
        stage.Speed = 0.5;
        Pass(0.3, share);
        Assert.Single(link.Last.Sent);
        Pass(1.5, share);
        Assert.Equal(2, link.Last.Sent.Count);
    }

    [Fact]
    public void The_show_found_on_arriving_is_told_from_a_change()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", ShowByOther);
        share.Tick();
        Assert.True(stage.LastArriving);

        link.Last.Push("""{"t":"show","settings":{"hung":true,"program":"Fan","speed":0.5},"by":"Rhas J'ae@Raiden","at":1765390002000,"seq":5}""");
        share.Tick();
        Assert.False(stage.LastArriving);
    }

    [Fact]
    public void A_driver_sends_at_most_one_change_a_second()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("manager", ShowByOther);
        share.Tick();

        var programs = new[] { "Down", "Fan", "Circles", "Down", "Fan", "Circles", "Down", "Fan", "Circles", "Down" };
        foreach (var program in programs)
        {
            stage.Program = program;
            Pass(0.8, share);
        }

        Pass(3, share);
        var times = link.Last.Sent.Count;
        Assert.InRange(times, 2, 9);
        Assert.Equal("Down", Settings(link.Last.Sent[^1]).GetProperty("program").GetString());
    }

    [Fact]
    public void A_driver_arriving_with_no_show_playing_sends_nothing_until_they_change_something()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("manager");
        share.Tick();
        Pass(3, share);
        Assert.Empty(link.Last.Sent);

        // The first change takes every setting with it.
        stage.Speed = 0.5;
        Pass(1, share);
        var settings = Settings(Assert.Single(link.Last.Sent));
        Assert.Equal("Fan", settings.GetProperty("program").GetString());
        Assert.Equal(0.5, settings.GetProperty("speed").GetDouble());
        Assert.False(settings.GetProperty("hung").GetBoolean());
    }

    [Fact]
    public void The_drivers_own_show_coming_back_doesnt_undo_a_newer_change()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();

        stage.Program = "Down";
        Pass(1, share);
        Assert.Single(link.Last.Sent);

        // Changed again before the hall's answer to the first arrives.
        stage.Program = "Fan";
        link.Last.Push($$"""{"t":"show","settings":{"hung":true,"program":"Down","speed":1.5},"by":"{{Dj}}","at":1765390001000,"seq":5}""");
        share.Tick();

        Assert.Equal("Fan", stage.Program);
        Assert.Equal(5, share.ShowNumber);
        Assert.Equal(Dj, share.ShowBy);
        Pass(2, share);
        Assert.Equal("Fan", Settings(link.Last.Sent[^1]).GetProperty("program").GetString());
    }

    [Fact]
    public void Someone_elses_change_wins_over_a_drivers_own()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();

        stage.Program = "Down";
        Pass(0.2, share);
        link.Last.Push("""{"t":"show","settings":{"hung":true,"program":"Fan","speed":0.5},"by":"Rhas J'ae@Raiden","at":1765390002000,"seq":6}""");
        Pass(3, share);

        Assert.Equal("Fan", stage.Program);
        Assert.Equal(0.5, stage.Speed);
        Assert.Empty(link.Last.Sent);
    }

    [Fact]
    public void On_arrival_the_venues_show_wins_even_the_drivers_own_last_one()
    {
        stage.Program = "Down";
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", $$"""{"settings":{"hung":false,"program":"Circles","speed":1},"by":"{{Dj}}","at":1765380000000,"seq":3}""");
        share.Tick();
        Pass(2, share);

        Assert.Equal("Circles", stage.Program);
        Assert.Empty(link.Last.Sent);
    }

    [Fact]
    public void Hanging_the_rig_over_yourself_to_try_something_doesnt_take_everyones_down()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();
        Assert.True(stage.RigOnStage);

        // Hung over the DJ instead: up, but not on the stage.
        stage.RigOnStage = false;
        stage.Program = "Down";
        Pass(1.5, share);
        Assert.True(Settings(Assert.Single(link.Last.Sent)).GetProperty("hung").GetBoolean());

        stage.ChooseDown();
        Pass(1.5, share);
        Assert.False(Settings(link.Last.Sent[^1]).GetProperty("hung").GetBoolean());
    }

    [Fact]
    public void A_drivers_rig_coming_down_by_itself_stays_on_that_deck_and_is_hung_again()
    {
        // 2026-12-11: a DJ walked in from the yard; the loading screen took their deck's rig down, and their deck sent
        // that to every deck as the lights going down, mid-set.
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();
        Assert.True(stage.RigOnStage);

        stage.CanHang = false;
        stage.TakeDown();
        Pass(5, share);
        Assert.Empty(link.Last.Sent);
        Assert.False(stage.RigUp);

        // In: hung again, and still nothing sent.
        stage.CanHang = true;
        Pass(StageShare.RehangEvery.TotalSeconds + 0.5, share);
        Assert.True(stage.RigOnStage);
        Assert.Equal(2, stage.Hangs);
        Assert.Empty(link.Last.Sent);

        // A change of their own still goes out with the rig on the stage.
        stage.Program = "Down";
        Pass(1.5, share);
        var settings = Settings(Assert.Single(link.Last.Sent));
        Assert.True(settings.GetProperty("hung").GetBoolean());
        Assert.Equal("Down", settings.GetProperty("program").GetString());
    }

    [Fact]
    public void Every_light_and_screen_switched_off_fits_one_setting_the_relay_passes()
    {
        var all = string.Join(' ', Enumerable.Range(1, 8).Select(n => $"MH{n}").Concat(Enumerable.Range(1, 4).Select(n => $"LZ{n}"))
            .Concat(["screen_back", "screen_north", "screen_south"]).Order(StringComparer.Ordinal));
        var text = LightsOffText.Compact(all);

        Assert.True(text.Length <= StageShare.MostTextChars, text);
        Assert.Null(StageShare.Unfit($$"""{"lightsOff":"{{text}}"}"""));
        Assert.Equal(all, string.Join(' ', LightsOffText.Expand(text).Split(' ').Order(StringComparer.Ordinal)));
        Assert.Equal("MH1 LZ2 screen_north", LightsOffText.Expand(LightsOffText.Compact("MH1 LZ2 screen_north")));
        Assert.Equal(string.Empty, LightsOffText.Compact(string.Empty));
        Assert.Equal(string.Empty, LightsOffText.Expand(string.Empty));

        // An older deck's show, written out, is read as it is.
        Assert.Equal("LZ1 MH3 screen_north", LightsOffText.Expand("LZ1 MH3 screen_north"));
        Assert.Equal("MH1", LightsOffText.Expand("MH1"));
    }

    [Fact]
    public void A_show_the_relay_would_turn_down_isnt_sent_and_the_deck_says_why()
    {
        Assert.NotNull(StageShare.Unfit("""{"lightsOff":"LZ1 LZ2 MH1 MH2 MH3 screen_north screen_south"}"""));
        Assert.NotNull(StageShare.Unfit("""{"bad name":1}"""));
        Assert.Null(StageShare.Unfit("""{"program":"Fan","speed":1.5,"hung":true}"""));

        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();
        stage.Program = "a program name far longer than the relay passes";
        Pass(2, share);
        Assert.Empty(link.Last.Sent);
        Assert.Contains("program", share.Refusal);

        stage.Program = "Down";
        Pass(2, share);
        Assert.Equal("Down", Settings(Assert.Single(link.Last.Sent)).GetProperty("program").GetString());
    }

    [Fact]
    public void A_drivers_lights_down_goes_to_every_deck_and_stays_down()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();

        stage.ChooseDown();
        Pass(StageShare.RehangEvery.TotalSeconds * 3, share);
        Assert.False(Settings(Assert.Single(link.Last.Sent)).GetProperty("hung").GetBoolean());
        Assert.False(stage.RigUp);
        Assert.Equal(1, stage.Hangs);

        stage.ChooseStage();
        Pass(1.5, share);
        Assert.True(Settings(link.Last.Sent[^1]).GetProperty("hung").GetBoolean());
    }

    [Fact]
    public void A_guests_rig_coming_down_by_itself_is_hung_again_but_a_rig_that_keeps_failing_is_left()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", ShowByOther);
        share.Tick();

        for (var fall = 0; fall < StageShare.MostRehangs + 3; fall++)
        {
            stage.TakeDown();
            Pass(StageShare.RehangEvery.TotalSeconds + 0.5, share);
        }

        Assert.Equal(1 + StageShare.MostRehangs, stage.Hangs);
        Assert.False(stage.RigUp);
        Assert.Empty(link.Last.Sent);
    }

    [Fact]
    public void A_show_with_the_rig_down_takes_down_only_a_rig_on_the_stage()
    {
        using var share = NewShare();
        share.Tick();
        stage.RigUp = true;
        link.Last!.Welcome("guest", """{"settings":{"hung":false,"program":"Fan","speed":1},"by":"Rhas J'ae@Raiden","at":1765390000000,"seq":2}""");
        share.Tick();
        Assert.Equal(0, stage.TakeDowns);

        link.Last.Push("""{"t":"show","settings":{"hung":true,"program":"Fan","speed":1},"by":"Rhas J'ae@Raiden","at":1765390002000,"seq":5}""");
        share.Tick();
        Assert.Equal(1, stage.Hangs);

        link.Last.Push("""{"t":"show","settings":{"hung":false,"program":"Fan","speed":1},"by":"Rhas J'ae@Raiden","at":1765390003000,"seq":6}""");
        share.Tick();
        Assert.Equal(1, stage.TakeDowns);
    }

    [Fact]
    public void A_managers_deck_hears_the_crew_and_hears_it_again_when_admin_changes_it()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("manager", crew: """[{"name":"Bar Keep@Raiden","role":"staff"},{"name":"Neon Pulse@Raiden","role":"dj"}]""");
        share.Tick();
        Assert.Equal(new[] { "Bar Keep@Raiden", "Neon Pulse@Raiden" }, crews.Single());

        link.Last.Push("""{"t":"role","role":"manager","crew":[{"name":"Bar Keep@Raiden","role":"staff"}]}""");
        share.Tick();
        Assert.Equal(new[] { "Bar Keep@Raiden" }, crews[^1]);
    }

    [Fact]
    public void Nobody_elses_deck_is_given_the_crew()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj");
        share.Tick();

        Assert.Empty(crews);
    }

    [Fact]
    public void A_role_change_in_admin_lets_a_deck_drive_or_stops_it()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", ShowByOther);
        share.Tick();

        link.Last.Push("""{"t":"role","role":"dj"}""");
        share.Tick();
        stage.Program = "Down";
        Pass(1, share);
        Assert.Single(link.Last.Sent);

        link.Last.Push("""{"t":"role","role":"guest"}""");
        share.Tick();
        stage.Program = "Fan";
        Pass(2, share);
        Assert.Single(link.Last.Sent);
    }

    [Fact]
    public void A_refusal_is_shown_until_the_next_show()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("dj", ShowByOther);
        share.Tick();

        link.Last.Push("""{"t":"error","code":"not-allowed","message":"Only a DJ or a manager can set the show."}""");
        share.Tick();
        Assert.Equal("Only a DJ or a manager can set the show.", share.Refusal);

        link.Last.Push("""{"t":"show","settings":{"hung":true,"program":"Fan","speed":1},"by":"Rhas J'ae@Raiden","at":1765390004000,"seq":7}""");
        share.Tick();
        Assert.Null(share.Refusal);
    }

    [Fact]
    public void Something_unreadable_from_the_hall_is_ignored()
    {
        using var share = NewShare();
        share.Tick();
        link.Last!.Welcome("guest", ShowByOther);
        link.Last.Push("not json");
        link.Last.Push("""{"t":"show","settings":"nonsense","by":5,"seq":"x"}""");
        share.Tick();

        Assert.True(share.Linked);
        Assert.Equal("Circles", stage.Program);
        Assert.Equal("Rhas J'ae@Raiden", share.ShowBy);
        Assert.Equal(4, share.ShowNumber);
    }
}
