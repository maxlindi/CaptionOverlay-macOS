using System.Windows;

namespace CaptionOverlay.App.Overlay;

/// <summary>Where the pivot letter of a Fast Reading word sits and how it is laid out; shared by the overlay and the settings preview.</summary>
public static class PivotLayout
{
    /// <summary>Splits a word (or a group such as "of the house") into the part before the pivot, the pivot letter and the rest.</summary>
    public static (string Before, string Pivot, string After) Split(string word)
    {
        if (word.Length == 0)
        {
            return ("", "", "");
        }

        // A group ("of the house") puts the pivot in its longest word, the one the eye should rest on.
        int tokenStart = 0;
        for (int pos = 0, best = -1; pos <= word.Length; )
        {
            int end = word.IndexOf(' ', pos);
            if (end < 0)
            {
                end = word.Length;
            }
            int letters = word[pos..end].Count(char.IsLetterOrDigit);
            if (letters > best)
            {
                best = letters;
                tokenStart = pos;
            }
            pos = end + 1;
        }
        int tokenEnd = word.IndexOf(' ', tokenStart);
        string token = tokenEnd < 0 ? word[tokenStart..] : word[tokenStart..tokenEnd];
        int firstLetter = 0;
        while (firstLetter < token.Length - 1 && !char.IsLetterOrDigit(token[firstLetter]))
        {
            firstLetter++;
        }
        int core = token.Count(char.IsLetterOrDigit);
        int pivotInCore = core <= 1 ? 0 : core <= 5 ? 1 : core <= 9 ? 2 : core <= 13 ? 3 : 4;
        int pivot = tokenStart + firstLetter + Math.Min(pivotInCore, Math.Max(0, token.Length - 1 - firstLetter));
        return (word[..pivot], word[pivot].ToString(), word[(pivot + 1)..]);
    }

    public static double FontSize(double textSize, double scale) => textSize * Math.Clamp(scale <= 0 ? 1 : scale, 0.5, 3);

    /// <summary>
    /// Space around the pivot letter. Every outlined block pads its text by the outline thickness on both sides, which
    /// would leave a gap between the parts of a word: the margin takes that back, so 0 means the letters touch normally.
    /// The bottom margin lines the baseline of a larger or smaller pivot letter up with the rest (descent about 25 %).
    /// </summary>
    public static Thickness Margin(double textSize, double pivotSize, double spacing, double outline)
    {
        double gap = Math.Clamp(spacing, -20, 60) - 2 * outline;
        return new Thickness(gap, 0, gap, 0.25 * (textSize - pivotSize));
    }

    public static double RowMinHeight(double textSize, double pivotSize, double outline) =>
        Math.Max(textSize, pivotSize) * 1.4 + 2 * outline;
}
