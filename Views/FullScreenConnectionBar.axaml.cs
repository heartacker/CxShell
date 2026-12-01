using System;
using AtomUI.Data;
using AtomUI.Theme.Resources;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CxShell.Services;
using CxShell.ViewModels;
using AtomToolTip = AtomUI.Desktop.Controls.ToolTip;

namespace CxShell.Views;

/// <summary>
/// Floating connection bar for full screen, modelled on the mstsc bar: pin,
/// link quality, endpoint, then minimize / leave full screen / close session.
/// <para>
/// The bar is laid out at the top centre at all times but stays transparent and
/// hit-test invisible. It shows itself for three seconds on entering full
/// screen, and after that resting the pointer in the top strip for half a
/// second reveals it - every reveal is followed by the same three second
/// auto-hide. The pin keeps it on screen instead.
/// </para>
/// </summary>
public partial class FullScreenConnectionBar : UserControl
{
    /// <summary>How long the pointer has to rest in the top strip.</summary>
    private static readonly TimeSpan RevealDelay = TimeSpan.FromMilliseconds(500);

    /// <summary>How long the bar stays up after it was revealed.</summary>
    private static readonly TimeSpan AutoHideDelay = TimeSpan.FromSeconds(3);

    private const double HotZoneHeight = 8;
    private const double HotZoneHorizontalSlop = 40;
    private const double BarHitPadding = 10;
    private const double FallbackBarWidth = 420;

    public static readonly StyledProperty<bool> IsFullScreenActiveProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, bool>(nameof(IsFullScreenActive));

    public static readonly StyledProperty<bool> IsPinnedProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, bool>(nameof(IsPinned));

    public static readonly StyledProperty<string?> EndpointProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, string?>(nameof(Endpoint));

    public static readonly StyledProperty<int> QualityLevelProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, int>(nameof(QualityLevel));

    public static readonly StyledProperty<bool> IsQualityVisibleProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, bool>(nameof(IsQualityVisible), true);

    public static readonly StyledProperty<string?> ColorQualityProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, string?>(nameof(ColorQuality));

    public static readonly StyledProperty<bool> ShowQualityMenuProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, bool>(nameof(ShowQualityMenu));

    private readonly DispatcherTimer _revealTimer;
    private readonly DispatcherTimer _hideTimer;
    private TopLevel? _topLevel;
    private bool _isShown;
    private bool _pointerInsideBar;
    private bool _externalPopupOpen;

    public FullScreenConnectionBar()
    {
        InitializeComponent();

        _revealTimer = new DispatcherTimer { Interval = RevealDelay };
        _revealTimer.Tick += OnRevealTimerTick;
        _hideTimer = new DispatcherTimer { Interval = AutoHideDelay };
        _hideTimer.Tick += OnHideTimerTick;

        // The quality dropdown is a real submenu, so while it is open the bar
        // must not auto-hide under the pointer that moved into the popup. The
        // menu item type has no public SubmenuClosed event, so track the
        // IsSubMenuOpen property instead.
        QualityMenuRoot.PropertyChanged += OnQualityMenuRootPropertyChanged;

        ApplyLocalizedText();
        UpdatePinVisual();
        UpdateSignalBars();
    }

    /// <summary>Raised when the window should be minimized.</summary>
    public event EventHandler? MinimizeRequested;

    /// <summary>Raised when the window should leave full screen.</summary>
    public event EventHandler? RestoreRequested;

    /// <summary>Raised when the current session should be closed.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Raised when the user toggles the pin, so the host can persist it.</summary>
    public event EventHandler? PinnedChanged;

    public event Action<RdpWorkspaceTabItem>? TabSelected;
    public event Action<RdpWorkspaceTabItem>? TabCloseRequested;
    public event Action<Control>? MultiMonitorRequested;

    /// <summary>
    /// Raised with one of "Auto", "32", "24", "16", "15", "8" when the user
    /// picks a picture quality; the host routes it to the session's
    /// <see cref="RdpViewModel.SetColorQualityCommand"/>.
    /// </summary>
    public event Action<string>? ColorQualitySelected;

