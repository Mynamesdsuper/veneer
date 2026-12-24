using Veneer.Core.Identity;
using Veneer.Core.Themes;

namespace Veneer.Core.Tests;

public class IdentityTests
{
    static readonly ThemeColor White = new(255, 255, 255, 255);
    static readonly ThemeColor Black = new(255, 0, 0, 0);
    static readonly ThemeColor Accent = C("#FF8E44AD"); // the author's purple Windows accent

    static ThemeColor C(string hex) => ThemeColor.TryParse(hex, out var c) ? c : throw new ArgumentException(hex);

    public static TheoryData<IdentityStyle, IdentityTone, bool> All()
    {
        var data = new TheoryData<IdentityStyle, IdentityTone, bool>();
        foreach (var style in Enum.GetValues<IdentityStyle>())
            foreach (var tone in Enum.GetValues<IdentityTone>())
                foreach (bool dark in new[] { false, true })
                    data.Add(style, tone, dark);
        return data;
    }

    // What a card shows behind its text: the card over the window tint over whatever Acrylic shows (white or black).
    static ThemeColor CardOn(IdentityColors c, ThemeColor backdrop) =>
        IdentityPalette.Over(c.Card, IdentityPalette.Over(c.Tint, backdrop));

    static void AssertReadable(IdentityColors c, string what)
    {
        foreach (var backdrop in new[] { White, Black })
        {
            // Section titles and the navigation sit on the bare tint, rows on cards: both must read.
            var bare = IdentityPalette.Over(c.Tint, backdrop);
            Assert.True(IdentityPalette.Contrast(c.TextPrimary, bare) >= 4.5, $"{what}: text on the tint over {backdrop}");
            var card = CardOn(c, backdrop);
            Assert.True(IdentityPalette.Contrast(c.TextPrimary, card) >= 4.5, $"{what}: text on {backdrop}");
            // Secondary lines are TextPrimary at opacity 0.7 (SettingsWindow.Labeled): measure what is drawn.
            var secondary = IdentityPalette.Over(c.TextPrimary with { A = 178 }, card);
            Assert.True(IdentityPalette.Contrast(secondary, card) >= 4.5, $"{what}: secondary text on {backdrop}");
            Assert.True(IdentityPalette.Contrast(c.Accent, card) >= 3, $"{what}: accent {c.Accent} on {backdrop} card {card} tint {c.Tint} = {IdentityPalette.Contrast(c.Accent, card):F2}");
            // The navigation pill and slider fills sit on the bare tint.
            Assert.True(IdentityPalette.Contrast(c.Accent, bare) >= 3, $"{what}: accent {c.Accent} on the tint over {backdrop} = {IdentityPalette.Contrast(c.Accent, bare):F2}");
        }

        Assert.True(IdentityPalette.Contrast(c.OnAccent, c.Accent) >= 4.5, $"{what}: text on accent");
        // The V on both colors of the glass, and at its foot, where light comes through and the shade begins.
        var foot = IdentityPalette.Over(c.LogoFrom with { A = 64 }, c.LogoTo);
        foreach (var ground in new[] { c.LogoFrom, c.LogoTo, IdentityPalette.Over(c.LogoGlow with { A = 30 }, foot), IdentityPalette.Over(c.LogoShade with { A = 25 }, foot) })
            Assert.True(IdentityPalette.Contrast(c.LogoMark, ground) >= 3, $"{what}: logo mark on {ground}");
    }

    [Theory, MemberData(nameof(All))]
    public void Every_style_tone_and_mode_is_readable_over_white_and_black(IdentityStyle style, IdentityTone tone, bool dark) =>
        AssertReadable(IdentityPalette.Resolve(style, tone, dark, Accent), $"{style}/{tone}/{(dark ? "dark" : "light")}");

    [Theory, MemberData(nameof(All))]
    public void Opaque_tint_is_the_tint_without_alpha(IdentityStyle style, IdentityTone tone, bool dark)
    {
        var c = IdentityPalette.Resolve(style, tone, dark, Accent);
        Assert.True(c.Tint.A < 255, "the glass tint lets the backdrop through");
        Assert.Equal(c.Tint with { A = 255 }, c.TintOpaque);
    }

