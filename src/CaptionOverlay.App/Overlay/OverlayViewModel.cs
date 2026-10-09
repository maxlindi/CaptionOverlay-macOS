using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CaptionOverlay.Core.Captions;
using CaptionOverlay.Core.Prosody;
using CaptionOverlay.Core.Settings;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// One overlay row: a piece of an utterance (see <see cref="CaptionLineSplitter"/>), in progress (tentative) and later the
/// same row committed. Key = utterance id + row index, so a row keeps its place when the utterance is committed.
/// </summary>
public sealed partial class CaptionLineViewModel(string key) : ObservableObject
{
    public string Key { get; } = key;

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    /// <summary>Still being spoken: italic and dimmed until the final text arrives.</summary>
    [ObservableProperty]
    public partial bool IsTentative { get; set; }

    /// <summary>Scrolled out or discarded: animates away, then is removed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShown))]
    public partial bool IsLeaving { get; set; }

    public bool IsShown => !IsLeaving;

    /// <summary>Word styles of this row in Combined mode (cursor, emphasis); null in the plain caption.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<TextRunStyle>? Runs { get; set; }

    /// <summary>Dock effect of the plain caption: size factor per letter from the voice pitch; null if off or unknown.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<double>? Scales { get; set; }

    /// <summary>Which words of which utterance this row shows (Combined mode), to style them from the reading cursor.</summary>
    internal Guid UtteranceId { get; set; }

    internal int FirstWord { get; set; }

    internal IReadOnlyList<WordCue>? Cues { get; set; }

    internal DispatcherTimer? RemovalTimer { get; set; }
}

public sealed partial class OverlayViewModel : ObservableObject
{
    private readonly DispatcherTimer _fadeTimer;
    private DateTime _lastActivity = DateTime.UtcNow;
    private OverlaySettings _settings;
    private CaptionSnapshot? _lastSnapshot;
    private double _rowWidth;
    private Func<string, double>? _measure;

