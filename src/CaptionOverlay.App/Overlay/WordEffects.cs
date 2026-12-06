using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// The "dynamic caption" look of one Fast Reading word from how it was spoken: loud words are larger, bright and pop
/// in (very loud ones shake), quiet words smaller and dimmer; a speech pause becomes dots. Shared by the overlay and the
/// settings preview. Emphasis is -1 (quiet) … 0 (usual) … +1 (loud).
/// </summary>
public static class WordEffects
{
    /// <summary>Speech pauses from this length on are shown (shorter ones are just the rhythm of speaking).</summary>
    public const double PauseBeatMinMs = 280;

    private static readonly Color Loud = Color.FromRgb(0xFF, 0xD6, 0x0A);
    private static readonly Color Quiet = Color.FromRgb(0x9D, 0xB4, 0xD6);

    public static double Scale(double emphasis) => 1 + 0.3 * Math.Clamp(emphasis, -1, 1);

    public static FontWeight Weight(FontWeight normal, double emphasis) =>
        emphasis >= 0.55 && (int)normal < 800 ? FontWeight.ExtraBold : normal;

    /// <summary>Text colour: toward yellow when loud, toward a cool dim tone when quiet.</summary>
    public static ImmutableSolidColorBrush TextBrush(Color normal, double emphasis)
    {
        double e = Math.Clamp(emphasis, -1, 1);
        Color c;
        if (e >= 0)
        {
            c = Mix(normal, Loud, e);
        }
        else
        {
            var cool = Mix(normal, Quiet, -e * 0.5);
            c = Color.FromArgb((byte)(normal.A * (1 + 0.45 * e)), cool.R, cool.G, cool.B);
        }
        return new ImmutableSolidColorBrush(c);
    }

    public static string PauseDots(double pauseMs) => pauseMs < 500 ? "•" : pauseMs < 900 ? "• •" : "• • •";

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, List<Anim>> Running = new();

    /// <summary>The word pops in at its size: a quick overshoot when loud, a soft settle when quiet; very loud words shake.</summary>
    public static void Pop(Control target, double emphasis)
    {
        if (target.RenderTransform is not TransformGroup { Children: [ScaleTransform scale, TranslateTransform shift] })
        {
            scale = new ScaleTransform(1, 1);
            shift = new TranslateTransform();
            target.RenderTransform = new TransformGroup { Children = { scale, shift } };
            target.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        }
        var list = Running.GetOrCreateValue(target);
        foreach (var old in list)
        {
            old.Dispose();
        }
        list.Clear();

        double e = Math.Clamp(emphasis, -1, 1);
        double to = Scale(e);
        double from = e > 0.15 ? to * 0.78 : to * 0.94;
        Func<double, double> ease = e > 0.15 ? Anim.BackOut(1.3) : Anim.CubicOut;
        var s = scale;
        list.Add(Anim.Run(TimeSpan.FromMilliseconds(e > 0.15 ? 170 : 120), ease, t =>
        {
            double v = from + (to - from) * t;
            s.ScaleX = v;
            s.ScaleY = v;
        }));

        if (e > 0.85)
        {
            double[] offsets = [-7, 7, -5, 5, -2, 0];
            double start = shift.X;
            var sh = shift;
            list.Add(Anim.Run(TimeSpan.FromMilliseconds(240), null, t =>
            {
                double pos = t * offsets.Length;
                int i = Math.Min(offsets.Length - 1, (int)pos);
                double a = i == 0 ? start : offsets[i - 1];
                sh.X = a + (offsets[i] - a) * (pos - i);
            }));
        }
        else
        {
            shift.X = 0;
        }
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromArgb(
        a.A,
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));
}
