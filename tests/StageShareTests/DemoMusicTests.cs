using System;
using GridNrootUpdate.Stage;
using Xunit;

namespace GridNrootUpdate.Tests;

/// <summary>The stand-in beat a change plays to with no music (Stage/DemoMusic.cs).</summary>
public sealed class DemoMusicTests
{
    [Fact]
    public void It_sounds_like_music_heard_and_stays_in_range()
    {
        var frame = new MusicFrame();
        for (var seconds = 0.0; seconds < 60.0; seconds += 0.013)
        {
            DemoMusic.Fill(frame, seconds);
            Assert.True(frame.Hearing);
            Assert.All(frame.Bands, b => Assert.InRange(b, 0f, 1f));
            Assert.All(frame.Peaks, p => Assert.InRange(p, 0f, 1f));
            Assert.All(frame.Wave, w => Assert.InRange(w, -1f, 1f));
            Assert.InRange(frame.Level, 0f, 1f);
            Assert.InRange(frame.Kick, 0f, 1f);
        }
    }

    [Fact]
    public void The_kick_lands_on_each_beat_at_120_bpm()
    {
        var frame = new MusicFrame();
        DemoMusic.Fill(frame, 0.0);
        Assert.Equal(1f, frame.Kick, 3);
        DemoMusic.Fill(frame, 0.25);
        Assert.True(frame.Kick < 0.2f);
        DemoMusic.Fill(frame, 0.5);
        Assert.Equal(1f, frame.Kick, 3);
        Assert.Equal(1, frame.Beats);
    }
}
