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

    [Fact]
    public void Create_WithPalette_TakesColorsFromAlbums_AndKeepsTextReadable()
    {
        var violet = new Hsl(280, 0.6, 0.35); // schon kräftig genug, bleibt unverändert
        var white = new Hsl(0, 0, 0.97);

        var spec = GeneratedCover.Create("Metal Queens", 0, [violet, white]);

        Assert.Equal(violet, spec.From);
        Assert.Equal(new Hsl(0, 0, 0.32), spec.To); // Weiß wird abgedunkelt, sonst wäre die Schrift unlesbar
        Assert.All(spec.Blobs, blob =>
        {
            Assert.Contains(blob.Color.Hue, new[] { 280d, 0d });
            Assert.InRange(blob.Color.Lightness, 0.38, 0.66);
        });
    }

    [Fact]
    public void Dominant_PrefersVividColorOverLargerGreyArea()
    {
        // 60 % Grau, 40 % kräftiges Violett: Violett prägt das Cover.
        var pixels = Enumerable.Repeat(new Rgb(128, 128, 128), 60).Concat(Enumerable.Repeat(new Rgb(140, 40, 200), 40));

        var colors = CoverColors.Dominant(pixels);

        Assert.Equal(2, colors.Count);
        Assert.InRange(colors[0].Hue, 270, 290);
        Assert.Equal(0, colors[1].Saturation);
    }

    [Fact]
    public void Dominant_BlackAndWhiteCover_GivesNeutralColors()
    {
        var pixels = Enumerable.Repeat(new Rgb(10, 10, 10), 50).Concat(Enumerable.Repeat(new Rgb(245, 245, 245), 50));

        var colors = CoverColors.Dominant(pixels);

        Assert.All(colors, c => Assert.Equal(0, c.Saturation));
        Assert.Equal(2, colors.Count);
    }

    [Fact]
    public void ToHsl_ConvertsPrimaryColors()
    {
        Assert.Equal(new Hsl(0, 1, 0.5), CoverColors.ToHsl(new Rgb(255, 0, 0)));
        Assert.Equal(new Hsl(120, 1, 0.5), CoverColors.ToHsl(new Rgb(0, 255, 0)));
        Assert.Equal(new Hsl(240, 1, 0.5), CoverColors.ToHsl(new Rgb(0, 0, 255)));
    }

    private static string Describe(GeneratedCoverSpec spec) => $"{spec.From}|{spec.To}|{string.Join(";", spec.Blobs)}";
}
