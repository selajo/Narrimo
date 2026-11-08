using Bard.Core.Models;

namespace Bard.Core.Tests;

public class AudiobookTests
{
    // 4 Kapitel à 1 h = 4 h
    private static readonly Audiobook Book = new("Audiobooks/Eragon 2", "Eragon 2", null,
        Enumerable.Range(1, 4)
            .Select(i => new Track($"t-{i}", $"{i:000}.mp3", null, null, TimeSpan.FromHours(1), new Uri($"content://media/{i}"), TrackSource.Local))
            .ToList());

    [Fact]
    public void FractionAt_CountsPreviousChaptersAndPosition()
    {
        Assert.Equal(0.375, Book.FractionAt(1, TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public void DescribeProgress_ShowsPercentChapterAndRemainingTime()
    {
        Assert.Equal("37 % · Kapitel 2/4 · noch 2 h 30 min", Book.DescribeProgress(1, TimeSpan.FromMinutes(30)));
    }

    [Fact]
    public void DescribeProgress_NeverShowsNegativeRemainingTime()
    {
        // Gemeldete Kapitellängen sind manchmal etwas kürzer als die echte Position.
        Assert.Equal("100 % · Kapitel 4/4 · noch 0 min", Book.DescribeProgress(3, TimeSpan.FromMinutes(61)));
    }

    [Theory]
    [InlineData(0.375, 1, 30)]
    [InlineData(0.0, 0, 0)]
    [InlineData(0.25, 1, 0)]
    [InlineData(1.0, 3, 60)]
    public void PositionAt_FindsChapterAndPosition(double fraction, int expectedIndex, int expectedMinutes)
    {
        var (index, position) = Book.PositionAt(fraction);

        Assert.Equal(expectedIndex, index);
        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), position);
    }
}
