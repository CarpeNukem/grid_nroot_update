using System;
using System.Linq;
using Xunit;

namespace GridNrootUpdate.Tests;

public class GuestStatsTests
{
    private const string Guest = "Aria Vale@Shiva";
    private const string Regular = "T'laan O'mir@Phoenix";
    private const string Passing = "Bram Holt@Odin";
    private const double Week = 7 * 24 * 60;

    [Theory]
    [InlineData("rhas j'ae", "Rhas J'ae")]
    [InlineData("RHAS J’AE", "Rhas J'ae")]
    [InlineData("  t'LAAN ", "T'laan O'mir")]
    [InlineData("o'm", "T'laan O'mir")]
    [InlineData("shiv", "Aria Vale")]
    [InlineData("aria vale@shiva", "Aria Vale")]
    public void SearchIgnoresCaseAndKnowsApostrophes(string query, string expected)
    {
        var venue = new Venue().Arrive(Guest, Regular, Passing, "Rhas J'ae@Raiden").Watch(5);

        Assert.Equal([expected], venue.Stats.Search(query).Select(guest => guest.Name));
    }

    [Fact]
    public void SearchMarksStaffAndListsOnlyGuestsWithoutAQuery()
    {
        var venue = new Venue().Arrive(Guest, "Rhas J'ae@Raiden").Watch(5);

        Assert.True(Assert.Single(venue.Stats.Search("rhas")).IsStaff);
        Assert.Equal(["Aria Vale"], venue.Stats.Search("  ").Select(guest => guest.Name));
        Assert.Empty(venue.Stats.Search("nobody"));
    }

    [Fact]
    public void NightCountsStaysNewAndReturning()
    {
        // First night: Aria for 90 minutes, the regular for 40, one passing through for 10.
        var venue = new Venue().Arrive(Guest, Regular, Passing).Watch(10).Leave(Passing).Watch(30).Leave(Regular).Watch(50).Leave(Guest).Away(31);
        // A week later the regular is back with someone new.
        venue.Gap(Week).Arrive(Regular, "New Face@Odin").Watch(30).Away(31);

        var nights = venue.Stats.Nights();
        Assert.Equal(2, nights.Count);
        var first = nights[1];
        Assert.Equal((3, 3), (first.Unique, first.New));
        Assert.Equal(40, first.MedianStay!.Value.TotalMinutes, 1);
        Assert.Equal((2, 1), (first.Stayed30, first.Stayed60));
        Assert.Equal((3, 1), (first.Worlds, first.DataCenters));

        var second = nights[0];
        Assert.Equal((2, 1), (second.Unique, second.New));
        Assert.Null(venue.Stats.Trend(true)[0].ReturnRate);
        Assert.Equal(0.5, venue.Stats.Trend(true)[1].ReturnRate);

        var rows = venue.Stats.NightGuests(second.Night);
        Assert.False(rows.Single(row => row.Key == Regular).IsNew);
        Assert.True(rows.Single(row => row.Name == "New Face").IsNew);
    }

    [Fact]
    public void TwoVisitsInANightAreOneGuestAndOneLine()
    {
        var venue = new Venue().Arrive(Guest).Watch(20).Leave(Guest).Watch(20).Arrive(Guest).Watch(20);

        var row = Assert.Single(venue.Stats.NightGuests(venue.Log.Nights[0]));
        Assert.Equal(2, row.Visits);
        Assert.Equal(40, row.Stay.TotalMinutes, 1);
        Assert.True(row.IsHere);
        Assert.Equal(1, venue.Stats.Summarize(venue.Log.Nights[0]).Unique);
        Assert.Equal(2, venue.Stats.Windows(venue.Log.Nights[0], 48).Sum(window => window.Arrivals));
    }

    [Fact]
    public void SteppedOutIsNotHereAndHasStayedUntilLastSeen()
    {
        var venue = new Venue().Arrive(Guest).Watch(20).Leave(Guest).Watch(10);

        var row = Assert.Single(venue.Stats.NightGuests(venue.Log.Nights[0]));
        Assert.False(row.IsHere);
        Assert.Equal(20, row.Stay.TotalMinutes, 1);
    }

    [Fact]
    public void WindowsCoverTheWholeNight()
    {
        var venue = new Venue().Arrive(Guest).Watch(35).Arrive(Regular).Watch(6).Away(31);

        var windows = venue.Stats.Windows(venue.Log.Nights[0], 48);
        Assert.Equal([1, 0, 0, 1, 0], windows.Select(window => window.Arrivals));
        Assert.Equal(Venue.Opening, windows[0].Started);
        Assert.Equal(1.5, windows[3].Average, 1);
        Assert.Equal(2, windows[3].Peak);
        Assert.All(windows, window => Assert.Equal(10, window.Length.TotalMinutes));
    }

