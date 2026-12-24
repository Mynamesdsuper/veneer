using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;

namespace Veneer.App;

/// <summary>
/// A top-level window with Veneer's own title bar instead of the Windows one. <see cref="WindowChrome"/> keeps the
/// native frame's behavior (move, resize from the edges, snap, rounded corners, shadow, Alt+Space, Win+arrows);
/// Veneer draws the icon, the title and the caption buttons. Subclasses put their content in <see cref="Body"/>.
/// </summary>
class VeneerWindow : Window
{
    const double TitleBarHeight = 40;
    const int WM_NCHITTEST = 0x0084, WM_NCMOUSEMOVE = 0x00A0, WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONUP = 0x00A2,
        WM_NCLBUTTONDBLCLK = 0x00A3, WM_NCMOUSELEAVE = 0x02A2, HTMAXBUTTON = 9;

    readonly WindowChrome chrome = new()
    {
        CaptionHeight = TitleBarHeight,
        ResizeBorderThickness = SystemParameters.WindowResizeBorderThickness,
        // No DWM glass in the client area: through it DWM paints its own caption (accent strip, buttons) under Veneer's.
        GlassFrameThickness = new Thickness(0),
        UseAeroCaptionButtons = false,
    };

    readonly Grid root = new();
    readonly Border body = new();
    readonly Image logo = new() { Width = 16, Height = 16, Margin = new Thickness(16, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock title = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly CaptionButton minimize, maximize, close;
    bool maximizeHover, maximizePressed;
    WindowGlass? glass;
    Veneer.Core.Identity.IdentityColors? identity;

    public VeneerWindow()
    {
        WindowChrome.SetWindowChrome(this, chrome);
        SetResourceReference(BackgroundProperty, "ApplicationBackgroundBrush");
        title.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(nameof(Title)) { Source = this });
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");

        minimize = new CaptionButton("\uE921", Strings.CaptionMinimize, isClose: false);
        minimize.Click += (_, _) => SystemCommands.MinimizeWindow(this);
        maximize = new CaptionButton("\uE922", Strings.CaptionMaximize, isClose: false);
        maximize.Click += (_, _) => ToggleMaximize(); // keyboard and UI Automation; the mouse arrives as HTMAXBUTTON below
        close = new CaptionButton("\uE8BB", Strings.CaptionClose, isClose: true);
        close.Click += (_, _) => SystemCommands.CloseWindow(this);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        buttons.Children.Add(minimize);
        buttons.Children.Add(maximize);
        buttons.Children.Add(close);
        var bar = new DockPanel { Height = TitleBarHeight };
        DockPanel.SetDock(buttons, Dock.Right);
        bar.Children.Add(buttons);
        bar.Children.Add(logo); // the mark in the user's tone, set by ApplyIdentity
        bar.Children.Add(title);

        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.Children.Add(bar);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Content = root;
        root.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler(OnRootClick));
        root.PreviewKeyDown += OnRootKeyDown; // not the window's: with the lens the content is in a window of its own

        Activated += (_, _) => title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        Deactivated += (_, _) =>
        {
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
            ClearMaximizeHover();
        };
    }

    /// <summary>What the window shows under its title bar.</summary>
    public UIElement? Body
    {
        get => body.Child;
        set => body.Child = value;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // ResizeMode is set by the subclass after this constructor: the buttons and edges follow it, like the Windows frame.
        bool resizable = ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        minimize.Visibility = ResizeMode == ResizeMode.NoResize ? Visibility.Collapsed : Visibility.Visible;
        maximize.Visibility = resizable ? Visibility.Visible : Visibility.Collapsed;
        if (!resizable)
            chrome.ResizeBorderThickness = new Thickness(0);
        nint hwnd = new WindowInteropHelper(this).Handle;
        Veneer.Interop.WindowTools.RoundCorners(hwnd);
        HwndSource.FromHwnd(hwnd)?.AddHook(Hook);
        (Application.Current as App)?.ApplyIdentityTo(this);
    }

    /// <summary>
    /// Veneer's look: identity colors on this window's Fluent keys, Nunito, and glass unless effects are reduced
    /// (transparency effects off, energy saver), when the tint turns opaque and the backdrop goes.
    /// </summary>
    public void ApplyIdentity(Veneer.Core.Identity.IdentityColors colors, bool reduced)
    {
        glass?.Tint(colors);
        identity = colors;
        IdentityResources.Apply(Resources, colors, opaque: reduced);
        FontFamily = IdentityResources.Font;
        logo.Source = BrandMark.Image(colors);
        Icon = BrandMark.Bitmap(colors, 32); // Alt+Tab and the Windows taskbar
        SetGlass(!reduced);
    }

    /// <summary>The lens, while the switch is on.</summary>
    internal ScreenLens? Lens => glass?.Lens;

