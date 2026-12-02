using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class FailedTrackSkipperTests
{
    [Fact]
    public void SkipsToNext_WhenThereIsOne()
    {
        var skipper = new FailedTrackSkipper();

        Assert.True(skipper.ShouldSkip(queueLength: 5, hasNext: true));
    }

    [Fact]
    public void Stops_AtTheEndOfTheQueue()
    {
        var skipper = new FailedTrackSkipper();

        Assert.False(skipper.ShouldSkip(queueLength: 5, hasNext: false));
    }

    [Fact]
    public void Stops_WhenEveryTrackFailedInARow_EvenWithRepeatAll()
    {
        // Mit "Alle wiederholen" gibt es immer einen nächsten Titel; ohne Grenze liefe eine kaputte Warteschlange endlos.
        var skipper = new FailedTrackSkipper();

        Assert.True(skipper.ShouldSkip(queueLength: 3, hasNext: true));
        Assert.True(skipper.ShouldSkip(queueLength: 3, hasNext: true));
        Assert.False(skipper.ShouldSkip(queueLength: 3, hasNext: true));
    }

    [Fact]
    public void CountStartsOver_OnceATrackPlays()
    {
        var skipper = new FailedTrackSkipper();
        skipper.ShouldSkip(queueLength: 2, hasNext: true);

        skipper.OnPlaying();

        Assert.True(skipper.ShouldSkip(queueLength: 2, hasNext: true));
    }
}