    /// <summary>Raised when the user toggles the session monitoring overlay.</summary>
    public event Action? MonitorToggleRequested;
    public event Action? TaskbarModeToggleRequested;
    public event Action? KeepTaskbarToggleRequested;
    public event Action? ToggleFullScreenRequested;
    public event Action? InteractionCompleted;
#pragma warning disable CS0067
    public event Action<PointerPressedEventArgs>? DragRestoreRequested;
#pragma warning restore CS0067

    public bool ShowTabSwitcher
    {
        get => TabSwitcherScroll.IsVisible;
        set
        {
            TabSwitcherScroll.IsVisible = value;
            EndpointText.IsVisible = !value;
        }
    }

    public System.Collections.IEnumerable? TabItemsSource
    {
        get => FloatingTabItems.ItemsSource;
        set => FloatingTabItems.ItemsSource = value;
    }

    public bool ShowMultiMonitorButton
    {
        get => MultiMonitorButton.IsVisible;
        set
        {
            MultiMonitorButton.IsVisible = value;
            UpdateExtraActionsDivider();
        }
    }

    public bool IsMultiMonitorEnabled
    {
        get => MultiMonitorButton.IsEnabled;
        set => MultiMonitorButton.IsEnabled = value;
    }

    private bool _isMultiMonitorActive;

    /// <summary>
    /// True while the session really drives a custom monitor layout. The label
    /// picks up the accent colour in that case, so the bar shows at a glance
    /// whether the remote desktop still spans a single screen.
    /// </summary>
    public bool IsMultiMonitorActive
    {
        get => _isMultiMonitorActive;
        set
        {
            if (_isMultiMonitorActive == value)
                return;

            _isMultiMonitorActive = value;
            UpdateMultiMonitorVisual();
        }
    }

    public bool ShowTaskbarModeButton
    {
        get => TaskbarModeButton.IsVisible;
        set
        {
            TaskbarModeButton.IsVisible = value;
            UpdateExtraActionsDivider();
        }
    }

    /// <summary>Current picture quality ("Auto"/"32"/"24"/"16"/"15"/"8"), for the menu check mark.</summary>
    public string? ColorQuality
    {
        get => GetValue(ColorQualityProperty);
        set => SetValue(ColorQualityProperty, value);
    }

    /// <summary>Whether the picture-quality menu is offered at all (RDP sessions only).</summary>
    public bool ShowQualityMenu
    {
        get => GetValue(ShowQualityMenuProperty);
        set => SetValue(ShowQualityMenuProperty, value);
    }

    public static readonly StyledProperty<bool> IsMonitorOverlayActiveProperty =
        AvaloniaProperty.Register<FullScreenConnectionBar, bool>(nameof(IsMonitorOverlayActive));

    /// <summary>
    /// True while the monitoring overlay is shown; accents the button so the
    /// toggle state is visible at a glance.
    /// </summary>
    public bool IsMonitorOverlayActive
    {
        get => GetValue(IsMonitorOverlayActiveProperty);
        set => SetValue(IsMonitorOverlayActiveProperty, value);
    }

    public string TaskbarModeLabel
    {
        get => TaskbarModeButton.Content?.ToString() ?? "保留任务栏";
        set => TaskbarModeButton.Content = value;
    }

    /// <summary>
    /// Shows the taskbar-visible full screen button at the left end of the bar.
    /// Only hosts that own that presentation turn it on; the mode hides the
    /// title bar that otherwise carries the same glyph.
    /// </summary>
    public bool ShowKeepTaskbarButton
    {
        get => KeepTaskbarButton.IsVisible;
        set => KeepTaskbarButton.IsVisible = value;
    }

    private bool _isKeepTaskbarActive;

    /// <summary>
    /// True while the window keeps the desktop taskbar. The glyph picks up the
    /// accent colour in that case, matching the multi-monitor button, so the bar
    /// shows which of the two full screen presentations is in force.
    /// </summary>
    public bool IsKeepTaskbarActive
    {
        get => _isKeepTaskbarActive;
        set
        {
            if (_isKeepTaskbarActive == value)
                return;

            _isKeepTaskbarActive = value;
            ApplyKeepTaskbarVisual();
            ApplyLocalizedText();
        }
    }

    public bool ShowMinimizeButton
    {
        get => MinimizeButton.IsVisible;
        set => MinimizeButton.IsVisible = value;
    }

    private bool _showFullScreenButton;