    [Fact]
    public void ALongNightFitsInLongerWindows()
    {
        var venue = new Venue().Arrive(Guest).Watch(119).Arrive(Regular).Watch(60);

        var windows = venue.Stats.Windows(venue.Log.Nights[0], 6);
        Assert.Equal(6, windows.Count);
        Assert.All(windows, window => Assert.Equal(30, window.Length.TotalMinutes));
        Assert.Equal(2, windows.Sum(window => window.Arrivals));
        Assert.Equal(1.0, windows[0].Average, 2);
        Assert.Equal(2.0, windows[5].Average, 2);
    }

    [Fact]
    public void AWindowNobodyWatchedIsNotAnEmptyOne()
    {
        var venue = new Venue().Arrive(Guest).Watch(9).Away(21).Watch(5);

        var windows = venue.Stats.Windows(venue.Log.Nights[0], 48);
        Assert.Equal([true, false, false, true], windows.Select(window => window.IsObserved));
    }

    [Fact]
    public void LiveListsGuestsThenStaffWithTheirNights()
    {
        var venue = new Venue();
        for (var night = 0; night < 4; night++)
            venue.Arrive(Regular).Watch(20).Leave(Regular).Away(31).Gap(Week);
        venue.Arrive(Regular, Guest, "Sketch Nine@Raiden").Watch(12);

        var live = venue.Stats.Live(venue.Tracker);
        Assert.Equal(["Aria Vale", "T'laan O'mir", "Sketch Nine"], live.Select(guest => guest.Name));
        Assert.True(live[0].IsNew);
        Assert.False(live[1].IsNew);
        Assert.Equal(5, live[1].NightNumber);
        Assert.True(live[2].IsStaff);
        Assert.Equal(12, live[0].Here.TotalMinutes, 1);
    }

    [Fact]
    public void TotalsAddUpAcrossNights()
    {
        var venue = new Venue().Arrive(Regular).Watch(60).Away(31).Gap(Week).Watch(30).Away(31);

        var totals = Assert.Single(venue.Stats.Guests());
        Assert.Equal(2, totals.Nights);
        Assert.Equal(90, totals.Total.TotalMinutes, 1);
        Assert.Equal(45, totals.AverageStay.TotalMinutes, 1);
        Assert.Equal(Venue.Opening.AddSeconds(1), totals.FirstSeen);
        Assert.Equal(Regular, Assert.Single(venue.Stats.RegularsByNights(10)).Key);
        Assert.Equal(Regular, Assert.Single(venue.Stats.RegularsByTime(10)).Key);
    }

    [Fact]
    public void ProfileHasTheHistoryTheUsualDayAndTime()
    {
        // Three Saturdays, arriving at 23:40, 00:20 and 23:50: around ten to midnight, and all of them Saturday nights.
        var venue = new Venue();
        foreach (var (week, wait) in new[] { (0, 220), (1, 260), (2, 230) })
        {
            venue.Gap((Venue.Opening.AddDays(7 * week) - venue.Now).TotalMinutes);
            venue.Watch(wait).Arrive(Regular).Watch(60).Leave(Regular).Away(31);
        }

        var profile = venue.Stats.Profile(Regular.ToUpperInvariant())!;
        Assert.Equal(DayOfWeek.Saturday, profile.UsualDay);
        Assert.Equal(3, profile.UsualDayNights);
        Assert.Equal((23 * 60) + 50, Math.Floor(profile.UsualArrival.TotalMinutes));
        Assert.Equal(3, profile.Visits.Count);
        Assert.True(profile.Visits[0].Arrived > profile.Visits[2].Arrived);
        Assert.Equal(60, profile.Visits[0].Stay.TotalMinutes, 1);
    }

    [Theory]
    [InlineData(new[] { 1410, 30 }, 0)]
    [InlineData(new[] { 1380, 1400, 10 }, 1400)]
    [InlineData(new[] { 1200, 1260 }, 1230)]
    [InlineData(new[] { 600 }, 600)]
    [InlineData(new[] { 600, 600, 600 }, 600)]
    [InlineData(new[] { 5, 10, 1435 }, 5)]
    public void UsualTimeGoesRoundTheClock(int[] minutes, int expected)
        => Assert.Equal(expected, GuestStats.UsualTimeOfDay(minutes.Select(minute => TimeSpan.FromMinutes(minute))).TotalMinutes, 3);

