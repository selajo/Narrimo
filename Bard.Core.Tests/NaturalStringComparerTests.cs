namespace Bard.Core.Tests;

public class NaturalStringComparerTests
{
    [Fact]
    public void SortsNumbersByValue()
    {
        string[] names = ["10 - Kapitel.mp3", "2 - Kapitel.mp3", "1 - Kapitel.mp3", "Teil 2 v 2.mp3", "Teil 1 v 2.mp3"];

        var sorted = names.Order(NaturalStringComparer.Instance).ToArray();

        Assert.Equal(["1 - Kapitel.mp3", "2 - Kapitel.mp3", "10 - Kapitel.mp3", "Teil 1 v 2.mp3", "Teil 2 v 2.mp3"], sorted);
    }
}