    [Fact]
    public void Neutral_has_no_tone()
    {
        foreach (bool dark in new[] { false, true })
        {
            var sage = IdentityPalette.Resolve(IdentityStyle.Neutral, IdentityTone.Sage, dark, Accent);
            foreach (var tone in Enum.GetValues<IdentityTone>())
                Assert.Equal(sage, IdentityPalette.Resolve(IdentityStyle.Neutral, tone, dark, Accent));
        }
    }

    [Fact]
    public void Sage_is_the_face()
    {
        var c = IdentityPalette.Resolve(IdentityStyle.Tone, IdentityTone.Sage, dark: false, Accent);
        Assert.Equal(C("#FF4E9A92"), c.LogoFrom); // the glass logo the author picked (decisions.md, 2026-12-24)
        Assert.Equal(C("#FF3B8079"), c.LogoTo);
        Assert.Equal(C("#FFFFFFFF"), c.LogoMark);
    }

    [Fact]
    public void Tones_differ()
    {
        var accents = Enum.GetValues<IdentityTone>().Where(t => t != IdentityTone.Windows)
            .Select(t => IdentityPalette.Resolve(IdentityStyle.Tone, t, false, Accent).Accent).ToList();
        Assert.Equal(accents.Count, accents.Distinct().Count());
    }

    [Fact]
    public void Windows_tone_follows_the_accent_it_is_given()
    {
        var blue = IdentityPalette.Resolve(IdentityStyle.Tone, IdentityTone.Windows, false, C("#FF0067C0"));
        var red = IdentityPalette.Resolve(IdentityStyle.Tone, IdentityTone.Windows, false, C("#FFC42B1C"));
        Assert.NotEqual(blue.Accent, red.Accent);
        Assert.NotEqual(blue.LogoFrom, red.LogoFrom);
    }

    [Fact]
    public void Layers_add_a_lighter_second_color_to_the_logo()
    {
        var tone = IdentityPalette.Resolve(IdentityStyle.Tone, IdentityTone.Mist, false, Accent);
        var layers = IdentityPalette.Resolve(IdentityStyle.Layers, IdentityTone.Mist, false, Accent);
        Assert.NotEqual(tone.LogoTo, layers.LogoTo);
        Assert.True(Luminance(layers.LogoTo) > Luminance(tone.LogoTo));
    }

    [Theory]
    [InlineData("#FFFFFFFF")]
    [InlineData("#FF000000")]
    [InlineData("#FFFFFF00")]
    public void Extreme_accents_still_meet_contrast(string accent)
    {
        foreach (var style in new[] { IdentityStyle.Tone, IdentityStyle.Layers })
            foreach (bool dark in new[] { false, true })
                AssertReadable(IdentityPalette.Resolve(style, IdentityTone.Windows, dark, C(accent)), $"{style}/{accent}/{dark}");
    }

    [Fact]
    public void Contrast_matches_WCAG()
    {
        Assert.Equal(21, IdentityPalette.Contrast(White, Black), 2);
        Assert.Equal(4.48, IdentityPalette.Contrast(C("#FF777777"), White), 2);
    }

    [Fact]
    public void Over_blends_source_over()
    {
        Assert.Equal(White, IdentityPalette.Over(White, Black));
        var half = IdentityPalette.Over(new ThemeColor(128, 255, 255, 255), Black);
        Assert.InRange(half.R, 127, 129);
        Assert.Equal(255, half.A);
    }

    [Fact]
    public void Ensure_contrast_keeps_a_color_that_passes_and_moves_one_that_does_not()
    {
        Assert.Equal(Black, IdentityPalette.EnsureContrast(Black, White, 4.5));
        var grey = C("#FF999999");
        var fixedGrey = IdentityPalette.EnsureContrast(grey, White, 4.5);
        Assert.True(IdentityPalette.Contrast(fixedGrey, White) >= 4.5);
        Assert.True(Luminance(fixedGrey) < Luminance(grey), "moved toward black, the end with more contrast on white");
    }

    static double Luminance(ThemeColor c) => IdentityPalette.Contrast(c, Black);
}
