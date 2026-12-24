using System.IO;
using System.Globalization;
using System.Numerics;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using Wpf = System.Windows;

namespace Glass;

/// <summary>Sliders for the lens, to choose the values on real glass. The plate can be dragged.</summary>
sealed class Tuner : Form
{
    sealed record Value(string Key, string Name, float Min, float Max);
    static readonly Value[] Values =
    [
        new("lens", "Forza della lente", 0, 60), new("rim", "Larghezza del bordo", 0, 60), new("rainbow", "Arcobaleno", 0, 0.5f),
        new("mouse", "Luce del mouse", 0, 1), new("light", "Luce fissa", 0, 1), new("blur", "Sfocatura", 0, 20),
        new("colors", "Colori", 0.5f, 2.5f), new("tint", "Tinta", 0, 0.8f), new("bulge", "Bombatura", 0, 1),
    ];
    // What the author left in the three demos at the end of the recordings (2026-12-23).
    static readonly Dictionary<string, (float[] Values, bool Soft, bool Sharp)> Presets = new()
    {
        ["Vetro"] = ([34, 22, 0.12f, 0.60f, 0.55f, 5, 1, 0.22f, 0], false, true),
        ["Curve"] = ([24, 42, 0.12f, 0.90f, 0.35f, 3, 1, 0.30f, 0], true, true),
        ["Tuoi"] = ([24, 40.2f, 0.12f, 0.90f, 0.35f, 4, 1, 0.30f, 0], true, true), // left by the author in this panel, 2026-12-23
        ["Gelatina"] = ([24, 25, 0, 0, 0.30f, 7, 1.82f, 0.16f, 0], true, false),
    };

    readonly Dictionary<string, TrackBar> bars = [];
    readonly Dictionary<string, Label> numbers = [];
    readonly CheckBox soft, sharp, dark;
    readonly LensRenderer lens;
    readonly Form plate;
    readonly Wpf.Window content;
    readonly string save;
    bool loading;
    Point grab;

