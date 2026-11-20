using Bard.Core.Playlists;

namespace Bard.Core.Tests;

public sealed class GeneratedCoverTests
{
    [Fact]
    public void Create_IsStableForSameNameAndVariant_IgnoringCaseAndSpaces() =>
        Assert.Equal(Describe(GeneratedCover.Create("Metal Queens")), Describe(GeneratedCover.Create("  metal queens ")));

    [Fact]
    public void Create_DiffersByNameAndVariant()
    {
        var original = Describe(GeneratedCover.Create("Metal Queens"));

        Assert.NotEqual(original, Describe(GeneratedCover.Create("Roadtrip")));
        Assert.NotEqual(original, Describe(GeneratedCover.Create("Metal Queens", 1)));
    }

    [Fact]
    public void StableHash_HasFixedValue() =>
        // Fester Wert: ändert sich der Hash, sähen alle Titelbilder nach einem Update anders aus.
        Assert.Equal(-944102278, GeneratedCover.StableHash("Bard")); // FNV-1a, 32 Bit

    [Theory]
    [InlineData("A")]
    [InlineData("Sommer 2026")]
    [InlineData("Ünïcödé 🎸")]
    public void Create_StaysInValidRanges(string name)
    {
        var spec = GeneratedCover.Create(name);

        Assert.InRange(spec.Blobs.Count, 3, 4);
        Assert.All([spec.From, spec.To, .. spec.Blobs.Select(b => b.Color)], color =>
        {
            Assert.InRange(color.Hue, 0, 360);
            Assert.InRange(color.Saturation, 0, 1);
            Assert.InRange(color.Lightness, 0, 1);
        });
    }

    private static string Describe(GeneratedCoverSpec spec) => $"{spec.From}|{spec.To}|{string.Join(";", spec.Blobs)}";
}
