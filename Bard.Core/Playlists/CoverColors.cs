namespace Bard.Core.Playlists;

/// <summary>
/// Bildpunkt eines (verkleinerten) Covers.
/// </summary>
public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>
/// Findet die prägenden Farben eines oder mehrerer Cover, ähnlich der Android-Bibliothek "Palette":
/// Bildpunkte werden nach Farbton gruppiert, kräftige Gruppen zählen etwas mehr als blasse.
/// Sehr dunkle, sehr helle und blasse Punkte zählen als Schwarz, Grau oder Weiß – ohne Farbton,
/// denn bei fast schwarzen Punkten ist der rechnerische Farbton nur Rauschen.
/// </summary>
public static class CoverColors
{
    private const int HueBuckets = 12;
    private const double MinSaturation = 0.18;
    private const double MinLightness = 0.12;
    private const double MaxLightness = 0.9;

    /// <summary>
    /// Bis zu <paramref name="count"/> Farben, die wichtigste zuerst.
    /// </summary>
    public static IReadOnlyList<Hsl> Dominant(IEnumerable<Rgb> pixels, int count = 3) =>
        Dominant(pixels.Select(p => (p, 1d)), count);

    /// <summary>
    /// Wie <see cref="Dominant(IEnumerable{Rgb}, int)"/>, aber mit Gewicht je Bildpunkt – z. B. für mehrere Cover,
    /// von denen eins für mehr Titel steht.
    /// </summary>
    public static IReadOnlyList<Hsl> Dominant(IEnumerable<(Rgb Pixel, double Weight)> pixels, int count = 3)
    {
        // Je Farbton ein Eimer, dazu drei für Unbuntes: dunkel, mittel, hell.
        var buckets = new Bucket[HueBuckets + 3];
        for (var i = 0; i < buckets.Length; i++)
        {
            buckets[i] = new Bucket(isChromatic: i < HueBuckets);
        }

        foreach (var (pixel, weight) in pixels)
        {
            var hsl = ToHsl(pixel);
            var index = IsChromatic(hsl)
                ? (int)(hsl.Hue / 360 * HueBuckets) % HueBuckets
                : HueBuckets + (hsl.Lightness < 0.33 ? 0 : hsl.Lightness < 0.66 ? 1 : 2);
            buckets[index].Add(pixel, hsl.Saturation, weight);
        }

        return buckets
            .Where(b => b.Weight > 0)
            // Kräftige Farben fallen etwas mehr auf, als ihre Fläche vermuten lässt – aber die Fläche zählt mehr.
            .OrderByDescending(b => b.Weight * (0.6 + 0.4 * b.AverageSaturation))
            .Take(count)
            .Select(b => b.Color)
            .ToList();
    }

    /// <summary>
    /// True, wenn die Farbe einen erkennbaren Farbton hat (nicht Schwarz, Weiß oder Grau).
    /// </summary>
    public static bool IsChromatic(Hsl color) =>
        color.Saturation >= MinSaturation && color.Lightness is > MinLightness and < MaxLightness;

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

    private sealed class Bucket(bool isChromatic)
    {
        private double _r, _g, _b, _saturation;

        public double Weight { get; private set; }

        public double AverageSaturation => isChromatic ? _saturation / Weight : 0;

        /// <summary>
        /// Durchschnittsfarbe; unbunte Eimer ohne Farbton und Sättigung.
        /// </summary>
        public Hsl Color
        {
            get
            {
                var average = ToHsl(new Rgb((byte)Math.Round(_r / Weight), (byte)Math.Round(_g / Weight), (byte)Math.Round(_b / Weight)));
                return isChromatic ? average : new Hsl(0, 0, average.Lightness);
            }
        }

        public void Add(Rgb pixel, double saturation, double weight)
        {
            _r += pixel.R * weight;
            _g += pixel.G * weight;
            _b += pixel.B * weight;
            _saturation += saturation * weight;
            Weight += weight;
        }
    }
}
