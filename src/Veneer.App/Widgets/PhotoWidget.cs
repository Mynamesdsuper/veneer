using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Veneer.Core;
using Veneer.Core.Themes;
using Veneer.Core.Widgets;
using Veneer.Interop;

namespace Veneer.App;

/// <summary>
/// Pictures from a folder the user picks, changing every <c>intervalMinutes</c> (10). Only the folder's top level,
/// at most <see cref="PhotoPicker.MaxFiles"/> files; listing and decoding run off the UI thread, at tile size. A broken
/// file is skipped; a missing folder shows "Choose folder…". Tile form only (not offered on thin bars).
/// </summary>
sealed class PhotoWidget : WidgetHost
{
    readonly Image image = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    const string PhotoGlyph = "";

    readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.8 };
    FrameworkElement hintView;
    readonly DispatcherTimer timer = new();
    readonly Random random = new();
    IReadOnlyList<string> files = [];
    string? folder;
    string? shown;
    int index = -1;
    int loading;

    public PhotoWidget(ModuleSpec spec, ModuleContext ctx) : base(spec, ctx)
    {
        hintView = hint;
        folder = WidgetValues.Text(LoadState()?["folder"]);
        timer.Interval = TimeSpan.FromMinutes(WidgetValues.Int(spec.Options["intervalMinutes"]) ?? 10);
        timer.Tick += (_, _) => NextPicture();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && files.Count > 1)
                timer.Start();
            else
                timer.Stop(); // a hidden bar (full-screen app) changes nothing
        };
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => timer.Stop();
        Build();
    }

    protected override FrameworkElement BuildTile()
    {
        // Full bleed: the picture fills its tile up to the tile's own border. The bar sets the padding after this
        // constructor, so it is taken away once loaded.
        Loaded += (_, _) => Padding = new Thickness(0);
        double radius = Math.Max(0, Spec.Style.CornerRadius - (Spec.Style.Border is null ? 0 : 1));
        var clip = new Border { CornerRadius = new CornerRadius(radius), ClipToBounds = true, Child = image };
        // Rounded clip: a Border does not clip its child to its corners by itself.
        clip.SizeChanged += (_, e) => clip.Clip = new RectangleGeometry(new Rect(e.NewSize), radius, radius);

        // Empty: a photo glyph over a short line.
        var icon = WidgetLook.Glyph(PhotoGlyph, FontSize * 1.6);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.Opacity = 0.8;
        hint.FontSize = FontSize * 0.85;
        hint.TextWrapping = TextWrapping.NoWrap;
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        hintView = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0), Children = { icon, hint } };
        return new Grid { Children = { clip, hintView } };
    }

    protected override FrameworkElement BuildCompact() => hint;

    protected override void FillMenu(ContextMenu menu)
    {
        menu.Items.Add(Modules.Item(Strings.PhotoChooseFolder, ChooseFolder));
        if (files.Count > 1)
            menu.Items.Add(Modules.Item(Strings.PhotoNext, () => NextPicture()));
    }

    protected override void OnClick()
    {
        if (shown is not null)
            SystemActions.Open(shown);
        else
            ChooseFolder();
    }

    void ChooseFolder()
    {
        if (!CheckStateReady())
            return;
        var dialog = new OpenFolderDialog { Title = Strings.PhotoChooseFolder };
        if (folder is not null && Directory.Exists(folder))
            dialog.InitialDirectory = folder;
        if (dialog.ShowDialog() != true)
            return;
        if (!SaveState(new JsonObject { ["folder"] = dialog.FolderName }))
            return;
        folder = dialog.FolderName;
        Refresh();
    }

    void Refresh()
    {
        if (folder is null)
        {
            ShowHint(Strings.PhotoChooseFolder);
            return;
        }

        string dir = folder;
        int mine = ++loading;
        _ = Task.Run(() =>
        {
            IReadOnlyList<string> list;
            try
            {
                list = Directory.Exists(dir) ? PhotoPicker.List(Directory.EnumerateFiles(dir)) : [];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // No folder or file names, here and below: the log goes into the diagnostics report, made to be shared.
                Log.Write($"photo widget: cannot list the folder: {e.GetType().Name}");
                list = [];
            }

            Log.Write($"photo widget: {list.Count} pictures");
            Dispatcher.BeginInvoke(() =>
            {
                if (mine != loading)
                    return;
                files = list;
                index = -1;
                if (files.Count == 0)
                {
                    ShowHint(Strings.PhotoChooseFolder);
                    return;
                }

                NextPicture();
                if (IsVisible && files.Count > 1)
                    timer.Start();
            });
        });
    }

    void NextPicture(int tries = 0)
    {
        if (files.Count == 0 || tries >= Math.Min(files.Count, 5))
        {
            if (tries > 0)
                ShowHint(Strings.PhotoChooseFolder);
            return;
        }

        index = PhotoPicker.Next(files.Count, index, random);
        string file = files[index];
        int width = (int)Math.Ceiling(Math.Max(1, ActualWidth) * Dpi());
        _ = Task.Run(() =>
        {
            BitmapImage? bitmap = null;
            try
            {
                bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(file);
                bitmap.DecodePixelWidth = Math.Clamp(width, 32, 1024);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bitmap.EndInit();
                bitmap.Freeze();
            }
            catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or FileFormatException)
            {
                Log.Write($"photo widget: skipped a picture: {e.GetType().Name}");
                bitmap = null;
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (bitmap is null)
                {
                    NextPicture(tries + 1);
                    return;
                }

                image.Source = bitmap;
                shown = file;
                hintView.Visibility = Visibility.Collapsed;
                ToolTip = Path.GetFileName(file);
            });
        });
    }

    void ShowHint(string text)
    {
        image.Source = null;
        shown = null;
        hint.Text = text;
        hintView.Visibility = Visibility.Visible;
        ToolTip = text;
    }

    double Dpi() => PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1;
}
