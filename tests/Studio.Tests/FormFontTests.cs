using PdfOmnibus.Studio.Tools;

namespace PdfOmnibus.Studio.Tests;

public sealed class FormFontTests
{
    [Fact]
    public void Fallback_fonts_are_read_once_from_their_files()
    {
        IReadOnlyList<Fonts.FontSource> fonts = FormFonts.Load([Studio.ScriptFont, " "]);

        Fonts.FontSource font = Assert.Single(fonts);
        Assert.Equal(new FileInfo(Studio.ScriptFont).Length, font.Data.Length);
    }

    [Fact]
    public void A_missing_font_file_stops_the_server_from_starting()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "no-such-font.ttf");

        var error = Assert.Throws<InvalidOperationException>(() => FormFonts.Load([path]));

        Assert.StartsWith($"Studio:FallbackFonts: \"{path}\" can't be used.", error.Message);
    }

    [Fact]
    public void A_file_that_is_not_a_font_stops_the_server_from_starting()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "..", "PdfOmnibus.Studio.Tests.dll");

        var error = Assert.Throws<InvalidOperationException>(() => FormFonts.Load([path]));

        Assert.IsType<FormatException>(error.InnerException);
    }
}
