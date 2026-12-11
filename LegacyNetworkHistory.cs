using System.Collections.Generic;

namespace GridNrootUpdate;

// The anonymous session history decks kept in their config before the guest
// log (through 2.0.7). Nothing writes it any more. The types stay so a saved
// config can still be read, taken into the guest log on a manager's deck and
// cleared; see GuestLog.Import.

public sealed class NetworkSessionCheckpoint
{
    public long StartedAtUnixMs { get; set; }
    public long LastSeenAtUnixMs { get; set; }
    public int PeakGuests { get; set; }
    public int UniqueGuests { get; set; }
    public int Arrivals { get; set; }
    public int Departures { get; set; }
    public long OccupancySampleTotal { get; set; }
    public int OccupancySampleCount { get; set; }
    public int WorldsRepresented { get; set; }
    public int DataCentersRepresented { get; set; }
    public List<NetworkOccupancyBucket> OccupancyBuckets { get; set; } = [];
}

public sealed class NetworkSessionSummary
{
    public long StartedAtUnixMs { get; set; }
    public long EndedAtUnixMs { get; set; }
    public int PeakGuests { get; set; }
    public int UniqueGuests { get; set; }
    public int Arrivals { get; set; }
    public int Departures { get; set; }
    public double AverageGuests { get; set; }
    public int WorldsRepresented { get; set; }
    public int DataCentersRepresented { get; set; }
    public List<NetworkOccupancyBucket> OccupancyBuckets { get; set; } = [];
}

public sealed class NetworkOccupancyBucket
{
    public long StartedAtUnixMs { get; set; }
    public long SampleTotal { get; set; }
    public int SampleCount { get; set; }
    public int PeakGuests { get; set; }
}
