using Android.Graphics;
using Bard.Core.Downloads;

namespace Bard.App.Downloads;

/// <summary>
/// Wandelt Bilder (z. B. WebP vom Server) über Android in JPEG um.
/// </summary>
public sealed class AndroidImageConverter : IImageConverter
{
    public byte[]? ToJpeg(byte[] image)
    {
        using var bitmap = BitmapFactory.DecodeByteArray(image, 0, image.Length);
        if (bitmap is null)
        {
            return null;
        }

        using var stream = new MemoryStream();
        bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 90, stream);
        return stream.ToArray();
    }
}