    public bool ShowFullScreenButton
    {
        get => _showFullScreenButton;
        set
        {
            _showFullScreenButton = value;
            UpdateFullScreenVisual();
        }
    }

    /// <summary>
    /// Picks which half of the full screen toggle is on screen. The bar only
    /// lives while full screen is active, so in practice this shows the inward
    /// arrows - the same glyph the caption button uses to leave.
    /// </summary>
    private void UpdateFullScreenVisual()
    {
        FullScreenButton.IsVisible = _showFullScreenButton && !IsFullScreenActive;
        ExitFullScreenButton.IsVisible = _showFullScreenButton && IsFullScreenActive;
    }

    /// <summary>
    /// The restore button leaves full screen (or the taskbar-visible mode). A
    /// bar that also shows the full screen toggle does not need it: the toggle
    /// goes both ways, and two neighbouring buttons that both leave full screen
    /// read as a mistake. Bars without the toggle (main window, monitor window)
    /// keep it, since it is their only way out.
    /// </summary>
    public bool ShowRestoreButton
    {
        get => RestoreButton.IsVisible;
        set => RestoreButton.IsVisible = value;
    }

    public string? RestoreToolTip
    {
        set => AtomToolTip.SetTip(RestoreButton, value);
    }

    public string? FullScreenToolTip
    {
        set
        {
            AtomToolTip.SetTip(FullScreenButton, value);
            AtomToolTip.SetTip(ExitFullScreenButton, value);
        }
    }

    public string? CloseToolTip
    {
        set => AtomToolTip.SetTip(CloseButton, value);
    }

    public void SetExternalPopupOpen(bool isOpen)
    {
        _externalPopupOpen = isOpen;
        if (isOpen)
        {
            _hideTimer.Stop();
            if (IsFullScreenActive && !_isShown)
            {
                _isShown = true;
                IsHitTestVisible = true;
                Opacity = 1;
            }
        }
        else if (IsFullScreenActive && !IsPinned)
        {
            ScheduleHide();
        }
    }

    public void SetImmersiveActive(bool active) => IsFullScreenActive = active;

    public void StopTimer()
    {
        _revealTimer.Stop();
        _hideTimer.Stop();
    }

    private void UpdateExtraActionsDivider()
    {
        ExtraActionsDivider.IsVisible = MultiMonitorButton.IsVisible || TaskbarModeButton.IsVisible ||
                                         QualityMenu.IsVisible;
    }

    /// <summary>The link-quality bars double as the monitor toggle.</summary>
    private void OnSignalPanelClick(object? sender, PointerPressedEventArgs e)
    {
        MonitorToggleRequested?.Invoke();
        InteractionCompleted?.Invoke();
        e.Handled = true;
    }

    /// <summary>
    /// Accents the link-quality bars while the monitoring overlay is visible,
    /// so the small signal glyph also reads as the toggle state.
    /// </summary>
    private void UpdateMonitorVisual()
    {
        var fill = IsMonitorOverlayActive
            ? new SolidColorBrush(ThemeTokenColorHelper.GetColor(SharedTokenKind.ColorPrimary, Color.Parse("#1677FF")))
            : new SolidColorBrush(ThemeTokenColorHelper.GetColor(SharedTokenKind.ColorSuccess, Color.Parse("#52C41A")));
        var bars = new[] { SignalBar1, SignalBar2, SignalBar3, SignalBar4 };
        foreach (var bar in bars)
            bar.Fill = fill;
    }