    [Fact]
    public void HeatmapIsByLocalWeekdayAndHour()
    {
        // 20:00 to 21:30 on a Saturday, UTC: one guest for the first hour, two after.
        var venue = new Venue().Arrive(Guest).Watch(60).Arrive(Regular).Watch(30).Away(31);

        var cells = venue.Stats.Heatmap(true);
        var saturday = GuestStats.DayIndex(DayOfWeek.Saturday);
        Assert.Equal(1.0, cells[saturday, 20].Average, 2);
        Assert.Equal(2.0, cells[saturday, 21].Average, 2);
        Assert.False(cells[saturday, 22].IsObserved);
        var busiest = venue.Stats.BusiestTimes(true, 1)[0];
        Assert.Equal((DayOfWeek.Saturday, 21, 2), (busiest.Day, busiest.Hour, busiest.Peak));

        // Four hours east the same night is already Sunday.
        var east = new GuestStats(venue.Log, TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(4), "east", "east"));
        Assert.True(east.Heatmap(true)[GuestStats.DayIndex(DayOfWeek.Sunday), 0].IsObserved);
    }

    [Fact]
    public void DaysStartOnMonday()
    {
        Assert.Equal(0, GuestStats.DayIndex(DayOfWeek.Monday));
        Assert.Equal(6, GuestStats.DayIndex(DayOfWeek.Sunday));
        Assert.All(Enum.GetValues<DayOfWeek>(), day => Assert.Equal(day, GuestStats.DayAt(GuestStats.DayIndex(day))));
    }

    [Fact]
    public void AGlimpseIsNotABusyTime()
    {
        var venue = new Venue().Arrive(Guest, Regular).Watch(5).Away(31).Gap(24 * 60).Leave(Regular).Watch(30).Away(31);

        Assert.All(venue.Stats.BusiestTimes(true, 5), time => Assert.Equal(DayOfWeek.Sunday, time.Day));
        Assert.NotEmpty(venue.Stats.BusiestTimes(true, 5));
    }

    [Fact]
    public void OldNightsCanBeLeftOutOfTheTrends()
    {
        var weekBefore = Venue.Opening.AddDays(-7);
        var log = new GuestLog();
        log.Import(
            [
                new NetworkSessionSummary
                {
                    StartedAtUnixMs = weekBefore.ToUnixTimeMilliseconds(),
                    EndedAtUnixMs = weekBefore.AddHours(1).ToUnixTimeMilliseconds(),
                    PeakGuests = 9,
                    UniqueGuests = 12,
                    OccupancyBuckets = [new NetworkOccupancyBucket { StartedAtUnixMs = weekBefore.ToUnixTimeMilliseconds(), SampleTotal = 5400, SampleCount = 600, PeakGuests = 9 }],
                },
            ],
            null);
        var venue = new Venue(log).Arrive(Guest).Watch(15).Away(31);

        var saturday = GuestStats.DayIndex(DayOfWeek.Saturday);
        Assert.True(venue.Stats.HasLegacyNights);
        Assert.True(venue.Stats.Heatmap(true)[saturday, 20].Average > 3);
        Assert.Equal(1.0, venue.Stats.Heatmap(false)[saturday, 20].Average, 2);
        Assert.Equal([12, 1], venue.Stats.Trend(true).Select(point => point.Summary.Unique));
        Assert.Equal([1], venue.Stats.Trend(false).Select(point => point.Summary.Unique));
        // Counts name nobody, so the first named night still has nobody to have come back.
        Assert.Null(venue.Stats.Trend(true)[1].ReturnRate);
    }

    [Fact]
    public void WorldsAndDataCentersCountEachGuestOnce()
    {
        var venue = new Venue().Arrive(Guest, Regular, Passing, "Second Odin@Odin", "Sketch Nine@Raiden").Watch(20).Away(31).Gap(Week).Watch(20);

        Assert.Equal(new NamedCount("Odin", 2), venue.Stats.TopWorlds(5)[0]);
        Assert.Equal(3, venue.Stats.TopWorlds(5).Count);
        Assert.Equal([new NamedCount("Light", 4)], venue.Stats.TopDataCenters(5));
        Assert.Equal(new NamedCount("Odin", 2), venue.Stats.NightWorlds(venue.Log.Nights[0])[0]);
    }

    [Fact]
    public void MedianOfAnEvenNumberIsHalfway()
    {
        Assert.Null(GuestStats.Median([]));
        Assert.Equal(TimeSpan.FromMinutes(25), GuestStats.Median([TimeSpan.FromMinutes(40), TimeSpan.FromMinutes(10)]));
    }

    [Fact]
    public void CsvQuotesWhatNeedsQuoting()
    {
        var venue = new Venue().Arrive(Regular, "Sketch Nine@Raiden", "Carpe Nukem@Raiden").Watch(30).Away(31);
        // The tracker takes names from the game each sample; a comma can only get here by hand.
        venue.Log.Guests[Regular].Name = "A \"quoted\", name";

        var visits = venue.Stats.VisitsCsv().Split(Environment.NewLine);
        Assert.Equal("night,name,world,data_center,arrived,left,minutes,role,here_now", visits[0]);
        Assert.Contains("2026-11-28,\"A \"\"quoted\"\", name\",Phoenix,Light,2026-11-28 20:00:01,2026-11-28 20:30:00,30.0,guest,no", visits);
        Assert.Equal(2, visits.Count(line => line.Contains(",staff,", StringComparison.Ordinal)));

        var nights = venue.Stats.NightsCsv().Split(Environment.NewLine);
        Assert.Equal(nights[0].Split(',').Length, nights[1].Split(',').Length);
        Assert.Contains("Carpe Nukem; Sketch Nine", nights[1]);
    }
}
