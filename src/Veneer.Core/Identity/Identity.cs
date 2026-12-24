using Veneer.Core.Themes;

namespace Veneer.Core.Identity;

/// <summary>How Veneer's own windows look (Settings › General › Appearance). Themes never change it.</summary>
public enum IdentityStyle
{
    /// <summary>Glass with no color of its own.</summary>
    Neutral,

    /// <summary>Glass and one calm tone: Veneer's face, the default.</summary>
    Tone,

    /// <summary>Layered glass: the tone and a lighter second color.</summary>
    Layers,
}

/// <summary>The calm tones a user can pick; <see cref="Windows"/> follows the Windows accent color.</summary>
public enum IdentityTone
{
    Sage,
    Mist,
    Lavender,
    Slate,
    Windows,
}

/// <summary>Every color Veneer's windows and logo need, resolved for one style, tone and mode.</summary>
public sealed record IdentityColors(
    ThemeColor Tint,
    ThemeColor TintOpaque,
    ThemeColor Card,
    ThemeColor CardStroke,
    ThemeColor TextPrimary,
    ThemeColor Accent,
    ThemeColor AccentHover,
    ThemeColor OnAccent,
    ThemeColor Subtle,
    ThemeColor LogoFrom,
    ThemeColor LogoTo,
    ThemeColor LogoGlow,
    ThemeColor LogoShade,
    ThemeColor LogoMark);

/// <summary>
/// Turns the user's style and tone into colors that stay readable on glass: text reaches 4.5:1 and marks (accent
/// fills, the V on the logo) 3:1 against the window tint over pure white and over pure black, the two extremes the
/// Acrylic backdrop can show. A tone that would fall short is darkened or lightened only where it is used.
/// The tone values were picked with the author on mockups (2026-12-04); they are design choices, not measurements.
/// </summary>
public static class IdentityPalette
{
    static readonly ThemeColor White = new(255, 255, 255, 255);
    static readonly ThemeColor Black = new(255, 0, 0, 0);
    static readonly ThemeColor DarkText = Rgb(0x1A, 0x1F, 0x24);
    static readonly ThemeColor LightText = Rgb(0xF3, 0xF5, 0xF7);

    static ThemeColor Rgb(byte r, byte g, byte b) => new(255, r, g, b);

    static ThemeColor ToneColor(IdentityTone tone) => tone switch
    {
        IdentityTone.Sage => Rgb(0x4F, 0x9A, 0x92),
        IdentityTone.Mist => Rgb(0x5B, 0x84, 0xA8),
        IdentityTone.Lavender => Rgb(0x8A, 0x7F, 0xC0),
        IdentityTone.Slate => Rgb(0x5F, 0x6B, 0x7A),
        _ => throw new ArgumentOutOfRangeException(nameof(tone)),
    };

    public static IdentityColors Resolve(IdentityStyle style, IdentityTone tone, bool dark, ThemeColor windowsAccent)
    {
        windowsAccent = windowsAccent with { A = 255 };
        ThemeColor? hue = style == IdentityStyle.Neutral ? null : tone == IdentityTone.Windows ? windowsAccent : ToneColor(tone);

        // The glass: near-white or near-black, faintly toned, as see-through as the text rule allows.
        var baseTint = dark ? Rgb(0x1B, 0x1F, 0x23) : Rgb(0xF3, 0xF5, 0xF7);
        var tinted = hue is { } h ? Mix(baseTint, h, dark ? 0.10 : 0.08) : baseTint;
        var card = dark ? new ThemeColor(0x0F, 255, 255, 255) : new ThemeColor(0x80, 255, 255, 255);
        var stroke = dark ? new ThemeColor(0x18, 255, 255, 255) : new ThemeColor(0x14, 0, 0, 0);
        var subtle = dark ? new ThemeColor(0x14, 255, 255, 255) : new ThemeColor(0x0F, 0, 0, 0);
        var text = dark ? LightText : DarkText;
        var tint = Glass(tinted, card, text);

        // Accent fills sit on cards (checkboxes) and on the bare tint (navigation pill, slider), over any backdrop.
        var grounds = new[] { White, Black }.SelectMany(b => new[] { Over(tint, b), Over(card, Over(tint, b)) }).ToArray();
        var accent = Fit(hue ?? (dark ? Rgb(0xC3, 0xCA, 0xD3) : DarkText), grounds, 3);
        // The accent is darker than the cards in light mode and lighter in dark mode, so text on it is the opposite;
        // moving the accent away from that text only adds contrast with the cards.
        var onAccent = dark ? DarkText : White;
        accent = EnsureContrast(accent, onAccent, 4.5);
        var hover = Mix(accent, dark ? White : Black, 0.10);

        var (from, to, glow, shade) = Logo(style, tone, hue);
        // The V's foot stands where the glass is mostly its deeper color, with an eighth of the light through it and a tenth
        // of the shade (measured in BrandMark's drawing).
        var foot = Mix(to, from, 0.25);
        ThemeColor[] under = [from, to, Mix(foot, glow, 0.125), Mix(foot, shade, 0.1)];
        var mark = new[] { White, DarkText }.FirstOrDefault(m => under.All(u => Contrast(m, u) >= 3), Black);

        return new IdentityColors(tint, tint with { A = 255 }, card, stroke, text, accent, hover, onAccent, subtle, from, to, glow, shade, mark);
    }

