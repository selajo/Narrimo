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
    public void Dominant_VividColorWinsAtEqualArea_ButLargerGreyAreaWins()
    {
        var violet = new Rgb(140, 40, 200);
        var grey = new Rgb(128, 128, 128);

        var equal = CoverColors.Dominant(Enumerable.Repeat(grey, 50).Concat(Enumerable.Repeat(violet, 50)));
        var mostlyGrey = CoverColors.Dominant(Enumerable.Repeat(grey, 70).Concat(Enumerable.Repeat(violet, 30)));

        Assert.InRange(equal[0].Hue, 270, 290);
        Assert.Equal(0, mostlyGrey[0].Saturation);
    }

    [Fact]
    public void Dominant_NearBlackWithTint_CountsAsBlack()
    {
        // Fast schwarz mit leichtem Rotstich (wie der dunkle Rand vieler Cover): rechnerisch hohe Sättigung, aber kein echter Farbton.
        var colors = CoverColors.Dominant(Enumerable.Repeat(new Rgb(20, 4, 12), 100));

        Assert.Equal(new Hsl(0, 0, colors[0].Lightness), colors[0]);
        Assert.False(CoverColors.IsChromatic(colors[0]));
    }

    [Fact]
    public void Dominant_Weighted_MajorityOfCoversDecides()
    {
        // Drei schwarz-weiße Cover, eins mit blauem Himmel: Schwarz/Weiß prägen, Blau ist nur ein Akzent.
        var bw = Enumerable.Range(0, 3).SelectMany(_ => Enumerable.Repeat(new Rgb(15, 15, 15), 50).Concat(Enumerable.Repeat(new Rgb(235, 235, 235), 50)));
        var blue = Enumerable.Repeat(new Rgb(60, 110, 200), 100);

        var colors = CoverColors.Dominant(bw.Concat(blue).Select(p => (p, 1d)), 5);

        Assert.False(CoverColors.IsChromatic(colors[0]));
        Assert.Contains(colors, CoverColors.IsChromatic);
    }

    [Fact]
    public void Create_WithMostlyGreyPalette_KeepsGradientGrey_AndAccentsTheColor()
    {
        var black = new Hsl(0, 0, 0.06);
        var white = new Hsl(0, 0, 0.92);
        var blue = new Hsl(220, 0.55, 0.5);

        var spec = GeneratedCover.Create("Metal Queens", 0, [black, white, blue]);

        Assert.Equal(0, spec.From.Saturation);
        Assert.Equal(0, spec.To.Saturation);
        Assert.Equal(220, spec.Blobs[0].Color.Hue); // der Akzent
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
