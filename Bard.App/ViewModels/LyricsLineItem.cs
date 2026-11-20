using Bard.Core.Lyrics;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Bard.App.ViewModels;

/// <summary>
/// Eine Zeile im Songtext auf der Player-Seite. Bei synchronisierten Texten ist die gerade gesungene Zeile hervorgehoben,
/// die übrigen sind abgeblendet; reiner Text erscheint ganz normal.
/// </summary>
public partial class LyricsLineItem(LyricsLine line, bool isSynced) : ObservableObject
{
	/// <summary>
	/// Leere Zeilen in synchronisierten Texten markieren instrumentale Stellen.
	/// </summary>
	public string Text { get; } = isSynced && string.IsNullOrWhiteSpace(line.Text) ? "♪" : line.Text;

	public TimeSpan? Start { get; } = line.Start;

	[ObservableProperty]
	[NotifyPropertyChangedFor(nameof(IsDimmed))]
	public partial bool IsCurrent { get; set; }

	public bool IsDimmed => isSynced && !IsCurrent;
}
