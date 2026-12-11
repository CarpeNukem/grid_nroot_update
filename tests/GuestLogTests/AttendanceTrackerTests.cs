using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace GridNrootUpdate.Tests;

public class AttendanceTrackerTests
{
    private const string Guest = "Aria Vale@Shiva";
    private const string Other = "Bram Holt@Odin";
    private const string Manager = "Rhas J'ae@Raiden";
    private const string Staff = "Damona Dawnfeather@Raiden";

    [Fact]
    public void OutOfSightTwoMinutesIsOneVisit()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(2).Arrive(Guest).Watch(10);

        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(VisitState.Open, visit.State);
        Assert.Equal(venue.Now.ToUnixTimeMilliseconds(), visit.LeftAtUnixMs);
    }

    [Fact]
    public void BackAtExactlyThreeMinutesIsStillOneVisit()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(3).Arrive(Guest).Watch(1);

        Assert.Single(venue.VisitsOf(Guest));
    }

    [Theory]
    [InlineData(5)]
    [InlineData(14.9)]
    public void BackWithinFifteenMinutesIsOneVisitWithTheTimeAwayInIt(double minutes)
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(minutes);
        Assert.Equal(0, venue.Tracker.GuestsNow);
        Assert.Equal(1, venue.Tracker.GuestsSteppedOut);
        Assert.Equal(VisitState.SteppedOut, venue.VisitsOf(Guest)[0].State);
        Assert.Empty(venue.Stats.Live(venue.Tracker));

        venue.Arrive(Guest).Watch(10);
        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(VisitState.Open, visit.State);
        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.Equal(0, venue.Tracker.GuestsSteppedOut);
        Assert.Equal(20 + minutes, TimeSpan.FromMilliseconds(visit.DurationMs).TotalMinutes, 1);
    }

    [Fact]
    public void OutOfSightSixteenMinutesIsTwoVisits()
    {
        var venue = new Venue().Arrive(Guest).Watch(10);
        var lastSeen = venue.Now;
        venue.Leave(Guest).Watch(16).Arrive(Guest).Watch(10);

        var visits = venue.VisitsOf(Guest);
        Assert.Equal(2, visits.Count);
        // It ends when they were last seen, not when the time ran out.
        Assert.Equal(lastSeen.ToUnixTimeMilliseconds(), visits[0].LeftAtUnixMs);
        Assert.Equal(VisitState.Closed, visits[0].State);
        Assert.Equal(VisitState.Open, visits[1].State);
    }

    [Fact]
    public void SteppedOutAndGoneIsOverByItself()
    {
        var venue = new Venue().Arrive(Guest).Watch(10);
        var lastSeen = venue.Now.ToUnixTimeMilliseconds();
        venue.Leave(Guest).Watch(15.1);

        Assert.Equal(0, venue.Tracker.GuestsSteppedOut);
        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(VisitState.Closed, visit.State);
        Assert.Equal(lastSeen, visit.LeftAtUnixMs);
        Assert.Equal(0u, visit.Area);
    }

    [Fact]
    public void SteppingOutLowersTheCountAsLeavingDoes()
    {
        // Ten minutes here, three still counted, twelve not, ten back.
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(15 - 0.1).Arrive(Guest).Watch(10);

        var night = venue.Log.Nights[0];
        Assert.Equal(23 / 34.9, night.AverageGuests, 2);
        Assert.Equal(1, night.PeakGuests);
        Assert.Equal(1, venue.Stats.Windows(night, 48).Sum(window => window.Arrivals));
    }

    [Fact]
    public void ManyTurnsRoundTheYardAreOneVisit()
    {
        var venue = new Venue().Arrive(Guest).Watch(10);
        for (var turn = 0; turn < 5; turn++)
            venue.Put(Venue.Yard, Guest).Watch(10).Put(Venue.House, Guest).Watch(5);

        Assert.Equal(85, TimeSpan.FromMilliseconds(Assert.Single(venue.VisitsOf(Guest)).DurationMs).TotalMinutes, 1);
    }

    [Fact]
    public void FoundInTheYardAfterSteppingOutIsTheSameVisitThere()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Put(Venue.Yard, Guest).Watch(8).Go(Venue.Yard).Watch(2);

        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.Equal(Venue.Yard, Assert.Single(venue.VisitsOf(Guest)).Area);
    }

    [Fact]
    public void TheFifteenMinutesRunWhileTheManagerIsInTheYard()
    {
        // Stepped out, then an hour nobody watched the house: too long for one stay.
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(5).Go(Venue.Yard).Watch(60).Arrive(Guest).Go(Venue.House).Watch(5);

        Assert.Equal(2, venue.VisitsOf(Guest).Count);
    }

    [Theory]
    [InlineData(5, 1)]
    [InlineData(20, 2)]
    public void TheFifteenMinutesRunThroughARelog(double minutes, int visits)
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(5).Relog(minutes).Arrive(Guest).Watch(5);

        Assert.Equal(visits, venue.VisitsOf(Guest).Count);
        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.Single(venue.Log.Nights);
    }

    [Fact]
    public void SteppedOutWhenTheNightEndsLeftWhenLastSeen()
    {
        var venue = new Venue().Arrive(Guest).Watch(10);
        var lastSeen = venue.Now.ToUnixTimeMilliseconds();
        venue.Leave(Guest).Watch(5).Away(31);

        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(VisitState.Closed, visit.State);
        Assert.Equal(lastSeen, visit.LeftAtUnixMs);
        Assert.Equal(0, venue.Tracker.GuestsSteppedOut);
    }

    [Fact]
    public void StaffStepOutWithoutBeingCountedAsGuests()
    {
        var venue = new Venue().Arrive(Staff, Guest).Watch(10).Leave(Staff).Watch(10);

        Assert.Equal(0, venue.Tracker.GuestsSteppedOut);
        Assert.Single(venue.Tracker.SteppedOutVisits);

        venue.Arrive(Staff).Watch(1);
        Assert.Single(venue.VisitsOf(Staff));
        Assert.Equal(1, venue.Tracker.StaffNow);
    }

    [Fact]
    public void ForgottenWhileSteppedOutStaysForgotten()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(5);
        Assert.True(venue.Tracker.Forget(Guest));
        venue.Arrive(Guest).Watch(5);

        Assert.Equal(0, venue.Tracker.GuestsSteppedOut);
        Assert.Empty(venue.VisitsOf(Guest));
    }

    [Fact]
    public void ClearedWhileSteppedOutComesBackAsSomeoneNew()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(5);
        venue.Tracker.Clear();
        Assert.Equal(0, venue.Tracker.GuestsSteppedOut);

        venue.Arrive(Guest).Watch(5);
        Assert.Equal(TimeSpan.FromSeconds((5 * 60) - 1), TimeSpan.FromMilliseconds(Assert.Single(venue.Log.Visits).DurationMs));
    }

    [Fact]
    public void StillCountedWhileOutOfSightUnderThreeMinutes()
    {
        var venue = new Venue().Arrive(Guest).Watch(5).Leave(Guest).Watch(2);
        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.Equal(TimeSpan.FromMinutes(2), venue.Tracker.OutOfSightFor(Guest));

        venue.Watch(1.1);
        Assert.Equal(0, venue.Tracker.GuestsNow);
    }

    [Fact]
    public void ManagerAwayTenMinutesWhileGuestStaysIsOneVisit()
    {
        var venue = new Venue().Arrive(Guest).Watch(10);
        var arrived = venue.VisitsOf(Guest)[0].ArrivedAtUnixMs;
        venue.Away(10);

        Assert.Equal(VisitState.Interrupted, venue.VisitsOf(Guest)[0].State);
        Assert.Equal(0, venue.Tracker.GuestsNow);

        venue.Watch(10);
        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(arrived, visit.ArrivedAtUnixMs);
        Assert.Equal(TimeSpan.FromSeconds((30 * 60) - 1), TimeSpan.FromMilliseconds(visit.DurationMs));
    }

    [Fact]
    public void GuestGoneWhenManagerReturnsLeftWhenLastSeen()
    {
        var venue = new Venue().Arrive(Guest).Watch(10);
        var lastSeen = venue.Now.ToUnixTimeMilliseconds();
        venue.Away(10).Leave(Guest).Watch(6);

        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(VisitState.Closed, visit.State);
        Assert.Equal(lastSeen, visit.LeftAtUnixMs);

        // Back after that: a visit of their own.
        venue.Arrive(Guest).Watch(1);
        Assert.Equal(2, venue.VisitsOf(Guest).Count);
    }

    [Theory]
    [InlineData(5, 4, 1)]
    [InlineData(5, 11, 2)]
    [InlineData(20, 2, 1)]
    [InlineData(20, 4, 2)]
    public void OutWhenTheManagerReturnsHasThreeMinutesOrFifteenSinceLastSeen(double away, double unseen, int visits)
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Away(away).Leave(Guest).Watch(unseen).Arrive(Guest).Watch(1);

        Assert.Equal(visits, venue.VisitsOf(Guest).Count);
    }

    [Fact]
    public void GuestWhoComesIntoSightAfterTheManagerReturnsIsMerged()
    {
        // The manager lands in the yard; the guest is inside.
        var venue = new Venue().Arrive(Guest).Watch(10).Away(10).Leave(Guest).Watch(2).Arrive(Guest).Watch(5);

        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void ManagerInTheYardLeavesTheGuestsInsideHere()
    {
        var venue = new Venue().Arrive(Guest, Other).Watch(10).Go(Venue.Yard).Loading(0.2).Watch(15);

        Assert.Equal(2, venue.Tracker.GuestsNow);
        Assert.Equal(2, venue.Tracker.UnwatchedGuests);
        Assert.True(venue.Tracker.IsUnwatched(Guest));
        Assert.Equal(TimeSpan.Zero, venue.Tracker.OutOfSightFor(Guest));
        Assert.Equal(25, venue.Stats.Live(venue.Tracker)[0].Here.TotalMinutes, 0);
        Assert.Equal(2.0, venue.Log.Nights[0].AverageGuests, 2);

        venue.Go(Venue.House).Loading(0.2).Watch(10);
        Assert.Equal(0, venue.Tracker.UnwatchedGuests);
        Assert.Single(venue.VisitsOf(Guest));
        Assert.Single(venue.VisitsOf(Other));
    }

    [Fact]
    public void GuestWhoLeftWhileTheManagerWasInTheYardLeftWhenLastSeen()
    {
        var venue = new Venue().Arrive(Guest, Other).Watch(10);
        var lastSeen = venue.Now.ToUnixTimeMilliseconds();
        venue.Go(Venue.Yard).Watch(10).Leave(Guest).Go(Venue.House).Watch(2.5);
        Assert.Equal(2, venue.Tracker.GuestsNow);

        venue.Watch(1);
        Assert.Equal(1, venue.Tracker.GuestsNow);
        venue.Watch(2);
        var visit = Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(VisitState.Closed, visit.State);
        Assert.Equal(lastSeen, visit.LeftAtUnixMs);
        Assert.Equal(0u, visit.Area);
    }

    [Fact]
    public void GuestFollowedIntoTheYardIsThereNow()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Go(Venue.Yard).Put(Venue.Yard, Guest).Watch(5).Go(Venue.House).Watch(10);

        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.True(venue.Tracker.IsUnwatched(Guest));
        Assert.Equal(Venue.Yard, Assert.Single(venue.VisitsOf(Guest)).Area);

        // Back in the yard and nobody there: the three minutes run now.
        venue.Leave(Guest).Go(Venue.Yard).Watch(4);
        Assert.Equal(0, venue.Tracker.GuestsNow);
    }

    [Fact]
    public void AnEveningInTheYardStopsCountingTheHouseButDoesNotSplitVisits()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Go(Venue.Yard).Watch(29);
        Assert.Equal(1, venue.Tracker.GuestsNow);

        venue.Watch(2);
        Assert.Equal(0, venue.Tracker.GuestsNow);
        Assert.Equal(VisitState.Interrupted, venue.VisitsOf(Guest)[0].State);

        venue.Watch(60).Go(Venue.House).Watch(5);
        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void RelogIntoTheYardWaitsToLookInside()
    {
        var venue = new Venue().Arrive(Guest).Watch(30).Relog(5).Go(Venue.Yard).Watch(10);
        Assert.Equal(VisitState.Interrupted, venue.VisitsOf(Guest)[0].State);

        venue.Go(Venue.House).Watch(5);
        Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(1, venue.Tracker.GuestsNow);
    }

    [Fact]
    public void WalkingBackInLeavesThemAMomentToAppear()
    {
        // Nearly three minutes out of sight, then a turn round the yard.
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(2.9).Go(Venue.Yard).Watch(5).Go(Venue.House).Watch(0.4).Arrive(Guest).Watch(5);

        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void PacingInAndOutDoesNotKeepSomeoneForever()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest);
        for (var turn = 0; turn < 10; turn++)
            venue.Go(Venue.Yard).Watch(1).Go(Venue.House).Watch(1);

        Assert.Equal(0, venue.Tracker.GuestsNow);
    }

    [Fact]
    public void LoadingDoesNotCloseVisitsNorCountAsOutOfSight()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Watch(2.5).Loading(1.5);

        Assert.True(venue.Tracker.IsPresent);
        Assert.Equal(1, venue.Tracker.GuestsNow);

        venue.Arrive(Guest).Watch(1);
        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void UnknownForTwoMinutesIsLeaving()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Loading(2.1);

        Assert.False(venue.Tracker.IsPresent);
        Assert.Equal(VisitState.Interrupted, venue.VisitsOf(Guest)[0].State);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    [InlineData(29)]
    public void RelogWithinThirtyMinutesKeepsTheNightAndTheVisit(double minutes)
    {
        var venue = new Venue().Arrive(Guest, Other).Watch(30).Relog(minutes).Watch(30);

        Assert.Single(venue.Log.Nights);
        Assert.Single(venue.VisitsOf(Guest));
        Assert.Equal(2, venue.Stats.Summarize(venue.Log.Nights[0]).Unique);
    }

    [Fact]
    public void RelogAfterFortyFiveMinutesIsANewNight()
    {
        var venue = new Venue().Arrive(Guest).Watch(30);
        var lastSample = venue.Now.ToUnixTimeMilliseconds();
        venue.Relog(45).Watch(30);

        Assert.Equal(2, venue.Log.Nights.Count);
        Assert.Equal(lastSample, venue.Log.Nights[0].EndedAtUnixMs);
        Assert.True(venue.Log.Nights[1].IsOpen);
        var visits = venue.VisitsOf(Guest);
        Assert.Equal(2, visits.Count);
        Assert.Equal(lastSample, visits[0].LeftAtUnixMs);
        Assert.Equal(VisitState.Closed, visits[0].State);
        Assert.Equal(venue.Log.Nights[1].Id, visits[1].NightId);
    }

    [Fact]
    public void CrashLeavesTheNightToBeCarriedOn()
    {
        var venue = new Venue().Arrive(Guest).Watch(30).Crash(5).Watch(10);

        Assert.Single(venue.Log.Nights);
        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void LoggingInElsewhereFirstStillKeepsTheVisit()
    {
        // Through the file twice before the manager is back at the venue.
        var venue = new Venue().Arrive(Guest).Watch(30).Crash(5).Relog(5).Watch(10);

        Assert.Single(venue.Log.Nights);
        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void CrashedNightIsClosedAtItsLastSampleOnLoad()
    {
        var venue = new Venue().Arrive(Guest).Watch(30);
        var lastSample = venue.Now.ToUnixTimeMilliseconds();
        venue.Crash(31);

        var night = Assert.Single(venue.Log.Nights);
        Assert.Equal(lastSample, night.EndedAtUnixMs);
        Assert.Null(venue.Tracker.Night);
        Assert.Equal(VisitState.Closed, venue.VisitsOf(Guest)[0].State);
    }

    [Fact]
    public void NightClosesAtItsLastSampleWhileTheManagerIsElsewhere()
    {
        var venue = new Venue().Arrive(Guest).Watch(30);
        var lastSample = venue.Now.ToUnixTimeMilliseconds();
        venue.Away(29);
        Assert.True(Assert.Single(venue.Log.Nights).IsOpen);

        venue.Away(2);
        Assert.Equal(lastSample, venue.Log.Nights[0].EndedAtUnixMs);
        Assert.Equal(VisitState.Closed, venue.VisitsOf(Guest)[0].State);
    }

    [Fact]
    public void SleepingPastTheGapStartsANewNightWithoutGoingAnywhere()
    {
        var venue = new Venue().Arrive(Guest).Watch(30).Gap(60).Watch(5);

        Assert.Equal(2, venue.Log.Nights.Count);
        Assert.Equal(2, venue.VisitsOf(Guest).Count);
    }

    [Fact]
    public void StaffAndManagersAreStaffAndNeverGuests()
    {
        var venue = new Venue().Arrive(Guest, Manager, Staff, "Vidir Sovbheire@Raiden").Watch(30);

        Assert.Equal(1, venue.Tracker.GuestsNow);
        Assert.Equal(3, venue.Tracker.StaffNow);
        var summary = venue.Stats.Summarize(venue.Log.Nights[0]);
        Assert.Equal(1, summary.Unique);
        Assert.Equal(1, summary.Peak);
        Assert.Equal(["Damona Dawnfeather", "Rhas J'ae", "Vidir Sovbheire"], summary.Staff);
        Assert.Equal(["Aria Vale"], venue.Stats.NightGuests(venue.Log.Nights[0]).Select(guest => guest.Name));
        Assert.Equal(["Aria Vale"], venue.Stats.Guests().Select(guest => guest.Name));
    }

    [Theory]
    [InlineData("Carpe Nukem@Raiden", true)]
    [InlineData("rhas j'ae@raiden", true)]
    [InlineData("Rhas J’ae@Raiden", true)]
    [InlineData("Rhas J'ae@Shiva", false)]
    [InlineData("vidir sovbheire@RAIDEN", true)]
    [InlineData("Aria Vale@Shiva", false)]
    public void RosterKnowsItsPeople(string key, bool staff)
        => Assert.Equal(staff, Venue.Roster.IsStaff(key));

    [Fact]
    public void SomeoneTheRosterNamesMidVisitBecomesStaff()
    {
        var tracker = new AttendanceTracker(new GuestLog(), Venue.Opening);
        var person = Venue.Person(Guest);
        tracker.Update(VenuePresence.Confirmed, [person], Venue.Opening);
        tracker.Update(VenuePresence.Confirmed, [person with { IsStaff = true }], Venue.Opening.AddSeconds(1));

        Assert.Equal(0, tracker.GuestsNow);
        Assert.Equal(1, tracker.StaffNow);
        Assert.Empty(new GuestStats(tracker.Log, TimeZoneInfo.Utc).Guests());
    }

    [Fact]
    public void PeakIsNeverBelowAverageAndBothCountOpenVisits()
    {
        var random = new Random(7);
        var keys = Enumerable.Range(0, 30).Select(index => $"Guest {index}@Odin").ToArray();
        var here = new HashSet<string>();
        var tracker = new AttendanceTracker(new GuestLog(), Venue.Opening);
        var now = Venue.Opening;
        var highest = 0;
        for (var sample = 0; sample < 4 * 3600; sample++)
        {
            now = now.AddSeconds(random.Next(40) == 0 ? random.Next(60) : 1);
            if (random.Next(20) == 0)
            {
                var key = keys[random.Next(keys.Length)];
                if (!here.Remove(key))
                    here.Add(key);
            }

            tracker.Update(VenuePresence.Confirmed, here.Select(key => Venue.Person(key)).ToList(), now);
            highest = Math.Max(highest, tracker.GuestsNow);
        }

        var night = Assert.Single(tracker.Log.Nights);
        Assert.True(highest > 5);
        Assert.Equal(highest, night.PeakGuests);
        Assert.True(night.AverageGuests > 1);
        Assert.True(night.PeakGuests >= night.AverageGuests);
        Assert.All(night.Buckets, bucket => Assert.True(bucket.PeakGuests >= bucket.AverageGuests));
        Assert.Equal(night.GuestMs, night.Buckets.Sum(bucket => bucket.GuestMs));
        Assert.Equal(night.ObservedMs, night.Buckets.Sum(bucket => bucket.ObservedMs));
    }

    [Fact]
    public void PeakCountsTheOnesOutOfSightLikeTheAverageDoes()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Leave(Guest).Arrive(Other).Watch(1);

        Assert.Equal(2, venue.Tracker.GuestsNow);
        Assert.Equal(2, venue.Log.Nights[0].PeakGuests);
    }

    [Fact]
    public void PeakKeepsItsTime()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Arrive(Other).Watch(5);
        var peakAt = Venue.Opening.AddMinutes(10).AddSeconds(1);
        venue.Leave(Guest, Other).Watch(10);

        Assert.Equal(2, venue.Log.Nights[0].PeakGuests);
        Assert.Equal(peakAt.ToUnixTimeMilliseconds(), venue.Log.Nights[0].PeakAtUnixMs);
    }

    [Fact]
    public void AStallWeighsFiveSecondsAtMost()
    {
        var tracker = new AttendanceTracker(new GuestLog(), Venue.Opening);
        var now = Venue.Opening;
        tracker.Update(VenuePresence.Confirmed, [], now);
        for (var second = 0; second < 5; second++)
            tracker.Update(VenuePresence.Confirmed, [], now = now.AddSeconds(1));

        // One sample after a minute's stall: five seconds of one guest against five of none.
        tracker.Update(VenuePresence.Confirmed, [Venue.Person(Guest)], now.AddMinutes(1));

        Assert.Equal(0.5, tracker.Night!.AverageGuests, 3);
        Assert.Equal(10_000, tracker.Night.ObservedMs);
    }

    [Fact]
    public void AStallDoesNotCloseVisits()
    {
        var tracker = new AttendanceTracker(new GuestLog(), Venue.Opening);
        tracker.Update(VenuePresence.Confirmed, [Venue.Person(Guest)], Venue.Opening);
        tracker.Update(VenuePresence.Confirmed, [], Venue.Opening.AddMinutes(10));

        Assert.Equal(1, tracker.GuestsNow);
    }

    [Fact]
    public void TimeTheManagerDidNotSeeIsNotInTheAverage()
    {
        var venue = new Venue().Arrive(Guest).Watch(10).Away(10).Watch(10);

        Assert.Equal(1.0, venue.Log.Nights[0].AverageGuests, 3);
        Assert.Equal(TimeSpan.FromSeconds((20 * 60) - 2), TimeSpan.FromMilliseconds(venue.Log.Nights[0].ObservedMs));
    }

    [Fact]
    public void ALookRoundTheEmptyHouseIsNotANight()
    {
        var venue = new Venue().Watch(5).Away(31);
        Assert.Empty(venue.Log.Nights);

        venue.Watch(15).Away(31);
        Assert.Single(venue.Log.Nights);
    }

    [Fact]
    public void ForgettingSomeonePresentKeepsThemOutForTheNight()
    {
        var venue = new Venue().Arrive(Guest, Other).Watch(5);
        Assert.True(venue.Tracker.Forget(Guest.ToUpperInvariant()));
        venue.Watch(5).Relog(5).Watch(5);

        Assert.Empty(venue.VisitsOf(Guest));
        Assert.DoesNotContain(Guest, venue.Log.Guests.Keys);
        Assert.Equal(1, venue.Tracker.GuestsNow);

        // Another night is another matter.
        venue.Away(31).Watch(5);
        Assert.Single(venue.VisitsOf(Guest));
    }

    [Fact]
    public void ClearingStartsANewNightWithTheNextSample()
    {
        var venue = new Venue().Arrive(Guest).Watch(30);
        venue.Tracker.Clear();
        Assert.Empty(venue.Log.Nights);
        Assert.Empty(venue.Log.Guests);
        Assert.Empty(venue.Log.Visits);

        venue.Watch(5);
        Assert.Single(venue.Log.Nights);
        Assert.Equal(TimeSpan.FromSeconds((5 * 60) - 1), TimeSpan.FromMilliseconds(Assert.Single(venue.Log.Visits).DurationMs));
    }

    [Fact]
    public void OneIdentityInTwoCasesIsOneGuest()
    {
        var tracker = new AttendanceTracker(new GuestLog(), Venue.Opening);
        tracker.Update(VenuePresence.Confirmed, [Venue.Person(Guest), Venue.Person(Guest.ToUpperInvariant())], Venue.Opening);

        Assert.Single(tracker.Log.Guests);
        Assert.Single(tracker.Log.Visits);
    }

    [Fact]
    public void PresenceLatchOutlastsALoadingScreenAndEndsElsewhere()
    {
        var latch = new VenuePresenceLatch();
        latch.Update(VenuePresence.Unknown, Venue.Opening);
        Assert.False(latch.IsAtVenue);
        latch.Update(VenuePresence.Confirmed, Venue.Opening);
        latch.Update(VenuePresence.Unknown, Venue.Opening.AddSeconds(90));
        Assert.True(latch.IsAtVenue);
        latch.Update(VenuePresence.Unknown, Venue.Opening.AddMinutes(2));
        Assert.False(latch.IsAtVenue);
        latch.Update(VenuePresence.Confirmed, Venue.Opening.AddMinutes(3));
        latch.Update(VenuePresence.Elsewhere, Venue.Opening.AddMinutes(3));
        Assert.False(latch.IsAtVenue);
    }
}
