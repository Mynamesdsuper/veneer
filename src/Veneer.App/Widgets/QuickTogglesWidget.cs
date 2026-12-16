using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Veneer.Core.Themes;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Wi-Fi, Bluetooth and airplane mode buttons. Wi-Fi and Bluetooth switch the radio (a user's choice: no snapshot,
/// no restore); a radio the PC lacks is hidden. Airplane mode has no public API: its button opens the Windows page.
/// Right click on a button opens its Windows settings page. A small tile has room for one button: Wi-Fi, else
/// Bluetooth, else Airplane mode.
/// </summary>
sealed class QuickTogglesWidget : WidgetHost
{
    const string WifiGlyph = "";
    const string BluetoothGlyph = "";
    const string AirplaneGlyph = "";

    readonly Border wifi;
    readonly Border bluetooth;
    readonly Border airplane;
    readonly IRadios? radios = Modules.Radios;

    public QuickTogglesWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        wifi = Toggle(WifiGlyph, Strings.ToggleWifi, () => Flip(RadioKind.WiFi), "ms-settings:network-wifi");
        bluetooth = Toggle(BluetoothGlyph, Strings.ToggleBluetooth, () => Flip(RadioKind.Bluetooth), "ms-settings:bluetooth");
        airplane = Toggle(AirplaneGlyph, Strings.ToggleAirplane, () => SystemActions.Open("ms-settings:network-airplanemode"), "ms-settings:network-airplanemode");
        wifi.Visibility = bluetooth.Visibility = Visibility.Collapsed; // until the radios answer
        Loaded += (_, _) =>
        {
            if (radios is not null)
                radios.Changed += OnRadiosChanged;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            if (radios is not null)
                radios.Changed -= OnRadiosChanged;
        };
        Build();
        if (Single && radios is not null)
            airplane.Visibility = Visibility.Collapsed; // until the radios answer
    }

    protected override FrameworkElement BuildTile()
    {
        double circle = Math.Min(TileHeight * 0.7, FontSize * 2.6);
        // One button fills a small tile's width inside its padding and border.
        if (Single && WidgetLook.TileWidth(Spec, Ctx) is { } width)
            circle = Math.Max(12, Math.Min(circle, width - 2 * (Spec.Style.Padding ?? 0) - 2));
        return Row(circle);
    }

    protected override FrameworkElement BuildCompact() => Row(0);

    // The whole widget is buttons: a click between them does nothing.
    protected override void OnClick()
    {
    }

    bool Single => IsTile && Spec.Size == WidgetSize.Small;

    StackPanel Row(double circle)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var button in new[] { wifi, bluetooth, airplane })
        {
            if (circle > 0)
            {
                button.Width = button.Height = circle;
                button.CornerRadius = new CornerRadius(circle / 2);
                button.Margin = Single ? new Thickness(0) : new Thickness(3, 0, 3, 0);
            }
            else
            {
                button.Padding = new Thickness(5, 0, 5, 0);
            }

            row.Children.Add(button);
        }

        return row;
    }

    Border Toggle(string glyph, string tip, Action click, string settingsPage)
    {
        var icon = WidgetLook.Glyph(glyph, FontSize * 1.15);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        var button = new Border { Child = icon, Background = Brushes.Transparent, ToolTip = tip, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
        button.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            click();
        };
        button.MouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            SystemActions.Open(settingsPage);
        };
        return button;
    }

    void OnRadiosChanged() => Dispatcher.BeginInvoke(Refresh);

    void Flip(RadioKind kind)
    {
        if (radios is null)
            return;
        _ = Task.Run(async () =>
        {
            if (await radios.GetAsync(kind) is { } on)
                await radios.SetAsync(kind, !on);
            _ = Dispatcher.BeginInvoke(Refresh);
        });
    }

    void Refresh()
    {
        if (radios is null)
            return;
        _ = Task.Run(async () =>
        {
            bool? w = await radios.GetAsync(RadioKind.WiFi);
            bool? b = await radios.GetAsync(RadioKind.Bluetooth);
            _ = Dispatcher.BeginInvoke(() =>
            {
                Show(wifi, w);
                Show(bluetooth, Single && w is not null ? null : b);
                if (Single)
                    airplane.Visibility = w is null && b is null ? Visibility.Visible : Visibility.Collapsed;
            });
        });
    }

    void Show(Border button, bool? on)
    {
        button.Visibility = on is null ? Visibility.Collapsed : Visibility.Visible;
        var icon = (TextBlock)button.Child;
        if (on == true)
        {
            if (IsTile)
            {
                UseActive(button, Border.BackgroundProperty);
                icon.Foreground = Brushes.White;
            }
            else
            {
                UseActive(icon, TextBlock.ForegroundProperty);
            }
        }
        else
        {
            // A tile's round button keeps a faint disc (the bar's hover color) so it reads as a button when off.
            button.Background = IsTile ? ThemeVisuals.Brush(Ctx.Bar?.Style.Hover) ?? Brushes.Transparent : Brushes.Transparent;
            icon.ClearValue(TextBlock.ForegroundProperty);
            icon.Opacity = on == false ? 0.6 : 1;
        }

        if (on == true)
            icon.Opacity = 1;
    }
}