    public Tuner(Form plate, LensRenderer lens, Scene? scene, string save, string preset, Action? shot)
    {
        (this.plate, this.lens, this.save) = (plate, lens, save);
        Text = "Vetro di Veneer: prova dei valori"; Font = new Font("Segoe UI", 10); TopMost = true; FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.Manual; Location = new Point((scene?.Right ?? plate.Right) + 20, scene?.Top ?? plate.Top); ClientSize = new Size(360, 660);
        int y = 10;
        Row(ref y, Presets.Keys.Select(k => Button(k, () => Load(k))));
        foreach (var v in Values)
        {
            Controls.Add(new Label { Text = v.Name, Left = 14, Top = y, Width = 220, Height = 20 });
            Controls.Add(numbers[v.Key] = new Label { Left = 280, Top = y, Width = 66, Height = 20, TextAlign = ContentAlignment.TopRight });
            var bar = new TrackBar { Minimum = 0, Maximum = 200, TickStyle = TickStyle.None, Left = 6, Top = y + 20, Width = 346, Height = 30, AutoSize = false, AccessibleName = v.Name };
            bar.ValueChanged += (_, _) => Apply();
            Controls.Add(bars[v.Key] = bar);
            y += 54;
        }

        CheckBox Check(string text, int left, ref int top, bool next) { var c = new CheckBox { Text = text, Left = left, Top = top, Width = 165, Checked = true }; c.CheckedChanged += (_, _) => Apply(); Controls.Add(c); if (next) top += 28; return c; }
        soft = Check("Curva dolce", 14, ref y, false);
        sharp = Check("Bordo nitido", 185, ref y, true);
        dark = Check("Tema scuro", 14, ref y, true);
        y += 6;
        void Show(bool text, bool moving) { if (scene is null) return; scene.Visible = true; (scene.text, scene.Moving) = (text, moving); scene.Invalidate(); Front(); }
        Row(ref y, [Button("Testo", () => Show(true, false)), Button("Cielo", () => Show(false, false)), Button("In moto", () => Show(false, true)), Button("Desktop", () => scene?.Hide())]);

        content = new Wpf.Window
        {
            WindowStyle = Wpf.WindowStyle.None, AllowsTransparency = true, Background = null, ShowInTaskbar = false, ShowActivated = false, Topmost = true, IsHitTestVisible = false,
            Content = new Wpf.Controls.StackPanel
            {
                VerticalAlignment = Wpf.VerticalAlignment.Center, Margin = new Wpf.Thickness(28, 0, 0, 0),
                Children =
                {
                    new Wpf.Controls.TextBlock { Text = "18:42", FontSize = 54, FontWeight = Wpf.FontWeights.SemiBold },
                    new Wpf.Controls.TextBlock { Text = "mercoledì 23 dicembre", FontSize = 17 },
                },
            },
        };
        content.Show();
        // The text must not be in the picture that the lens bends.
        PInvoke.SetWindowDisplayAffinity((HWND)new Wpf.Interop.WindowInteropHelper(content).Handle, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);

        plate.MouseDown += (_, e) => grab = e.Location;
        plate.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) { plate.Location = new Point(plate.Left + e.X - grab.X, plate.Top + e.Y - grab.Y); Front(); Apply(); } };
        var pointer = new System.Windows.Forms.Timer { Interval = 10 };
        var seen = Point.Empty;
        pointer.Tick += (_, _) =>
        {
            Point at = Cursor.Position;
            if (at == seen || !Rectangle.Inflate(plate.Bounds, 250, 250).Contains(at) && !Rectangle.Inflate(plate.Bounds, 250, 250).Contains(seen)) return;
            seen = at; Apply();
        };
        pointer.Start();
        Load(preset);
        Front();
        if (shot is not null)
        {
            var t = new System.Windows.Forms.Timer { Interval = 1200 };
            t.Tick += (_, _) =>
            {
                t.Stop();
                foreach (nint h in new[] { plate.Handle, new Wpf.Interop.WindowInteropHelper(content).Handle }) PInvoke.SetWindowDisplayAffinity((HWND)h, WINDOW_DISPLAY_AFFINITY.WDA_NONE);
                lens.Dispose(); // the picture stays, and nothing can capture itself
                var u = new System.Windows.Forms.Timer { Interval = 200 }; u.Tick += (_, _) => { u.Stop(); shot(); Close(); }; u.Start();
            };
            t.Start();
        }
    }

    Button Button(string text, Action click) { var b = new Button { Text = text, Height = 32 }; b.Click += (_, _) => click(); return b; }
    void Row(ref int y, IEnumerable<Button> row)
    {
        var all = row.ToArray(); int w = (344 - 6 * (all.Length - 1)) / all.Length;
        for (int i = 0; i < all.Length; i++) { all[i].SetBounds(8 + i * (w + 6), y, w, 32); Controls.Add(all[i]); }
        y += 42;
    }

    float Get(string key) { var v = Values.First(v => v.Key == key); return v.Min + (v.Max - v.Min) * bars[key].Value / 200f; }

    void Load(string preset)
    {
        var (values, isSoft, isSharp) = Presets[preset];
        loading = true;
        for (int i = 0; i < Values.Length; i++) bars[Values[i].Key].Value = (int)MathF.Round((values[i] - Values[i].Min) / (Values[i].Max - Values[i].Min) * 200);
        (soft.Checked, sharp.Checked) = (isSoft, isSharp);
        if (preset == "Tuoi" && File.Exists(save)) // what the last panel was closed with
            foreach (var pair in File.ReadAllLines(save).Select(l => l.Split(": ")))
            {
                if (Values.FirstOrDefault(v => v.Name == pair[0]) is { } v) bars[v.Key].Value = Math.Clamp((int)MathF.Round((float.Parse(pair[1], CultureInfo.InvariantCulture) - v.Min) / (v.Max - v.Min) * 200), 0, 200);
                else (pair[0] switch { "Curva dolce" => soft, "Bordo nitido" => sharp, _ => dark }).Checked = bool.Parse(pair[1]);
            }
        loading = false;
        Apply();
    }

    void Front()
    {
        var b = plate.Bounds;
        const SET_WINDOW_POS_FLAGS keep = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        PInvoke.SetWindowPos((HWND)plate.Handle, (HWND)(-1), b.X, b.Y, b.Width, b.Height, keep);
        PInvoke.SetWindowPos((HWND)new Wpf.Interop.WindowInteropHelper(content).Handle, (HWND)(-1), b.X, b.Y, b.Width, b.Height, keep);
    }

    void Apply()
    {
        if (loading) return;
        foreach (var v in Values) numbers[v.Key].Text = Get(v.Key).ToString("0.##", CultureInfo.CurrentCulture);
        var ink = dark.Checked ? Wpf.Media.Brushes.White : Wpf.Media.Brushes.Black;
        foreach (Wpf.Controls.TextBlock t in ((Wpf.Controls.StackPanel)content.Content).Children) t.Foreground = ink;
        var at = new Vector2(Cursor.Position.X - plate.Left, Cursor.Position.Y - plate.Top);
        lens.Change(p =>
        {
            p.Depth = Get("lens"); p.Rim = Get("rim"); p.Spread = Get("rainbow"); p.MouseLight = Get("mouse"); p.EdgeLight = Get("light"); p.Sigma = Get("blur"); p.Saturation = Get("colors"); p.Bulge = Get("bulge");
            p.Tint = dark.Checked ? new(0.06f, 0.08f, 0.11f, Get("tint")) : new(1, 1, 1, Get("tint"));
            p.Outward = 1; p.Corner = 1; p.Soft = soft.Checked ? 1 : 0; p.Clear = sharp.Checked ? 1 : 0; p.Mouse = at;
            return p;
        }, plate.Location);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(save))!);
        File.WriteAllLines(save, [.. Values.Select(v => $"{v.Name}: {Get(v.Key).ToString("0.###", CultureInfo.InvariantCulture)}"), $"Curva dolce: {soft.Checked}", $"Bordo nitido: {sharp.Checked}", $"Tema scuro: {dark.Checked}"]);
        content.Close();
        base.OnFormClosed(e);
    }
}
