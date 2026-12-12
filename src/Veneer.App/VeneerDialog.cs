using System.Windows;
using System.Windows.Controls;

namespace Veneer.App;

/// <summary>A yes/no question in Veneer's own look (glass, tone), for Veneer's own windows.</summary>
sealed class VeneerDialog : VeneerWindow
{
    VeneerDialog(string text, string yes, string no)
    {
        Title = "Veneer";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var yesButton = new Button { Content = yes, MinWidth = 100, Margin = new Thickness(0, 0, 8, 0) };
        yesButton.SetResourceReference(StyleProperty, "AccentButtonStyle");
        yesButton.Click += (_, _) => DialogResult = true;
        var noButton = new Button { Content = no, IsCancel = true, IsDefault = true, MinWidth = 100 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        buttons.Children.Add(yesButton);
        buttons.Children.Add(noButton);
        var panel = new StackPanel { Margin = new Thickness(24), MaxWidth = 420 };
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(buttons);
        Body = panel;
    }

    /// <summary>Asks; "no" is the default answer (Enter and Escape).</summary>
    public static bool Confirm(Window? owner, string text, string yes, string no)
    {
        var dialog = new VeneerDialog(text, yes, no);
        if (owner is { IsVisible: true })
            dialog.Owner = owner;
        else
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true;
    }
}
