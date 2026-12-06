using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// Text drawn as geometry with an outline (stroke) behind the fill, readable on any background.
/// Wraps to the available width.
/// </summary>
public sealed class OutlinedTextBlock : Control
{
    public static readonly StyledProperty<string> TextProperty = AvaloniaProperty.Register<OutlinedTextBlock, string>(nameof(Text), "");
    public static readonly StyledProperty<bool> FadeInProperty = AvaloniaProperty.Register<OutlinedTextBlock, bool>(nameof(FadeIn));
    public static readonly StyledProperty<FontFamily> FontFamilyProperty = AvaloniaProperty.Register<OutlinedTextBlock, FontFamily>(nameof(FontFamily), new FontFamily("Segoe UI"));
    public static readonly StyledProperty<double> FontSizeProperty = AvaloniaProperty.Register<OutlinedTextBlock, double>(nameof(FontSize), 28.0);
    public static readonly StyledProperty<FontWeight> FontWeightProperty = AvaloniaProperty.Register<OutlinedTextBlock, FontWeight>(nameof(FontWeight), FontWeight.SemiBold);
    public static readonly StyledProperty<FontStyle> FontStyleProperty = AvaloniaProperty.Register<OutlinedTextBlock, FontStyle>(nameof(FontStyle), FontStyle.Normal);
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<OutlinedTextBlock, IBrush?>(nameof(Fill), Brushes.White);
    public static readonly StyledProperty<IBrush?> StrokeProperty = AvaloniaProperty.Register<OutlinedTextBlock, IBrush?>(nameof(Stroke), Brushes.Black);
    public static readonly StyledProperty<double> StrokeThicknessProperty = AvaloniaProperty.Register<OutlinedTextBlock, double>(nameof(StrokeThickness), 2.0);
    public static readonly StyledProperty<TextAlignment> TextAlignmentProperty = AvaloniaProperty.Register<OutlinedTextBlock, TextAlignment>(nameof(TextAlignment), TextAlignment.Center);
    public static readonly StyledProperty<bool> NoWrapProperty = AvaloniaProperty.Register<OutlinedTextBlock, bool>(nameof(NoWrap));
    public static readonly StyledProperty<IReadOnlyList<TextRunStyle>?> RunsProperty = AvaloniaProperty.Register<OutlinedTextBlock, IReadOnlyList<TextRunStyle>?>(nameof(Runs));
    public static readonly StyledProperty<IBrush?> PivotBrushProperty = AvaloniaProperty.Register<OutlinedTextBlock, IBrush?>(nameof(PivotBrush), Brushes.OrangeRed);
    public static readonly StyledProperty<IBrush?> HighlightBrushProperty = AvaloniaProperty.Register<OutlinedTextBlock, IBrush?>(nameof(HighlightBrush), Brushes.Transparent);
    public static readonly StyledProperty<IReadOnlyList<double>?> LetterScalesProperty = AvaloniaProperty.Register<OutlinedTextBlock, IReadOnlyList<double>?>(nameof(LetterScales));

    /// <summary>Text that is new (appended or changed) fades in over this long; unchanged letters stay put.</summary>
    private static readonly long FadeTicks = Stopwatch.Frequency * 280 / 1000;

    private static readonly TimeSpan LetterGlide = TimeSpan.FromMilliseconds(220);

    private FormattedText? _formatted;
    private double[]? _scalesFrom;
    private double _letterBlend = 1;
    private Anim? _glide;
    private long[] _born = [];
    private bool _fading;
    private DispatcherTimer? _fadeTimer;
    private Geometry? _geometry;
    private Geometry? _highlight;
    private double _geometryWidth = double.NaN;

