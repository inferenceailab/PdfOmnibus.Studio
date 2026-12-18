using System.Globalization;
using PdfOmnibus.Objects;
using PdfOmnibus.Reading;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class EditToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.With("Studio:FallbackFonts:0", ScriptFont).CreateClient();

    [Fact]
    public async Task Watermark_writes_the_text_on_the_chosen_pages()
    {
        Answer answer = await Run(_client, "watermark", [File("a.pdf", Pages(3))], ("text", "CONFIDENTIAL"), ("pages", "1, 3"));

        List<string> texts = Texts(answer.Pdf());
        Assert.Equal([true, false, true], texts.Select(t => t.Contains("CONFIDENTIAL", StringComparison.Ordinal)));
        Assert.Equal(2, answer.Report!.Value.GetProperty("pages").GetInt32());
    }

    [Fact]
    public async Task Watermark_runs_through_the_middle_at_its_angle_and_in_its_color()
    {
        Answer answer = await Run(_client, "watermark", [File("a.pdf", Pages(1))], ("text", "DRAFT"), ("angle", "30"), ("color", "#336699"));

        List<Letter> letters = Mark(answer.Pdf().Pages[0], "DRAFT");
        Assert.All(letters, l => Assert.Equal(30, l.Angle, 1));
        Assert.InRange((letters.Min(l => l.Box.Left) + letters.Max(l => l.Box.Right)) / 2, 595.28 / 2 - 3, 595.28 / 2 + 3);
        Assert.InRange((letters.Min(l => l.Box.Bottom) + letters.Max(l => l.Box.Top)) / 2, 841.89 / 2 - 6, 841.89 / 2 + 6);
        Assert.Equal([0.2, 0.4, 0.6], letters[0].Color.Components.Select(c => Math.Round(c, 2)));
    }

    [Fact]
    public async Task Watermark_on_a_turned_page_comes_out_at_its_angle_as_shown()
    {
        // The viewer turns the page 90° clockwise, so text that shows at 45° runs at 135° in the page's own coordinates.
        byte[] input = Pages(1, change: d => d.Pages[0].Rotation = 90);

        Answer answer = await Run(_client, "watermark", [File("a.pdf", input)], ("text", "DRAFT"));

        Assert.All(Mark(answer.Pdf().Pages[0], "DRAFT"), l => Assert.Equal(135, l.Angle, 1));
    }

    [Fact]
    public async Task Watermark_image_is_drawn_on_each_page()
    {
        Answer answer = await Run(_client, "watermark", File("a.pdf", Pages(2)), [("image", Convert.FromBase64String(OnePixelPng))], ("kind", "image"));

        Assert.All(answer.Pdf().Pages, page => Assert.Equal(1, Images(page)));
    }

    [Fact]
    public async Task Watermark_text_helvetica_lacks_comes_from_a_fallback_font()
    {
        Answer answer = await Run(_client, "watermark", [File("a.pdf", Pages(1))], ("text", "李雷"));

        Assert.Contains("李雷", answer.Pdf().Pages[0].ExtractText());
    }

    [Fact]
    public async Task Watermark_refuses_a_character_no_font_has()
    {
        Answer answer = await Run(_client, "watermark", [File("a.pdf", Pages(1))], ("text", "Ω"));

        Assert.Equal(400, answer.Status);
        Assert.Contains("U+03A9", answer.Problem);
    }

    [Theory]
    [InlineData("opacity", "0", "\"opacity\" must be a whole number from 1 to 100.")]
    [InlineData("color", "red", "\"color\" must be a color as #RRGGBB")]
    [InlineData("kind", "video", "\"kind\" must be text or image")]
    public async Task Watermark_names_a_bad_option(string name, string value, string problem)
    {
        Answer answer = await Run(_client, "watermark", [File("a.pdf", Pages(1))], ("text", "DRAFT"), (name, value));

        Assert.Equal(400, answer.Status);
        Assert.StartsWith(problem, answer.Problem);
    }

    [Fact]
    public async Task Stamp_goes_in_the_corner_chosen()
    {
        Answer answer = await Run(_client, "stamp", [File("a.pdf", Pages(1))], ("text", "APPROVED"), ("position", "top-right"), ("margin", "36"));

        List<Letter> letters = Mark(answer.Pdf().Pages[0], "APPROVED");
        Assert.InRange(letters.Max(l => l.Box.Right), 595.28 - 36 - 12, 595.28 - 36);
        Assert.InRange(letters.Max(l => l.Box.Top), 841.89 - 36 - 12, 841.89 - 36);
        Assert.All(letters, l => Assert.Equal(0, l.Angle, 1));
    }

    [Fact]
    public async Task Stamp_corner_is_the_corner_a_turned_page_shows()
    {
        // Turned 90° clockwise, the page shows its top-left corner at the top right, and its text runs up.
        byte[] input = Pages(1, change: d => d.Pages[0].Rotation = 90);

        Answer answer = await Run(_client, "stamp", [File("a.pdf", input)], ("text", "OK"), ("position", "top-right"), ("margin", "36"), ("border", "false"));

        List<Letter> letters = Mark(answer.Pdf().Pages[0], "OK");
        Assert.All(letters, l => Assert.Equal(90, l.Angle, 1));
        Assert.InRange(letters.Min(l => l.Box.Left), 36 - 1, 36 + 12);
        Assert.InRange(letters.Max(l => l.Box.Top), 841.89 - 36 - 40, 841.89 - 36);
    }

    [Fact]
    public async Task Stamp_keeps_to_the_part_of_the_page_a_viewer_shows()
    {
        byte[] input = Pages(1, change: d => d.Pages[0].Dictionary["CropBox"] = new PdfArray(new PdfInteger(100), new PdfInteger(100), new PdfInteger(400), new PdfInteger(600)));

        Answer answer = await Run(_client, "stamp", [File("a.pdf", input)], ("text", "OK"), ("position", "bottom-left"), ("margin", "10"));

        List<Letter> letters = Mark(answer.Pdf().Pages[0], "OK");
        Assert.InRange(letters.Min(l => l.Box.Left), 110, 130);
        Assert.InRange(letters.Min(l => l.Box.Bottom), 110, 130);
    }

    [Fact]
    public async Task Stamp_fills_in_the_page_number_and_date()
    {
        Answer answer = await Run(_client, "stamp", [File("a.pdf", Pages(2))], ("text", "Received {date} p{page}/{pages}"), ("pages", "all"));

        string today = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Assert.Contains($"Received {today} p2/2", answer.Pdf().Pages[1].ExtractText());
    }

    [Fact]
    public async Task Stamp_image_goes_on_the_first_page_by_default()
    {
        Answer answer = await Run(_client, "stamp", File("a.pdf", Pages(2)), [("image", Convert.FromBase64String(OnePixelPng))], ("kind", "image"));

        Assert.Equal([1, 0], answer.Pdf().Pages.Select(Images));
    }

    [Fact]
    public async Task Page_numbers_count_the_chosen_pages_from_the_first_number()
    {
        Answer answer = await Run(_client, "page-numbers", [File("a.pdf", Pages(3))], ("format", "{page} / {pages}"), ("pages", "2-"));

        List<string> texts = Texts(answer.Pdf());
        Assert.DoesNotContain("/", texts[0]);
        Assert.Contains("1 / 2", texts[1]);
        Assert.Contains("2 / 2", texts[2]);
    }

    [Fact]
    public async Task Page_numbers_take_a_format_of_your_own_and_a_first_number()
    {
        Answer answer = await Run(_client, "page-numbers", [File("a.pdf", Pages(2))], ("format", "custom"), ("custom", "Sheet {page}"), ("start", "5"));

        List<string> texts = Texts(answer.Pdf());
        Assert.Contains("Sheet 5", texts[0]);
        Assert.Contains("Sheet 6", texts[1]);
    }

    [Fact]
    public async Task Page_numbers_sit_at_the_bottom_center_by_default()
    {
        Answer answer = await Run(_client, "page-numbers", [File("a.pdf", Pages(1))], ("format", "- {page} -"));

        List<Letter> letters = Mark(answer.Pdf().Pages[0], "-1");
        Assert.InRange((letters.Min(l => l.Box.Left) + letters.Max(l => l.Box.Right)) / 2, 595.28 / 2 - 1, 595.28 / 2 + 1);
        Assert.InRange(letters.Min(l => l.Box.Bottom), 26, 32);
    }

    /// <summary>The letters drawn by a tool: those of the given characters that the test file's "Page n" line doesn't use.</summary>
    private static List<Letter> Mark(PdfPage page, string characters) =>
        page.GetLetters().Where(l => l.Y < 750 || l.Y > 775 || l.X > 200).Where(l => l.Text.Length > 0 && characters.Contains(l.Text, StringComparison.Ordinal)).ToList();

    private static int Images(PdfPage page)
    {
        var counter = new ImageCounter();
        page.ReadContent(counter);
        return counter.Count;
    }

    internal sealed class ImageCounter : IContentListener
    {
        public int Count { get; private set; }

        public void ShowText(TextEvent text)
        {
        }

        public void PaintPath(PathEvent path)
        {
        }

        public void DrawImage(ImageEvent image) => Count++;
    }
}
