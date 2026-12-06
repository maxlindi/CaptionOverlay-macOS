using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using CaptionOverlay.App.Overlay;
using CaptionOverlay.Core.Prosody;
using CaptionOverlay.Core.Settings;

namespace CaptionOverlay.App.Settings;

/// <summary>
/// Live preview of the overlay in Settings: plays a sample text in the chosen display mode with the values currently
/// set (before they are saved). It draws with the same building blocks and layout rules as the real overlay.
/// DataContext: <see cref="SettingsViewModel"/>.
/// </summary>
public sealed class OverlayPreview : Border
{
    private const int PauseTicks = 4;

    private readonly DispatcherTimer _timer = new();
    private readonly Viewbox _fit = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 12, 16, 12) };
    private readonly ContentControl _slot = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    private bool _attached;
    private string[][] _sentences = [];
    private int _sentence;
    private int _word = 1;
    private int _pause;
    private bool _beat; // showing the dots of a pause before the next word
    private SettingsViewModel? _vm;

    public OverlayPreview()
    {
        Height = 210;
        CornerRadius = new CornerRadius(8);
        ClipToBounds = true;
        Background = Backdrop();
        // A bright patch on top of the dim backdrop, so transparent and semi-transparent text backgrounds are visible.
        var light = new Border
        {
            IsHitTestVisible = false,
            Background = new RadialGradientBrush
            {
                Center = new RelativePoint(0.78, 0.3, RelativeUnit.Relative),
                GradientOrigin = new RelativePoint(0.78, 0.3, RelativeUnit.Relative),
                RadiusX = RelativeScalar.Parse("40%"),
                RadiusY = RelativeScalar.Parse("60%"),
                GradientStops = [new GradientStop(Color.FromArgb(0x90, 0xFF, 0xE0, 0x9A), 0), new GradientStop(Colors.Transparent, 1)],
            },
        };
        _slot.Content = _fit;
        Child = new Grid { Children = { light, _slot } };
        _timer.Tick += (_, _) => Tick();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Attach();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _attached = false;
        Detach();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (!_attached)
        {
            return;
        }
        if (change.Property == DataContextProperty)
        {
            Attach();
        }
        else if (change.Property == IsVisibleProperty)
        {
            UpdateTimer();
        }
    }

    private static IBrush Backdrop() =>
        new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = [new GradientStop(Color.FromRgb(0x1E, 0x2A, 0x44), 0), new GradientStop(Color.FromRgb(0x3D, 0x5A, 0x6C), 1)],
        };

    private void Attach()
    {
        Detach();
        _vm = DataContext as SettingsViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelChanged;
        }
        LoadSentences();
        _sentence = 0;
        _word = _sentences.Length > 0 && _vm is not null ? Groups()[0].End : 1;
        UpdateTimer();
        Rebuild();
    }

    private void Detach()
    {
        if (_vm is not null)
        {
            _vm.PropertyChanged -= OnViewModelChanged;
            _vm = null;
        }
        _timer.Stop();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not null && e.PropertyName.StartsWith("Overlay", StringComparison.Ordinal))
        {
            UpdateTimer();
            Rebuild();
        }
    }

    /// <summary>The sample text is a localized resource: sentences separated by '|'.</summary>
    private void LoadSentences() =>
        _sentences = [.. Loc.Get("Overlay_PreviewText").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.Split(' ', StringSplitOptions.RemoveEmptyEntries))];

    /// <summary>The current sentence split into the groups of words shown together (same rule as the overlay).</summary>
    private List<(int Start, int End)> Groups()
    {
        string[] words = _sentences[_sentence];
        int size = (int)(_vm?.OverlayWordGroupSize ?? 1);
        var groups = new List<(int, int)>();
        for (int i = 0; i < words.Length; )
        {
            int j = i + 1;
            string chunk = words[i];
            while (size > 1 && j < words.Length && WordGrouping.ShouldBind(chunk, words[j], size))
            {
                chunk += " " + words[j];
                j++;
            }
            groups.Add((i, j));
            i = j;
        }
        return groups;
    }

    /// <summary>Sample cues for the preview: long words are stressed, the word after a comma or full stop follows a pause.</summary>
    private static WordCue DemoCue(string[] words, int i)
    {
        int letters = words[i].Count(char.IsLetterOrDigit);
        double emphasis = letters >= 8 ? 1 : letters >= 6 ? 0.55 : i % 5 == 2 ? -0.7 : 0;
        bool pause = i > 0 && words[i - 1] is { Length: > 0 } prev && prev[^1] is '.' or ',' or '!' or '?';
        return new WordCue(pause ? 650 : 0, emphasis);
    }

    private bool WordMode => _vm?.OverlayModeIndex != (int)OverlayMode.Caption;

    private void UpdateTimer()
    {
        if (_vm is null || !IsEffectivelyVisible)
        {
            _timer.Stop();
            return;
        }
        // Fast Reading plays at the chosen speed; the plain caption just builds up at a calm pace.
        double ms = WordMode ? 60000 / Math.Clamp(_vm.OverlayWordsPerMinute, 100, 500) : 420;
        _timer.Interval = TimeSpan.FromMilliseconds(ms);
        _timer.Start();
    }

    private void Tick()
    {
        if (_sentences.Length == 0)
        {
            return;
        }
        if (!IsEffectivelyVisible)
        {
            return;
        }
        if (_pause > 0)
        {
            // Sentence finished: it stays for a moment, then the next one starts below it.
            if (--_pause > 0)
            {
                return;
            }
            _sentence = (_sentence + 1) % _sentences.Length;
            _word = Groups()[0].End;
            _beat = false;
        }
        else if (_word < _sentences[_sentence].Length)
        {
            var next = Groups().First(g => g.End > _word);
            if (_vm!.OverlayShowPauses && !_beat && DemoCue(_sentences[_sentence], next.Start).PauseBeforeMs >= WordEffects.PauseBeatMinMs)
            {
                _beat = true; // the pause of the speaker, as dots, before the next word
            }
            else
            {
                _beat = false;
                _word = next.End;
            }
        }
        else
        {
            _pause = PauseTicks;
            return;
        }
        Rebuild();
    }

    private void Rebuild()
    {
        if (_vm is null || _sentences.Length == 0)
        {
            return;
        }
        var mode = (OverlayMode)Math.Clamp(_vm.OverlayModeIndex, 0, 2);
        if (mode == OverlayMode.Caption)
        {
            // Caption only: the running text fills the preview from the top left, as it flows in the real overlay.
            var box = BuildCaptionBox();
            box.Margin = new Thickness(12);
            _slot.Content = box;
            return;
        }
        var stack = new StackPanel { Width = 900, HorizontalAlignment = HorizontalAlignment.Center };
        if (mode == OverlayMode.Combined)
        {
            // Fast Reading inside the caption: the word being read is marked in the sentence.
            var box = BuildCaptionBox(inline: true);
            box.Margin = new Thickness(0);
            stack.Children.Add(box);
        }
        else
        {
            stack.Children.Add(BuildWordBox());
        }
        _fit.Child = stack;
        _slot.Content = _fit;
    }

    private Border BuildWordBox()
    {
        var st = _vm!.FastStyle;
        string[] words = _sentences[_sentence];
        var group = Groups().First(g => g.End > Math.Clamp(_word - 1, 0, words.Length - 1));
        string shown = string.Join(' ', words[group.Start..group.End]);
        double emphasis = _vm.OverlayShowEmphasis
            ? Math.Clamp(Enumerable.Range(group.Start, group.End - group.Start).Select(i => DemoCue(words, i).Emphasis).MaxBy(Math.Abs) * _vm.OverlayEmphasisSensitivity, -1, 1)
            : 0;
        if (_beat)
        {
            shown = "";
            emphasis = 0;
        }
        var (before, pivot, after) = PivotLayout.Split(shown);

        var family = new FontFamily(st.FontFamily);
        var weight = WordEffects.Weight((FontWeight)Math.Clamp((int)st.FontWeight, 100, 950), emphasis);
        var textColor = OverlayViewModel.ParseBrush(st.TextColor, Colors.White);
        var fill = WordEffects.TextBrush(textColor.Color, emphasis);
        var stroke = OverlayViewModel.ParseBrush(st.OutlineColor, Colors.Black);
        double pivotSize = PivotLayout.FontSize(st.FontSize, _vm.OverlayPivotScale);

        var grid = new Grid { MinHeight = PivotLayout.RowMinHeight(st.FontSize, pivotSize, st.OutlineThickness) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        OutlinedTextBlock Part(string text, double size, FontWeight w, IBrush f, int column, HorizontalAlignment h)
        {
            var block = new OutlinedTextBlock
            {
                NoWrap = true, Text = text, FontFamily = family, FontSize = size, FontWeight = w, Fill = f, Stroke = stroke,
                StrokeThickness = st.OutlineThickness, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = h,
            };
            Grid.SetColumn(block, column);
            return block;
        }
        var mid = Part(pivot, pivotSize, FontWeight.Bold, OverlayViewModel.ParseBrush(_vm.OverlayPivotColor, Color.FromRgb(0xFF, 0x5A, 0x4D)), 1, HorizontalAlignment.Stretch);
        mid.Margin = PivotLayout.Margin(st.FontSize, pivotSize, _vm.OverlayPivotSpacing, st.OutlineThickness);
        grid.Children.Add(Part(before, st.FontSize, weight, fill, 0, HorizontalAlignment.Right));
        grid.Children.Add(mid);
        grid.Children.Add(Part(after, st.FontSize, weight, fill, 2, HorizontalAlignment.Left));
        if (_beat)
        {
            var dots = Part(WordEffects.PauseDots(650), st.FontSize, FontWeight.Bold, textColor, 0, HorizontalAlignment.Center);
            dots.Opacity = 0.8;
            dots.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumnSpan(dots, 3);
            grid.Children.Add(dots);
        }
        else
        {
            WordEffects.Pop(grid, emphasis);
        }

        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 8, 18, 8),
            Background = OverlayViewModel.BackgroundBrushOf(st.BackgroundColor, st.BackgroundOpacity),
            Child = grid,
        };
    }

    private Border BuildCaptionBox(bool inline = false)
    {
        var st = _vm!.CaptionStyle;
        int lines = Math.Max(1, (int)_vm.OverlayLinesShown);

        // The finished sentences before the current one, then the current one as far as it is spoken (in progress: italic, dimmed).
        var rows = new List<(string Text, bool Tentative)>();
        for (int back = lines - 1; back >= 1; back--)
        {
            int i = ((_sentence - back) % _sentences.Length + _sentences.Length) % _sentences.Length;
            rows.Add((string.Join(' ', _sentences[i]), false));
        }
        // Combined: the sentence is ahead of the reading cursor, as the live captions are.
        int ahead = inline ? 3 : 0;
        rows.Add((string.Join(' ', _sentences[_sentence].Take(_word + ahead)), _word + ahead < _sentences[_sentence].Length));

        var panel = new StackPanel();
        for (int r = 0; r < rows.Count; r++)
        {
            var (text, tentative) = rows[r];
            IReadOnlyList<TextRunStyle>? runs = null;
            if (inline)
            {
                int sentence = r == rows.Count - 1 ? _sentence : ((_sentence - (rows.Count - 1 - r)) % _sentences.Length + _sentences.Length) % _sentences.Length;
                string[] words = _sentences[sentence];
                int shown = Math.Min(words.Length, r == rows.Count - 1 ? _word + ahead : words.Length);
                var group = r == rows.Count - 1 && !_beat ? Groups().First(g => g.End > Math.Clamp(_word - 1, 0, words.Length - 1)) : (Start: -1, End: -1);
                text = string.Join(' ', Enumerable.Range(0, shown).Select(i => InlineWords.Token(words[i], DemoCue(words, i), _vm!.OverlayShowPauses)));
                runs = InlineWords.Runs(text, 0, i =>
                {
                    double e = _vm!.OverlayShowEmphasis ? Math.Clamp(DemoCue(words, i).Emphasis * _vm.OverlayEmphasisSensitivity, -1, 1) : 0;
                    if (i >= group.Start && i < group.End)
                    {
                        return (WordState.Current, e);
                    }
                    bool read = r < rows.Count - 1 || i < _word;
                    return (read ? WordState.Read : WordState.Unread, e);
                });
            }
            panel.Children.Add(new OutlinedTextBlock
            {
                Text = text,
                Runs = runs,
                PivotBrush = OverlayViewModel.ParseBrush(_vm!.OverlayPivotColor, Color.FromRgb(0xFF, 0x5A, 0x4D)),
                HighlightBrush = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
                FontFamily = new FontFamily(st.FontFamily),
                FontSize = st.FontSize,
                FontWeight = (FontWeight)Math.Clamp((int)st.FontWeight, 100, 950),
                TextAlignment = TextAlignment.Left,
                FontStyle = tentative ? FontStyle.Italic : FontStyle.Normal,
                Opacity = tentative ? 0.72 : 1,
                Fill = OverlayViewModel.ParseBrush(st.TextColor, Colors.White),
                Stroke = OverlayViewModel.ParseBrush(st.OutlineColor, Colors.Black),
                StrokeThickness = st.OutlineThickness,
            });
        }
        return new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 8, 18, 8),
            Margin = new Thickness(0, 4, 0, 0),
            Background = OverlayViewModel.BackgroundBrushOf(st.BackgroundColor, st.BackgroundOpacity),
            Child = panel,
        };
    }
}
