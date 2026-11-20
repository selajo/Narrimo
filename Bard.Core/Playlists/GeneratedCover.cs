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
    public static GeneratedCoverSpec Create(string name, int variant = 0)
    {
        var random = new Random(StableHash($"{name.Trim().ToUpperInvariant()}#{variant}"));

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