    // The lowest tint alpha (most glass) at which text reads on the bare tint and on cards, over white and over black.
    // Secondary lines are the text at opacity 0.7 (SettingsWindow), so they are the ones that decide.
    static ThemeColor Glass(ThemeColor tint, ThemeColor card, ThemeColor text)
    {
        for (int a = 0x80; a < 255; a += 4)
        {
            var glass = tint with { A = (byte)a };
            bool readable = new[] { White, Black }.All(backdrop =>
            {
                var bare = Over(glass, backdrop);
                var onCard = Over(card, bare);
                return new[] { bare, onCard }.All(bg => Contrast(text, bg) >= 4.5 && Contrast(Over(text with { A = 178 }, bg), bg) >= 4.5);
            });
            if (readable)
                return glass;
        }

        return tint with { A = 255 };
    }

    // The logo's glass: its color at the corners, the deeper one across the middle, the light that comes through it, its shade.
    static (ThemeColor From, ThemeColor To, ThemeColor Glow, ThemeColor Shade) Logo(IdentityStyle style, IdentityTone tone, ThemeColor? hue)
    {
        // Sage is Veneer's face: the values of the drawing the author picked (2026-12-23, "2 Vetro").
        if (style == IdentityStyle.Tone && tone == IdentityTone.Sage)
            return (Rgb(0x4E, 0x9A, 0x92), Rgb(0x3B, 0x80, 0x79), Rgb(0xA9, 0xF0, 0xE4), Rgb(0x0A, 0x2B, 0x28));
        var (from, to) = hue is not { } h ? (Rgb(0x8A, 0x96, 0xA3), Rgb(0x4A, 0x55, 0x62)) // neutral slate
            : style == IdentityStyle.Layers ? (h, Mix(h, White, 0.45))
            : (EnsureContrast(Mix(h, White, 0.15), White, 3), Mix(h, Black, 0.20));
        // The same steps as from the old flat Sage (#55A098, #3F857E) to the glass one above.
        return (Mix(from, Black, 0.06), Mix(to, Black, 0.05), Mix(from, White, 0.6), Mix(to, Black, 0.7));
    }

    /// <summary>WCAG contrast ratio of two opaque colors, 1 to 21.</summary>
    public static double Contrast(ThemeColor a, ThemeColor b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary><paramref name="top"/> painted over <paramref name="below"/> (source-over); opaque if below is.</summary>
    public static ThemeColor Over(ThemeColor top, ThemeColor below)
    {
        double ta = top.A / 255.0, ba = below.A / 255.0;
        double a = ta + ba * (1 - ta);
        if (a <= 0)
            return default;
        byte Channel(byte t, byte b) => (byte)Math.Round((t * ta + b * ba * (1 - ta)) / a);
        return new ThemeColor((byte)Math.Round(a * 255), Channel(top.R, below.R), Channel(top.G, below.G), Channel(top.B, below.B));
    }

    /// <summary>
    /// <paramref name="fg"/> if it reaches <paramref name="min"/> against <paramref name="bg"/>; otherwise fg blended in
    /// 5% steps toward black or white, whichever has more contrast with bg, stopping at the first step that passes.
    /// </summary>
    public static ThemeColor EnsureContrast(ThemeColor fg, ThemeColor bg, double min)
    {
        if (Contrast(fg, bg) >= min)
            return fg;
        var end = Contrast(Black, bg) >= Contrast(White, bg) ? Black : White;
        for (int step = 1; step <= 20; step++)
        {
            var candidate = Mix(fg, end, step / 20.0);
            if (Contrast(candidate, bg) >= min)
                return candidate;
        }

        return end;
    }

    // Against several grounds on the same side (all light or all dark): fix the weakest first, then the rest; moving
    // toward the far end for one only helps the others.
    static ThemeColor Fit(ThemeColor fg, ThemeColor[] grounds, double min)
    {
        foreach (var ground in grounds.OrderBy(g => Contrast(fg, g)))
            fg = EnsureContrast(fg, ground, min);
        return fg;
    }

    static ThemeColor Mix(ThemeColor a, ThemeColor b, double t)
    {
        byte Lerp(byte x, byte y) => (byte)Math.Round(x + (y - x) * t);
        return new ThemeColor(255, Lerp(a.R, b.R), Lerp(a.G, b.G), Lerp(a.B, b.B));
    }

    /// <summary>Linear (WCAG relative) luminance, 0 to 1. Alpha is ignored.</summary>
    public static double Luminance(ThemeColor c)
    {
        static double Linear(byte v)
        {
            double s = v / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }
}
