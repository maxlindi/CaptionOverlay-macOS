using CaptionOverlay.Core.Prosody;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// The macOS Dock effect on the letters of a caption row: the letters are the icons, the voice pitch is the mouse.
/// Each letter gets the pitch of the moment it was spoken (relative to the sentence), and a bell curve over the neighbouring
/// letters smooths it, so higher tones swell up smoothly out of the row and lower ones sink back, like icons around the pointer.
/// </summary>
public static class DockLetters
{
    private const double Sigma = 1.3;     // width of the bell curve in letters
    private const int Radius = 4;
    private const double Grow = 0.6;      // scale added at the highest pitch
    private const double Shrink = 0.2;    // scale removed at the lowest pitch

    /// <summary>One scale factor per character of <paramref name="rowText"/> (words separated by single spaces); null if no word has a pitch.</summary>
    public static IReadOnlyList<double>? Scales(string rowText, int firstWord, IReadOnlyList<WordCue>? cues, double strength)
    {
        if (cues is null || rowText.Length == 0)
        {
            return null;
        }

        var raw = new double[rowText.Length];
        Array.Fill(raw, double.NaN);
        bool any = false;
        for (int pos = 0, k = 0; pos < rowText.Length; k++)
        {
            int end = rowText.IndexOf(' ', pos);
            if (end < 0)
            {
                end = rowText.Length;
            }
            int index = firstWord + k;
            if (end > pos && index < cues.Count && cues[index].Pitch is { Length: > 0 } pitch)
            {
                int n = end - pos;
                for (int i = 0; i < n; i++)
                {
                    // Letter i covers the slice of the word's voiced frames it was spoken in.
                    int from = i * pitch.Length / n;
                    int to = Math.Max(from + 1, (i + 1) * pitch.Length / n);
                    double sum = 0;
                    int count = 0;
                    for (int j = from; j < Math.Min(to, pitch.Length); j++)
                    {
                        if (!float.IsNaN(pitch[j]))
                        {
                            sum += pitch[j];
                            count++;
                        }
                    }
                    if (count > 0)
                    {
                        raw[pos + i] = sum / count;
                        any = true;
                    }
                }
            }
            pos = end + 1;
        }
        if (!any)
        {
            return null;
        }

        FillGaps(raw);

        var scales = new double[raw.Length];
        for (int i = 0; i < raw.Length; i++)
        {
            double sum = 0, weights = 0;
            for (int d = -Radius; d <= Radius; d++)
            {
                int j = i + d;
                if (j < 0 || j >= raw.Length)
                {
                    continue;
                }
                double w = Math.Exp(-d * d / (2 * Sigma * Sigma));
                sum += w * raw[j];
                weights += w;
            }
            double v = Math.Clamp(sum / weights * strength, -1, 1);
            scales[i] = rowText[i] == ' ' ? 1 : 1 + (v >= 0 ? Grow * v : Shrink * v);
        }
        return scales;
    }

    /// <summary>Letters without a pitch (spaces, unvoiced sounds) take the value of their neighbours; before the first and after the last known letter, 0.</summary>
    private static void FillGaps(double[] v)
    {
        int last = -1;
        for (int i = 0; i < v.Length; i++)
        {
            if (double.IsNaN(v[i]))
            {
                continue;
            }
            for (int g = last + 1; g < i; g++)
            {
                v[g] = last < 0 ? 0 : v[last] + (v[i] - v[last]) * (g - last) / (i - last);
            }
            last = i;
        }
        for (int g = last + 1; g < v.Length; g++)
        {
            v[g] = 0;
        }
    }
}
