using System.Globalization;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// Text drawn as geometry with an outline (stroke) behind the fill, readable on any background.
/// Wraps to the available width.
/// </summary>
public sealed class OutlinedTextBlock : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender,
            (d, e) => ((OutlinedTextBlock)d).OnTextChanged((string?)e.OldValue ?? "", (string?)e.NewValue ?? "")));
    public static readonly DependencyProperty FadeInProperty = Register(nameof(FadeIn), typeof(bool), false, affectsMeasure: false);
    public static readonly DependencyProperty FontFamilyProperty = Register(nameof(FontFamily), typeof(FontFamily), new FontFamily("Segoe UI"));
    public static readonly DependencyProperty FontSizeProperty = Register(nameof(FontSize), typeof(double), 28.0);
    public static readonly DependencyProperty FontWeightProperty = Register(nameof(FontWeight), typeof(FontWeight), FontWeights.SemiBold);
    public static readonly DependencyProperty FontStyleProperty = Register(nameof(FontStyle), typeof(FontStyle), FontStyles.Normal);
    public static readonly DependencyProperty FillProperty = Register(nameof(Fill), typeof(Brush), Brushes.White, affectsMeasure: false);
    public static readonly DependencyProperty StrokeProperty = Register(nameof(Stroke), typeof(Brush), Brushes.Black, affectsMeasure: false);
    public static readonly DependencyProperty StrokeThicknessProperty = Register(nameof(StrokeThickness), typeof(double), 2.0);
    public static readonly DependencyProperty TextAlignmentProperty = Register(nameof(TextAlignment), typeof(TextAlignment), TextAlignment.Center);
    public static readonly DependencyProperty NoWrapProperty = Register(nameof(NoWrap), typeof(bool), false);
    public static readonly DependencyProperty RunsProperty = Register(nameof(Runs), typeof(IReadOnlyList<TextRunStyle>), null);
    public static readonly DependencyProperty PivotBrushProperty = Register(nameof(PivotBrush), typeof(Brush), Brushes.OrangeRed, affectsMeasure: false);
    public static readonly DependencyProperty HighlightBrushProperty = Register(nameof(HighlightBrush), typeof(Brush), Brushes.Transparent, affectsMeasure: false);

    public static readonly DependencyProperty LetterScalesProperty = DependencyProperty.Register(nameof(LetterScales), typeof(IReadOnlyList<double>), typeof(OutlinedTextBlock),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender, (d, e) => ((OutlinedTextBlock)d).OnLetterScalesChanged((IReadOnlyList<double>?)e.OldValue)));
    public static readonly DependencyProperty LetterBlendProperty = Register(nameof(LetterBlend), typeof(double), 1.0);

    /// <summary>Text that is new (appended or changed) fades in over this long; unchanged letters stay put.</summary>
    private static readonly long FadeTicks = Stopwatch.Frequency * 280 / 1000;

    private FormattedText? _formatted;
    private double[]? _scalesFrom;
    private long[] _born = [];
    private bool _fading;
    private Geometry? _geometry;
    private Geometry? _highlight;
    private double _geometryWidth = double.NaN;

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    public FontWeight FontWeight { get => (FontWeight)GetValue(FontWeightProperty); set => SetValue(FontWeightProperty, value); }

    public FontStyle FontStyle { get => (FontStyle)GetValue(FontStyleProperty); set => SetValue(FontStyleProperty, value); }

    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }

    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public double StrokeThickness { get => (double)GetValue(StrokeThicknessProperty); set => SetValue(StrokeThicknessProperty, value); }

    public TextAlignment TextAlignment { get => (TextAlignment)GetValue(TextAlignmentProperty); set => SetValue(TextAlignmentProperty, value); }

    /// <summary>Never wrap (single words): the text is always as wide as it is, whatever the available width.</summary>
    public bool NoWrap { get => (bool)GetValue(NoWrapProperty); set => SetValue(NoWrapProperty, value); }

    /// <summary>Styles of single words (Combined mode: read / current / not read yet, how loud they were spoken); null: plain text.</summary>
    public IReadOnlyList<TextRunStyle>? Runs { get => (IReadOnlyList<TextRunStyle>?)GetValue(RunsProperty); set => SetValue(RunsProperty, value); }

    /// <summary>Colour of the pivot letter of the current word.</summary>
    public Brush PivotBrush { get => (Brush)GetValue(PivotBrushProperty); set => SetValue(PivotBrushProperty, value); }

    /// <summary>Pill behind the current word.</summary>
    public Brush HighlightBrush { get => (Brush)GetValue(HighlightBrushProperty); set => SetValue(HighlightBrushProperty, value); }

    /// <summary>Size factor per character of <see cref="Text"/> (Dock effect from the voice pitch); null: all letters the same size. Changes glide over instead of jumping.</summary>
    public IReadOnlyList<double>? LetterScales { get => (IReadOnlyList<double>?)GetValue(LetterScalesProperty); set => SetValue(LetterScalesProperty, value); }

    /// <summary>0 = letters at the previous sizes, 1 = at <see cref="LetterScales"/> (animated).</summary>
    public double LetterBlend { get => (double)GetValue(LetterBlendProperty); set => SetValue(LetterBlendProperty, value); }

    private void OnLetterScalesChanged(IReadOnlyList<double>? old)
    {
        // Start the glide from what is on screen now.
        double blend = LetterBlend;
        int n = Math.Max(old?.Count ?? 0, LetterScales?.Count ?? 0);
        var from = new double[n];
        for (int i = 0; i < n; i++)
        {
            double a = _scalesFrom is not null && i < _scalesFrom.Length ? _scalesFrom[i] : 1;
            double b = old is not null && i < old.Count ? old[i] : 1;
            from[i] = a + (b - a) * blend;
        }
        _scalesFrom = from;
        BeginAnimation(LetterBlendProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
        });
    }

    private void ApplyLetterScales(FormattedText ft)
    {
        if (LetterScales is not { } to)
        {
            return;
        }
        double blend = LetterBlend;
        for (int i = 0; i < Math.Min(to.Count, ft.Text.Length); i++)
        {
            double a = _scalesFrom is not null && i < _scalesFrom.Length ? _scalesFrom[i] : 1;
            double scale = a + (to[i] - a) * blend;
            if (Math.Abs(scale - 1) > 0.01)
            {
                ft.SetFontSize(Math.Max(1, FontSize * scale), i, 1);
            }
        }
    }

    /// <summary>New letters fade in softly (live captions): only what changed since the last text, so the words already read do not move or flicker.</summary>
    public bool FadeIn { get => (bool)GetValue(FadeInProperty); set => SetValue(FadeInProperty, value); }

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
            CompositionTarget.Rendering += OnFrame;
        }
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        InvalidateVisual();
        if (_born.Length == 0 || Stopwatch.GetTimestamp() - _born.Max() > FadeTicks)
        {
            _fading = false;
            CompositionTarget.Rendering -= OnFrame;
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

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Building the outline geometry is the expensive part: reuse it unless the text was re-measured (_geometry
        // reset) or the width changed. Animated line moves re-arrange every frame.
        if (_geometry is null || finalSize.Width != _geometryWidth)
        {
            _formatted = Create(finalSize.Width);
            var origin = new Point(StrokeThickness, StrokeThickness);
            _geometry = _formatted.BuildGeometry(origin);
            _highlight = BuildHighlight(origin);
            _geometryWidth = finalSize.Width;
        }
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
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
            Geometry? fading = null;
            foreach (var (start, length, alpha) in fades)
            {
                if (alpha >= 1 || _formatted.BuildHighlightGeometry(origin, start, length) is not { } box)
                {
                    continue;
                }
                fading = fading is null ? box : Geometry.Combine(fading, box, GeometryCombineMode.Union, null);
                if (alpha > 0)
                {
                    dc.PushClip(box);
                    dc.PushOpacity(alpha);
                    DrawOutlineAndFill(dc);
                    dc.Pop();
                    dc.Pop();
                }
            }
            // Everything that is fully visible: all but the fading letters (one pass, so no seams between groups).
            var all = new RectangleGeometry(new Rect(-StrokeThickness, -StrokeThickness, ActualWidth + 2 * StrokeThickness, ActualHeight + 2 * StrokeThickness));
            dc.PushClip(fading is null ? all : Geometry.Combine(all, fading, GeometryCombineMode.Exclude, null));
            DrawOutlineAndFill(dc);
            dc.Pop();
            return;
        }
        DrawOutlineAndFill(dc);
    }

    private void DrawOutlineAndFill(DrawingContext dc)
    {
        if (StrokeThickness > 0)
        {
            // Stroke twice as wide and draw the fill on top, so the outline sits outside the glyphs.
            var pen = new Pen(Stroke, StrokeThickness * 2) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, _geometry);
        }
        if (Runs is { Count: > 0 } && _formatted is not null)
        {
            dc.DrawText(_formatted, new Point(StrokeThickness, StrokeThickness)); // per-word colours: the text itself, not one geometry
        }
        else
        {
            dc.DrawGeometry(Fill, null, _geometry);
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
        var baseColor = (Fill as SolidColorBrush)?.Color ?? Colors.White;
        foreach (var run in runs)
        {
            if (run.Start + run.Length > ft.Text.Length)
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
            var color = WordEffects.TextBrush(baseColor, e) is SolidColorBrush b ? b.Color : baseColor;
            if (run.State == WordState.Unread)
            {
                color.A = (byte)(color.A * 0.5);
            }
            ft.SetForegroundBrush(new SolidColorBrush(color), run.Start, run.Length);
            if (run.State == WordState.Current && run.PivotIndex >= 0 && run.PivotIndex < run.Length)
            {
                ft.SetForegroundBrush(PivotBrush, run.Start + run.PivotIndex, 1);
            }
        }
    }

    private FormattedText Create(double width)
    {
        var ft = new FormattedText(
            Text ?? "",
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyle, FontWeight, FontStretches.Normal),
            Math.Max(1, FontSize),
            Fill,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = NoWrap ? 100000 : Math.Max(1, width - 2 * StrokeThickness),
            TextAlignment = NoWrap ? System.Windows.TextAlignment.Left : TextAlignment,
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

    private static DependencyProperty Register(string name, Type type, object defaultValue, bool affectsMeasure = true) =>
        DependencyProperty.Register(name, type, typeof(OutlinedTextBlock), new FrameworkPropertyMetadata(defaultValue,
            affectsMeasure
                ? FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsArrange | FrameworkPropertyMetadataOptions.AffectsRender
                : FrameworkPropertyMetadataOptions.AffectsRender));
}
