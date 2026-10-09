using CaptionOverlay.Core.Prosody;

namespace CaptionOverlay.App.Overlay;

/// <summary>Where the Fast Reading cursor is relative to a word of a caption row: not reached yet, read, or being read now.</summary>
public enum WordState
{
    Unread,
    Read,
    Current,
}

/// <summary>Style of one word inside a caption row (character range of the row text).</summary>
/// <param name="Emphasis">-1 (quiet) … +1 (loud), already scaled by the sensitivity setting.</param>
/// <param name="PivotIndex">Index of the pivot letter within the range (current word only), else -1.</param>
public readonly record struct TextRunStyle(int Start, int Length, WordState State, double Emphasis, int PivotIndex);

/// <summary>
/// Combined mode: Fast Reading happens inside the caption. The caption shows the whole sentence; the word being read
/// is marked (pill behind it, red pivot letter), words not read yet are dimmed, and how a word was spoken shows in the
/// word itself (loud: larger, bold, yellow; quiet: smaller, dim blue) with speech pauses as dots in front of the word.
/// Shared by the overlay and the settings preview.
/// </summary>
public static class InlineWords
{
    private const char Glue = ' ';

    /// <summary>The caption text of one word: with dots in front of it if the speaker paused before it. Glued with no-break spaces, so a row split never separates them.</summary>
    public static string Token(string word, WordCue? cue, bool showPauses) =>
        showPauses && cue is { } c && c.PauseBeforeMs >= WordEffects.PauseBeatMinMs
            ? WordEffects.PauseDots(c.PauseBeforeMs).Replace(' ', Glue) + Glue + word
            : word;

    /// <summary>
    /// Styles for the words of a row. <paramref name="rowText"/> is the row (tokens separated by single spaces),
    /// <paramref name="firstWord"/> the index of its first word in the utterance, <paramref name="styleOf"/> gives state and emphasis of a word index.
    /// </summary>
    public static IReadOnlyList<TextRunStyle> Runs(string rowText, int firstWord, Func<int, (WordState State, double Emphasis)> styleOf)
    {
        var tokens = new List<(int Start, int Length, WordState State, double Emphasis)>();
        for (int pos = 0, k = 0; pos < rowText.Length; k++)
        {
            int end = rowText.IndexOf(' ', pos);
            if (end < 0)
            {
                end = rowText.Length;
            }
            if (end > pos)
            {
                var (state, emphasis) = styleOf(firstWord + k);
                tokens.Add((pos, end - pos, state, emphasis));
            }
            pos = end + 1;
        }

        // The current word (or group of words read together) carries the pivot letter, in its longest word.
        var pivots = new Dictionary<int, int>();
        int groupFrom = tokens.FindIndex(t => t.State == WordState.Current);
        if (groupFrom >= 0)
        {
            int groupTo = groupFrom;
            while (groupTo + 1 < tokens.Count && tokens[groupTo + 1].State == WordState.Current)
            {
                groupTo++;
            }
            var cores = new List<(int Offset, string Text)>();
            for (int i = groupFrom; i <= groupTo; i++)
            {
                string token = rowText.Substring(tokens[i].Start, tokens[i].Length);
                int prefix = 0;
                while (prefix < token.Length - 1 && (token[prefix] == '•' || token[prefix] == Glue))
                {
                    prefix++;
                }
                cores.Add((prefix, token[prefix..]));
            }
            string group = string.Join(' ', cores.Select(c => c.Text));
            int pivot = PivotLayout.Split(group).Before.Length;
            int walked = 0;
            for (int i = 0; i < cores.Count; i++)
            {
                if (pivot < walked + cores[i].Text.Length)
                {
                    pivots[groupFrom + i] = cores[i].Offset + pivot - walked;
                    break;
                }
                walked += cores[i].Text.Length + 1;
            }
        }

        var runs = new List<TextRunStyle>(tokens.Count);
        for (int i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i];
            runs.Add(new TextRunStyle(t.Start, t.Length, t.State, t.Emphasis, pivots.GetValueOrDefault(i, -1)));
        }
        return runs;
    }
}