    /// <summary>The user's switch, and whether effects are not reduced. True when the window wants the screen's picture.</summary>
    internal bool PrepareLens(bool on)
    {
        if (!on || identity is null)
            return false;
        if (glass is not null)
            return true;
        // The content no longer sizes the window: it keeps the size it has (see FitContent).
        if (SizeToContent != SizeToContent.Manual)
        {
            var (width, height) = (ActualWidth, ActualHeight);
            SizeToContent = SizeToContent.Manual;
            (Width, Height) = (width, height);
        }

        var focused = IsKeyboardFocusWithin ? Keyboard.FocusedElement : null;
        Content = null;
        try
        {
            glass = new WindowGlass(this, root, identity, IsFrame);
            Content = glass.Host;
            // After WPF's own look at a focused element that left its window (same priority, queued by the lines above):
            // that one gives the focus to the window, where no key reaches the content.
            if (focused is not null)
            {
                Dispatcher.BeginInvoke(() =>
                {
                    if (!root.IsKeyboardFocusWithin)
                        (focused == this ? root : focused).Focus();
                }, System.Windows.Threading.DispatcherPriority.Input);
            }

            return true;
        }
        catch (Exception e)
        {
            Veneer.Core.Log.Write($"window \"{Title}\": no lens: {e.Message}");
            Content = root;
            return false;
        }
    }

    /// <summary>For a window as high as its content, when that changes: with the lens on it does not follow by itself.</summary>
    protected void FitContent()
    {
        if (glass is null)
            return;
        root.Measure(new Size(ActualWidth, double.PositiveInfinity));
        Height = root.DesiredSize.Height;
        root.InvalidateMeasure();
    }

    // With the lens on a Cancel button (Escape) does not find its window, where WPF would answer the dialog with "no".
    void OnRootClick(object sender, RoutedEventArgs e)
    {
        if (glass is not null && e.OriginalSource is Button { IsCancel: true } && ComponentDispatcher.IsThreadModal)
            DialogResult = false;
    }

    internal void PaintLens(Veneer.Interop.Lens.LensSource? source, Veneer.Core.Themes.GlassStyle values) => glass?.Paint(source, values);

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        glass?.Close();
        glass = null;
        (Application.Current as App)?.RefreshLens(); // nobody may need the screen's picture now
    }

    // The title bar but for its buttons (the maximize button is Windows' too: see Hook), and the resize edges.
    bool IsFrame(Point p)
    {
        if (WindowState != WindowState.Maximized && chrome.ResizeBorderThickness is var edge
            && (p.X < edge.Left || p.Y < edge.Top || p.X >= root.ActualWidth - edge.Right || p.Y >= root.ActualHeight - edge.Bottom))
            return true;
        return p.Y < TitleBarHeight && !minimize.IsMouseOverAt(p, root) && !close.IsMouseOverAt(p, root);
    }

    /// <summary>The light or dark mode this window shows: its own when set (self-test), otherwise the app's.</summary>
#pragma warning disable WPF0001 // Fluent ThemeMode is marked experimental
    public bool? OwnDarkMode => ThemeMode == ThemeMode.Dark ? true : ThemeMode == ThemeMode.Light ? false : null;