    static OutlinedTextBlock()
    {
        AffectsMeasure<OutlinedTextBlock>(TextProperty, FontFamilyProperty, FontSizeProperty, FontWeightProperty, FontStyleProperty,
            StrokeThicknessProperty, TextAlignmentProperty, NoWrapProperty, RunsProperty, LetterScalesProperty);
        AffectsRender<OutlinedTextBlock>(TextProperty, FadeInProperty, FillProperty, StrokeProperty, StrokeThicknessProperty, PivotBrushProperty,
            HighlightBrushProperty, RunsProperty, LetterScalesProperty, TextAlignmentProperty, FontFamilyProperty, FontSizeProperty,
            FontWeightProperty, FontStyleProperty, NoWrapProperty);
        TextProperty.Changed.AddClassHandler<OutlinedTextBlock>((o, e) => o.OnTextChanged(e.OldValue as string ?? "", e.NewValue as string ?? ""));
        LetterScalesProperty.Changed.AddClassHandler<OutlinedTextBlock>((o, e) => o.OnLetterScalesChanged(e.OldValue as IReadOnlyList<double>));
        FillProperty.Changed.AddClassHandler<OutlinedTextBlock>((o, _) => o.Rebuild());
        RunsProperty.Changed.AddClassHandler<OutlinedTextBlock>((o, _) => o.Rebuild());
        PivotBrushProperty.Changed.AddClassHandler<OutlinedTextBlock>((o, _) => o.Rebuild());
    }

