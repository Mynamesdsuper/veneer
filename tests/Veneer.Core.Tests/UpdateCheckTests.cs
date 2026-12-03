using Veneer.Core.Updates;

namespace Veneer.Core.Tests;

public class UpdateCheckTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    static string Release(string tag, bool draft = false, bool prerelease = false) =>
        $$"""{"tag_name":"{{tag}}","draft":{{(draft ? "true" : "false")}},"prerelease":{{(prerelease ? "true" : "false")}},"html_url":"https://example.com/evil"}""";

    [Fact]
    public void Due_now_when_never_checked_or_a_day_passed_or_the_clock_went_back()
    {
        Assert.Equal(TimeSpan.Zero, UpdateCheck.DueIn(null, Now));
        Assert.Equal(TimeSpan.Zero, UpdateCheck.DueIn(Now.AddDays(-1), Now));
        Assert.Equal(TimeSpan.Zero, UpdateCheck.DueIn(Now.AddDays(-3), Now));
        Assert.Equal(TimeSpan.Zero, UpdateCheck.DueIn(Now.AddHours(2), Now));
    }

    [Fact]
    public void Waits_for_the_rest_of_the_day()
    {
        Assert.Equal(TimeSpan.FromHours(18), UpdateCheck.DueIn(Now.AddHours(-6), Now));
    }

    [Theory]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData("v10.0.12", "10.0.12")]
    [InlineData("0.2.0", null)]
    [InlineData("v0.2", null)]
    [InlineData("v0.2.0-beta", null)]
    [InlineData("v0.2.0\n", null)]
    [InlineData("v999999.0.0", null)]
    [InlineData(null, null)]
    public void Reads_only_plain_version_tags(string? tag, string? expected)
    {
        Assert.Equal(expected is null ? null : Version.Parse(expected), UpdateCheck.ParseTag(tag));
    }

    [Fact]
    public void Newer_release_links_to_its_own_page_not_to_the_answer_url()
    {
        var update = UpdateCheck.Newer(Release("v0.2.0"), new Version(0, 1, 0, 0));

        Assert.NotNull(update);
        Assert.Equal(new Version(0, 2, 0), update.Version);
        Assert.Equal("https://github.com/Mynamesdsuper/veneer/releases/tag/v0.2.0", update.PageUrl);
    }

    [Theory]
    [InlineData("v0.1.0")]
    [InlineData("v0.0.9")]
    public void Same_or_older_release_is_no_update(string tag)
    {
        Assert.Null(UpdateCheck.Newer(Release(tag), new Version(0, 1, 0, 0)));
    }

    [Fact]
    public void Drafts_and_prereleases_are_ignored()
    {
        Assert.Null(UpdateCheck.Newer(Release("v0.2.0", draft: true), new Version(0, 1, 0)));
        Assert.Null(UpdateCheck.Newer(Release("v0.2.0", prerelease: true), new Version(0, 1, 0)));
    }

    [Fact]
    public void A_two_part_running_version_still_compares()
    {
        Assert.NotNull(UpdateCheck.Newer(Release("v0.1.1"), new Version(0, 1)));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"message":"Not Found"}""")]
    [InlineData("""{"tag_name":"latest"}""")]
    public void An_answer_that_is_not_a_release_is_an_error(string json)
    {
        Assert.Throws<FormatException>(() => UpdateCheck.Newer(json, new Version(0, 1, 0)));
    }
}
