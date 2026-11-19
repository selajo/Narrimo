using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class PlayNextQueueTests
{
    private readonly PlayNextQueue<string> _queue = new();

    [Fact]
    public void Update_ReportsNewQueue_WhenCurrentTrackIsNew()
    {
        Assert.True(_queue.Update(["a", "b", "c"], current: 1, isPlayNext: _ => false));
        Assert.False(_queue.Update(["a", "b", "c"], current: 1, isPlayNext: _ => false));
        Assert.True(_queue.Update(["x", "y"], current: 0, isPlayNext: _ => false));
    }

    [Fact]
    public void Update_QueuesNewMarkedTracks_InTheOrderTheyWereAdded()
    {
        _queue.Update(["a", "b", "c"], current: 0, isPlayNext: _ => false);

        string[] first = ["a", "q1", "b", "c"];
        Assert.False(_queue.Update(first, current: 0, i => first[i] == "q1"));

        // Der zweite landet bei Zufall evtl. vor dem ersten in der Liste – zählt trotzdem als später eingereiht.
        string[] second = ["q2", "a", "q1", "b", "c"];
        _queue.Update(second, current: 1, i => second[i] is "q1" or "q2");

        Assert.Equal([2, 0], _queue.IndicesIn(second));
    }

    [Fact]
    public void Update_IgnoresUnmarkedNewTracks()
    {
        _queue.Update(["a", "b"], current: 0, isPlayNext: _ => false);

        _queue.Update(["a", "other", "b"], current: 0, isPlayNext: _ => false);

        Assert.Empty(_queue.IndicesIn(["a", "other", "b"]));
    }

    [Fact]
    public void Played_RemovesTrackFromQueue()
    {
        _queue.Update(["a", "b"], current: 0, isPlayNext: _ => false);
        string[] items = ["a", "q1", "q2", "b"];
        _queue.Update(items, current: 0, i => items[i].StartsWith('q'));

        _queue.Played("q1");

        Assert.Equal([2], _queue.IndicesIn(items));
    }

    [Fact]
    public void Update_ForgetsRemovedTracks_AndClearsOnNewQueue()
    {
        _queue.Update(["a", "b"], current: 0, isPlayNext: _ => false);
        string[] items = ["a", "q1", "q2", "b"];
        _queue.Update(items, current: 0, i => items[i].StartsWith('q'));

        _queue.Update(["a", "q2", "b"], current: 0, i => i == 1);
        Assert.Equal([1], _queue.IndicesIn(["a", "q2", "b"]));

        _queue.Update(["x", "q2"], current: 0, i => i == 1);
        Assert.Empty(_queue.IndicesIn(["x", "q2"]));
    }

    [Fact]
    public void Update_KeepsQueue_WhenTracksAreMoved()
    {
        _queue.Update(["a", "b", "c"], current: 0, isPlayNext: _ => false);
        string[] items = ["a", "q1", "b", "c"];
        _queue.Update(items, current: 0, i => items[i] == "q1");

        string[] moved = ["b", "a", "c", "q1"];
        Assert.False(_queue.Update(moved, current: 1, i => moved[i] == "q1"));

        Assert.Equal([3], _queue.IndicesIn(moved));
    }
}
