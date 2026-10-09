namespace CaptionOverlay.Core.Prosody;

/// <summary>
/// Turns the measured loudness of words into emphasis: how much louder or quieter a word is than the rest of its
/// sentence (the stress) and than this speaker's usual level (which the tracker learns from finished utterances).
/// Thread-safe.
/// </summary>
public sealed class ProsodyTracker
{
    /// <summary>Loudness difference (dB) that counts as full emphasis, against the usual level and within the sentence.</summary>
    private const double UsualRangeDb = 9;
    private const double SentenceRangeDb = 6;

    private readonly Lock _gate = new();
    private double _usualDb = double.NaN;

    /// <param name="samples">16 kHz mono audio of the utterance (so far).</param>
    /// <param name="text">The caption text; cues are given per word, split at white space.</param>
    /// <param name="learn">Finished utterance: remember its level as the speaker's usual level.</param>
    /// <returns>One cue per word, or null if the audio cannot be analysed.</returns>
    public IReadOnlyList<WordCue>? Analyze(ReadOnlySpan<float> samples, string text, bool learn)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var measured = ProsodyAnalyzer.Analyze(samples, words);
        if (measured is null)
        {
            return null;
        }

        var sorted = measured.Select(m => m.LoudnessDb).Order().ToArray();
        double sentenceDb = sorted[sorted.Length / 2];
        double usual;
        lock (_gate)
        {
            usual = double.IsNaN(_usualDb) ? sentenceDb : _usualDb;
            if (learn)
            {
                _usualDb = double.IsNaN(_usualDb) ? sentenceDb : 0.85 * _usualDb + 0.15 * sentenceDb;
            }
        }

        // Pitch relative to the median pitch of the sentence: 4 semitones up or down is full scale.
        var allPitch = measured.Where(m => m.PitchSt is not null).SelectMany(m => m.PitchSt!).Where(double.IsFinite).Order().ToArray();
        double pitchRef = allPitch.Length >= 5 ? allPitch[allPitch.Length / 2] : double.NaN;

        var cues = new WordCue[words.Length];
        for (int i = 0; i < cues.Length; i++)
        {
            double stress = 0.35 * (measured[i].LoudnessDb - usual) / UsualRangeDb + 0.65 * (measured[i].LoudnessDb - sentenceDb) / SentenceRangeDb;
            // The silence before the first word is long over when the word appears; only pauses inside the text count.
            float[]? pitch = double.IsNaN(pitchRef) || measured[i].PitchSt is not { } st
                ? null
                : st.Select(v => double.IsFinite(v) ? (float)Math.Clamp((v - pitchRef) / 4, -1, 1) : float.NaN).ToArray();
            cues[i] = new WordCue(i == 0 ? 0 : measured[i].PauseBeforeMs, Math.Clamp(stress, -1, 1), pitch);
        }
        return cues;
    }
}
