using Bard.Core.Playlists;

namespace Bard.App.Services;

/// <summary>
/// Liest die Bildpunkte eines Covers, stark verkleinert – für die Farbauswahl reichen ein paar hundert Punkte.
/// </summary>
public static class CoverPixels
{
	private const int SampleSize = 24;

	/// <summary>
	/// Leer, wenn sich das Bild nicht lesen lässt (oder auf Plattformen ohne Umsetzung).
	/// </summary>
	public static IReadOnlyList<Rgb> Read(byte[] image)
	{
#if ANDROID
		using var bitmap = Android.Graphics.BitmapFactory.DecodeByteArray(image, 0, image.Length);
		if (bitmap is null)
		{
			return [];
		}

		using var small = Android.Graphics.Bitmap.CreateScaledBitmap(bitmap, SampleSize, SampleSize, filter: true);
		var colors = new int[SampleSize * SampleSize];
		small.GetPixels(colors, 0, SampleSize, 0, 0, SampleSize, SampleSize);
		return colors.Select(c => new Rgb((byte)(c >> 16), (byte)(c >> 8), (byte)c)).ToList();
#else
		return [];
#endif
	}
}
