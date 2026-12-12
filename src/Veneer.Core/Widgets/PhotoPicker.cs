namespace Veneer.Core.Widgets;

/// <summary>Which pictures the photo widget shows from its folder, and which one comes next.</summary>
public static class PhotoPicker
{
    public const int MaxFiles = 500;

    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp" };

    public static IReadOnlyList<string> List(IEnumerable<string> files) =>
        files.Where(f => Extensions.Contains(Path.GetExtension(f)))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Take(MaxFiles)
            .ToList();

    /// <summary>A random index other than <paramref name="previous"/>; -1 when there is nothing to show.</summary>
    public static int Next(int count, int previous, Random random)
    {
        if (count <= 1)
            return count - 1;
        int next = random.Next(count - 1);
        return next >= previous ? next + 1 : next;
    }
}
