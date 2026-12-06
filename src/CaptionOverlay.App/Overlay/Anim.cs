using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// Tiny frame-driven animation helper (one shared 60 fps timer on the UI thread), used instead of storyboards.
/// Capped at 60 fps on purpose: overlay animation should not render at the monitor rate (ADR-023).
/// </summary>
internal sealed class Anim : IDisposable
{
    private static readonly List<Anim> Active = [];
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Anim> Opacities = new();
    private static DispatcherTimer? _timer;

    private readonly TimeSpan _duration;
    private readonly Func<double, double> _ease;
    private readonly Action<double> _step;
    private readonly Action? _completed;
    private readonly long _start = Stopwatch.GetTimestamp();

    private Anim(TimeSpan duration, Func<double, double>? ease, Action<double> step, Action? completed)
    {
        _duration = duration;
        _ease = ease ?? Linear;
        _step = step;
        _completed = completed;
    }

    public static double Linear(double t) => t;

    public static double QuadOut(double t) => 1 - (1 - t) * (1 - t);

    public static double CubicOut(double t) => 1 - Math.Pow(1 - t, 3);

    /// <summary>Overshooting ease-out (like WPF BackEase).</summary>
    public static Func<double, double> BackOut(double amplitude) => t =>
    {
        double u = 1 - t;
        return 1 - (u * u * u - amplitude * u * Math.Sin(Math.PI * u));
    };

    /// <summary>Runs <paramref name="step"/> with the eased progress 0…1 once per frame (first call immediately).</summary>
    public static Anim Run(TimeSpan duration, Func<double, double>? ease, Action<double> step, Action? completed = null)
    {
        var anim = new Anim(duration, ease, step, completed);
        step(anim._ease(0));
        Active.Add(anim);
        if (_timer is null)
        {
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => Tick());
        }
        _timer.Start();
        return anim;
    }

    /// <summary>Animates the opacity from its current value; replaces an animation of the same control still running.</summary>
    public static void Opacity(Control target, double to, TimeSpan duration, Func<double, double>? ease = null)
    {
        if (Opacities.TryGetValue(target, out var running))
        {
            running.Dispose();
            Opacities.Remove(target);
        }
        double from = target.Opacity;
        if (Math.Abs(from - to) < 0.001)
        {
            target.Opacity = to;
            return;
        }
        Opacities.Add(target, Run(duration, ease, t => target.Opacity = from + (to - from) * t));
    }

    /// <summary>Stops an opacity animation of the control and sets the value directly.</summary>
    public static void SetOpacity(Control target, double value)
    {
        if (Opacities.TryGetValue(target, out var running))
        {
            running.Dispose();
            Opacities.Remove(target);
        }
        target.Opacity = value;
    }

    private bool _disposed;

    public void Dispose()
    {
        _disposed = true;
        Active.Remove(this);
    }

    private static void Tick()
    {
        long now = Stopwatch.GetTimestamp();
        foreach (var anim in Active.ToArray())
        {
            if (anim._disposed)
            {
                continue;
            }
            double p = _durationSeconds(anim) <= 0 ? 1 : Math.Min(1, Stopwatch.GetElapsedTime(anim._start, now).TotalSeconds / _durationSeconds(anim));
            anim._step(anim._ease(p));
            if (p >= 1)
            {
                Active.Remove(anim);
                anim._completed?.Invoke();
            }
        }
        if (Active.Count == 0)
        {
            _timer?.Stop();
        }
    }

    private static double _durationSeconds(Anim a) => a._duration.TotalSeconds;
}