    public string Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public FontFamily FontFamily { get => GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    public FontWeight FontWeight { get => GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }

    public FontStyle FontStyle { get => GetValue(FontStyleProperty); set => SetValue(FontStyleProperty, value); }

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public IBrush? Stroke { get => GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public double StrokeThickness { get => GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    public TextAlignment TextAlignment { get => GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    /// <summary>Never wrap (single words): the text is always as wide as it is, whatever the available width.</summary>
    public bool NoWrap { get => GetValue(NoWrapProperty); set => SetValue(NoWrapProperty, value); }

    /// <summary>Styles of single words (Combined mode: read / current / not read yet, how loud they were spoken); null: plain text.</summary>
    public IReadOnlyList<TextRunStyle>? Runs { get => GetValue(RunsProperty); set => SetValue(RunsProperty, value); }

    /// <summary>Colour of the pivot letter of the current word.</summary>
    public IBrush? PivotBrush { get => GetValue(PivotBrushProperty); set => SetValue(PivotBrushProperty, value); }

    /// <summary>Pill behind the current word.</summary>
    public IBrush? HighlightBrush { get => GetValue(HighlightBrushProperty); set => SetValue(HighlightBrushProperty, value); }

    /// <summary>Size factor per character of <see cref="Text"/> (Dock effect from the voice pitch); null: all letters the same size. Changes glide over instead of jumping.</summary>
    public IReadOnlyList<double>? LetterScales { get => GetValue(LetterScalesProperty); set => SetValue(LetterScalesProperty, value); }

    /// <summary>New letters fade in softly (live captions): only what changed since the last text, so the words already read do not move or flicker.</summary>
    public bool FadeIn { get => GetValue(FadeInProperty); set => SetValue(FadeInProperty, value); }

    private void Rebuild()
    {
        _geometry = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private void OnLetterScalesChanged(IReadOnlyList<double>? old)
    {
        // Start the glide from what is on screen now.
        double blend = _letterBlend;
        int n = Math.Max(old?.Count ?? 0, LetterScales?.Count ?? 0);
        var from = new double[n];
        for (int i = 0; i < n; i++)
        {
            double a = _scalesFrom is not null && i < _scalesFrom.Length ? _scalesFrom[i] : 1;
            double b = old is not null && i < old.Count ? old[i] : 1;
            from[i] = a + (b - a) * blend;
        }
        _scalesFrom = from;
        _glide?.Dispose();
        _letterBlend = 0;
        _glide = Anim.Run(LetterGlide, Anim.CubicOut, t =>
        {
            _letterBlend = t;
            Rebuild();
        });
    }

    private void ApplyLetterScales(FormattedText ft)
    {
        if (LetterScales is not { } to)
        {
            return;
        }
        double blend = _letterBlend;
        for (int i = 0; i < Math.Min(to.Count, Text.Length); i++)
        {
            double a = _scalesFrom is not null && i < _scalesFrom.Length ? _scalesFrom[i] : 1;
            double scale = a + (to[i] - a) * blend;
            if (Math.Abs(scale - 1) > 0.01)
            {
                ft.SetFontSize(Math.Max(1, FontSize * scale), i, 1);
            }
        }
    }

    private void OnTextChanged(string old, string cur)
    {
        if (!FadeIn)
        {
            return;
        }
        // Letters shared with the old text (same start, same end) keep their age; the part in between is new.
        int prefix = 0;
        int max = Math.Min(old.Length, cur.Length);
        while (prefix < max && old[prefix] == cur[prefix])
        {
            prefix++;
        }
        int suffix = 0;
        while (suffix < max - prefix && old[old.Length - 1 - suffix] == cur[cur.Length - 1 - suffix])
        {
            suffix++;
        }
        long now = Stopwatch.GetTimestamp();
        var born = new long[cur.Length];
        for (int i = 0; i < cur.Length; i++)
        {
            int fromOld = old.Length - (cur.Length - i);
            if (i < prefix && i < _born.Length)
            {
                born[i] = _born[i];
            }
            else if (i >= cur.Length - suffix && fromOld >= 0 && fromOld < _born.Length)
            {
                born[i] = _born[fromOld];
            }
            else
            {
                born[i] = now;
            }
        }
        _born = born;
        if (!_fading)
        {
            _fading = true;
            _fadeTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => OnFrame());
            _fadeTimer.Start();
        }
    }

    protected override void OnDetachedFromVisualTree(Avalonia.VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _fadeTimer?.Stop();
        _fading = false;
        _glide?.Dispose();
        _letterBlend = 1;
    }

    private void OnFrame()
    {
        InvalidateVisual();
        if (_born.Length == 0 || Stopwatch.GetTimestamp() - _born.Max() > FadeTicks)
        {
            _fading = false;
            _fadeTimer?.Stop();
        }
    }

    /// <summary>Opacity of the letters (start, length, opacity) while something is fading in; null when everything is fully visible.</summary>
    private List<(int Start, int Length, double Alpha)>? Fades()
    {
        if (!FadeIn || !_fading || _born.Length != (Text?.Length ?? 0) || _born.Length == 0)
        {
            return null;
        }
        long now = Stopwatch.GetTimestamp();
        var groups = new List<(int Start, int Length, double Alpha)>();
        bool any = false;
        for (int i = 0; i < _born.Length; i++)
        {
            double t = Math.Clamp((double)(now - _born[i]) / FadeTicks, 0, 1);
            double alpha = Math.Round((1 - Math.Pow(1 - t, 2)) * 8) / 8; // ease out in 8 steps: letters of one word share a group
            any |= alpha < 1;
            if (groups.Count > 0 && groups[^1].Alpha == alpha)
            {
                groups[^1] = groups[^1] with { Length = groups[^1].Length + 1 };
            }
            else
            {
                groups.Add((i, 1, alpha));
            }
        }
        return any ? groups : null;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _formatted = Create(double.IsInfinity(availableSize.Width) ? 10000 : availableSize.Width);
        _geometry = null;
        double pad = StrokeThickness;
        return new Size(
            Math.Min(availableSize.Width, _formatted.WidthIncludingTrailingWhitespace + 2 * pad),
            _formatted.Height + 2 * pad);
    }

    public override void Render(DrawingContext dc)
    {
        double width = Bounds.Width;
        // Building the outline geometry is the expensive part: reuse it unless the text was re-measured (_geometry
        // reset) or the width changed. Animated line moves re-render every frame.
        if (_geometry is null || width != _geometryWidth)
        {
            _formatted = Create(width);
            var origin = new Point(StrokeThickness, StrokeThickness);
            _geometry = _formatted.BuildGeometry(origin);
            _highlight = BuildHighlight(origin);
            _geometryWidth = width;
        }
        if (_geometry is null)
        {
            return;
        }
        if (_highlight is not null)
        {
            dc.DrawGeometry(HighlightBrush, null, _highlight);
        }
        if (Runs is not { Count: > 0 } && _formatted is not null && Fades() is { } fades)
        {
            // Fading in: the whole text is drawn once per group of equally old letters, clipped to those letters.
            var origin = new Point(StrokeThickness, StrokeThickness);
            foreach (var (start, length, alpha) in fades)
            {
                if (alpha <= 0 || _formatted.BuildHighlightGeometry(origin, start, length) is not { } box)
                {
                    continue;
                }
                // Fully visible groups get room for the outline around single-row boxes (the clip would cut it off).
                Geometry clip = alpha >= 1 && box.Bounds.Height < FontSize * 2.2
                    ? new RectangleGeometry(box.Bounds.Inflate(StrokeThickness))
                    : box;
                using (dc.PushGeometryClip(clip))
                using (dc.PushOpacity(alpha))
                {
                    DrawOutlineAndFill(dc);
                }
            }
            return;
        }
        DrawOutlineAndFill(dc);
    }

    private void DrawOutlineAndFill(DrawingContext dc)
    {
        if (StrokeThickness > 0 && Stroke is not null)
        {
            // Stroke twice as wide and draw the fill on top, so the outline sits outside the glyphs.
            var pen = new Pen(Stroke, StrokeThickness * 2, lineJoin: PenLineJoin.Round);
            dc.DrawGeometry(null, pen, _geometry!);
        }
        if (Runs is { Count: > 0 } && _formatted is not null)
        {
            dc.DrawText(_formatted, new Point(StrokeThickness, StrokeThickness)); // per-word colours: the text itself, not one geometry
        }
        else
        {
            dc.DrawGeometry(Fill, null, _geometry!);
        }
    }

    /// <summary>Pill behind the words being read now (one range, even if the group spans several words).</summary>
    private Geometry? BuildHighlight(Point origin)
    {
        if (Runs is not { Count: > 0 } runs || _formatted is null)
        {
            return null;
        }
        var current = runs.Where(r => r.State == WordState.Current).ToList();
        if (current.Count == 0)
        {
            return null;
        }
        int start = current.Min(r => r.Start);
        int end = current.Max(r => r.Start + r.Length);
        return _formatted.BuildHighlightGeometry(origin, start, end - start);
    }

    private void ApplyRuns(FormattedText ft, IReadOnlyList<TextRunStyle> runs)
    {
        var baseColor = (Fill as ISolidColorBrush)?.Color ?? Colors.White;
        foreach (var run in runs)
        {
            if (run.Start + run.Length > Text.Length)
            {
                continue;
            }
            // Size and weight follow the emphasis only (not the state), so a row never changes its layout while it is being read.
            double e = Math.Clamp(run.Emphasis, -1, 1);
            ft.SetFontSize(Math.Max(1, FontSize * (1 + 0.15 * e)), run.Start, run.Length);
            var weight = WordEffects.Weight(FontWeight, e);
            if (weight != FontWeight)
            {
                ft.SetFontWeight(weight, run.Start, run.Length);
            }
            var color = WordEffects.TextBrush(baseColor, e).Color;
            if (run.State == WordState.Unread)
            {
                color = Color.FromArgb((byte)(color.A * 0.5), color.R, color.G, color.B);
            }
            ft.SetForegroundBrush(new ImmutableSolidColorBrush(color), run.Start, run.Length);
            if (run.State == WordState.Current && run.PivotIndex >= 0 && run.PivotIndex < run.Length && PivotBrush is { } pivot)
            {
                ft.SetForegroundBrush(pivot, run.Start + run.PivotIndex, 1);
            }
        }
    }

    private FormattedText Create(double width)
    {
        var ft = new FormattedText(
            Text ?? "",
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyle, FontWeight, FontStretch.Normal),
            Math.Max(1, FontSize),
            Fill)
        {
            MaxTextWidth = NoWrap ? 100000 : Math.Max(1, width - 2 * StrokeThickness),
            TextAlignment = NoWrap ? TextAlignment.Left : TextAlignment,
            Trimming = TextTrimming.None,
        };
        if (Runs is { Count: > 0 } runs)
        {
            ApplyRuns(ft, runs);
        }
        else
        {
            ApplyLetterScales(ft);
        }
        return ft;
    }
}
