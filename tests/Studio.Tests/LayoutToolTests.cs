using PdfOmnibus.Content;
using PdfOmnibus.Fonts;
using PdfOmnibus.Objects;
using PdfOmnibus.Reading;
using PdfOmnibus.Studio.Tools;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class LayoutToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Crop_by_margins_sets_the_crop_box()
    {
        Answer answer = await Run(_client, "crop", [File("a.pdf", Pages(1))], ("mode", "margins"), ("top", "10"), ("right", "20"), ("bottom", "30"), ("left", "40"));

        Assert.Equal([40, 30, 575.28, 831.89], CropBox(answer.Pdf().Pages[0]));
    }

    [Fact]
    public async Task Crop_margins_go_by_the_edges_a_turned_page_shows()
    {
        // Turned 90° clockwise, the page shows its left edge at the top.
        byte[] input = Pages(1, change: d => d.Pages[0].Rotation = 90);

        Answer answer = await Run(_client, "crop", [File("a.pdf", input)], ("mode", "margins"), ("top", "100"), ("right", "0"), ("bottom", "0"), ("left", "0"));

        Assert.Equal([100, 0, 595.28, 841.89], CropBox(answer.Pdf().Pages[0]));
    }

    [Fact]
    public async Task Crop_refuses_margins_that_leave_nothing()
    {
        Answer answer = await Run(_client, "crop", [File("a.pdf", Pages(1))], ("mode", "margins"), ("left", "300"), ("right", "300"));

        Assert.Equal(400, answer.Status);
        Assert.StartsWith("The margins leave nothing of page 1", answer.Problem);
    }

    [Fact]
    public async Task Crop_to_the_content_keeps_the_padding_around_it()
    {
        // "Page 1" is the only thing on the page: 14 pt Helvetica from (72, 760).
        Answer answer = await Run(_client, "crop", [File("a.pdf", Pages(1))], ("padding", "12"));

        PdfPage page = answer.Pdf().Pages[0];
        double[] box = CropBox(page);
        List<Letter> letters = page.GetLetters().ToList();
        Assert.Equal(letters.Min(l => l.Box.Left) - 12, box[0], tolerance: 0.05);
        Assert.Equal(letters.Min(l => l.Box.Bottom) - 12, box[1], tolerance: 0.05);
        Assert.Equal(letters.Max(l => l.Box.Right) + 12, box[2], tolerance: 0.05);
        Assert.Equal(letters.Max(l => l.Box.Top) + 12, box[3], tolerance: 0.05);
    }

    [Fact]
    public async Task Crop_to_the_content_sees_through_a_white_background()
    {
        byte[] input = Pages(1, change: d => d.Pages[0].Underlay.SetFillColor(Color.White).Rectangle(0, 0, 595, 842).Fill());

        Answer answer = await Run(_client, "crop", [File("a.pdf", input)]);

        double[] box = CropBox(answer.Pdf().Pages[0]);
        Assert.InRange(box[2] - box[0], 40, 100);
        Assert.InRange(box[3] - box[1], 30, 60);
    }

    [Fact]
    public async Task Crop_to_the_content_leaves_an_empty_page_and_says_so()
    {
        byte[] input = Pages(1, change: d => d.AddPage(PageSize.A4));

        Answer answer = await Run(_client, "crop", [File("a.pdf", input)]);

        PdfDocument result = answer.Pdf();
        Assert.NotNull(result.Pages[0].Dictionary["CropBox"]);
        Assert.Null(result.Pages[1].Dictionary["CropBox"]);
        Assert.Contains("page 2", answer.Report!.Value.GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public async Task Page_size_fits_each_page_onto_the_paper_turned_as_the_page_is()
    {
        byte[] input = Pages(1, change: d =>
        {
            d.AddPage(new PageSize(612, 792)).Content.BeginText().SetFont(StandardFont.Helvetica, 14).MoveTextPosition(72, 700).ShowText("Letter").EndText();
            d.AddPage(new PageSize(842, 595)).Content.BeginText().SetFont(StandardFont.Helvetica, 14).MoveTextPosition(72, 500).ShowText("Wide").EndText();
        });

        Answer answer = await Run(_client, "page-size", [File("a.pdf", input)], ("paper", "a4"));

        PdfDocument result = answer.Pdf();
        Assert.Equal([(595, 842), (595, 842), (842, 595)], result.Pages.Select(p => (Math.Round(p.Width), Math.Round(p.Height))));
        Assert.Equal(["Page 1", "Letter", "Wide"], Texts(result));
        Assert.Equal("Test file", result.Info.Title);
    }

    [Fact]
    public async Task Four_pages_per_sheet_go_across_then_down()
    {
        Answer answer = await Run(_client, "pages-per-sheet", [File("a.pdf", Pages(5))], ("perSheet", "4"));

        PdfDocument result = answer.Pdf();
        Assert.Equal(2, result.Pages.Count);
        Assert.Equal((595, 842), (Math.Round(result.Pages[0].Width), Math.Round(result.Pages[0].Height)));
        (double X, double Y)[] at = [.. Enumerable.Range(1, 4).Select(n => Where(result.Pages[0], $"{n}"))];
        Assert.True(at[1].X > at[0].X && Math.Abs(at[1].Y - at[0].Y) < 1, "page 2 is right of page 1");
        Assert.True(at[2].Y < at[0].Y && Math.Abs(at[2].X - at[0].X) < 1, "page 3 is under page 1");
        Assert.Contains("Page 5", result.Pages[1].ExtractText());
    }

    [Fact]
    public async Task Pages_per_sheet_can_go_down_then_across()
    {
        Answer answer = await Run(_client, "pages-per-sheet", [File("a.pdf", Pages(4))], ("perSheet", "4"), ("order", "down"));

        PdfPage sheet = answer.Pdf().Pages[0];
        Assert.True(Where(sheet, "2").Y < Where(sheet, "1").Y, "page 2 is under page 1");
    }

    [Fact]
    public async Task Two_portrait_pages_per_sheet_turn_the_sheet_to_landscape()
    {
        Answer answer = await Run(_client, "pages-per-sheet", [File("a.pdf", Pages(2))], ("perSheet", "2"), ("paper", "a4"));

        PdfPage sheet = answer.Pdf().Pages[0];
        Assert.Equal((842, 595), (Math.Round(sheet.Width), Math.Round(sheet.Height)));
        Assert.True(Where(sheet, "2").X > Where(sheet, "1").X);
    }

    [Fact]
    public async Task Pages_per_sheet_keep_filled_in_form_fields()
    {
        byte[] input = Pages(1, change: d => d.Form.AddTextField("name", d.Pages[0], x: 180, y: 600, width: 250, height: 20).Value = "Ada Lovelace");

        Answer answer = await Run(_client, "pages-per-sheet", [File("a.pdf", input)], ("perSheet", "2"));

        Assert.Contains("Ada Lovelace", answer.Pdf().Pages[0].ExtractText());
    }

    [Fact]
    public async Task Layout_says_that_links_and_bookmarks_are_left_out()
    {
        byte[] input = Pages(1, change: d =>
        {
            d.Pages[0].AddLink(72, 700, 100, 20, "https://example.com/");
            d.Outline.Add("Start", Destination.Fit(d.Pages[0]));
        });

        Answer answer = await Run(_client, "page-size", [File("a.pdf", input)]);

        Assert.Equal(["Links on the pages don't work in the result.", "The bookmarks are left out."], answer.Report!.Value.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()));
    }

    [Fact]
    public void Booklet_sides_hold_the_pages_that_read_in_order_once_folded()
    {
        Assert.Equal([(7, 0), (1, 6), (5, 2), (3, 4)], BookletTool.Sides(8));
    }

    [Fact]
    public async Task Booklet_pads_to_a_multiple_of_four_and_puts_pages_on_their_halves()
    {
        Answer answer = await Run(_client, "booklet", [File("a.pdf", Pages(6))]);

        PdfDocument result = answer.Pdf();
        Assert.Equal(4, result.Pages.Count);
        Assert.Equal((1191, 842), (Math.Round(result.Pages[0].Width), Math.Round(result.Pages[0].Height)));
        Assert.Equal(2, answer.Report!.Value.GetProperty("blankPages").GetInt32());

        // Sides: 8|1, 2|7, 6|3, 4|5, where 7 and 8 are blank.
        string[] halves = [.. result.Pages.Select(sheet => $"{Half(sheet, 0)}|{Half(sheet, 1)}")];
        Assert.Equal(["|Page 1", "Page 2|", "Page 6|Page 3", "Page 4|Page 5"], halves);
    }

    [Fact]
    public async Task Booklet_bound_on_the_right_mirrors_each_side()
    {
        Answer answer = await Run(_client, "booklet", [File("a.pdf", Pages(4))], ("binding", "right"));

        string[] halves = [.. answer.Pdf().Pages.Select(sheet => $"{Half(sheet, 0)}|{Half(sheet, 1)}")];
        Assert.Equal(["Page 1|Page 4", "Page 3|Page 2"], halves);
    }

    private static double[] CropBox(PdfPage page) =>
        [.. ((PdfArray)page.Dictionary["CropBox"]!).Select(n => Math.Round(((PdfNumber)n).ToDouble(), 2))];

    /// <summary>Where the digit of a test page's "Page n" line ends up.</summary>
    private static (double X, double Y) Where(PdfPage page, string digit)
    {
        Letter letter = page.GetLetters().Single(l => l.Text == digit);
        return (letter.X, letter.Y);
    }

    /// <summary>The text on the left (0) or right (1) half of a sheet.</summary>
    private static string Half(PdfPage sheet, int half) =>
        string.Concat(sheet.GetLetters().Where(l => (l.X < sheet.Width / 2) == (half == 0)).Select(l => l.Text)).Replace(" ", "", StringComparison.Ordinal).Replace("Page", "Page ", StringComparison.Ordinal);
}
