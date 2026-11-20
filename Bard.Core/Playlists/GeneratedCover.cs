namespace Bard.Core.Playlists;

/// <summary>
/// Welches automatische Cover eine Playlist zeigt.
/// </summary>
public enum PlaylistCoverStyle
{
    /// <summary>
    /// Cover zufällig gewählter Alben aus der Playlist (siehe <see cref="PlaylistCovers"/>).
    /// </summary>
    Mosaic = 0,

    /// <summary>
    /// Aus dem Namen berechnete Grafik (siehe <see cref="GeneratedCover"/>).
    /// </summary>
    Generated = 1,
}

/// <summary>
/// Farbe als Farbton (0–360), Sättigung und Helligkeit (0–1).
/// </summary>
public readonly record struct Hsl(double Hue, double Saturation, double Lightness);

/// <summary>
/// Weicher Farbfleck auf dem Cover. Lage und Radius relativ zur Kantenlänge (0–1).
/// </summary>
public sealed record CoverBlob(double X, double Y, double Radius, Hsl Color);

/// <summary>
/// Bauplan eines Titelbilds: Verlauf von <see cref="From"/> (oben links) nach <see cref="To"/> (unten rechts),
/// darüber weiche Farbflecken. Gezeichnet wird in der App.
/// </summary>
public sealed record GeneratedCoverSpec(Hsl From, Hsl To, IReadOnlyList<CoverBlob> Blobs);

/// <summary>
/// Berechnet aus dem Playlist-Namen ein Titelbild. Derselbe Name mit derselben Variante ergibt immer dasselbe Bild –
/// auch nach einem Neustart (deshalb ein eigener Hash statt <see cref="string.GetHashCode()"/>, der je Prozess anders ist).
/// </summary>
public static class GeneratedCover
{
    /// <param name="palette">
    /// Prägende Farben der Album-Cover aus der Playlist (siehe <see cref="CoverColors"/>). Sind welche da, stammen
    /// Verlauf und Farbflecken daraus; die Anordnung bestimmt weiter der Name. Ohne Palette auch die Farben.
    /// </param>
    public static GeneratedCoverSpec Create(string name, int variant = 0, IReadOnlyList<Hsl>? palette = null)
    {
        var random = new Random(StableHash($"{name.Trim().ToUpperInvariant()}#{variant}"));
        if (palette is { Count: > 0 })
        {
            return FromPalette(random, palette);
        }

        // Zwei benachbarte Farbtöne für den Verlauf, mittlere Helligkeit, damit weiße Schrift gut lesbar bleibt.
        var hue = random.NextDouble() * 360;
        var shift = 35 + random.NextDouble() * 55;
        var from = new Hsl(hue, 0.55 + random.NextDouble() * 0.2, 0.42 + random.NextDouble() * 0.08);
        var to = new Hsl(Wrap(hue + shift), 0.55 + random.NextDouble() * 0.2, 0.30 + random.NextDouble() * 0.08);

        var blobs = new List<CoverBlob>();
        var count = 3 + random.Next(2);
        for (var i = 0; i < count; i++)
        {
            // Akzente teils im Ton des Verlaufs, teils als Gegenfarbe.
            var blobHue = Wrap(hue + (random.NextDouble() < 0.35 ? 150 + random.NextDouble() * 60 : random.NextDouble() * shift * 1.5));
            blobs.Add(new CoverBlob(
                X: random.NextDouble(),
                Y: random.NextDouble() * 0.8,
                Radius: 0.3 + random.NextDouble() * 0.35,
                Color: new Hsl(blobHue, 0.65 + random.NextDouble() * 0.25, 0.5 + random.NextDouble() * 0.15)));
        }

        return new GeneratedCoverSpec(from, to, blobs);
    }

    /// <summary>
    /// Verlauf aus den ersten beiden (häufigsten) Farben, Flecken bevorzugt aus den häufigen Farben – so überwiegt im Bild,
    /// was in der Playlist überwiegt. Die kräftigste echte Farbe bekommt immer einen Akzent, damit eine schwarz-weiße
    /// Playlist mit einem roten Cover nicht ganz grau wird. Die Helligkeit wird begrenzt, damit die weiße Schrift
    /// lesbar bleibt – Weiß wird zu Hellgrau, Schwarz zu Dunkelgrau.
    /// </summary>
    private static GeneratedCoverSpec FromPalette(Random random, IReadOnlyList<Hsl> palette)
    {
        // Gemittelte Cover-Farben wirken matt: echte Farben kräftiger machen; Schwarz, Weiß und Grau bleiben, wie sie sind.
        palette = palette.Select(c => CoverColors.IsChromatic(c) ? c with { Saturation = Math.Max(c.Saturation, 0.6) } : c).ToList();

        var first = palette[0];
        var second = palette.Count > 1 ? palette[1] : first with { Hue = Wrap(first.Hue + 25) };
        var from = WithLightness(first, 0.30, 0.48);
        var to = WithLightness(second, 0.16, 0.32);

        var blobs = new List<CoverBlob>();
        var count = 3 + random.Next(2);
        var accent = palette.FirstOrDefault(CoverColors.IsChromatic);
        for (var i = 0; i < count; i++)
        {
            var color = i == 0 && CoverColors.IsChromatic(accent) ? accent : palette[WeightedIndex(random, palette.Count)];
            blobs.Add(new CoverBlob(
                X: random.NextDouble(),
                Y: random.NextDouble() * 0.8,
                // Der Akzent etwas kleiner, damit er nicht das ganze Bild einfärbt.
                Radius: (i == 0 ? 0.22 : 0.3) + random.NextDouble() * 0.3,
                Color: WithLightness(color with { Saturation = Math.Min(1, color.Saturation * 1.15) }, 0.38, 0.66)));
        }

        return new GeneratedCoverSpec(from, to, blobs);
    }

    /// <summary>
    /// Zufälliger Index, vordere (häufigere) Farben öfter: Gewicht 1, 1/2, 1/3 …
    /// </summary>
    private static int WeightedIndex(Random random, int count)
    {
        var total = Enumerable.Range(1, count).Sum(i => 1d / i);
        var pick = random.NextDouble() * total;
        for (var i = 0; i < count; i++)
        {
            pick -= 1d / (i + 1);
            if (pick <= 0)
            {
                return i;
            }
        }

        return count - 1;
    }

    private static Hsl WithLightness(Hsl color, double min, double max) =>
        color with { Lightness = Math.Clamp(color.Lightness, min, max) };

    /// <summary>
    /// FNV-1a: einfach und über Prozesse und Geräte hinweg gleich.
    /// </summary>
    public static int StableHash(string text)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var c in text)
            {
                hash = (hash ^ c) * 16777619u;
            }

            return (int)hash;
        }
    }

    private static double Wrap(double hue) => ((hue % 360) + 360) % 360;
}