    private void OnQualityMenuRootPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property?.Name == "IsSubMenuOpen")
            SetExternalPopupOpen(e.NewValue is true);
    }

    private void OnQualityMenuItemClick(object? sender, RoutedEventArgs e)
    {
        var value = QualityValueOf(sender);
        if (value == null)
            return;

        ColorQualitySelected?.Invoke(value);
        InteractionCompleted?.Invoke();
    }

    private string? QualityValueOf(object? sender)
    {
        if (ReferenceEquals(sender, QualityAutoItem))
            return "Auto";
        if (ReferenceEquals(sender, Quality32Item))
            return "32";
        if (ReferenceEquals(sender, Quality24Item))
            return "24";
        if (ReferenceEquals(sender, Quality16Item))
            return "16";
        if (ReferenceEquals(sender, Quality15Item))
            return "15";
        if (ReferenceEquals(sender, Quality8Item))
            return "8";
        return null;
    }

    /// <summary>
    /// Refreshes the quality menu item labels and moves the check mark to the
    /// active tier. Called on localization changes and whenever the bound
    /// ColorQuality changes.
    /// </summary>
    private void UpdateQualityTexts()
    {
        var current = string.IsNullOrEmpty(ColorQuality) ? "Auto" : ColorQuality;
        QualityAutoItem.Header = MarkActive(Text("Rdp.Quality.Auto"), current == "Auto");
        Quality32Item.Header = MarkActive(Text("Rdp.Quality.32"), current == "32");
        Quality24Item.Header = MarkActive(Text("Rdp.Quality.24"), current == "24");
        Quality16Item.Header = MarkActive(Text("Rdp.Quality.16"), current == "16");
        Quality15Item.Header = MarkActive(Text("Rdp.Quality.15"), current == "15");
        Quality8Item.Header = MarkActive(Text("Rdp.Quality.8"), current == "8");
    }

    private static string MarkActive(string text, bool isActive) => isActive ? "✓ " + text : text;

    /// <summary>
    /// Accents the multi-monitor entry while a layout is in force. Clearing the
    /// local value instead of assigning a fallback colour keeps the button on
    /// its themed foreground once the session is back to a single screen.
    /// </summary>
    private void UpdateMultiMonitorVisual()
    {
        if (_isMultiMonitorActive)
        {
            MultiMonitorButton.Foreground = new SolidColorBrush(
                ThemeTokenColorHelper.GetColor(SharedTokenKind.ColorPrimary, Color.Parse("#1677FF")));
            return;
        }

        MultiMonitorButton.ClearValue(TemplatedControl.ForegroundProperty);
    }

    /// <summary>
    /// Accents the taskbar-visible glyph while that presentation is active. The
    /// outline and the taskbar strip both bind to the button foreground, so
    /// setting it here recolours the whole glyph.
    /// </summary>
    private void ApplyKeepTaskbarVisual()
    {
        if (_isKeepTaskbarActive)
        {
            KeepTaskbarButton.Foreground = new SolidColorBrush(
                ThemeTokenColorHelper.GetColor(SharedTokenKind.ColorPrimary, Color.Parse("#1677FF")));
            return;
        }

        KeepTaskbarButton.ClearValue(TemplatedControl.ForegroundProperty);
    }

    private void OnTabItemPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: RdpWorkspaceTabItem item })
        {
            TabSelected?.Invoke(item);
            InteractionCompleted?.Invoke();
            e.Handled = true;
        }
    }

    private void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: RdpWorkspaceTabItem item })
        {
            TabCloseRequested?.Invoke(item);
            InteractionCompleted?.Invoke();
        }
    }

    private void OnMultiMonitorClick(object? sender, RoutedEventArgs e)
    {
        MultiMonitorRequested?.Invoke(MultiMonitorButton);
    }

    private void OnTaskbarModeClick(object? sender, RoutedEventArgs e)
    {
        TaskbarModeToggleRequested?.Invoke();
        InteractionCompleted?.Invoke();
    }

    private void OnKeepTaskbarClick(object? sender, RoutedEventArgs e)
    {
        KeepTaskbarToggleRequested?.Invoke();
        InteractionCompleted?.Invoke();
    }

    private void OnFullScreenClick(object? sender, RoutedEventArgs e)
    {
        ToggleFullScreenRequested?.Invoke();
        InteractionCompleted?.Invoke();
    }

    /// <summary>True while the host window is in either full screen mode.</summary>
    public bool IsFullScreenActive
    {
        get => GetValue(IsFullScreenActiveProperty);
        set => SetValue(IsFullScreenActiveProperty, value);
    }

    /// <summary>When true the bar stays visible instead of auto hiding.</summary>
    public bool IsPinned
    {
        get => GetValue(IsPinnedProperty);
        set => SetValue(IsPinnedProperty, value);
    }

    /// <summary>Endpoint text shown in the middle of the bar.</summary>
    public string? Endpoint
    {
        get => GetValue(EndpointProperty);
        set => SetValue(EndpointProperty, value);
    }

    /// <summary>Link quality, 0 (unknown) to 4 (excellent).</summary>
    public int QualityLevel
    {
        get => GetValue(QualityLevelProperty);
        set => SetValue(QualityLevelProperty, value);
    }

    /// <summary>Hides the quality bars for sessions that have no RDP transport.</summary>
    public bool IsQualityVisible
    {
        get => GetValue(IsQualityVisibleProperty);
        set => SetValue(IsQualityVisibleProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        LocalizationService.Shared.LanguageChanged += OnLanguageChanged;
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel != null)
        {
            _topLevel.AddHandler(PointerMovedEvent, OnTopLevelPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
            _topLevel.AddHandler(PointerExitedEvent, OnTopLevelPointerExited, RoutingStrategies.Tunnel, handledEventsToo: true);
        }

        ApplyLocalizedText();
        UpdateSignalBars();

        if (IsFullScreenActive)
            Reveal();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        LocalizationService.Shared.LanguageChanged -= OnLanguageChanged;

        if (_topLevel != null)
        {
            _topLevel.RemoveHandler(PointerMovedEvent, OnTopLevelPointerMoved);
            _topLevel.RemoveHandler(PointerExitedEvent, OnTopLevelPointerExited);
        }

        _topLevel = null;
        _revealTimer.Stop();
        _hideTimer.Stop();
        HideBar();

        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == IsFullScreenActiveProperty)
        {
            UpdateFullScreenVisual();

            if (IsFullScreenActive)
            {
                // Entering full screen shows the bar once so the controls are
                // discoverable, then it fades out like any other reveal.
                Reveal();
                return;
            }

            _revealTimer.Stop();
            _hideTimer.Stop();
            HideBar();
            return;
        }

        if (change.Property == IsPinnedProperty)
        {
            UpdatePinVisual();
            if (IsPinned)
                Reveal();
            else if (IsFullScreenActive)
                ScheduleHide();

            ApplyLocalizedText();
            PinnedChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (change.Property == EndpointProperty)
        {
            EndpointText.Text = Endpoint ?? string.Empty;
            return;
        }

        if (change.Property == QualityLevelProperty)
        {
            UpdateSignalBars();
            return;
        }

        if (change.Property == IsQualityVisibleProperty)
        {
            SignalPanel.IsVisible = IsQualityVisible;
            return;
        }

        if (change.Property == ColorQualityProperty)
        {
            UpdateQualityTexts();
            return;
        }

        if (change.Property == ShowQualityMenuProperty)
        {
            QualityMenu.IsVisible = ShowQualityMenu;
            UpdateExtraActionsDivider();
        }

        if (change.Property == IsMonitorOverlayActiveProperty)
            UpdateMonitorVisual();
    }

    private void OnRevealTimerTick(object? sender, EventArgs e)
    {
        _revealTimer.Stop();
        if (IsFullScreenActive)
            Reveal();
    }

    private void OnHideTimerTick(object? sender, EventArgs e)
    {
        _hideTimer.Stop();

        // The timer only measures how long the bar stays up, so a pointer that
        // happens to rest on it when the time is up would otherwise lose the
        // click. Wait for it to leave instead of pulling the bar away.
        if (!IsPinned && _pointerInsideBar && _isShown)
        {
            _hideTimer.Start();
            return;
        }

        if (!IsPinned)
            HideBar();
    }

    private void OnTopLevelPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!IsFullScreenActive || _topLevel == null)
            return;

        var point = e.GetPosition(_topLevel);

        if (_isShown)
        {
            _pointerInsideBar = IsInsideBar(point) || IsInHotZone(point);
            return;
        }

        _pointerInsideBar = false;

        if (IsInHotZone(point))
        {
            if (!_revealTimer.IsEnabled)
                _revealTimer.Start();
        }
        else
        {
            _revealTimer.Stop();
        }
    }

    private void OnTopLevelPointerExited(object? sender, PointerEventArgs e)
    {
        _revealTimer.Stop();
        _pointerInsideBar = false;
    }

    private void OnPinClick(object? sender, RoutedEventArgs e)
    {
        IsPinned = !IsPinned;
        e.Handled = true;
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        MinimizeRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnRestoreClick(object? sender, RoutedEventArgs e)
    {
        RestoreRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
    }

    private void Reveal()
    {
        if (!IsFullScreenActive)
            return;

        if (!_isShown)
        {
            _isShown = true;
            IsHitTestVisible = true;
            Opacity = 1;
        }

        ScheduleHide();
    }

    private void HideBar()
    {
        _hideTimer.Stop();
        _pointerInsideBar = false;
        _isShown = false;
        IsHitTestVisible = false;
        Opacity = 0;
    }

    /// <summary>Starts the three second countdown that takes the bar away.</summary>
    private void ScheduleHide()
    {
        _hideTimer.Stop();
        if (_externalPopupOpen)
            return;

        if (IsPinned)
            return;

        _hideTimer.Start();
    }

    private bool IsInsideBar(Point point)
    {
        if (_topLevel == null || !_isShown)
            return false;

        var origin = this.TranslatePoint(new Point(0, 0), _topLevel);
        if (origin is not { } topLeft)
            return false;

        return new Rect(topLeft, Bounds.Size).Inflate(BarHitPadding).Contains(point);
    }

    private bool IsInHotZone(Point point)
    {
        if (_topLevel == null)
            return false;

        var width = _topLevel.Bounds.Width;
        if (width <= 0)
            return false;

        var barWidth = Bounds.Width > 1 ? Bounds.Width : FallbackBarWidth;
        var center = width / 2;
        var left = center - barWidth / 2 - HotZoneHorizontalSlop;
        var right = center + barWidth / 2 + HotZoneHorizontalSlop;

        return point.Y >= 0 && point.Y <= HotZoneHeight && point.X >= left && point.X <= right;
    }

    private void UpdatePinVisual()
    {
        // Pinned shows the filled pushpin, auto-hiding shows the outline one.
        PinButton.IsVisible = !IsPinned;
        PinnedButton.IsVisible = IsPinned;
    }

    private void UpdateSignalBars()
    {
        var level = Math.Clamp(QualityLevel, 0, 4);
        var bars = new[] { SignalBar1, SignalBar2, SignalBar3, SignalBar4 };
        for (var i = 0; i < bars.Length; i++)
            bars[i].Opacity = i < level ? 1 : 0.2;

        UpdateQualityTip(level);
    }

    private void UpdateQualityTip(int level)
    {
        var quality = level switch
        {
            >= 4 => Text("FullScreenBar.QualityGood"),
            3 => Text("FullScreenBar.QualityFair"),
            >= 1 => Text("FullScreenBar.QualityPoor"),
            _ => Text("FullScreenBar.QualityUnknown")
        };

        AtomToolTip.SetTip(SignalPanel, $"{Text("FullScreenBar.Quality")}: {quality} · {Text("Rdp.Monitor.ClickHint")}");
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        ApplyLocalizedText();
        UpdateSignalBars();
    }

    private void ApplyLocalizedText()
    {
        var pinTip = Text(IsPinned ? "FullScreenBar.Unpin" : "FullScreenBar.Pin");
        AtomToolTip.SetTip(PinButton, pinTip);
        AtomToolTip.SetTip(PinnedButton, pinTip);
        AtomToolTip.SetTip(MultiMonitorButton, Text("Rdp.MultiMonitorTip"));
        MultiMonitorButton.Content = Text("Rdp.MultiMonitor");
        // The tip names what the click does next, which is the opposite of the
        // presentation currently in force.
        AtomToolTip.SetTip(
            KeepTaskbarButton,
            Text(IsKeepTaskbarActive ? "FullScreenBar.Immersive" : "FullScreenBar.KeepTaskbar"));
        QualityMenuHeaderText.Text = Text("Rdp.Quality");
        AtomToolTip.SetTip(QualityMenuRoot, Text("Rdp.QualityTip"));
        UpdateQualityTexts();
        AtomToolTip.SetTip(MinimizeButton, Text("FullScreenBar.Minimize"));
        AtomToolTip.SetTip(RestoreButton, Text("FullScreenBar.Restore"));
        AtomToolTip.SetTip(FullScreenButton, Text("FullScreenBar.ToggleFullScreen"));
        AtomToolTip.SetTip(ExitFullScreenButton, Text("FullScreenBar.ExitFullScreen"));
        AtomToolTip.SetTip(CloseButton, Text("FullScreenBar.Close"));
    }

    private static string Text(string key) => LocalizationService.Shared.Text(key);
}
