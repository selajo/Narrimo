using Bard.Core.Lyrics;

namespace Bard.Core.Tests;

public class LyricsTests
{
    [Fact]
    public void Parse_ReadsLrcTimestamps()
    {
        var lyrics = SongLyrics.Parse("""
            [ar:Spiritbox]
            [ti:Holy Roller]
            [00:01.50]First line
            [00:04.25]Second line
            [01:02.123]Third line
            """)!;

        Assert.True(lyrics.IsSynced);
        Assert.Equal(["First line", "Second line", "Third line"], lyrics.Lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromMilliseconds(1500), lyrics.Lines[0].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(4250), lyrics.Lines[1].Start);
        Assert.Equal(TimeSpan.FromMilliseconds(62123), lyrics.Lines[2].Start);
    }

    [Fact]
    public void Parse_SplitsRepeatedLinesAndSortsThem()
    {
        var lyrics = SongLyrics.Parse("[00:10.00][00:30.00]Chorus\n[00:20.00]Verse")!;

        Assert.Equal(["Chorus", "Verse", "Chorus"], lyrics.Lines.Select(l => l.Text));
        Assert.Equal(TimeSpan.FromSeconds(30), lyrics.Lines[2].Start);
    }

    [Fact]
    public void Parse_AppliesOffsetAndDropsWordTimestamps()
    {
        var lyrics = SongLyrics.Parse("[offset:+500]\n[00:02.00]<00:02.00>Hello <00:02.50>world")!;

        var line = Assert.Single(lyrics.Lines);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), line.Start);
        Assert.Equal("Hello world", line.Text);
    }

    [Fact]
    public void Parse_KeepsPlainTextWithStanzaBreaks()
    {
        var lyrics = SongLyrics.Parse("\r\n\r\nLine one\r\nLine two\r\n\r\nLine three\r\n\r\n")!;

        Assert.False(lyrics.IsSynced);
        Assert.Equal(["Line one", "Line two", "", "Line three"], lyrics.Lines.Select(l => l.Text));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n ")]
    public void Parse_ReturnsNull_WhenEmpty(string? text) => Assert.Null(SongLyrics.Parse(text));

    [Fact]
    public void LineIndexAt_FindsCurrentLine()
    {
        var lyrics = SongLyrics.Parse("[00:05.00]A\n[00:10.00]B\n[00:15.00]C")!;

        Assert.Equal(-1, lyrics.LineIndexAt(TimeSpan.FromSeconds(1)));
        Assert.Equal(0, lyrics.LineIndexAt(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, lyrics.LineIndexAt(TimeSpan.FromSeconds(14.9)));
        Assert.Equal(2, lyrics.LineIndexAt(TimeSpan.FromMinutes(3)));
    }

    [Fact]
    public void ToText_RoundTrips()
    {
        var synced = SongLyrics.Parse("[00:05.25]A\n[01:10.00]B")!;
        var plain = SongLyrics.Parse("A\n\nB")!;

        Assert.Equal("[00:05.25]A\n[01:10.00]B", synced.ToText());
        Assert.Equal(synced.Lines, SongLyrics.Parse(synced.ToText())!.Lines);
        Assert.Equal(plain.Lines, SongLyrics.Parse(plain.ToText())!.Lines);
    }
}
