using System.IO.Compression;
using static PdfOmnibus.Studio.Tests.Studio;

namespace PdfOmnibus.Studio.Tests;

public sealed class PageToolTests(StudioFactory factory) : IClassFixture<StudioFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Merge_keeps_the_order_the_files_came_in()
    {
        Answer answer = await Run(_client, "merge", [File("a.pdf", Pages(2)), File("b.pdf", Pages(3))]);

        Assert.Equal(["Page 1", "Page 2", "Page 1", "Page 2", "Page 3"], Texts(answer.Pdf()));
        Assert.Equal("merged.pdf", answer.FileName);
    }

    [Fact]
    public async Task Merge_needs_two_files()
    {
        Answer answer = await Run(_client, "merge", [File("a.pdf", Pages(2))]);

        Assert.Equal(400, answer.Status);
        Assert.Contains("2 to 50 files", answer.Problem);
    }

    [Fact]
    public async Task Split_every_two_pages_gives_a_zip_of_three_files()
    {
        Answer answer = await Run(_client, "split", [File("report.pdf", Pages(5))], ("mode", "every"), ("every", "2"));

        Assert.Equal(200, answer.Status);
        Assert.Equal("application/zip", answer.ContentType);
        using var zip = new ZipArchive(new MemoryStream(answer.Data));
        Assert.Equal(["report-001-p1-2.pdf", "report-002-p3-4.pdf", "report-003-p5.pdf"], zip.Entries.Select(e => e.Name));
        using var last = new MemoryStream();
        zip.Entries[2].Open().CopyTo(last);
        Assert.Equal(["Page 5"], Texts(PdfDocument.Open(last.ToArray())));
    }

    [Fact]
    public async Task Split_by_ranges_makes_one_file_for_each()
    {
        Answer answer = await Run(_client, "split", [File("report.pdf", Pages(5))], ("mode", "ranges"), ("ranges", "1-2, 5"));

        using var zip = new ZipArchive(new MemoryStream(answer.Data));
        Assert.Equal(2, zip.Entries.Count);
        Assert.Equal(2, answer.Report!.Value.GetProperty("files").GetInt32());
    }

    [Fact]
    public async Task Organize_reorders_rotates_and_drops_pages()
    {
        Answer answer = await Run(_client, "organize", [File("a.pdf", Pages(3))], ("pages", """[{"page": 3, "rotate": 90}, {"page": 1}]"""));

        PdfDocument result = answer.Pdf();
        Assert.Equal(["Page 3", "Page 1"], Texts(result));
        Assert.Equal([90, 0], result.Pages.Select(p => p.Rotation));
    }

    [Fact]
    public async Task Organize_refuses_a_page_twice()
    {
        Answer answer = await Run(_client, "organize", [File("a.pdf", Pages(3))], ("pages", """[{"page": 2}, {"page": 2}]"""));

        Assert.Equal(400, answer.Status);
        Assert.Contains("listed twice", answer.Problem);
    }

    [Fact]
    public async Task Rotate_turns_only_the_pages_named()
    {
        Answer answer = await Run(_client, "rotate", [File("a.pdf", Pages(3))], ("angle", "180"), ("pages", "2"));

        Assert.Equal([0, 180, 0], answer.Pdf().Pages.Select(p => p.Rotation));
    }

    [Fact]
    public async Task Remove_pages_understands_last()
    {
        Answer answer = await Run(_client, "remove-pages", [File("a.pdf", Pages(4))], ("pages", "1, last"));

        Assert.Equal(["Page 2", "Page 3"], Texts(answer.Pdf()));
    }

    [Fact]
    public async Task Remove_pages_leaves_at_least_one()
    {
        Answer answer = await Run(_client, "remove-pages", [File("a.pdf", Pages(2))], ("pages", "all"));

        Assert.Equal(400, answer.Status);
    }

    [Fact]
    public async Task Extract_pages_keeps_the_order_given()
    {
        Answer answer = await Run(_client, "extract-pages", [File("a.pdf", Pages(3))], ("pages", "3, 1"));

        Assert.Equal(["Page 3", "Page 1"], Texts(answer.Pdf()));
    }

    [Fact]
    public async Task Page_labels_switch_from_roman_to_decimal()
    {
        Answer answer = await Run(_client, "page-labels", [File("a.pdf", Pages(4))],
            ("labels", """[{"page": 1, "style": "lowerRoman"}, {"page": 3, "style": "decimal", "prefix": "A-"}]"""));

        PdfDocument result = answer.Pdf();
        Assert.Equal(["i", "ii", "A-1", "A-2"], Enumerable.Range(0, 4).Select(result.GetPageLabel));
    }

    [Fact]
    public async Task A_page_that_does_not_exist_is_named_in_the_problem()
    {
        Answer answer = await Run(_client, "extract-pages", [File("a.pdf", Pages(3))], ("pages", "7"));

        Assert.Equal(400, answer.Status);
        Assert.Equal("Page 7 doesn't exist: the file has 3 pages.", answer.Problem);
    }
}
