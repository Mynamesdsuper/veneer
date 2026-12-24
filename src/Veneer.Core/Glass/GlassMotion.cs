using Veneer.Core.Layout;

namespace Veneer.Core.Glass;

/// <summary>
/// How a glass card moves: it follows its target on a spring, grows along its way and gets thinner across, bounces when
/// it stops, and lifts a little under the pointer. Lengths in device-independent pixels. The spring and its numbers are
/// ported from the glass demo of FluidWin (MIT, see THIRD-PARTY-NOTICES.md).
/// </summary>
public sealed class GlassMotion
{
    const double Tick = 1 / 480.0, LongestFrame = 0.05;
    const double PerSpeed = 0.00011, MostStretch = 0.16, HeldGrowth = 0.045, OverGrowth = 0.016, ScaleStiffness = 24 * 24;

    readonly double[] target = new double[2], at = new double[2], speed = new double[2], scale = [1, 1, 1], scaleSpeed = new double[3]; // third: the lift alone
    double left; // of the last frame, less than one tick

    /// <summary>0: moves at once and keeps its shape. 1: the softest.</summary>
    public double Elasticity { get; set; }

    /// <summary>The mouse holds the card.</summary>
    public bool Held { get; set; }

    /// <summary>The pointer is over the card.</summary>
    public bool Over { get; set; }

    /// <summary>The pointer is over the glass or close enough to light its rim (<see cref="Reaches"/>).</summary>
    public bool Near { get; set; }

    /// <summary>
    /// Whether the light of a pointer here reaches the plate (all on screen, physical pixels). It falls to a third every
    /// 95 DIP (Lens.hlsl): from this far away nothing of it is seen.
    /// </summary>
    public static bool Reaches(PixelRect plate, int x, int y, double scale)
    {
        double across = Math.Max(0, Math.Max(plate.Left - x, x - plate.Right)), along = Math.Max(0, Math.Max(plate.Top - y, y - plate.Bottom));
        return Math.Sqrt(across * across + along * along) < 380 * scale;
    }

    public double X => at[0];

    public double Y => at[1];

    public double ScaleX => scale[0];

    public double ScaleY => scale[1];

    /// <summary>The growth under the pointer or in the hand without the stretch: the same both ways, for text and controls.</summary>
    public double Lift => scale[2];

    /// <summary>How present the pointer's light is, 0 to 1: it fades in and out.</summary>
    public double Light { get; private set; }

    /// <summary>The pointer's light goes out at once.</summary>
    public void Dim()
    {
        Near = false;
        Light = 0;
    }

    public void MoveTo(double x, double y) => (target[0], target[1]) = (x, y);

    /// <summary>There at once, at rest.</summary>
    public void Jump(double x, double y)
    {
        MoveTo(x, y);
        Rest();
    }

    void Rest()
    {
        for (int i = 0; i < 2; i++)
            (at[i], speed[i]) = (target[i], 0);
        Array.Fill(scale, 1 + Growth);
        Array.Clear(scaleSpeed);
        Light = Near ? 1 : 0;
        left = 0;
    }

    double Growth => Elasticity * (Held ? HeldGrowth : Over ? OverGrowth : 0);

    /// <summary>Goes on by this time. False: at rest, nothing moves until something above changes.</summary>
    public bool Advance(double seconds)
    {
        seconds = Math.Clamp(seconds, 0, LongestFrame);
        Light += ((Near ? 1 : 0) - Light) * (1 - Math.Exp(-11 * seconds));
        if (Elasticity <= 0)
        {
            double light = Light;
            Rest();
            Light = light;
        }

        double pull = 30 - 12 * Elasticity, drag = 2 * (1 - 0.38 * Elasticity) * pull, scaleDrag = 2 * 24 * (1 - 0.55 * Elasticity);
        for (left += seconds; left >= Tick; left -= Tick)
        {
            for (int i = 0; i < 2; i++)
            {
                speed[i] += ((target[i] - at[i]) * pull * pull - speed[i] * drag) * Tick;
                at[i] += speed[i] * Tick;
            }

            double alongX = Stretch(speed[0]), alongY = Stretch(speed[1]);
            Shape(0, 1 + Growth + alongX - alongY / 2);
            Shape(1, 1 + Growth + alongY - alongX / 2);
            Shape(2, 1 + Growth);
        }

        void Shape(int i, double to)
        {
            scaleSpeed[i] += ((to - scale[i]) * ScaleStiffness - scaleSpeed[i] * scaleDrag) * Tick;
            scale[i] += scaleSpeed[i] * Tick;
        }

        bool still = Math.Abs(Light - (Near ? 1 : 0)) < 0.004;
        for (int i = 0; i < 2; i++)
            still &= Math.Abs(target[i] - at[i]) < 0.05 && Math.Abs(speed[i]) < 0.5;
        for (int i = 0; i < 3; i++)
            still &= Math.Abs(scale[i] - 1 - Growth) < 0.0005 && Math.Abs(scaleSpeed[i]) < 0.0005;
        if (still)
            Rest();
        return !still;
    }

    double Stretch(double speed) => Math.Min(Math.Abs(speed) * PerSpeed * Elasticity, MostStretch);

    /// <summary>The room a card this long needs on each side: its shadow, and the most it grows.</summary>
    public static double Room(double length) => 38 + 0.12 * length;
}
