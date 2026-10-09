using CaptionOverlay.Core.Prosody;

namespace CaptionOverlay.Core.Tests;

public sealed class ProsodyTests
{
    private const int Rate = ProsodyAnalyzer.SampleRate;

    /// <summary>Four equally long "words" (tone bursts) with the given loudness; <paramref name="gapAfter"/> seconds of silence after a word.</summary>
    private static float[] Speech(double[] amplitude, double[] gapAfter, double burstSec = 0.3)
    {
        var rng = new Random(1);
        var samples = new List<float>();
        void Silence(double sec)
        {
            for (int i = 0; i < (int)(sec * Rate); i++)
            {
                samples.Add((float)(rng.NextDouble() - 0.5) * 0.0004f);
            }
        }
        Silence(0.2);
        for (int w = 0; w < amplitude.Length; w++)
        {
            for (int i = 0; i < (int)(burstSec * Rate); i++)
            {
                samples.Add((float)(amplitude[w] * Math.Sin(2 * Math.PI * 180 * i / Rate)));
            }
            Silence(gapAfter[w]);
        }
        return [.. samples];
    }

    [Fact]
    public void Finds_the_pause_and_the_loud_word()
    {
        string[] words = ["eins", "zwei", "drei", "vier"];
        var audio = Speech([0.1, 0.4, 0.1, 0.1], [0.02, 0.5, 0.02, 0.2]);

        var result = ProsodyAnalyzer.Analyze(audio, words);

        result.Should().NotBeNull();
        result![2].PauseBeforeMs.Should().BeInRange(400, 600, "half a second of silence sits between word 2 and word 3");
        result[1].PauseBeforeMs.Should().Be(0);
        result[3].PauseBeforeMs.Should().Be(0);
        result[1].LoudnessDb.Should().BeGreaterThan(result[0].LoudnessDb + 8, "word 2 is four times as loud");
    }

    [Fact]
    public void Tracker_marks_stressed_word_and_ignores_the_gap_before_the_first_word()
    {
        string[] words = ["eins", "zwei", "drei", "vier"];
        var audio = Speech([0.1, 0.4, 0.1, 0.1], [0.02, 0.5, 0.02, 0.2]);

        var cues = new ProsodyTracker().Analyze(audio, string.Join(' ', words), learn: true);

        cues.Should().NotBeNull();
        cues!.Should().HaveCount(4);
        cues[0].PauseBeforeMs.Should().Be(0);
        cues[1].Emphasis.Should().BeGreaterThan(0.8);
        cues[0].Emphasis.Should().BeLessThan(0.1);
    }

    [Fact]
    public void Silence_or_constant_noise_gives_no_cues()
    {
        var silence = new float[Rate * 2];
        new ProsodyTracker().Analyze(silence, "hallo welt", learn: false).Should().BeNull();

        var rng = new Random(2);
        var noise = Enumerable.Range(0, Rate * 2).Select(_ => (float)(rng.NextDouble() - 0.5) * 0.2f).ToArray();
        new ProsodyTracker().Analyze(noise, "hallo welt", learn: false).Should().BeNull();
    }

    /// <summary>A voice that rises from 150 to 300 Hz in four word-long bursts.</summary>
    private static float[] RisingVoice()
    {
        var samples = new List<float>(new float[(int)(0.2 * Rate)]);
        double phase = 0;
        double[] pitch = [150, 190, 240, 300];
        foreach (double hz in pitch)
        {
            for (int i = 0; i < (int)(0.3 * Rate); i++)
            {
                phase += 2 * Math.PI * hz / Rate;
                samples.Add((float)(0.3 * (Math.Sin(phase) + 0.5 * Math.Sin(2 * phase) + 0.25 * Math.Sin(3 * phase))));
            }
            samples.AddRange(new float[(int)(0.05 * Rate)]);
        }
        return [.. samples];
    }

    [Fact]
    public void Measures_the_pitch_of_each_word()
    {
        var result = ProsodyAnalyzer.Analyze(RisingVoice(), ["eins", "zwei", "drei", "vier"]);

        Assert.NotNull(result);
        double[] means = result.Select(w => w.PitchSt!.Where(double.IsFinite).Average()).ToArray();
        Assert.True(means[0] < means[1] && means[1] < means[2] && means[2] < means[3], string.Join(", ", means));
        // 150 Hz = 7.1 semitones over 100 Hz, 300 Hz = 19.1
        Assert.InRange(means[0], 6, 8.5);
        Assert.InRange(means[3], 17.5, 20.5);
    }

    [Fact]
    public void Rising_voice_gives_rising_cues()
    {
        var cues = new ProsodyTracker().Analyze(RisingVoice(), "eins zwei drei vier", learn: false);

        Assert.NotNull(cues);
        Assert.True(cues[0].Pitch!.Where(float.IsFinite).Average() < 0);
        Assert.True(cues[3].Pitch!.Where(float.IsFinite).Average() > 0);
    }
}
