using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CaptionOverlay.App.Platform;
using CaptionOverlay.Core.Settings;

namespace CaptionOverlay.App.Overlay;

/// <summary>
/// Transparent, always-on-top, click-through caption window. Positioned in physical pixels relative to a
/// monitor's work area (DPI independent) and anchored at its bottom edge: it grows upwards with more text.
/// </summary>
public partial class OverlayWindow : Window
{
    private const double MinWidthFraction = 0.15;

    /// <summary>The panel's fade-out (0.6 s) plus a margin: after it the panel is invisible.</summary>
    private static readonly TimeSpan PanelFadeOut = TimeSpan.FromMilliseconds(700);

    private readonly OverlayViewModel _vm;
    private readonly OverlaySettings _settings;
    private readonly DispatcherTimer _moveTimer;
    private int _bottomPx;
    private bool _opened;
    private bool _heightUpdateQueued;
    private bool _userMoving;
    private long _lastContentChange;
    private DispatcherTimer? _shrinkTimer;
    private Border? _grip;
    private bool _gripFromLeft;
    private int _gripStartX;
    private PixelRect _gripStartRect;

    public OverlayWindow(OverlayViewModel vm, OverlaySettings settings)
    {
        InitializeComponent();
        _vm = vm;
        _settings = settings;
        DataContext = vm;
        _moveTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(350), DispatcherPriority.Background, (_, _) => OnMoveSettled());

        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(OverlayViewModel.ShowPanel))
            {
                UpdatePanelOpacity(animate: true);
            }
            else if (e.PropertyName == nameof(OverlayViewModel.IsEditMode))
            {
                Panel.Classes.Set("edit", _vm.IsEditMode);
            }
            OnContentChanged();
        };
        vm.WordShown += () => WordEffects.Pop(WordHost, vm.WordEmphasis);
        vm.Lines.CollectionChanged += (_, _) => OnContentChanged();
        PointerPressed += OnPointerPressed;
        PositionChanged += (_, _) =>
        {
            if (_userMoving)
            {
                _moveTimer.Stop();
                _moveTimer.Start();
            }
        };
        ScalingChanged += (_, _) => QueueHeightUpdate();
        LinesHost.SizeChanged += (_, e) =>
        {
            if (e.WidthChanged)
            {
                _vm.SetTextLayout(LinesHost.Bounds.Width, MeasureCaption);
            }
        };
        OpacitySlider.AddHandler(PointerReleasedEvent, (_, _) => _vm.CommitOpacity(), RoutingStrategies.Tunnel | RoutingStrategies.Bubble, handledEventsToo: true);
        foreach (var grip in new[] { LeftGrip, RightGrip })
        {
            grip.PointerPressed += OnGripPressed;
            grip.PointerMoved += OnGripMoved;
            grip.PointerReleased += OnGripReleased;
        }
        UpdatePanelOpacity(animate: false);
    }

    /// <summary>Raised after the user moved or resized the overlay (placement already written to settings).</summary>
    public event Action? PlacementChanged;

    public bool IsEditMode => _vm.IsEditMode;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _opened = true;
        MacWindow.MakeOverlay(this);
        MacWindow.SetClickThrough(this, !_vm.IsEditMode);
        ApplyPlacement();
    }

    protected override void OnClosed(EventArgs e)
    {
        _moveTimer.Stop();
        _shrinkTimer?.Stop();
        base.OnClosed(e);
    }

    public void SetEditMode(bool edit)
    {
        _vm.IsEditMode = edit;
        MacWindow.SetClickThrough(this, !edit);
        QueueHeightUpdate();
    }

    private void UpdatePanelOpacity(bool animate)
    {
        double to = _vm.ShowPanel ? 1 : 0;
        if (animate)
        {
            Anim.Opacity(Panel, to, TimeSpan.FromMilliseconds(to > 0 ? 150 : 600));
        }
        else
        {
            Anim.SetOpacity(Panel, to);
        }
    }

    // ───── Screens ─────

    private static string ScreenName(Screen s) => string.IsNullOrEmpty(s.DisplayName) ? $"{s.Bounds.X},{s.Bounds.Y}" : s.DisplayName;

    private Screen? FindScreen(string? name) =>
        string.IsNullOrEmpty(name) ? null : Screens.All.FirstOrDefault(s => ScreenName(s) == name);

    private Screen? ScreenOfWindow()
    {
        var rect = CurrentRect();
        return Screens.ScreenFromPoint(new PixelPoint(rect.X + rect.Width / 2, rect.Y + rect.Height / 2)) ?? Screens.Primary ?? Screens.All.FirstOrDefault();
    }

    private PixelRect CurrentRect()
    {
        double scale = RenderScaling;
        int w = double.IsNaN(Width) ? 800 : (int)Math.Round(Width * scale);
        int h = double.IsNaN(Height) ? 100 : (int)Math.Round(Height * scale);
        return new PixelRect(Position, new PixelSize(w, h));
    }

    private void SetRect(int left, int top, int width, int height)
    {
        double scale = RenderScaling;
        Width = width / scale;
        Height = height / scale;
        Position = new PixelPoint(left, top);
    }

    /// <summary>Places the overlay on the saved monitor, or bottom-centre of the primary monitor if it is gone.</summary>
    public void ApplyPlacement()
    {
        if (!_opened || (Screens.Primary ?? Screens.All.FirstOrDefault()) is null)
        {
            return;
        }
        var monitor = FindScreen(_settings.LastMonitor) ?? Screens.Primary ?? Screens.All[0];
        string name = ScreenName(monitor);
        var placement = _settings.Placements.GetValueOrDefault(name) ?? DefaultPlacement();
        var work = monitor.WorkingArea;
        int width = (int)Math.Round(work.Width * Math.Clamp(placement.Width, MinWidthFraction, 1));
        int left = work.X + (int)Math.Round(work.Width * Math.Clamp(placement.Left, 0, 1));
        left = Math.Clamp(left, work.X, Math.Max(work.X, work.Right - width));
        _bottomPx = Math.Clamp(work.Y + (int)Math.Round(work.Height * placement.Bottom), work.Y + 50, work.Bottom);
        int height = CurrentRect().Height > 0 ? CurrentRect().Height : 100;
        SetRect(left, _bottomPx - height, width, height);
        QueueHeightUpdate();
    }

    private OverlayPlacement DefaultPlacement()
    {
        double w = Math.Clamp(_settings.DefaultWidthFraction, MinWidthFraction, 1);
        return new OverlayPlacement { Left = (1 - w) / 2, Bottom = 0.93, Width = w };
    }

    /// <summary>Stores the current rect as fractions of the monitor it is on.</summary>
    private void SavePlacement()
    {
        if (!_opened || ScreenOfWindow() is not { } monitor)
        {
            return;
        }
        var rect = CurrentRect();
        var work = monitor.WorkingArea;
        string name = ScreenName(monitor);
        _bottomPx = rect.Bottom;
        _settings.LastMonitor = name;
        _settings.Placements[name] = new OverlayPlacement
        {
            Left = (rect.X - work.X) / (double)Math.Max(1, work.Width),
            Bottom = (rect.Bottom - work.Y) / (double)Math.Max(1, work.Height),
            Width = rect.Width / (double)Math.Max(1, work.Width),
        };
        PlacementChanged?.Invoke();
    }

    /// <summary>Width of <paramref name="text"/> on one line in the caption font (DIPs), for splitting captions into rows.</summary>
    private double MeasureCaption(string text) =>
        new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface(_vm.FontFamily, FontStyle.Normal, _vm.FontWeight, FontStretch.Normal), Math.Max(1, _vm.FontSize),
            Brushes.White).WidthIncludingTrailingWhitespace;

    private void OnContentChanged()
    {
        _lastContentChange = Stopwatch.GetTimestamp();
        QueueHeightUpdate();
    }

    private void QueueHeightUpdate()
    {
        if (_heightUpdateQueued)
        {
            return;
        }
        _heightUpdateQueued = true;
        Dispatcher.UIThread.Post(UpdateHeight, DispatcherPriority.Render);
    }

    /// <summary>
    /// Resizes the window to fit its content while keeping the bottom edge in place, sized for the end of the running
    /// line animations. While captions are visible the window only grows, with one text row of room to spare, and it
    /// shrinks only once the panel has faded out. The extra height above the panel is transparent (and click-through).
    /// </summary>
    private void UpdateHeight()
    {
        _heightUpdateQueued = false;
        if (!_opened)
        {
            return;
        }
        var rect = CurrentRect();
        double scale = RenderScaling;
        var available = new Size(rect.Width / scale, double.PositiveInfinity);
        RevealDecorator.MeasureFinalLayout = true;
        try
        {
            RevealDecorator.InvalidateAll(Root);
            Root.Measure(available);
        }
        finally
        {
            RevealDecorator.MeasureFinalLayout = false;
            RevealDecorator.InvalidateAll(Root);
        }
        int height = Math.Max(1, (int)Math.Ceiling(Root.DesiredSize.Height * scale));
        Root.Measure(available);

        int target;
        if (_vm.IsEditMode || rect.Bottom != _bottomPx)
        {
            target = height; // the user is arranging the overlay (or it moved): fit exactly
        }
        else if (height > rect.Height)
        {
            target = height + (int)Math.Ceiling(_vm.SpareFontSize * 1.3 * scale);
        }
        else if (height < rect.Height && !_vm.ShowPanel)
        {
            var sinceHidden = Stopwatch.GetElapsedTime(_lastContentChange);
            if (sinceHidden < PanelFadeOut)
            {
                _shrinkTimer ??= new DispatcherTimer(DispatcherPriority.Render);
                _shrinkTimer.Stop();
                _shrinkTimer.Interval = PanelFadeOut - sinceHidden;
                _shrinkTimer.Tick -= OnShrinkTimer;
                _shrinkTimer.Tick += OnShrinkTimer;
                _shrinkTimer.Start();
                return;
            }
            target = height;
        }
        else
        {
            return;
        }
        if (target != rect.Height || rect.Bottom != _bottomPx)
        {
            SetRect(rect.X, _bottomPx - target, rect.Width, target);
        }
    }

    private void OnShrinkTimer(object? sender, EventArgs e)
    {
        _shrinkTimer!.Stop();
        QueueHeightUpdate();
    }

    // ───── Edit mode: move and resize ─────

    private static bool IsInteractive(object? source)
    {
        for (var v = source as Visual; v is not null && v is not Window; v = v.GetVisualParent())
        {
            if (v is Button or Slider or Thumb)
            {
                return true;
            }
        }
        return false;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_vm.IsEditMode || e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || IsInteractive(e.Source))
        {
            return;
        }
        _userMoving = true;
        try
        {
            BeginMoveDrag(e);
        }
        catch (InvalidOperationException)
        {
            _userMoving = false;
            return;
        }
        _moveTimer.Stop();
        _moveTimer.Start();
    }

    private void OnMoveSettled()
    {
        _moveTimer.Stop();
        if (!_userMoving)
        {
            return;
        }
        _userMoving = false;
        SavePlacement();
        QueueHeightUpdate();
    }

    private void OnGripPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_vm.IsEditMode || sender is not Border grip || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        _grip = grip;
        _gripFromLeft = ReferenceEquals(grip, LeftGrip);
        _gripStartX = this.PointToScreen(e.GetPosition(this)).X;
        _gripStartRect = CurrentRect();
        e.Pointer.Capture(grip);
        e.Handled = true;
    }

    private void OnGripMoved(object? sender, PointerEventArgs e)
    {
        if (_grip is null || !ReferenceEquals(e.Pointer.Captured, _grip) || ScreenOfWindow() is not { } monitor)
        {
            return;
        }
        int delta = this.PointToScreen(e.GetPosition(this)).X - _gripStartX;
        // The window itself moves while resizing from the left: the pointer position is measured in screen pixels, not window pixels.
        int minWidth = (int)(monitor.WorkingArea.Width * MinWidthFraction);
        var r = _gripStartRect;
        int left = r.X;
        int width = r.Width;
        if (_gripFromLeft)
        {
            int newWidth = Math.Max(minWidth, width - delta);
            left += width - newWidth;
            width = newWidth;
        }
        else
        {
            width = Math.Max(minWidth, width + delta);
        }
        var current = CurrentRect();
        SetRect(left, current.Y, width, current.Height);
        QueueHeightUpdate();
    }

    private void OnGripReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_grip is null)
        {
            return;
        }
        e.Pointer.Capture(null);
        _grip = null;
        SavePlacement();
        QueueHeightUpdate();
    }
}
