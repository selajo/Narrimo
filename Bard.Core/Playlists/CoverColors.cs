namespace Bard.Core.Playlists;

/// <summary>
/// Bildpunkt eines (verkleinerten) Covers.
/// </summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>
/// Findet die prägenden Farben eines Covers, ähnlich der Android-Bibliothek "Palette":
/// Bildpunkte werden nach Farbton gruppiert, kräftige Gruppen zählen mehr als blasse.
/// Schwarz-weiße Cover liefern entsprechend Grau-, Schwarz- oder Weißtöne.
/// </summary>
public static class CoverColors
{
    private const int HueBuckets = 12;
    private const double MinSaturation = 0.18;

    /// <summary>
    /// Bis zu <paramref name="count"/> Farben, die wichtigste zuerst.
    /// </summary>
    public static IReadOnlyList<Hsl> Dominant(IEnumerable<Rgb> pixels, int count = 3)
    {
        // Je Farbton ein Eimer, dazu drei für Unbuntes: dunkel, mittel, hell.
        var buckets = new Bucket[HueBuckets + 3];
        for (var i = 0; i < buckets.Length; i++)
        {
            buckets[i] = new Bucket();
        }

        foreach (var pixel in pixels)
        {
            var hsl = ToHsl(pixel);
            var index = hsl.Saturation >= MinSaturation && hsl.Lightness is > 0.12 and < 0.9
                ? (int)(hsl.Hue / 360 * HueBuckets) % HueBuckets
                : HueBuckets + (hsl.Lightness < 0.33 ? 0 : hsl.Lightness < 0.66 ? 1 : 2);
            buckets[index].Add(pixel, hsl.Saturation);
        }

        return buckets
            .Where(b => b.Count > 0)
            // Kräftige Farben prägen ein Cover mehr als ihre Fläche vermuten lässt.
            .OrderByDescending(b => b.Count * (0.35 + b.AverageSaturation))
            .Take(count)
            .Select(b => ToHsl(b.Average))
            .ToList();
    }

    public static Hsl ToHsl(Rgb color)
    {
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var lightness = (max + min) / 2;
        var delta = max - min;
        if (delta < 1e-9)
        {
            return new Hsl(0, 0, lightness);
        }

        var saturation = lightness > 0.5 ? delta / (2 - max - min) : delta / (max + min);
        var hue = max == r ? (g - b) / delta + (g < b ? 6 : 0)
            : max == g ? (b - r) / delta + 2
            : (r - g) / delta + 4;
        return new Hsl(hue * 60, saturation, lightness);
    }

    private sealed class Bucket
    {
        private long _r, _g, _b;
        private double _saturation;

        public int Count { get; private set; }

        public double AverageSaturation => _saturation / Count;

        public Rgb Average => new((byte)(_r / Count), (byte)(_g / Count), (byte)(_b / Count));

        public void Add(Rgb pixel, double saturation)
        {
            _r += pixel.R;
            _g += pixel.G;
            _b += pixel.B;
            _saturation += saturation;
            Count++;
        }
    }
}
