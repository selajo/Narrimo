using Android.Graphics;
using Android.Media;
using Bard.Core.Downloads;

namespace Bard.App.Downloads;

/// <summary>
/// Wandelt Bilder (z. B. WebP vom Server) über Android in JPEG um.
/// </summary>
public sealed class AndroidImageConverter : IImageConverter
{
    private const int JpegQuality = 90;

    public byte[]? ToJpeg(byte[] image)
    {
        using var bitmap = BitmapFactory.DecodeByteArray(image, 0, image.Length);
        return bitmap is null ? null : Compress(bitmap);
    }

    public CoverImage? ToCover(byte[] image, int maxSize)
    {
        var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeByteArray(image, 0, image.Length, bounds);
        var longest = Math.Max(bounds.OutWidth, bounds.OutHeight);
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0)
        {
            return null;
        }

        // Kleine, aufrechte JPEG/PNG unverändert übernehmen.
        var rotation = Rotation(image);
        if (rotation == 0 && longest <= maxSize && CoverImage.EmbeddableMimeType(image) is { } mimeType)
        {
            return new CoverImage(image, mimeType);
        }

        // Große Fotos schon beim Lesen in Zweierpotenzen verkleinern, damit sie nicht ganz in den Speicher müssen.
        var sample = 1;
        while (longest / (sample * 2) >= maxSize)
        {
            sample *= 2;
        }

        using var decoded = BitmapFactory.DecodeByteArray(image, 0, image.Length, new BitmapFactory.Options { InSampleSize = sample });
        if (decoded is null)
        {
            return null;
        }

        var scale = Math.Min(1f, (float)maxSize / Math.Max(decoded.Width, decoded.Height));
        using var matrix = new Matrix();
        matrix.PostScale(scale, scale);
        matrix.PostRotate(rotation);
        using var cover = Bitmap.CreateBitmap(decoded, 0, 0, decoded.Width, decoded.Height, matrix, true);
        return new CoverImage(Compress(cover), "image/jpeg");
    }

    /// <summary>
    /// Handyfotos sind oft quer gespeichert und tragen die Drehung nur als EXIF-Angabe; Android beachtet die beim Lesen nicht.
    /// </summary>
    private static int Rotation(byte[] image)
    {
        try
        {
            using var exif = new ExifInterface(new MemoryStream(image));
            return exif.GetAttributeInt(ExifInterface.TagOrientation, (int)Android.Media.Orientation.Normal) switch
            {
                (int)Android.Media.Orientation.Rotate90 => 90,
                (int)Android.Media.Orientation.Rotate180 => 180,
                (int)Android.Media.Orientation.Rotate270 => 270,
                _ => 0,
            };
        }
        catch (Exception)
        {
            // PNG, WebP ohne EXIF oder unlesbar: nicht drehen.
            return 0;
        }
    }

    private static byte[] Compress(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Compress(Bitmap.CompressFormat.Jpeg!, JpegQuality, stream);
        return stream.ToArray();
    }
}
