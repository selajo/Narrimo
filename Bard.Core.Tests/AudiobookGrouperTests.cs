using Bard.Core.Audiobooks;
using Bard.Core.Models;

namespace Bard.Core.Tests;

public class AudiobookGrouperTests
{
    [Fact]
    public void GroupsByFolder_AndSortsChaptersByFileName()
    {
        var books = AudiobookGrouper.Group(
        [
            File("Audiobooks/Artemis Fowl 1/", "16 - Artemis Fowl CD 2 Track 1.mp3"),
            File("Audiobooks/Artemis Fowl 1/", "02 - Artemis Fowl. CD 1 Track 2.mp3"),
            File("Audiobooks/Eragon 2/", "001.mp3"),
            File("Audiobooks/Artemis Fowl 1/", "01 - Artemis Fowl. CD 1 Track 1.mp3"),
        ]);

        Assert.Collection(
            books,
            artemis =>
            {
                Assert.Equal("Audiobooks/Artemis Fowl 1", artemis.Id);
                Assert.Equal("Artemis Fowl 1", artemis.Title);
                Assert.Null(artemis.Series);
                Assert.Equal(
                    ["01 - Artemis Fowl. CD 1 Track 1.mp3", "02 - Artemis Fowl. CD 1 Track 2.mp3", "16 - Artemis Fowl CD 2 Track 1.mp3"],
                    artemis.Tracks.Select(t => t.Title));
            },
            eragon => Assert.Equal("Eragon 2", eragon.Title));
    }

    [Fact]
    public void NestedFolder_BecomesSeries()
    {
        var book = Assert.Single(AudiobookGrouper.Group(
        [
            File("Audiobooks/Club der geschiedenen Männer/Employing Patience/", "001.mp3"),
        ]));

        Assert.Equal("Employing Patience", book.Title);
        Assert.Equal("Club der geschiedenen Männer", book.Series);
    }

    private static AudiobookFile File(string folder, string fileName) =>
        new(folder, fileName, new Track($"local:{folder}{fileName}", fileName, null, null, TimeSpan.FromMinutes(1), new Uri("content://media/1"), TrackSource.Local));
}
