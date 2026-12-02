using AGSFontEditor.Theming;

namespace AGSTools.Tests;

public class ThemeTests
{
    public static TheoryData<string> Themes()
    {
        var data = new TheoryData<string>();
        foreach (Palette p in AppTheme.All)
            data.Add(p.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Themes))]
    public void Warning_and_error_texts_are_readable_on_the_panels(string theme)
    {
        Palette p = AppTheme.Find(theme);

        Assert.True(AppTheme.Contrast(p.WarningText, p.Panel) >= 4.5, $"{theme}: {p.WarningText} on {p.Panel}");
        Assert.True(AppTheme.Contrast(p.ErrorText, p.Panel) >= 4.5, $"{theme}: {p.ErrorText} on {p.Panel}");
        Assert.True(AppTheme.Contrast(p.WarningText, p.Bg) >= 4.5, $"{theme}: {p.WarningText} on {p.Bg}");
    }

    [Fact]
    public void Colors_that_read_well_stay_as_they_are()
    {
        Palette mocha = AppTheme.Find("Catppuccin Mocha");
        Assert.Equal(mocha.Warning, mocha.WarningText);
        Assert.Equal(21, AppTheme.Contrast("#000000", "#FFFFFF"), 3);
    }
}
