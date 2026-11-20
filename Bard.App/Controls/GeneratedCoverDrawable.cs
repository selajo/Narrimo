using Bard.Core.Playlists;

namespace Bard.App.Controls;

/// <summary>
/// Zeichnet ein Titelbild nach dem Bauplan aus <see cref="GeneratedCover"/>: Farbverlauf, weiche Farbflecken,
/// unten abgedunkelt und darauf der Name. Kleine Kacheln zeigen statt des Namens nur die Anfangsbuchstaben.
/// </summary>
public sealed class GeneratedCoverDrawable(GeneratedCoverSpec spec, string title) : IDrawable
{
	/// <summary>
	/// Darunter (in dp) passt der ganze Name nicht lesbar hinein.
	/// </summary>
	private const float FullTitleMinSize = 100;

	public void Draw(ICanvas canvas, RectF rect)
	{
		if (rect.Width <= 0 || rect.Height <= 0)
		{
			return;
		}

		canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, ToColor(spec.From)), new PaintGradientStop(1, ToColor(spec.To))], new Point(0, 0), new Point(1, 1)), rect);
		canvas.FillRectangle(rect);

		var size = Math.Min(rect.Width, rect.Height);
		foreach (var blob in spec.Blobs)
		{
			var radius = (float)(blob.Radius * size);
			var center = new PointF(rect.X + (float)(blob.X * rect.Width), rect.Y + (float)(blob.Y * rect.Height));
			var bounds = new RectF(center.X - radius, center.Y - radius, radius * 2, radius * 2);
			canvas.SetFillPaint(
				new RadialGradientPaint(
					[new PaintGradientStop(0, ToColor(blob.Color, 0.85f)), new PaintGradientStop(1, ToColor(blob.Color, 0))],
					new Point(0.5, 0.5),
					0.5),
				bounds);
			canvas.FillEllipse(bounds);
		}

		// Unten abdunkeln, damit die weiße Schrift auf jeder Farbe lesbar ist.
		var shade = new RectF(rect.X, rect.Y + rect.Height * 0.4f, rect.Width, rect.Height * 0.6f);
		canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, Colors.Black.WithAlpha(0)), new PaintGradientStop(1, Colors.Black.WithAlpha(0.45f))], new Point(0, 0), new Point(0, 1)), shade);
		canvas.FillRectangle(shade);

		DrawTitle(canvas, rect, size);
	}

	private void DrawTitle(ICanvas canvas, RectF rect, float size)
	{
		var text = size >= FullTitleMinSize ? title.Trim() : Initials(title);
		if (text.Length == 0)
		{
			return;
		}

		var padding = size * 0.08f;
		canvas.FontColor = Colors.White;
		canvas.Font = new Microsoft.Maui.Graphics.Font("OpenSansSemibold", 600);
		canvas.FontSize = size >= FullTitleMinSize ? size * 0.13f : size * 0.36f;
		canvas.DrawString(
			text,
			rect.X + padding,
			rect.Y + padding,
			rect.Width - 2 * padding,
			rect.Height - 2 * padding,
			HorizontalAlignment.Left,
			VerticalAlignment.Bottom,
			TextFlow.ClipBounds);
	}

	/// <summary>
	/// "Metal Queens" → "MQ", "Sommer" → "S".
	/// </summary>
	internal static string Initials(string title) =>
		string.Concat(title.Split(' ', StringSplitOptions.RemoveEmptyEntries)
			.Select(word => word.FirstOrDefault(char.IsLetterOrDigit))
			.Where(c => c != default)
			.Take(2)
			.Select(char.ToUpper));

	private static Color ToColor(Hsl color, float alpha = 1) =>
		Color.FromHsla(color.Hue / 360, color.Saturation, color.Lightness, alpha);
}
