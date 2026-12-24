using Veneer.Core;
using Veneer.Core.Layout;
using Veneer.Interop.Lens;

namespace Veneer.App;

/// <summary>
/// The lens shown on one glass plate, on the UI thread. Until a first picture is there the plate stays as it is: frosted,
/// or the lens of its former size. <c>show</c> puts a picture in place of the blur, or (0) the blur back. <c>covered</c>: see
/// <see cref="LensPlate.Covered"/>.
/// </summary>
sealed class LensPicture(Action<nint> show, string name, Func<bool>? covered = null)
{
    LensPlate? shown, coming; // on screen; waiting for its first picture
    LensSource? source; // of the newest of the two
    int turn;
    bool hidden;

    public bool Showing => shown is not null;

    /// <summary>The lens came or went, or could not come.</summary>
    public event Action? Changed;

    /// <summary>"lens", or null for whatever shows in its place; for the log.</summary>
    public string? State => shown is not null ? "lens" : coming is not null ? "frosted, lens on its way" : null;

    /// <summary>The window is hidden: nothing is drawn meanwhile.</summary>
    public bool Hidden
    {
        get => hidden;
        set
        {
            hidden = value;
            if (shown is not null)
                shown.Hidden = value;
            if (coming is not null)
                coming.Hidden = value;
        }
    }

    /// <summary>
    /// Pictures from this source for a window of this size. <paramref name="draw"/> calls <see cref="Set"/> with the
    /// current values.
    /// </summary>
    public async void Use(LensSource from, int width, int height, Action draw)
    {
        if ((coming ?? shown) is { } same && ReferenceEquals(from, source) && (same.Width, same.Height) == (width, height))
        {
            draw();
            return;
        }

        source = from;
        coming?.Dispose();
        coming = null;
        int mine = ++turn; // another size, another source or Drop ends this one
        try
        {
            var next = await from.AddAsync(width, height);
            if (mine != turn)
            {
                next.Dispose();
                return;
            }

            next.Hidden = hidden;
            next.Covered = covered;
            coming = next;
            draw();
            await next.Drawn; // for ever while the source is paused; whoever ends the turn disposes it
            if (mine != turn)
                return;
            show(next.SwapChain);
            shown?.Dispose();
            (shown, coming) = (next, null);
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            Log.Write($"{name}: no lens: {e.Message}");
            if (mine != turn)
                return;
            bool told = Showing;
            Drop();
            if (!told)
                Changed?.Invoke();
        }
    }

    /// <summary>Draws the newest plate with these values, unless the window has another size now: that waits for <see cref="Use"/>.</summary>
    public void Set(PixelRect bounds, PixelRect plate, in LensLook look, in LensPose pose)
    {
        if ((coming ?? shown) is { } drawn && (drawn.Width, drawn.Height) == (bounds.Width, bounds.Height))
            drawn.Set(bounds, plate, look, pose);
    }

    public void Drop()
    {
        turn++;
        source = null;
        coming?.Dispose();
        coming = null;
        if (shown is null)
            return;
        show(0);
        shown.Dispose();
        shown = null;
        Changed?.Invoke();
    }
}
