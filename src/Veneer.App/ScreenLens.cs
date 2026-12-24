using System.Diagnostics;
using System.Windows.Threading;
using Veneer.Core;
using Veneer.Core.Glass;
using Veneer.Core.Layout;
using Veneer.Core.Themes;
using Veneer.Interop;
using Veneer.Interop.Lens;

namespace Veneer.App;

/// <summary>
/// The lens of one bar or dock, over its <see cref="GlassPlate"/>. It shows the screen behind the surface, so while it is
/// on every window of the surface is left out of screen captures: the glass would see itself. Whenever it cannot show, the
/// plate is the frosted glass it always was.
/// </summary>
sealed class ScreenLens
{
    readonly string name;
    readonly SurfaceStyle style;
    readonly double radius;
    readonly uint dpi;
    readonly LensSides sides;
    readonly double inside;
    readonly Func<IEnumerable<nint>> windows;
    readonly LensPicture picture;
    readonly GlassMotion motion = new(); // only its light: a bar keeps its shape
    readonly Stopwatch clock = new();
    readonly DispatcherTimer still = new() { Interval = TimeSpan.FromMilliseconds(250) }; // since the last change of its own
    readonly DispatcherTimer step = new(); // the second half of Rest
    LensSource? source;
    GlassStyle values = GlassStyle.Default;
    PixelRect window, plate; // on screen; inside the window
    (int X, int Y) pointer;
    bool blocked, hidden, resting, closed, ticking, excluded, refused;

    public ScreenLens(GlassPlate glass, string name, SurfaceStyle style, double radius, uint dpi, LensSides sides, Func<IEnumerable<nint>> windows, double inside = 0, Func<bool>? covered = null)
    {
        (this.name, this.style, this.radius, this.dpi, this.sides, this.windows, this.inside) = (name, style, radius, dpi, sides, windows, inside);
        picture = new LensPicture(glass.ShowSwapChain, name, covered);
        picture.Changed += () =>
        {
            PointerWatch.Watch(OnPointer, picture.Showing);
            if (picture.State is null)
                Exclude(false); // frosted: no reason to be missing from screenshots
            GlassStack.Check();
        };
        still.Tick += (_, _) =>
        {
            still.Stop();
            GlassStack.Check();
        };
        step.Tick += (_, _) =>
        {
            step.Stop();
            picture.Hidden = hidden || resting;
            if (resting)
                Exclude(false);
        };
        GlassStack.Add(this);
    }

    /// <summary>The lens came or went.</summary>
    public event Action? Changed
    {
        add => picture.Changed += value;
        remove => picture.Changed -= value;
    }

    public bool Showing => picture.Showing;

    /// <summary>For the log.</summary>
    public string GlassNow => (picture.State ?? "frosted") + (resting ? ", resting under other glass" : "") + (excluded ? ", not in captures" : "") + (motion.Light > 0 ? FormattableString.Invariant($", light {motion.Light:0.0}") : "");

    /// <summary>Null: frosted.</summary>
    public void Paint(LensSource? from, GlassStyle glass)
    {
        if (closed) // the app is closing, and this surface went before another one
            return;
        if (from != source || glass != values)
            Stir();
        (source, values) = (from, glass);
        Update();
    }

    /// <summary>Where the window is on screen, and the plate inside it. Call on every move.</summary>
    public void Place(PixelRect onScreen, PixelRect inside)
    {
        if ((onScreen, inside) != (window, plate))
            Stir();
        GlassStack.Check(); // also for a window that only came to the front
        bool resized = (onScreen.Width, onScreen.Height) != (window.Width, window.Height);
        (window, plate) = (onScreen, inside);
        if (resized)
            Update();
        else
            Draw();
    }

    /// <summary>The same place in the window, which moved.</summary>
    public void Move(PixelRect onScreen) => Place(onScreen, plate);

    /// <summary>The widget catalog stands on the surface: frosted, so that the two stay one piece of glass.</summary>
    public bool Blocked
    {
        set
        {
            if (blocked == value)
                return;
            blocked = value;
            Update();
            GlassStack.Check();
        }
    }

