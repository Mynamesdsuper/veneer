using Veneer.Core.Widgets;

namespace Veneer.Core.Tests.Widgets;

public class PhotoPickerTests
{
    [Fact]
    public void Picker_caps_and_filters()
    {
        var files = Enumerable.Range(0, 600).Select(i => $@"C:\p\img{i:D3}.JPG")
            .Concat([@"C:\p\a.png", @"C:\p\b.bmp", @"C:\p\c.jpeg", @"C:\p\d.gif", @"C:\p\e.txt", @"C:\p\noext"]);
        var list = PhotoPicker.List(files);
        Assert.Equal(PhotoPicker.MaxFiles, list.Count);
        Assert.Equal(500, PhotoPicker.MaxFiles);
        Assert.Contains(@"C:\p\a.png", list);
        Assert.Contains(@"C:\p\b.bmp", list);
        Assert.Contains(@"C:\p\c.jpeg", list);
        Assert.DoesNotContain(list, f => f.EndsWith(".gif") || f.EndsWith(".txt") || f.EndsWith("noext"));
    }

    [Fact]
    public void Next_never_repeats()
    {
        var random = new Random(1);
        int previous = 0;
        for (int i = 0; i < 1000; i++)
        {
            int next = PhotoPicker.Next(3, previous, random);
            Assert.InRange(next, 0, 2);
            Assert.NotEqual(previous, next);
            previous = next;
        }
    }

    [Theory]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    public void Next_with_few_pictures(int count, int expected) => Assert.Equal(expected, PhotoPicker.Next(count, 0, new Random(1)));
}
