using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using Veneer.Core;
using Veneer.Core.Weather;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Picks a weather card's city. Searching is the user's consent: it turns weather on, and nothing is sent before.
/// </summary>
sealed class CityPanel : VeneerWindow
{
    const string Credit = "Weather data by Open-Meteo.com"; // the wording Open-Meteo asks for, in every language
    const string CreditUrl = "https://open-meteo.com/";

    static CityPanel? current;

    readonly string id;
    readonly TextBox box = new() { MaxLength = 100 };
    readonly Button search = new() { Content = Strings.CitySearch, IsDefault = true, Margin = new Thickness(8, 0, 0, 0) };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
    readonly ListBox results = new() { Margin = new Thickness(0, 8, 0, 0), MaxHeight = 220, Visibility = Visibility.Collapsed };
    bool closed;

    CityPanel(string id)
    {
        this.id = id;
        Title = Strings.CityTitle;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = false;
        Topmost = true; // above the cards, which are topmost while the desktop is in front

        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(box, Strings.CityBox);
        AutomationProperties.SetName(results, Strings.CityBox);
        var row = new DockPanel();
        DockPanel.SetDock(search, Dock.Right);
        row.Children.Add(search);
        row.Children.Add(box);

        var link = new Hyperlink(new Run(Credit));
        link.Click += (_, _) => SystemActions.Open(CreditUrl);
        var panel = new StackPanel { Margin = new Thickness(16, 8, 16, 16) };
        panel.Children.Add(row);
        panel.Children.Add(status);
        panel.Children.Add(results);
        panel.Children.Add(new TextBlock { Text = Strings.CityPrivacy, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 12, 0, 4) });
        panel.Children.Add(new TextBlock(link) { FontSize = 12 });
        Body = panel;

        search.Click += async (_, _) => await Search();
        results.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true; // not the Search button's Enter
            Pick();
        };
        results.MouseLeftButtonUp += (_, e) =>
        {
            // Not a click on the list's empty space or scroll bar.
            if (ItemsControl.ContainerFromElement(results, (DependencyObject)e.OriginalSource) is ListBoxItem)
                Pick();
        };
        panel.KeyDown += (_, e) => // not the window's: see WindowGlass
        {
            if (e.Key == Key.Escape)
                Close();
        };
        Loaded += (_, _) => box.Focus();
        Closed += (_, _) =>
        {
            closed = true;
            if (current == this)
                current = null;
        };
    }

    /// <summary>One panel at a time: opening it for another card replaces it.</summary>
    public static void Open(string id)
    {
        if (current is { } open && open.id != id)
            open.Close();
        current ??= new CityPanel(id);
        current.Show();
        current.Activate();
    }

    /// <summary>Back above the desktop cards, which raise themselves while they are edited.</summary>
    public static void Raise()
    {
        if (current is { IsVisible: true } open)
            SurfaceWindow.Raise(new WindowInteropHelper(open).Handle);
    }

    async Task Search()
    {
        string city = box.Text.Trim();
        if (city.Length == 0 || Modules.Weather is not { } weather)
            return;
        search.IsEnabled = false;
        results.Visibility = Visibility.Collapsed;
        Say(Strings.CitySearching);
        try
        {
            if (!weather.Enabled)
                await weather.SetEnabled(true);
            var places = await weather.FindAsync(city);
            if (closed)
                return;
            results.Items.Clear();
            foreach (var place in places)
            {
                string name = string.Join(", ", new[] { place.Name, place.Region, place.Country }.Where(p => !string.IsNullOrEmpty(p)));
                results.Items.Add(new ListBoxItem { Content = name, Tag = place });
            }

            Say(places.Count == 0 ? Strings.CityNone : null);
            if (places.Count > 0)
            {
                results.Visibility = Visibility.Visible;
                results.SelectedIndex = 0;
                FitContent();
                results.UpdateLayout();
                ((ListBoxItem)results.Items[0]!).Focus();
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            Log.Write($"weather: city search failed: {e.Message}");
            Say(Strings.CityFailed);
        }
        finally
        {
            search.IsEnabled = true;
        }
    }

    void Pick()
    {
        if (results.SelectedItem is not ListBoxItem { Tag: Place place } || Modules.Weather is not { } weather)
            return;
        if (weather.SetPlace(id, place))
            Close();
        else
            Say(Strings.CityNotSaved);
    }

    void Say(string? text)
    {
        status.Text = text ?? "";
        status.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        if (text is not null) // screen readers read it out
            UIElementAutomationPeer.CreatePeerForElement(status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        FitContent();
    }
}