    public bool Hidden
    {
        set
        {
            if (hidden == value)
                return;
            hidden = value;
            picture.Hidden = hidden || resting;
            GlassStack.Check();
        }
    }

    internal nint Handle => windows().First();

    /// <summary>The plate on screen, physical pixels.</summary>
    internal PixelRect Area => new(window.Left + plate.Left, window.Top + plate.Top, window.Left + plate.Right, window.Top + plate.Bottom);

    /// <summary>There is a lens to see here, or one on its way.</summary>
    internal bool Shown => !hidden && picture.State is not null;

    /// <summary>It shows, and has not moved or changed for a moment: it may rest.</summary>
    internal bool Still => picture.Showing && !hidden && !still.IsEnabled;

    void Stir()
    {
        still.Stop();
        still.Start();
        Rest(false);
    }

    /// <summary>
    /// Under other glass: the picture stands still and the surface is in captures, so that the glass above shows it. Each
    /// way in two steps, or the lens would draw a picture of itself: the last drawing first (without the pointer's light,
    /// which would stay), then into captures; and out of captures first, then drawing once a picture without it is there.
    /// </summary>
    internal void Rest(bool on)
    {
        if (resting == on)
            return;
        resting = on;
        if (on)
        {
            motion.Dim();
            Draw();
        }
        else if (source is not null && !blocked)
        {
            Exclude(true);
        }

        step.Stop();
        step.Interval = TimeSpan.FromMilliseconds(on ? 50 : 100);
        step.Start();
    }

    // The pointer moved, anywhere on screen: the rim lights up near it.
    void OnPointer(int x, int y)
    {
        bool near = !hidden && !resting && GlassMotion.Reaches(Area, x, y, dpi / 96.0);
        if (!near && !motion.Near)
            return;
        motion.Near = near;
        pointer = (x, y);
        if (ticking)
            return;
        ticking = true;
        clock.Restart();
        FrameTicker.Add(Tick);
    }

    void Tick()
    {
        double seconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        bool moving = motion.Advance(seconds);
        Draw();
        if (!moving || !picture.Showing)
            StopTicking();
    }

    void StopTicking()
    {
        if (ticking)
            FrameTicker.Remove(Tick);
        ticking = false;
    }

    void Update()
    {
        if (source is not null && !blocked && window.Width > 0 && (resting || Exclude(true)))
        {
            picture.Use(source, window.Width, window.Height, Draw);
        }
        else
        {
            step.Stop();
            resting = false;
            picture.Drop();
            picture.Hidden = hidden;
            Exclude(false);
        }
    }

    void Draw()
    {
        // No shadow: the window ends where the plate does and would cut it off.
        var look = LensService.Look(values, style, radius, plate.Width, plate.Height, dpi, sides) with { Shadow = 0, Inside = (float)inside };
        picture.Set(window, plate, look, new LensPose(1, 1, pointer.X, pointer.Y, (float)motion.Light));
    }

    // False when Windows refuses: then the surface stays frosted.
    bool Exclude(bool on)
    {
        if (on == excluded)
            return true;
        if (on && refused)
            return false;
        excluded = on;
        foreach (nint hwnd in windows())
        {
            if (SurfaceWindow.ExcludeFromCapture(hwnd, on) || !on)
                continue;
            Log.Write($"{name}: Windows does not leave it out of captures, so it stays frosted");
            refused = true;
            Exclude(false);
            return false;
        }

        return true;
    }

    /// <summary>For the self-test's screenshots: into captures and out again. Only while the source is paused.</summary>
    public void ShowInCaptures(bool on)
    {
        if (!excluded)
            return;
        foreach (nint hwnd in windows())
            SurfaceWindow.ExcludeFromCapture(hwnd, !on);
    }

    public void Close()
    {
        StopTicking();
        still.Stop();
        step.Stop();
        closed = true;
        GlassStack.Remove(this);
        source = null;
        picture.Drop();
        Exclude(false);
    }
}