#pragma warning restore WPF0001

    // Glass on: Windows' Acrylic backdrop shows through the semi-transparent identity tint. Off: an opaque window.
    void SetGlass(bool on)
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == 0)
            return;
        chrome.GlassFrameThickness = new Thickness(on ? -1 : 0);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = on ? Colors.Transparent : Colors.Black; // off: the opaque tint covers it
        Veneer.Interop.WindowTools.SetAcrylic(hwnd, on);
    }

    // Glass windows have no WS_SYSMENU (WindowTools.SetAcrylic), so Windows no longer opens the system menu on
    // Alt+Space: open it here, under the title bar's left end, like Windows does. (WindowChrome still opens it on a
    // right click on the title bar.)
    void OnRootKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.System && e.SystemKey == Key.Space && Keyboard.Modifiers == ModifierKeys.Alt)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            var at = PointToScreen(new Point(0, TitleBarHeight)); // physical pixels; ShowSystemMenu wants DIPs
            SystemCommands.ShowSystemMenu(this, new Point(at.X / dpi.DpiScaleX, at.Y / dpi.DpiScaleY));
            e.Handled = true;
        }
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        bool maximized = WindowState == WindowState.Maximized;
        // A maximized window is as large as the screen plus its invisible resize edges: keep the content on screen.
        root.Margin = maximized ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
        maximize.Glyph = maximized ? "\uE923" : "\uE922";
        AutomationProperties.SetName(maximize, maximized ? Strings.CaptionRestore : Strings.CaptionMaximize);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        ClearMaximizeHover(); // back in the client area: Windows does not always send WM_NCMOUSELEAVE
    }

    void ToggleMaximize()
    {
        if (WindowState == WindowState.Maximized)
            SystemCommands.RestoreWindow(this);
        else
            SystemCommands.MaximizeWindow(this);
    }

    void ClearMaximizeHover() => PaintMaximize(hover: false, pressed: false);

    // Repaints only on a change: client-area mouse moves call this all the time.
    void PaintMaximize(bool hover, bool pressed)
    {
        if (hover == maximizeHover && pressed == maximizePressed)
            return;
        maximizeHover = hover;
        maximizePressed = pressed;
        maximize.Paint(hover, pressed);
    }

    // Windows 11 shows the snap layouts flyout only over a window's HTMAXBUTTON. Saying HTMAXBUTTON makes the clicks
    // non-client messages that WPF never sees, so the maximize button's hover, press and click are handled here.
    nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST when OverMaximize(lParam):
                handled = true;
                return HTMAXBUTTON;
            case WM_NCMOUSEMOVE:
                bool over = wParam == HTMAXBUTTON;
                PaintMaximize(hover: over, pressed: over && maximizePressed);
                break;
            case WM_NCMOUSELEAVE:
                ClearMaximizeHover();
                break;
            // A double click arrives as DOWN, UP, DBLCLK, UP: the DBLCLK counts as a press, or DefWindowProc would act on it.
            case WM_NCLBUTTONDOWN or WM_NCLBUTTONDBLCLK when wParam == HTMAXBUTTON:
                PaintMaximize(hover: true, pressed: true);
                handled = true;
                break;
            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                bool click = maximizePressed;
                ClearMaximizeHover();
                handled = true;
                if (click)
                    ToggleMaximize();
                break;
        }

        return 0;
    }

    bool OverMaximize(nint lParam)
    {
        if (!maximize.IsVisible)
            return false;
        // Screen coordinates in physical pixels, signed (a monitor left of or above the primary one is negative).
        var point = maximize.PointFromScreen(new Point((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)));
        return point.X >= 0 && point.Y >= 0 && point.X < maximize.ActualWidth && point.Y < maximize.ActualHeight;
    }

    /// <summary>The maximize button's center on screen, in physical pixels (for the self-test's hit test).</summary>
    public Point MaximizeCenterOnScreen() => maximize.PointToScreen(new Point(maximize.ActualWidth / 2, maximize.ActualHeight / 2));

    /// <summary>The title bar's center on screen, between the title and the buttons (for the self-test's hit test).</summary>
    public Point TitleBarPointOnScreen() => root.PointToScreen(new Point(root.ActualWidth / 2, TitleBarHeight / 2));

    /// <summary>A caption button drawn like the Windows 11 ones: a Segoe Fluent Icons glyph, red when Close is hovered.</summary>
    sealed class CaptionButton : Button
    {
        static readonly ControlTemplate Plain = MakeTemplate();
        static readonly Brush CloseHover = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));
        static readonly Brush ClosePressed = Frozen(Color.FromArgb(0xE6, 0xC4, 0x2B, 0x1C));
        readonly TextBlock glyph = new() { FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10 };
        readonly bool isClose;

        public CaptionButton(string glyphText, string name, bool isClose)
        {
            this.isClose = isClose;
            glyph.Text = glyphText;
            Template = Plain;
            Content = glyph;
            Width = 46;
            Height = TitleBarHeight;
            Focusable = false; // like the Windows caption buttons: Alt+Space and Alt+F4 are the keyboard path
            AutomationProperties.SetName(this, name);
            WindowChrome.SetIsHitTestVisibleInChrome(this, true);
            Paint(hover: false, pressed: false);
        }

        public bool IsMouseOverAt(Point p, UIElement from) =>
            IsVisible && new Rect(RenderSize).Contains(from.TranslatePoint(p, this));

        public string Glyph
        {
            set => glyph.Text = value;
        }

        public void Paint(bool hover, bool pressed)
        {
            if (isClose && (hover || pressed))
            {
                Background = pressed ? ClosePressed : CloseHover;
                glyph.Foreground = Brushes.White;
                return;
            }

            if (pressed)
                SetResourceReference(BackgroundProperty, "SubtleFillColorTertiaryBrush");
            else if (hover)
                SetResourceReference(BackgroundProperty, "SubtleFillColorSecondaryBrush");
            else
                Background = Brushes.Transparent;
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        }

        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            Paint(hover: true, pressed: IsPressed);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            Paint(hover: false, pressed: false);
        }

        protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsPressedChanged(e);
            Paint(hover: IsMouseOver, pressed: IsPressed);
        }

        static ControlTemplate MakeTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(presenter);
            return new ControlTemplate(typeof(Button)) { VisualTree = border };
        }

        static Brush Frozen(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
