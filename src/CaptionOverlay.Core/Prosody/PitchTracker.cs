namespace CaptionOverlay.Core.Prosody;

/// <summary>
/// Fundamental frequency (voice pitch) per 20 ms frame of 16 kHz audio, by normalised autocorrelation on 8 kHz audio
/// (McLeod pitch method, simplified). Only the frames asked for are analysed.
/// </summary>
public static class PitchTracker
{
    private const int SourceHop = 320;       // 20 ms at 16 kHz
    private const int Decimate = 2;
    private const int Window = 320;          // 40 ms at 8 kHz
    private const int MinLag = 20;           // 400 Hz
    private const int MaxLag = 114;          // 70 Hz
    private const double MinClarity = 0.55;

    /// <summary>Pitch in Hz for each frame index in <paramref name="frames"/>; NaN where the frame has no clear pitch.</summary>
    public static double[] Track(ReadOnlySpan<float> samples, IReadOnlyList<int> frames)
    {
        var half = new float[samples.Length / Decimate];
        for (int i = 0; i < half.Length; i++)
        {
            half[i] = 0.5f * (samples[2 * i] + samples[2 * i + 1]);
        }

        var hz = new double[frames.Count];
        var nsdf = new double[MaxLag + 2];
        for (int k = 0; k < frames.Count; k++)
        {
            int center = frames[k] * SourceHop / Decimate + SourceHop / Decimate / 2;
            int start = center - Window / 2;
            hz[k] = start < 0 || start + Window + MaxLag >= half.Length ? double.NaN : Estimate(half, start, nsdf);
        }

        // One-frame glitches (octave jumps, single unvoiced frames inside a vowel) are smoothed away.
        var smooth = (double[])hz.Clone();
        for (int k = 1; k < hz.Length - 1; k++)
        {
            double a = hz[k - 1], b = hz[k], c = hz[k + 1];
            if (!double.IsNaN(a) && !double.IsNaN(c) && (double.IsNaN(b) || Math.Abs(Math.Log2(b / Math.Sqrt(a * c))) > 0.35))
            {
                smooth[k] = Math.Sqrt(a * c);
            }
        }
        return smooth;
    }

    public static double ToSemitones(double hz) => 12 * Math.Log2(hz / 100);

    private static double Estimate(float[] x, int start, double[] nsdf)
    {
        double energy = 0;
        for (int j = 0; j < Window; j++)
        {
            energy += x[start + j] * x[start + j];
        }
        if (energy < 1e-6)
        {
            return double.NaN;
        }

        for (int lag = MinLag - 1; lag <= MaxLag + 1; lag++)
        {
            double r = 0, m = 0;
            for (int j = 0; j < Window; j++)
            {
                float a = x[start + j], b = x[start + j + lag];
                r += a * b;
                m += a * a + b * b;
            }
            nsdf[lag] = m > 0 ? 2 * r / m : 0;
        }

        // Highest peak first, then the earliest peak that is nearly as high (avoids picking multiples of the period).
        double best = 0;
        for (int lag = MinLag; lag <= MaxLag; lag++)
        {
            if (nsdf[lag] > nsdf[lag - 1] && nsdf[lag] >= nsdf[lag + 1] && nsdf[lag] > best)
            {
                best = nsdf[lag];
            }
        }
        if (best < MinClarity)
        {
            return double.NaN;
        }
        for (int lag = MinLag; lag <= MaxLag; lag++)
        {
            if (nsdf[lag] > nsdf[lag - 1] && nsdf[lag] >= nsdf[lag + 1] && nsdf[lag] >= 0.9 * best)
            {
                double a = nsdf[lag - 1], b = nsdf[lag], c = nsdf[lag + 1];
                double denom = a - 2 * b + c;
                double shift = denom < -1e-9 ? 0.5 * (a - c) / denom : 0;
                return 8000.0 / (lag + shift);
            }
        }
        return double.NaN;
    }
}
