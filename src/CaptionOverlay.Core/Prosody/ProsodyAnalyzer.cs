namespace CaptionOverlay.Core.Prosody;

/// <summary>How one word was spoken, relative to how this speaker usually talks.</summary>
/// <param name="PauseBeforeMs">Silence before the word in milliseconds (0 = spoken straight after the previous word).</param>
/// <param name="Emphasis">-1 (much quieter than usual) … 0 (usual) … +1 (much louder / stressed).</param>
/// <param name="Pitch">Voice pitch over the word's voiced frames, relative to the sentence (-1 lower … +1 higher, NaN = no clear pitch); null if unknown.</param>
public sealed record WordCue(double PauseBeforeMs, double Emphasis, float[]? Pitch = null);

/// <summary>Loudness and pause measured for one word (before it is compared with the speaker's usual level).</summary>
/// <param name="PitchSt">Voice pitch in semitones (re 100 Hz) for each voiced frame of the word; NaN where no clear pitch.</param>
public sealed record WordProsody(double PauseBeforeMs, double LoudnessDb, double[]? PitchSt = null);

/// <summary>
/// Reads pauses and loudness out of the audio of an utterance and assigns them to its words. The recogniser gives no
/// word times, so the words are spread over the time the speaker was actually talking (in proportion to their length)
/// and each silence is attached to the word boundary it is closest to, preferring boundaries after punctuation.
/// </summary>
public static class ProsodyAnalyzer
{
    public const int SampleRate = 16000;
    private const int FrameSamples = SampleRate / 50; // 20 ms
    private const double FrameMs = 20;

    /// <summary>Silences shorter than this (140 ms) are the gaps inside words and between quick words, not pauses.</summary>
    private const int MinGapFrames = 7;

    /// <summary>Per word, or null if the audio has no usable structure (silence, constant noise, no words).</summary>
    public static WordProsody[]? Analyze(ReadOnlySpan<float> samples, IReadOnlyList<string> words)
    {
        int frames = samples.Length / FrameSamples;
        if (frames < 10 || words.Count == 0)
        {
            return null;
        }

        var db = new double[frames];
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            foreach (float s in samples.Slice(f * FrameSamples, FrameSamples))
            {
                sum += s * s;
            }
            db[f] = 20 * Math.Log10(Math.Sqrt(sum / FrameSamples) + 1e-6);
        }

        var sorted = (double[])db.Clone();
        Array.Sort(sorted);
        double floor = sorted[(int)(frames * 0.10)];
        double peak = sorted[Math.Min(frames - 1, (int)(frames * 0.90))];
        if (peak - floor < 6)
        {
            return null; // no difference between speech and silence to work with
        }
        double threshold = floor + 0.4 * (peak - floor);

        var voiced = new bool[frames];
        for (int f = 0; f < frames; f++)
        {
            voiced[f] = db[f] > threshold;
        }
        RemoveShortRuns(voiced, wanted: true, maxLength: 1);   // clicks
        RemoveShortRuns(voiced, wanted: false, maxLength: MinGapFrames - 1); // stops inside words

        int first = Array.IndexOf(voiced, true);
        int last = Array.LastIndexOf(voiced, true);
        if (first < 0)
        {
            return null;
        }

        // Voiced frames in order, and the silences between them (with the number of voiced frames before each).
        var voicedFrames = new List<int>();
        var gaps = new List<(int VoicedBefore, int Frames)>();
        for (int f = first; f <= last; f++)
        {
            if (voiced[f])
            {
                voicedFrames.Add(f);
                continue;
            }
            int start = f;
            while (f <= last && !voiced[f])
            {
                f++;
            }
            gaps.Add((voicedFrames.Count, f - start));
            f--;
        }
        int total = voicedFrames.Count;
        if (total < words.Count)
        {
            return null; // fewer voiced frames than words: nothing sensible to assign
        }

        // Word boundaries on the voiced timeline, in proportion to the length of the words.
        var weight = words.Select(w => (double)Math.Max(1, w.Count(char.IsLetterOrDigit))).ToArray();
        double weightSum = weight.Sum();
        var bounds = new int[words.Count + 1];
        double cum = 0;
        for (int k = 1; k <= words.Count; k++)
        {
            cum += weight[k - 1];
            bounds[k] = k == words.Count ? total : (int)Math.Round(total * cum / weightSum);
        }

        var pause = new double[words.Count];
        foreach (var (voicedBefore, gapFrames) in gaps)
        {
            int best = -1;
            double bestCost = double.MaxValue;
            for (int k = 1; k < words.Count; k++)
            {
                double cost = Math.Abs(bounds[k] - voicedBefore) * (EndsPhrase(words[k - 1]) ? 0.5 : 1);
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = k;
                }
            }
            if (best > 0)
            {
                pause[best] += gapFrames * FrameMs;
            }
        }

        var hz = PitchTracker.Track(samples, voicedFrames);
        var result = new WordProsody[words.Count];
        for (int k = 0; k < words.Count; k++)
        {
            int from = bounds[k];
            int to = Math.Max(bounds[k + 1], from + 1);
            var loud = new List<double>(to - from);
            var pitch = new List<double>(to - from);
            for (int i = from; i < Math.Min(to, total); i++)
            {
                loud.Add(db[voicedFrames[i]]);
                pitch.Add(double.IsNaN(hz[i]) ? double.NaN : PitchTracker.ToSemitones(hz[i]));
            }
            result[k] = new WordProsody(pause[k], loud.Count == 0 ? floor : TopHalfMean(loud), pitch.ToArray());
        }
        return result;
    }

    /// <summary>The loud half of the frames: the vowel peaks decide how loud a word sounds, not the quiet edges.</summary>
    private static double TopHalfMean(List<double> values)
    {
        values.Sort();
        int skip = values.Count / 2;
        return values.Skip(skip).Average();
    }

    private static bool EndsPhrase(string word) => word.Length > 0 && word[^1] is '.' or ',' or ';' or ':' or '!' or '?' or '…' or '–' or '—';

    /// <summary>Flips runs of <paramref name="wanted"/> that are at most <paramref name="maxLength"/> long to the opposite value.</summary>
    private static void RemoveShortRuns(bool[] flags, bool wanted, int maxLength)
    {
        for (int i = 0; i < flags.Length; i++)
        {
            if (flags[i] != wanted)
            {
                continue;
            }
            int j = i;
            while (j < flags.Length && flags[j] == wanted)
            {
                j++;
            }
            // Only runs with the opposite value on both sides are "inside": leading and trailing runs stay.
            if (j - i <= maxLength && i > 0 && j < flags.Length)
            {
                for (int k = i; k < j; k++)
                {
                    flags[k] = !wanted;
                }
            }
            i = j - 1;
        }
    }
}
