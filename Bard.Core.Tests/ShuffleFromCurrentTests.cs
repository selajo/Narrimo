using Bard.Core.Playback;

namespace Bard.Core.Tests;

public class ShuffleFromCurrentTests
{
    [Fact]
    public void Create_PutsCurrentFirst_AndEveryOtherTrackOnceAfterIt()
    {
        var order = ShuffleFromCurrent.Create(count: 10, current: 4, firstInOrder: 7, force: false, new Random(1));

        Assert.NotNull(order);
        Assert.Equal(4, order[0]);
        Assert.Equal(Enumerable.Range(0, 10), order.Order());
    }

    [Fact]
    public void Create_DoesNothing_WhenCurrentIsAlreadyFirst()
    {
        var order = ShuffleFromCurrent.Create(count: 10, current: 4, firstInOrder: 4, force: false, new Random(1));

        Assert.Null(order);
    }

    [Fact]
    public void Create_Reshuffles_WhenForcedEvenIfCurrentIsAlreadyFirst()
    {
        var order = ShuffleFromCurrent.Create(count: 10, current: 4, firstInOrder: 4, force: true, new Random(1));

        Assert.NotNull(order);
        Assert.Equal(4, order[0]);
    }

    [Fact]
    public void Create_GivesDifferentOrders_WhenToggledRepeatedly()
    {
        var random = new Random(1);
        var orders = Enumerable.Range(0, 5)
            .Select(_ => ShuffleFromCurrent.Create(count: 20, current: 0, firstInOrder: 0, force: true, random)!)
            .Select(order => string.Join(",", order))
            .ToList();

        Assert.Equal(orders.Count, orders.Distinct().Count());
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    [InlineData(5, -1)]
    [InlineData(5, 5)]
    public void Create_DoesNothing_WithoutSomethingToShuffle(int count, int current)
    {
        var order = ShuffleFromCurrent.Create(count, current, firstInOrder: null, force: true, new Random(1));

        Assert.Null(order);
    }
}
