using Xunit;

namespace MAUIDesigner.Preview.Tests;

public sealed class WindowSizesTests
{
    [Theory]
    [InlineData("1280x800", 1280, 800)]
    [InlineData("1280 × 800", 1280, 800)]
    [InlineData(" 1024 , 768 ", 1024, 768)]
    [InlineData("1440X900", 1440, 900)]
    public void ParsesTheWaysAUserWritesASize(string text, int width, int height) =>
        Assert.Equal((width, height), WindowSizes.TryParse(text));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("wide")]
    [InlineData("1280")]
    [InlineData("100x800")]
    [InlineData("1280x99999")]
    [InlineData("-5x800")]
    [InlineData("12.5x800")]
    public void RejectsWhatIsNotAUsableSize(string? text) => Assert.Null(WindowSizes.TryParse(text));

    [Fact]
    public void KeyRoundTrips()
    {
        foreach (var preset in WindowSizes.Presets)
            Assert.Equal(preset, WindowSizes.TryParse(WindowSizes.Key(preset)));
    }

    [Fact]
    public void TheHostDefaultIsFirstAndLabelledAsSuch()
    {
        Assert.Equal(WindowSizes.HostDefault, WindowSizes.Presets[0]);
        Assert.Equal("Default (390 × 844)", WindowSizes.Label(WindowSizes.HostDefault));
        Assert.Equal("1280 × 800", WindowSizes.Label((1280, 800)));
    }
}
