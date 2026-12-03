using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Veneer.Core.Updates;

/// <summary>A published release newer than the running Veneer.</summary>
public sealed record UpdateInfo(Version Version, string PageUrl);

/// <summary>
/// The pure half of the opt-in update check (Settings › General): when the next check is due, and what GitHub's
/// "latest release" answer means. The answer is untrusted: only a <c>vMAJOR.MINOR.PATCH</c> tag is read from it,
/// and the page to open is built from that tag, never taken from the answer.
/// </summary>
public static partial class UpdateCheck
{
    public const string LatestReleaseUrl = "https://api.github.com/repos/Mynamesdsuper/veneer/releases/latest";
    const string ReleasesPage = "https://github.com/Mynamesdsuper/veneer/releases/tag/";

    /// <summary>At most one check a day.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>How long until the next check: zero when it is due now (never checked, a day passed, or the clock went back).</summary>
    public static TimeSpan DueIn(DateTimeOffset? last, DateTimeOffset now) =>
        last is { } l && l <= now && now - l < Interval ? Interval - (now - l) : TimeSpan.Zero;

    /// <summary>The version in a tag like <c>v0.2.0</c>, or null for any other text.</summary>
    public static Version? ParseTag(string? tag) =>
        tag is not null && Tag().Match(tag) is { Success: true } m
            ? new Version(Number(m.Groups[1]), Number(m.Groups[2]), Number(m.Groups[3]))
            : null;

    /// <summary>
    /// The release in GitHub's answer if it is newer than <paramref name="current"/>; null when it is not, or when it
    /// is a draft or a pre-release. Throws <see cref="FormatException"/> when the answer is not a release.
    /// </summary>
    public static UpdateInfo? Newer(string json, Version current)
    {
        JsonObject release;
        try
        {
            release = JsonNode.Parse(json) as JsonObject ?? throw new FormatException("the answer is not a JSON object");
        }
        catch (JsonException e)
        {
            throw new FormatException($"the answer is not JSON: {e.Message}");
        }

        if (Flag(release, "draft") || Flag(release, "prerelease"))
            return null;
        string? tag = release["tag_name"] is JsonValue t && t.TryGetValue(out string? s) ? s : null;
        var version = ParseTag(tag) ?? throw new FormatException($"the release tag is not vMAJOR.MINOR.PATCH: \"{tag}\"");
        // Assembly versions have four parts (0.1.0.0) and a missing part is -1: compare three, as tags have.
        var running = new Version(Math.Max(current.Major, 0), Math.Max(current.Minor, 0), Math.Max(current.Build, 0));
        return version > running ? new UpdateInfo(version, ReleasesPage + tag) : null;
    }

    static bool Flag(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out bool b) && b;

    static int Number(Group g) => int.Parse(g.Value, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^v(\d{1,5})\.(\d{1,5})\.(\d{1,5})\z")]
    private static partial Regex Tag();
}