    public OverlayViewModel(OverlaySettings settings)
    {
        _settings = settings;
        ApplyStyle(settings);
        _fadeTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => CheckFade(), Dispatcher.CurrentDispatcher);
        _fadeTimer.Start();
    }

    /// <summary>Raised when the user changed styling from the edit toolbar (persist it).</summary>
    public event Action? StyleEdited;

    /// <summary>Raised when the user clicks "Done" in edit mode.</summary>
    public event Action? EditFinished;

    public ObservableCollection<CaptionLineViewModel> Lines { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPanel), nameof(ShowPlaceholder))]
    public partial bool IsEditMode { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPanel))]
    public partial bool IsFaded { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; } = "";

    [ObservableProperty]
    public partial FontFamily FontFamily { get; set; } = new("Segoe UI");

    [ObservableProperty]
    public partial double FontSize { get; set; }

    [ObservableProperty]
    public partial FontWeight FontWeight { get; set; }

    [ObservableProperty]
    public partial Brush TextBrush { get; set; } = Brushes.White;

    [ObservableProperty]
    public partial Brush OutlineBrush { get; set; } = Brushes.Black;

    [ObservableProperty]
    public partial double OutlineThickness { get; set; }

    [ObservableProperty]
    public partial Brush BackgroundBrush { get; set; } = Brushes.Transparent;

    [ObservableProperty]
    public partial double BackgroundOpacity { get; set; }

    [ObservableProperty]
    public partial int LinesShown { get; set; }

    // ───── Fast Reading style (independent of the caption style above) ─────

    public FontFamily FrFontFamily { get; private set; } = new("Segoe UI");

    public double FrFontSize { get; private set; } = 44;

    public FontWeight FrFontWeight { get; private set; } = FontWeights.SemiBold;

    public Brush FrTextBrush { get; private set; } = Brushes.White;

    public Brush FrOutlineBrush { get; private set; } = Brushes.Black;

    public double FrOutlineThickness { get; private set; } = 2;

    public Brush FrBackgroundBrush { get; private set; } = Brushes.Transparent;

    public Brush PivotBrush { get; private set; } = Brushes.OrangeRed;

    /// <summary>Pill behind the word being read in the caption (Combined mode).</summary>
    public Brush WordHighlightBrush { get; } = FrozenBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));

    /// <summary>Space around the pivot letter, see <see cref="PivotLayout.Margin"/>.</summary>
    public Thickness PivotMargin { get; private set; }

    public double PivotFontSize => PivotLayout.FontSize(FrFontSize, _settings.PivotScale);

    public double WordRowMinHeight => PivotLayout.RowMinHeight(FrFontSize, PivotFontSize, FrOutlineThickness);

    /// <summary>Font size that decides how much room the overlay window keeps above its content.</summary>
    public double SpareFontSize => ShowLines ? FontSize : FrFontSize;

    /// <summary>A word, or the dots of a speech pause, is on screen (Fast Reading alone; in Combined mode the word is marked in the caption).</summary>
    private bool HasWord => !ShowLines && (WordPivot.Length > 0 || PauseText.Length > 0);

    public bool HasContent => HasWord || Lines.Any(l => !l.IsLeaving);

    public bool ShowPanel => IsEditMode || (HasContent && !IsFaded);

    public bool ShowPlaceholder => IsEditMode && !HasContent;

    /// <summary>Boxes show only while they have something: no empty background strip below or above a part.</summary>
    public bool ShowWordBox => WordMode && !ShowLines && (HasWord || IsEditMode);

    public bool ShowCaptionBox => ShowLines && (IsEditMode || Lines.Any(l => !l.IsLeaving));

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(HasContent) or nameof(ShowLines) or nameof(WordMode) or nameof(IsEditMode) or nameof(WordPivot) or nameof(PauseText))
        {
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowWordBox)));
            base.OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowCaptionBox)));
        }
    }

    public void ApplyStyle(OverlaySettings s)
    {
        _settings = s;
        FontFamily = new FontFamily(s.FontFamily);
        FontSize = s.FontSize;
        FontWeight = FontWeight.FromOpenTypeWeight(Math.Clamp(s.FontWeight, 100, 950));
        TextBrush = ParseBrush(s.TextColor, Colors.White);
        OutlineBrush = ParseBrush(s.OutlineColor, Colors.Black);
        OutlineThickness = s.OutlineThickness;
        BackgroundOpacity = s.BackgroundOpacity;
        LinesShown = Math.Max(1, s.LinesShown);
        RevealDecorator.Enabled = s.AnimateLines;
        SetWordMode(s.Mode != OverlayMode.Caption);
        SetShowLines(s.Mode != OverlayMode.FastReading);
        IsInline = s.Mode == OverlayMode.Combined;

        var fr = s.FastReadingStyle;
        FrFontFamily = new FontFamily(fr.FontFamily);
        FrFontSize = fr.FontSize;
        FrFontWeight = FontWeight.FromOpenTypeWeight(Math.Clamp(fr.FontWeight, 100, 950));
        FrTextBrush = ParseBrush(fr.TextColor, Colors.White);
        FrOutlineBrush = ParseBrush(fr.OutlineColor, Colors.Black);
        FrOutlineThickness = fr.OutlineThickness;
        FrBackgroundBrush = BackgroundBrushOf(fr.BackgroundColor, fr.BackgroundOpacity);
        PivotBrush = ParseBrush(s.PivotColor, Color.FromRgb(0xFF, 0x5A, 0x4D));
        PivotMargin = PivotLayout.Margin(FrFontSize, PivotFontSize, s.PivotSpacing, FrOutlineThickness);
        foreach (string name in new[]
        {
            nameof(FrFontFamily), nameof(FrFontSize), nameof(FrFontWeight), nameof(FrTextBrush), nameof(FrOutlineBrush),
            nameof(FrOutlineThickness), nameof(FrBackgroundBrush), nameof(PivotBrush), nameof(PivotMargin), nameof(PivotFontSize),
            nameof(WordRowMinHeight), nameof(SpareFontSize),
        })
        {
            OnPropertyChanged(name);
        }
        UpdateWordLook();

        UpdateBackground();
        Refresh(); // the font may have changed: split again
    }

    /// <summary>
    /// Width available for one row of text and a function measuring text in the caption font (both in DIPs), set by
    /// the window. Until they are known, each utterance is one row.
    /// </summary>
    public void SetTextLayout(double rowWidth, Func<string, double> measure)
    {
        if (Math.Abs(rowWidth - _rowWidth) < 0.5 && _measure is not null)
        {
            return;
        }
        _rowWidth = rowWidth;
        _measure = measure;
        Refresh();
    }

    /// <summary>Splits the last captions again (width or font changed).</summary>
    public void Refresh()
    {
        if (ShowLines && _lastSnapshot is { } snapshot)
        {
            Render(snapshot);
        }
    }

    /// <summary>
    /// Renders the newest rows: committed captions and the tentative one, each split into rows that fit the width
    /// (<see cref="CaptionLineSplitter"/>); <see cref="LinesShown"/> counts rows. UI thread only. Rows are diffed,
    /// never rebuilt: the tentative rows of an utterance become its committed rows in place (italic → normal, no jump),
    /// new rows grow in at the bottom and old ones animate out at the top (see <see cref="RevealDecorator"/>).
    /// </summary>
    public void Update(CaptionSnapshot snapshot)
    {
        _lastSnapshot = snapshot;
        if (WordMode)
        {
            EnqueueWords(snapshot);
        }
        if (ShowLines)
        {
            Render(snapshot);
        }
        _lastActivity = DateTime.UtcNow;
        IsFaded = false;
        OnPropertyChanged(nameof(ShowPanel));
    }

    // ───── Word by word (RSVP) ─────

    private readonly record struct QueuedWord(string Text, WordCue? Cue, Guid Id, int Index);

    private readonly Queue<QueuedWord> _wordQueue = new();
    private bool _beatShown;
    private readonly Dictionary<Guid, int> _wordsEmitted = [];
    private DispatcherTimer? _wordTimer;
    private bool _seedWords;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasContent), nameof(ShowPanel))]
    public partial bool WordMode { get; set; }

    /// <summary>Current word, split at its pivot letter so the pivot stays at one fixed spot.</summary>
    [ObservableProperty]
    public partial string WordBefore { get; set; } = "";

    [ObservableProperty]
    public partial string WordPivot { get; set; } = "";

    [ObservableProperty]
    public partial string WordAfter { get; set; } = "";

    /// <summary>Dots shown for a speech pause, instead of a word ("• • •"); empty while a word is shown.</summary>
    [ObservableProperty]
    public partial string PauseText { get; set; } = "";

    /// <summary>How the current word was spoken (-1 quiet … +1 loud), for the pop animation of the window.</summary>
    public double WordEmphasis { get; private set; }

    /// <summary>A new word was put on screen (after its text and look are set); the window plays the pop animation.</summary>
    public event Action? WordShown;

    /// <summary>Colour and weight of the current word: loud words are bright and bold, quiet ones dim.</summary>
    [ObservableProperty]
    public partial Brush WordTextBrush { get; set; } = Brushes.White;

    [ObservableProperty]
    public partial FontWeight WordFontWeight { get; set; } = FontWeights.SemiBold;

    /// <summary>Combined mode: Fast Reading runs inside the caption lines (reading cursor, emotions in the words).</summary>
    private bool IsInline { get => _isInline; set { if (_isInline != value) { _isInline = value; ResetInline(); } } }

    private bool _isInline;

    /// <summary>The words read so far per utterance, and the group being read now (id, first and last word index).</summary>
    private readonly Dictionary<Guid, int> _wordsRead = [];
    private (Guid Id, int First, int Last)? _current;

    private void ResetInline()
    {
        _current = null;
        foreach (var line in Lines)
        {
            line.Runs = null;
        }
        Refresh();
    }

    /// <summary>Caption lines are shown (Caption and Combined mode).</summary>
    [ObservableProperty]
    public partial bool ShowLines { get; set; } = true;

    private void SetShowLines(bool on)
    {
        if (on == ShowLines)
        {
            return;
        }
        ShowLines = on;
        if (on)
        {
            Refresh();
            return;
        }
        foreach (var line in Lines.ToList())
        {
            line.RemovalTimer?.Stop();
            Lines.Remove(line);
        }
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(ShowPanel));
    }

    private void SetWordMode(bool on)
    {
        if (on == WordMode)
        {
            return;
        }
        ResetWords();
        WordMode = on;
        if (on)
        {
            // Text that is already on screen is not read out again: mark it as shown.
            _seedWords = _lastSnapshot is not null;
            if (_lastSnapshot is { } snapshot)
            {
                EnqueueWords(snapshot);
            }
        }
    }

    private void EnqueueWords(CaptionSnapshot snapshot)
    {
        if (snapshot.Lines.Count == 0 && snapshot.Tentative is null)
        {
            ResetWords();
            _seedWords = false;
            return;
        }
        if (_wordsEmitted.Count > 500)
        {
            _wordsEmitted.Clear();
            _wordsRead.Clear();
        }
        foreach (var line in snapshot.Lines)
        {
            TakeNewWords(line.UtteranceId, line.Text, line.Cues, final: true);
        }
        if (snapshot.Tentative is { } t)
        {
            TakeNewWords(t.UtteranceId, t.Text, t.Cues, final: false);
        }
        _seedWords = false;
        if (_wordQueue.Count > 0 && _wordTimer is null or { IsEnabled: false })
        {
            ShowNextWord();
        }
    }

    private void TakeNewWords(Guid id, string text, IReadOnlyList<WordCue>? cues, bool final)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        // While still being spoken the last word may be incomplete or revised: hold it back.
        int stable = final ? words.Length : words.Length - 1;
        _wordsEmitted.TryGetValue(id, out int done);
        if (_seedWords)
        {
            _wordsEmitted[id] = Math.Max(done, stable); // old text from before the mode was switched on
            _wordsRead[id] = Math.Max(_wordsRead.GetValueOrDefault(id), stable);
            return;
        }
        for (int i = done; i < stable; i++)
        {
            _wordQueue.Enqueue(new QueuedWord(words[i], cues is not null && i < cues.Count ? cues[i] : null, id, i));
        }
        _wordsEmitted[id] = Math.Max(done, stable);
    }

    private void ResetWords()
    {
        _wordQueue.Clear();
        _wordsEmitted.Clear();
        _wordsRead.Clear();
        _wordTimer?.Stop();
        _beatShown = false;
        _current = null;
        PauseText = "";
        SetWord("", 0);
    }

    /// <summary>Colour and weight of the shown word from how loudly it was spoken.</summary>
    private void UpdateWordLook()
    {
        var baseColor = FrTextBrush is SolidColorBrush solid ? solid.Color : Colors.White;
        WordTextBrush = WordEffects.TextBrush(baseColor, WordEmphasis);
        WordFontWeight = WordEffects.Weight(FrFontWeight, WordEmphasis);
    }

    private void ShowNextWord()
    {
        if (_wordQueue.Count == 0)
        {
            _wordTimer?.Stop();
            if (_current is not null)
            {
                _current = null; // everything is read: the marker leaves the caption
                RefreshRuns();
            }
            return;
        }
        var first = _wordQueue.Peek();
        // A pause in the speech before this word is shown as dots first (not while catching up on a backlog).
        if (_settings.ShowPauses && !_beatShown && _wordQueue.Count <= 10 && first.Cue is { } cue && cue.PauseBeforeMs >= WordEffects.PauseBeatMinMs)
        {
            _beatShown = true;
            _current = null;
            SetWord("", 0);
            PauseText = WordEffects.PauseDots(cue.PauseBeforeMs);
            _lastActivity = DateTime.UtcNow;
            StartWordTimer(Math.Min(cue.PauseBeforeMs, 1600) * 0.8);
            return;
        }
        _beatShown = false;
        PauseText = "";
        _wordQueue.Dequeue();
        string word = first.Text;
        double emphasis = first.Cue?.Emphasis ?? 0;
        double delay = WordDelayMs(word, _wordQueue.Count, _settings.WordsPerMinute);
        int lastIndex = first.Index;
        if (_settings.WordGroupSize > 1)
        {
            // Words that belong together are read in one glance ("a lot of", "der Hund", "give up"); never across punctuation or a pause.
            while (_wordQueue.Count > 0 && _wordQueue.Peek().Id == first.Id && WordGrouping.ShouldBind(word, _wordQueue.Peek().Text, _settings.WordGroupSize)
                   && !(_settings.ShowPauses && _wordQueue.Peek().Cue is { PauseBeforeMs: >= WordEffects.PauseBeatMinMs }))
            {
                var next = _wordQueue.Dequeue();
                delay += WordDelayMs(next.Text, _wordQueue.Count, _settings.WordsPerMinute) * 0.6;
                word = word + " " + next.Text;
                lastIndex = next.Index;
                if (Math.Abs(next.Cue?.Emphasis ?? 0) > Math.Abs(emphasis))
                {
                    emphasis = next.Cue!.Emphasis;
                }
            }
        }
        _current = (first.Id, first.Index, lastIndex);
        _wordsRead[first.Id] = Math.Max(_wordsRead.GetValueOrDefault(first.Id), lastIndex + 1);
        SetWord(word, emphasis);
        _lastActivity = DateTime.UtcNow;
        StartWordTimer(delay);
    }

    private void StartWordTimer(double ms)
    {
        _wordTimer ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher.CurrentDispatcher);
        _wordTimer.Tick -= OnWordTick;
        _wordTimer.Tick += OnWordTick;
        _wordTimer.Interval = TimeSpan.FromMilliseconds(ms);
        _wordTimer.Start();
    }

    private void OnWordTick(object? sender, EventArgs e) => ShowNextWord();

    /// <summary>How long a word stays: base speed, longer for long words, breathing pauses at punctuation, faster when behind.</summary>
    internal static double WordDelayMs(string word, int queued, double wordsPerMinute = 250)
    {
        double baseMs = 60000.0 / Math.Clamp(wordsPerMinute, 60, 900);
        string letters = word.Trim('"', '\'', ')', ']', '»', '“', '”', '„', '…');
        double factor = 1;
        int len = word.Count(char.IsLetterOrDigit);
        if (len > 6)
        {
            factor += Math.Min(0.6, (len - 6) * 0.1);
        }
        if (letters.EndsWith('.') || letters.EndsWith('!') || letters.EndsWith('?'))
        {
            factor += 1.3;
        }
        else if (letters.EndsWith(',') || letters.EndsWith(';') || letters.EndsWith(':') || letters.EndsWith('–') || letters.EndsWith('-'))
        {
            factor += 0.6;
        }
        double catchUp = queued > 10 ? Math.Max(0.5, 10.0 / queued) : 1;
        return baseMs * factor * catchUp;
    }

    private void SetWord(string word, double emphasis)
    {
        WordEmphasis = _settings.ShowEmphasis ? Math.Clamp(emphasis * _settings.EmphasisSensitivity, -1, 1) : 0;
        UpdateWordLook();
        (WordBefore, WordPivot, WordAfter) = PivotLayout.Split(word);
        if (word.Length > 0)
        {
            WordShown?.Invoke();
        }
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(ShowPanel));
        RefreshRuns();
    }

    /// <summary>Combined mode: styles the words of every row from the reading cursor and the emphasis of each word.</summary>
    private void RefreshRuns()
    {
        if (!IsInline)
        {
            return;
        }
        foreach (var line in Lines)
        {
            UpdateRuns(line);
        }
    }

    private void UpdateRuns(CaptionLineViewModel line)
    {
        if (!IsInline)
        {
            line.Runs = null;
            var scales = _settings.DockPitch ? DockLetters.Scales(line.Text, line.FirstWord, line.Cues, _settings.EmphasisSensitivity) : null;
            if (!(scales is null && line.Scales is null) && (scales is null || line.Scales is null || !scales.SequenceEqual(line.Scales)))
            {
                line.Scales = scales;
            }
            return;
        }
        line.Scales = null;
        int read = _wordsRead.GetValueOrDefault(line.UtteranceId);
        var runs = InlineWords.Runs(line.Text, line.FirstWord, i =>
        {
            double emphasis = _settings.ShowEmphasis && line.Cues is { } cues && i < cues.Count
                ? Math.Clamp(cues[i].Emphasis * _settings.EmphasisSensitivity, -1, 1)
                : 0;
            if (_current is { } c && c.Id == line.UtteranceId && i >= c.First && i <= c.Last)
            {
                return (WordState.Current, emphasis);
            }
            return (i < read ? WordState.Read : WordState.Unread, emphasis);
        });
        if (line.Runs is null || !line.Runs.SequenceEqual(runs))
        {
            line.Runs = runs;
        }
    }

    private void Render(CaptionSnapshot snapshot)
    {
        var rows = new List<RowSpec>();
        foreach (var line in snapshot.Lines)
        {
            AddRows(rows, line.UtteranceId, line.Text, line.Cues, tentative: false);
        }
        if (snapshot.Tentative is { } tentative)
        {
            AddRows(rows, tentative.UtteranceId, StableText(tentative.UtteranceId, tentative.Text), tentative.Cues, tentative: true);
        }
        else
        {
            _stable = null;
        }
        var wanted = rows.TakeLast(LinesShown).ToList();

        foreach (var line in Lines.Where(l => !l.IsLeaving && !wanted.Any(w => w.Key == l.Key)).ToList())
        {
            Leave(line);
        }

        // Insert or update in the wanted order; leaving rows keep their place until their animation is over.
        for (int i = 0; i < wanted.Count; i++)
        {
            var (key, text, isTentative, utteranceId, firstWord, cues) = wanted[i];
            var line = Lines.FirstOrDefault(l => l.Key == key);
            if (line is null)
            {
                line = new CaptionLineViewModel(key);
                var nextWanted = wanted.Skip(i + 1).Select(w => Lines.FirstOrDefault(l => l.Key == w.Key)).FirstOrDefault(l => l is not null);
                Lines.Insert(nextWanted is null ? Lines.Count : Lines.IndexOf(nextWanted), line);
            }
            else if (line.IsLeaving)
            {
                // Wanted again (e.g. committed right after the next utterance's tentative text replaced it).
                line.RemovalTimer?.Stop();
                line.IsLeaving = false;
            }
            line.UtteranceId = utteranceId;
            line.FirstWord = firstWord;
            line.Cues = cues;
            line.Text = text;
            line.IsTentative = isTentative;
            UpdateRuns(line);
        }

        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(ShowPanel));
        OnPropertyChanged(nameof(ShowPlaceholder));
    }

    /// <summary>The words of the running text as first shown, so a live caption does not jump around while the recogniser revises it.</summary>
    private (Guid Id, List<string> Shown, HashSet<int> Settled)? _stable;

    /// <summary>
    /// Live captions: a word that is recognised the same way keeps the spelling it was shown with (the recogniser keeps
    /// changing commas, full stops and capitals of earlier words, which would shift every word behind them). The last two
    /// words may still change; from the third last on a word takes its punctuation once and then stays. A really different
    /// word replaces the words from there on. The number of words stays the same.
    /// </summary>
    private string StableText(Guid utteranceId, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (_stable is not { } s || s.Id != utteranceId)
        {
            s = (utteranceId, [], []);
        }
        var shown = new List<string>(words.Length);
        bool same = true;
        for (int i = 0; i < words.Length; i++)
        {
            if (same && i < s.Shown.Count && Plain(s.Shown[i]) == Plain(words[i]))
            {
                shown.Add(i < words.Length - 2 && s.Settled.Add(i) ? words[i] : s.Shown[i]);
                continue;
            }
            if (same)
            {
                s.Settled.RemoveWhere(k => k >= i);
                same = false;
            }
            shown.Add(words[i]);
        }
        _stable = (utteranceId, shown, s.Settled);
        return string.Join(' ', shown);
    }

    private static string Plain(string word) => new(word.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    private readonly record struct RowSpec(string Key, string Text, bool Tentative, Guid UtteranceId, int FirstWord, IReadOnlyList<WordCue>? Cues);

    private void AddRows(List<RowSpec> rows, Guid utteranceId, string text, IReadOnlyList<WordCue>? cues, bool tentative)
    {
        // OutlinedTextBlock wraps at its width minus the outline on both sides; a little spare, so a row measured here never
        // wraps differently there. Combined mode: more, loud words are a bit larger.
        double width = (_rowWidth - 2 * OutlineThickness) * (IsInline ? 0.92 : 0.97);
        if (IsInline)
        {
            // Pauses of the speaker become dots in front of the word they precede; row splitting keeps them together.
            string[] words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            text = string.Join(' ', words.Select((w, i) => InlineWords.Token(w, cues is not null && i < cues.Count ? cues[i] : null, _settings.ShowPauses)));
        }
        var pieces = _measure is { } measure ? CaptionLineSplitter.Split(text, width, measure) : [text];
        int first = 0;
        for (int i = 0; i < pieces.Count; i++)
        {
            rows.Add(new RowSpec(string.Create(CultureInfo.InvariantCulture, $"{utteranceId:N}/{i}"), pieces[i], tentative, utteranceId, first, cues));
            first += pieces[i].Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        }
    }

    private void Leave(CaptionLineViewModel line)
    {
        line.IsLeaving = true;
        line.RemovalTimer ??= new DispatcherTimer(RevealDecorator.Duration + TimeSpan.FromMilliseconds(60), DispatcherPriority.Background, (_, _) =>
        {
            line.RemovalTimer!.Stop();
            if (line.IsLeaving)
            {
                Lines.Remove(line);
            }
        }, Dispatcher.CurrentDispatcher);
        line.RemovalTimer.Stop();
        line.RemovalTimer.Start();
    }

    partial void OnBackgroundOpacityChanged(double value) => UpdateBackground();

    partial void OnFontSizeChanged(double value) => OnPropertyChanged(nameof(SpareFontSize));

    partial void OnShowLinesChanged(bool value) => OnPropertyChanged(nameof(SpareFontSize));

    partial void OnLinesShownChanged(int value) => Refresh();

    [RelayCommand]
    private void IncreaseFont() => EditFontSize(+2);

    [RelayCommand]
    private void DecreaseFont() => EditFontSize(-2);

    [RelayCommand]
    private void MoreLines() => EditStyle(() => _settings.LinesShown = LinesShown = Math.Min(8, LinesShown + 1));

    [RelayCommand]
    private void FewerLines() => EditStyle(() => _settings.LinesShown = LinesShown = Math.Max(1, LinesShown - 1));

    [RelayCommand]
    private void Done() => EditFinished?.Invoke();

    /// <summary>Called by the opacity slider after the user releases it.</summary>
    public void CommitOpacity() => EditStyle(() => _settings.BackgroundOpacity = BackgroundOpacity);

    private void EditStyle(Action change)
    {
        change();
        StyleEdited?.Invoke();
    }

    /// <summary>The toolbar's font buttons change the style of what is shown: Fast Reading alone, otherwise the captions.</summary>
    private void EditFontSize(double delta) => EditStyle(() =>
    {
        if (!ShowLines)
        {
            _settings.FastReadingStyle.FontSize = Math.Clamp(_settings.FastReadingStyle.FontSize + delta, 10, 160);
            ApplyStyle(_settings);
        }
        else
        {
            _settings.FontSize = FontSize = Math.Clamp(FontSize + delta, 10, 160);
        }
    });

    internal static Brush BackgroundBrushOf(string color, double opacity)
    {
        var c = ParseBrush(color, Colors.Black).Color;
        c.A = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        var brush = new SolidColorBrush(c);
        brush.Freeze();
        return brush;
    }

    private void UpdateBackground()
    {
        var color = ParseBrush(_settings.BackgroundColor, Colors.Black).Color;
        color.A = (byte)Math.Round(Math.Clamp(BackgroundOpacity, 0, 1) * 255);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        BackgroundBrush = brush;
    }

    private void CheckFade()
    {
        double timeout = _settings.FadeTimeoutSec;
        if (!IsEditMode && timeout > 0 && HasContent && !IsFaded && DateTime.UtcNow - _lastActivity > TimeSpan.FromSeconds(timeout))
        {
            IsFaded = true;
        }
    }

    private static Brush FrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    internal static SolidColorBrush ParseBrush(string? text, Color fallback)
    {
        Color color;
        try
        {
            color = text is null ? fallback : (Color)ColorConverter.ConvertFromString(text);
        }
        catch (FormatException)
        {
            color = fallback;
        }
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
