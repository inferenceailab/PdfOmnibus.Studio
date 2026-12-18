using System.Text.Json;
using PdfOmnibus.Content;
using PdfOmnibus.Fonts;
using PdfOmnibus.Images;
using PdfOmnibus.Objects;
using PdfOmnibus.Reading;
using PdfOmnibus.Studio.Tools;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class OcrToolTests
{
    /// <summary>
    /// pdftoppm and Tesseract as the tool sees them: pdftoppm "draws" a picture, and Tesseract writes a 1000 by 2000
    /// page with the words near its top-left corner, and the words again as text.
    /// </summary>
    private static (HttpClient Client, FakeRunner Runner) Reading(string words = "Invoice 4711", StudioFactory? factory = null)
    {
        var runner = new FakeRunner(call =>
        {
            if (call.Program.EndsWith("pdftoppm", StringComparison.Ordinal))
            {
                System.IO.File.WriteAllBytes(call.Arguments[^1] + ".png", [1, 2, 3]);
            }
            else
            {
                string stem = call.Arguments[1];
                var text = new PdfDocument();
                text.AddPage(new PageSize(1000, 2000)).Content.BeginText().SetFont(StandardFont.Helvetica, 40).MoveTextPosition(50, 1900).ShowText(words).EndText();
                text.Save(stem + ".pdf");
                System.IO.File.WriteAllText(stem + ".txt", words);
            }

            return FakeRunner.Done;
        });
        return ((factory ?? new StudioFactory()).With(runner.Programs).CreateClient(), runner);
    }

    [Fact]
    public async Task Scanned_pages_get_their_text_and_keep_everything_else()
    {
        (HttpClient client, FakeRunner runner) = Reading();

        // "Page 1" alone is too little text to count: a scan with a page number on it is still read.
        Answer answer = await Run(client, "ocr", [File("scan.pdf", Pages(2))]);

        PdfDocument result = answer.Pdf();
        Assert.Equal("scan-ocr.pdf", answer.FileName);
        Assert.All(Texts(result), text => Assert.Contains("Invoice 4711", text, StringComparison.Ordinal));
        Assert.Contains("Page 2", Texts(result)[1], StringComparison.Ordinal);
        JsonElement report = answer.Report!.Value;
        Assert.Equal(2, report.GetProperty("pages").GetInt32());
        Assert.Equal(4, report.GetProperty("words").GetInt32());
        Assert.Equal(4, runner.Calls.Count);

        ProgramCall draw = runner.Calls.First(c => c.Program.EndsWith("pdftoppm", StringComparison.Ordinal) && c.After("-f") == "1");
        Assert.Equal("300", draw.After("-r"));
        Assert.Equal("1", draw.After("-l"));
        Assert.Contains("-cropbox", draw.Arguments);
        Assert.Contains("-singlefile", draw.Arguments);
        ProgramCall read = runner.Calls.First(c => c.Program.EndsWith("tesseract", StringComparison.Ordinal));
        Assert.Equal("eng", read.After("-l"));
        Assert.Equal("300", read.After("--dpi"));
        Assert.Equal("textonly_pdf=1", read.After("-c"));
        Assert.Equal(["pdf", "txt"], read.Arguments.TakeLast(2));
        Assert.Equal("1", read.Environment["OMP_THREAD_LIMIT"]);
    }

    [Fact]
    public async Task The_text_lies_where_the_viewer_sees_the_words_on_a_turned_and_cropped_page()
    {
        (HttpClient client, _) = Reading();
        byte[] input = Pages(1, change: d =>
        {
            d.Pages[0].Dictionary["CropBox"] = new PdfArray(new PdfInteger(100), new PdfInteger(100), new PdfInteger(500), new PdfInteger(700));
            d.Pages[0].Rotation = 90;
        });

        Answer answer = await Run(client, "ocr", [File("scan.pdf", input)]);

        // The viewer shows the 400 by 600 crop box turned: 600 wide, 400 high. The words sit at (50, 1900) of the
        // 1000 by 2000 text page, so at (30, 380) of what the viewer shows, its top-left; turned back, that is
        // (500 - 380, 100 + 30) on the page.
        var texts = new TextOrigins();
        answer.Pdf().Pages[0].ReadContent(texts);
        (double x, double y) = texts.Origins.Single(o => o.Text.Contains("Invoice", StringComparison.Ordinal)).Origin;
        Assert.Equal(120, x, tolerance: 0.01);
        Assert.Equal(130, y, tolerance: 0.01);
    }

    [Fact]
    public async Task Pages_that_have_text_are_left_unless_asked()
    {
        (HttpClient client, FakeRunner runner) = Reading();
        byte[] input = Pages(3, firstPageText: "This page was typed, not scanned.");

        Answer skipping = await Run(client, "ocr", [File("mixed.pdf", input)]);
        int calls = runner.Calls.Count;
        Answer all = await Run(client, "ocr", [File("mixed.pdf", input)], ("redo", "all"));

        Assert.Equal([1], skipping.Report!.Value.GetProperty("skipped").EnumerateArray().Select(p => p.GetInt32()));
        Assert.Equal(2, skipping.Report!.Value.GetProperty("pages").GetInt32());
        Assert.DoesNotContain("Invoice", Texts(skipping.Pdf())[0], StringComparison.Ordinal);
        Assert.Equal(4, calls);
        Assert.Equal(3, all.Report!.Value.GetProperty("pages").GetInt32());
        Assert.Contains("Invoice", Texts(all.Pdf())[0], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "The page already has text")]
    [InlineData(2, "Both pages already have text")]
    [InlineData(3, "All 3 pages already have text")]
    public async Task When_every_page_has_text_the_file_comes_back_as_it_was(int count, string which)
    {
        (HttpClient client, FakeRunner runner) = Reading();
        var typed = new PdfDocument();
        for (int i = 0; i < count; i++)
        {
            typed.AddPage(PageSize.A4).Content.BeginText().SetFont(StandardFont.Helvetica, 12).MoveTextPosition(72, 700).ShowText("This page was typed, not scanned.").EndText();
        }

        byte[] input = Save(typed);

        Answer answer = await Run(client, "ocr", [File("typed.pdf", input)]);

        Assert.Equal(input, answer.Data);
        Assert.Empty(runner.Calls);
        JsonElement report = answer.Report!.Value;
        Assert.Equal(0, report.GetProperty("pages").GetInt32());
        Assert.Equal(0, report.GetProperty("words").GetInt32());
        Assert.Equal($"{which}, so the file is unchanged. If searching it finds only a stamp or a header, choose \"Read them too\".", report.GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public async Task Only_the_chosen_pages_are_read()
    {
        (HttpClient client, FakeRunner runner) = Reading();

        Answer answer = await Run(client, "ocr", [File("scan.pdf", Pages(4))], ("pages", "2, 4"));

        Assert.Equal(["2", "4"], runner.Calls.Where(c => c.Program.EndsWith("pdftoppm", StringComparison.Ordinal)).Select(c => c.After("-f")).Order());
        List<string> texts = Texts(answer.Pdf());
        Assert.DoesNotContain("Invoice", texts[0], StringComparison.Ordinal);
        Assert.Contains("Invoice", texts[3], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_large_page_is_drawn_at_fewer_dots_per_inch()
    {
        (HttpClient client, FakeRunner runner) = Reading();
        var poster = new PdfDocument();
        poster.AddPage(new PageSize(2384, 3370));

        await Run(client, "ocr", [File("poster.pdf", Save(poster))]);

        // A0 at 300 dpi would be 140 million pixels; 160 dpi keeps it under 40 million.
        Assert.Equal("160", runner.Calls.First().After("-r"));
        Assert.Equal("160", runner.Calls.Last().After("--dpi"));
    }

    [Theory]
    [InlineData("eng,deu", "eng+deu")]
    [InlineData("deu+eng", "deu+eng")]
    [InlineData("""["deu","eng"]""", "deu+eng")]
    [InlineData(" deu ", "deu")]
    public async Task Languages_can_be_listed_several_ways(string languages, string expected)
    {
        (HttpClient client, FakeRunner runner) = Reading();

        await Run(client, "ocr", [File("scan.pdf", Pages(1))], ("languages", languages));

        Assert.Equal(expected, runner.Calls.Last().After("-l"));
    }

    [Fact]
    public async Task A_language_Tesseract_does_not_have_is_refused_with_the_ones_it_has()
    {
        (HttpClient client, FakeRunner runner) = Reading();

        Answer answer = await Run(client, "ocr", [File("scan.pdf", Pages(1))], ("languages", "eng,xyz"));

        Assert.Equal(400, answer.Status);
        Assert.Equal("Tesseract on this server can't read \"xyz\". It has deu, eng.", answer.Problem);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task The_tool_lists_the_languages_by_name_in_their_order()
    {
        (HttpClient client, _) = Reading();

        JsonElement tool = JsonDocument.Parse(await client.GetStringAsync("/api/tools")).RootElement.EnumerateArray().Single(t => t.GetProperty("id").GetString() == "ocr");

        JsonElement languages = tool.GetProperty("options")[0];
        Assert.True(languages.GetProperty("multiple").GetBoolean());
        Assert.Equal("eng", languages.GetProperty("default").GetString());
        Assert.Equal(["English", "German"], languages.GetProperty("choices").EnumerateArray().Select(c => c.GetProperty("label").GetString()));
    }

    [Fact]
    public async Task OCR_reads_at_most_the_pages_the_settings_allow()
    {
        (HttpClient client, FakeRunner runner) = Reading(factory: new StudioFactory().With("Studio:MaxOcrPages", "2"));

        Answer answer = await Run(client, "ocr", [File("scan.pdf", Pages(3))]);

        Assert.Equal(400, answer.Status);
        Assert.Equal("OCR reads at most 2 pages at a time, and 3 were to be read. Choose fewer pages, or raise Studio__MaxOcrPages.", answer.Problem);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task A_page_Tesseract_finds_nothing_on_is_named()
    {
        (HttpClient client, _) = Reading(words: "");

        Answer answer = await Run(client, "ocr", [File("blank.pdf", Pages(1))]);

        Assert.Equal(200, answer.Status);
        Assert.Equal("No text was found on page 1.", answer.Report!.Value.GetProperty("warnings")[0].GetString());
    }

    [Fact]
    public async Task When_Tesseract_writes_nothing_the_answer_quotes_it()
    {
        var runner = new FakeRunner(call =>
        {
            if (call.Program.EndsWith("pdftoppm", StringComparison.Ordinal))
            {
                System.IO.File.WriteAllBytes(call.Arguments[^1] + ".png", [1]);
                return FakeRunner.Done;
            }

            return new ProgramRun(1, "", "Error, could not create PDF output file: Permission denied\n");
        });
        HttpClient client = new StudioFactory().With(runner.Programs).CreateClient();

        Answer answer = await Run(client, "ocr", [File("scan.pdf", Pages(1))]);

        Assert.Equal(400, answer.Status);
        Assert.Equal("Page 1 couldn't be read (Tesseract: Error, could not create PDF output file: Permission denied).", answer.Problem);
    }

    [Theory]
    [InlineData(null, "/usr/bin/pdftoppm", "eng", "This tool needs Tesseract, which this server doesn't have.")]
    [InlineData("/usr/bin/tesseract", null, "eng", "This tool needs Poppler's pdftoppm, which this server doesn't have.")]
    [InlineData("/usr/bin/tesseract", "/usr/bin/pdftoppm", null, "Tesseract on this server has no languages installed.")]
    public async Task Without_its_programs_or_a_language_OCR_is_unavailable(string? tesseract, string? pdftoppm, string? language, string why)
    {
        var programs = new Programs(null, pdftoppm, tesseract, new FakeRunner(_ => FakeRunner.Done), TimeSpan.FromSeconds(5), language is null ? [] : [language]);
        HttpClient client = new StudioFactory().With(programs).CreateClient();

        Answer answer = await Run(client, "ocr", [File("scan.pdf", Pages(1))]);

        Assert.Equal(501, answer.Status);
        Assert.StartsWith(why, answer.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task In_a_pipeline_OCR_can_come_before_other_tools()
    {
        (HttpClient client, _) = Reading();

        Answer answer = await Run(client, "pipeline", [File("scan.pdf", Pages(2))], ("steps", """[{"tool":"ocr","options":{"languages":["deu"]}},{"tool":"protect","options":{"userPassword":"s3cret"}}]"""));

        Assert.Contains("Invoice", Texts(answer.Pdf("s3cret"))[0], StringComparison.Ordinal);
    }

    [Fact]
    public void Tesseracts_language_list_is_read_without_its_heading_or_osd()
    {
        string output = "List of available languages in \"/usr/share/tesseract-ocr/5/tessdata/\" (4):\neng\nosd\nchi_sim\ndeu\n";

        Assert.Equal(["eng", "chi_sim", "deu"], Programs.ParseLanguages(output));
    }

    [ProgramsFact("tesseract", "pdftoppm")]
    public async Task Tesseract_reads_a_scanned_page()
    {
        byte[] scan = Scanned("Invoice 4711 was paid in full", turned: false);

        Answer answer = await Run(new StudioFactory().CreateClient(), "ocr", [File("scan.pdf", scan)]);

        string text = Texts(answer.Pdf())[0];
        Assert.Contains("Invoice", text, StringComparison.Ordinal);
        Assert.Contains("4711", text, StringComparison.Ordinal);
        Assert.True(answer.Report!.Value.GetProperty("words").GetInt32() >= 5);
    }

    [ProgramsFact("tesseract", "pdftoppm")]
    public async Task Tesseract_reads_a_scanned_page_that_is_turned()
    {
        byte[] scan = Scanned("Delivery note 2026 signed", turned: true);

        Answer answer = await Run(new StudioFactory().CreateClient(), "ocr", [File("scan.pdf", scan)]);

        string text = Texts(answer.Pdf())[0];
        Assert.Contains("Delivery", text, StringComparison.Ordinal);
        Assert.Contains("signed", text, StringComparison.Ordinal);
    }

    /// <summary>
    /// A page that is only a picture of text, as a scanner makes it: the text is set in Helvetica, drawn to a PNG
    /// by pdftoppm and put on an A4 page. Turned, the page is landscape with /Rotate 90 and the picture drawn so that a
    /// viewer shows it upright.
    /// </summary>
    private static byte[] Scanned(string words, bool turned)
    {
        var typed = new PdfDocument();
        typed.AddPage(PageSize.A4).Content.BeginText().SetFont(StandardFont.Helvetica, 28).MoveTextPosition(60, 700).ShowText(words).EndText();
        using var folder = new Scratch();
        typed.Save(folder.File("typed.pdf"));
        var programs = new Programs(null, null, null, new ProgramRunner(), TimeSpan.FromSeconds(60));
        programs.Run(Programs.Locate("pdftoppm")!, ["-r", "200", "-gray", "-png", "-singlefile", folder.File("typed.pdf"), folder.File("typed")], folder, CancellationToken.None);
        PdfImage picture = PdfImage.Load(System.IO.File.ReadAllBytes(folder.File("typed.png")));

        var scan = new PdfDocument();
        if (turned)
        {
            PdfPage page = scan.AddPage(new PageSize(PageSize.A4.Height, PageSize.A4.Width));
            page.Rotation = 90;
            page.Content.SaveState().Transform(0, 1, -1, 0, PageSize.A4.Height, 0).DrawImage(picture, 0, 0, PageSize.A4.Width, PageSize.A4.Height).RestoreState();
        }
        else
        {
            scan.AddPage(PageSize.A4).Content.DrawImage(picture, 0, 0, PageSize.A4.Width, PageSize.A4.Height);
        }

        Assert.Equal("", scan.Pages[0].ExtractText().Trim());
        return Save(scan);
    }

    private static byte[] Save(PdfDocument document)
    {
        using var stream = new MemoryStream();
        document.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Where each piece of text starts on the page, in the page's own coordinates.</summary>
    private sealed class TextOrigins : IContentListener
    {
        public List<(string Text, (double X, double Y) Origin)> Origins { get; } = [];

        public void ShowText(TextEvent text) => Origins.Add((text.Text, (text.TextMatrix * text.Ctm).Transform(0, 0)));

        public void PaintPath(PathEvent path)
        {
        }

        public void DrawImage(ImageEvent image)
        {
        }
    }
}
