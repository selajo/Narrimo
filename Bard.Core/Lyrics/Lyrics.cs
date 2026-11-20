using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Bard.Core.Lyrics;

/// <summary>
/// Eine Zeile des Songtexts. <see cref="Start"/> ist nur bei synchronisierten Texten gesetzt.
/// </summary>
public sealed record LyricsLine(TimeSpan? Start, string Text);

/// <summary>
/// Songtext eines Titels – synchronisiert (jede Zeile mit Startzeit, aufsteigend sortiert) oder als reiner Text.
/// </summary>
public sealed partial record SongLyrics(IReadOnlyList<LyricsLine> Lines)
{
    public bool IsSynced => Lines.Count > 0 && Lines.All(l => l.Start is not null);

    /// <summary>
    /// Index der Zeile, die bei <paramref name="position"/> gesungen wird; -1 vor der ersten Zeile oder bei reinem Text.
    /// </summary>
    public int LineIndexAt(TimeSpan position)
    {
        if (!IsSynced)
        {
            return -1;
        }

        var index = -1;
        for (var i = 0; i < Lines.Count && Lines[i].Start <= position; i++)
        {
            index = i;
        }

        return index;
    }

    /// <summary>
    /// Synchronisiert als LRC ("[01:02.34]Text"), sonst der reine Text – so lässt er sich speichern
    /// und mit <see cref="Parse"/> wieder einlesen.
    /// </summary>
    public string ToText()
    {
        if (!IsSynced)
        {
            return string.Join('\n', Lines.Select(l => l.Text));
        }

        var text = new StringBuilder();
        foreach (var line in Lines)
        {
            var start = line.Start!.Value;
            text.Append(CultureInfo.InvariantCulture, $"[{(int)start.TotalMinutes:00}:{start.Seconds:00}.{start.Milliseconds / 10:00}]")
                .Append(line.Text)
                .Append('\n');
        }

        return text.ToString().TrimEnd('\n');
    }

    /// <summary>
    /// Liest LRC ("[mm:ss.xx]Text", auch mehrere Zeitmarken je Zeile und "[offset:±ms]") oder reinen Text.
    /// Null, wenn der Text leer ist.
    /// </summary>
    public static SongLyrics? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var rawLines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var synced = new List<LyricsLine>();
        var offset = TimeSpan.Zero;
        var timedLines = 0;

        foreach (var raw in rawLines)
        {
            var line = raw.Trim();
            if (OffsetTag().Match(line) is { Success: true } offsetMatch)
            {
                offset = TimeSpan.FromMilliseconds(int.Parse(offsetMatch.Groups[1].Value, CultureInfo.InvariantCulture));
                continue;
            }

            var stamps = new List<TimeSpan>();
            var rest = line;
            while (TimeStamp().Match(rest) is { Success: true } match)
            {
                stamps.Add(ToTime(match));
                rest = rest[match.Length..];
            }

            if (stamps.Count == 0)
            {
                continue;
            }

            timedLines++;
            // Erweitertes LRC hat zusätzlich Zeitmarken je Wort ("<00:12.34>"); die braucht es hier nicht.
            var lineText = WordStamp().Replace(rest, "").Trim();
            synced.AddRange(stamps.Select(s => new LyricsLine(s, lineText)));
        }

        if (timedLines > 0)
        {
            // Positiver Offset heißt im LRC-Format: Text kommt früher.
            var lines = synced
                .Select(l => l with { Start = l.Start - offset < TimeSpan.Zero ? TimeSpan.Zero : l.Start - offset })
                .OrderBy(l => l.Start)
                .ToList();
            return new SongLyrics(lines);
        }

        // Reiner Text: führende und abschließende Leerzeilen weg, Leerzeilen zwischen Strophen bleiben.
        var plain = rawLines.Select(l => l.TrimEnd()).ToList();
        while (plain.Count > 0 && plain[^1].Length == 0)
        {
            plain.RemoveAt(plain.Count - 1);
        }

        var first = plain.FindIndex(l => l.Length > 0);
        return first < 0 ? null : new SongLyrics(plain.Skip(first).Select(l => new LyricsLine(null, l)).ToList());
    }

    private static TimeSpan ToTime(Match match)
    {
        var minutes = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        var seconds = int.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture);
        var fraction = match.Groups["f"].Success ? match.Groups["f"].Value : "";
        // ".5" = 500 ms, ".25" = 250 ms, ".123" = 123 ms
        var milliseconds = fraction.Length == 0 ? 0 : int.Parse(fraction.PadRight(3, '0')[..3], CultureInfo.InvariantCulture);
        return new TimeSpan(0, 0, minutes, seconds, milliseconds);
    }

    [GeneratedRegex(@"^\[(?<m>\d{1,3}):(?<s>\d{1,2})(?:[.:](?<f>\d{1,3}))?\]")]
    private static partial Regex TimeStamp();

    [GeneratedRegex(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>")]
    private static partial Regex WordStamp();

    [GeneratedRegex(@"^\[offset:\s*([+-]?\d+)\s*\]$", RegexOptions.IgnoreCase)]
    private static partial Regex OffsetTag();
}
