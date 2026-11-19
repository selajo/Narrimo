using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class PlayOrderTests
{
    [Fact]
    public void ShuffleFromCurrent_PutsCurrentFirst_AndEveryOtherTrackOnceAfterIt()
    {
        var order = PlayOrder.ShuffleFromCurrent(count: 10, current: 4, new Random(1));

        Assert.Equal(4, order[0]);
        Assert.Equal(Enumerable.Range(0, 10), order.Order());
    }

    [Fact]
    public void ShuffleFromCurrent_GivesDifferentOrders_WhenToggledRepeatedly()
    {
        var random = new Random(1);
        var orders = Enumerable.Range(0, 5)
            .Select(_ => string.Join(",", PlayOrder.ShuffleFromCurrent(count: 20, current: 0, random)))
            .ToList();

        Assert.Equal(orders.Count, orders.Distinct().Count());
    }

    [Fact]
    public void PutNext_MovesQueuedTracksRightBehindCurrent_InTheirOrder()
    {
        var order = PlayOrder.PutNext([3, 0, 5, 1, 4, 2], current: 0, playNext: [2, 5]);

        Assert.Equal([3, 0, 2, 5, 1, 4], order);
    }

    [Fact]
    public void PutNext_PullsQueuedTrackFromBeforeCurrent()
    {
        // ExoPlayer fügt neue Titel bei Zufall an zufälliger Stelle ein, auch vor dem aktuellen.
        var order = PlayOrder.PutNext([4, 1, 0, 3, 2], current: 0, playNext: [4]);

        Assert.Equal([1, 0, 4, 3, 2], order);
    }

    [Fact]
    public void PutNext_KeepsOrder_WhenAlreadyInPlace()
    {
        int[] existing = [0, 2, 5, 1, 4, 3];

        Assert.Equal(existing, PlayOrder.PutNext(existing, current: 0, playNext: [2, 5]));
        Assert.Equal(existing, PlayOrder.PutNext(existing, current: 0, playNext: []));
    }

    [Fact]
    public void PutNext_IgnoresCurrentInPlayNext()
    {
        var order = PlayOrder.PutNext([0, 1, 2, 3], current: 2, playNext: [2, 0]);

        Assert.Equal([1, 2, 0, 3], order);
    }

    [Fact]
    public void InsertIndex_IsRightAfterCurrent_WithoutQueuedTracks()
    {
        Assert.Equal(3, PlayOrder.InsertIndex(current: 2, count: 6, isPlayNext: _ => false));
    }

    [Fact]
    public void InsertIndex_IsBehindAlreadyQueuedTracks()
    {
        bool[] queued = [false, false, false, true, true, false, true];

        Assert.Equal(5, PlayOrder.InsertIndex(current: 2, count: queued.Length, i => queued[i]));
    }

    [Fact]
    public void InsertIndex_IsAtTheEnd_WhenCurrentIsLast()
    {
        Assert.Equal(4, PlayOrder.InsertIndex(current: 3, count: 4, isPlayNext: _ => true));
    }
}
